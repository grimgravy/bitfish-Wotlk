using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;

namespace Bitfish
{
    /// <summary>
    /// TODO:
    /// Logging
    /// </summary>
    public class Bot
    {
        public struct Stats
        {
            public static int afkTime = 290;
            public int
                seconds,
                startTime,
                fishCaught,
                nextAfkTime;
        }

        private readonly BackgroundWorker worker;
        private readonly BackgroundWorker clock;
        private readonly MemoryReader mem;
        private readonly Random random;
        private readonly BotFunctions func;
        private Config config;
        private Stats session;

        // blacklist these guids, clicked bobbers stay in memory for a small time
        // the que will hold last 5 bobbers
        private readonly Queue<ulong> prevBobbers;

        // Tracks wheter the bot as failed to fish {maxFails} number times in a row
        private bool failed;
        private readonly int maxFails;

        public Bot(MemoryReader mem)
        {
            this.mem = mem;
            worker = new BackgroundWorker();
            clock = new BackgroundWorker();
            random = new Random();
            prevBobbers = new Queue<ulong>();
            session = new Stats();
            func = new BotFunctions(mem);

            worker.WorkerReportsProgress = true;
            worker.WorkerSupportsCancellation = true;
            worker.DoWork += new DoWorkEventHandler(DoWork);
            worker.RunWorkerCompleted += new RunWorkerCompletedEventHandler(Finished);
            worker.ProgressChanged += new ProgressChangedEventHandler(FishCaught);

            clock.WorkerReportsProgress = true;
            clock.WorkerSupportsCancellation = true;
            clock.DoWork += new DoWorkEventHandler(ClockWork);
            clock.ProgressChanged += new ProgressChangedEventHandler(ClockTick);

            failed = false;
            maxFails = 6;
        }

        /// <summary>
        /// Starts the bot. Before we start the fishing routune we first load current 
        /// config from option GUI.
        /// </summary>
        internal void Start(out bool started)
        {
            started = false;

            // Antes era só uma verificação: se o Object Manager não existisse
            // na hora do clique, o bot desistia. Agora ele tenta reconectar
            // ao WoW novo por até 2 minutos, esperando você entrar no mundo.
            for (int i = 0; i < 60; i++)
            {
                bool connected = false;
                try
                {
                    connected = mem.Reconnect();
                }
                catch (Exception ex)
                {
                    Console.WriteLine("Reconnect falhou: " + ex.Message);
                    connected = false;
                }

                if (connected)
                    break;

                BitfishForm.instance.UpdateStatus(false, true);
                Console.WriteLine("Aguardando entrar no mundo... tentando reconectar ao WoW.");
                Thread.Sleep(2000);
            }

            if (!mem.StatusCheckObjectManager())
            {
                BitfishForm.instance.UpdateStatus(false, true);
                Console.WriteLine("Can't find object list. Please enter world.");
                started = false;
                return;
            }

            // load config with current option values
            config = BitfishForm.instance.ReadOptionValues();
            func.SetConfig(config);

            // Create a background worker and start fishing
            if (!worker.IsBusy)
            {
                func.EquipFishingPole();

                worker.RunWorkerAsync();
                clock.RunWorkerAsync();
                started = true;
            }
        }

        /// <summary>
        /// Stops the bot. When stopped it can be started again and the current session
        /// will keep on going as normal.
        /// </summary>
        internal void Stop()
        {
            Console.WriteLine("Stopping the bot ...");
            worker.CancelAsync();
            clock.CancelAsync();
        }

        /// <summary>
        /// Make character start fish
        /// </summary>
        private void BeginFishing()
        {
            mem.LuaDoString("CastSpellByName('Fishing')");
            Thread.Sleep(1500);
        }

        /// <summary>
        /// Main bot routine
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void DoWork(object sender, DoWorkEventArgs e)
        {
            // If routine generates too many fails we stop
            int fails = 0;

            session.startTime = session.seconds;
            session.nextAfkTime = session.startTime + Stats.afkTime;

            Point fishingPosition = mem.ReadPlayerPosition();

            bool inWintergrasp = func.IsPlayerInWG();
            int wgStartTime = 0;
            if (inWintergrasp)
            {
                wgStartTime = func.GetWGTimer() + session.startTime;
                Console.WriteLine($"[{session.seconds}] Wintergrasp will start at: [{wgStartTime}]");
            }

            // wait a global for fish pole equip
            if (config.AutoEquip)
                Thread.Sleep(1000);

            while (fails < maxFails)
            {
                // Item 3: se o jogador saiu do jogo no meio da pescaria,
                // não conta como falha. Pausa, tenta reconectar e continua.
                // Sem isso, 6 tentativas sem bobber paravam o bot sozinho.
                if (!mem.StatusCheckObjectManager())
                {
                    Console.WriteLine("Perdi conexão com o WoW, aguardando voltar...");
                    try
                    {
                        if (mem.Reconnect())
                        {
                            Console.WriteLine("Reconectado ao WoW.");
                            fails = 0;
                            fishingPosition = mem.ReadPlayerPosition();
                        }
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("Reconnect falhou: " + ex.Message);
                    }
                    Thread.Sleep(2000);
                    continue;
                }

                #region BreakEvents

                if (CancellationPending(worker, e))
                {
                    Console.WriteLine("A cancellation is pending.");
                    break;
                }

                if (func.IsPlayerDead())
                {
                    Console.WriteLine("Player is dead.");
                    break;
                }

                if (func.HasPlayerMoved(fishingPosition))
                {
                    Console.WriteLine("Player has moved.");
                    break;
                }

                if (func.HasTimerExpired(session))
                {
                    Console.WriteLine("Timer has expired.");
                    break;
                }

                if (func.NearbyPlayers(40, 25, session))
                {
                    Console.WriteLine("Detected nearby players for too long");
                    break;
                }

                if (inWintergrasp && config.Wintergrasp)
                {
                    if (session.seconds > wgStartTime - 300)
                    {
                        Console.WriteLine("Wintergrasp is starting soon!");
                        break;
                    }
                }

                #endregion BreakEvents

                // Prevent <Away> tag
                if (config.PreventAfk && func.IsPlayerAfk(ref session))
                {
                    KeyHandler.PressKey(0x25, 100); // Seta esquerda
                    Thread.Sleep(100);
                    KeyHandler.PressKey(0x27, 100); // Seta direita
                }

                // Start cast
                BeginFishing();

                // Search for bobber
                GameObject bobber = mem.FindBobber(prevBobbers);
                if (bobber == null)
                {
                    fails++;
                    Console.WriteLine("No bobber was found!");
                    Thread.Sleep(2000);
                    continue;
                }

                bool fish = false;  // fish hooked?
                int timeout = 24;   // 24 x 500ms = 12 segundos até desistir
                int ticks = 0;

                // wait for fish to hook.
                // Stop if either timer has exceeded or a fish is on the hook.
                // v2: verifica a cada 500ms em vez de 1s — detectar a mordida
                // mais cedo dá mais margem antes da boia sumir.
                while (!fish && ticks < timeout)
                {
                    if (CancellationPending(worker, e) ||
                        func.HasPlayerMoved(fishingPosition) ||
                        func.IsPlayerDead())
                    {
                        break;
                    }

                    Thread.Sleep(500);
                    fish = mem.ReadBobberStatus(bobber);
                    ticks++;
                }

                // check if a fish was hooked
                if (fish)
                {
                    // v2 — crash na hora de pegar a isca (confirmado por Alan):
                    // o bot esperava 1,5 a 2,5s DEPOIS de detectar a mordida
                    // para clicar. Nesse tempo a boia pode sumir (o peixe
                    // escapa em poucos segundos) e o InteractUnit com a
                    // boia morta derruba o WoW com #132 (0x00000008).
                    // Agora: rebusca a boia NA HORA e clica rápido, sem
                    // a espera longa entre detectar e clicar.
                    if (!mem.StatusCheckObjectManager())
                    {
                        Console.WriteLine("Object Manager sumiu antes do loot, pulando este peixe.");
                        fails++;
                        Thread.Sleep(2000);
                        continue;
                    }

                    // Rebusca: se a boia não está mais na lista de objetos,
                    // ela já sumiu — não clica.
                    GameObject fresh = mem.FindBobber(prevBobbers);
                    if (fresh == null || fresh.guid != bobber.guid)
                    {
                        Console.WriteLine("Boia sumiu antes do loot, pulando este peixe.");
                        fails++;
                        Thread.Sleep(2000);
                        continue;
                    }
                    bobber = fresh;

                    // Clica rápido: só 200-500ms, não 1,5-2,5s.
                    Thread.Sleep(random.Next(300) + 200);
                    mem.LuaMouseoverInteract(bobber);
                    session.fishCaught++;
                    worker.ReportProgress(session.fishCaught);

                    // add guid to blacklist
                    prevBobbers.Enqueue(bobber.guid);
                    if (prevBobbers.Count > 5)
                        prevBobbers.Dequeue();

                    // check slots left
                    if (config.StopIfInventoryFull)
                    {
                        int slots = func.GetFreeInventorySlots();
                        if (slots == 0)
                        {
                            Console.WriteLine("Inventory has no free slots left, stopping");
                            break;
                        }
                    }
                }
                else
                {
                    Console.WriteLine("Failed to click on bobber");
                    // add guid to blacklist
                    prevBobbers.Enqueue(bobber.guid);
                    if (prevBobbers.Count > 5)
                        prevBobbers.Dequeue();
                    fails++;
                }

                // REMOVIDO o segundo Interact incondicional que existia aqui.
                // Antes o bot clicava na boia de novo SEMPRE, mesmo quando
                // não tinha peixe (timeout de 12s) ou a boia já tinha sido
                // lootada e sumido. Esse clique numa boia morta é o
                // candidato mais provável ao #132 deste crash: o log mostra
                // a boia sendo rastreada no momento da queda e o WoW
                // tentando ler 0x00000008. Agora só há UM clique, e só
                // quando fish == true, dentro do if acima.
                Thread.Sleep(random.Next(500) + 1000);
            }

            if (fails == maxFails)
                failed = true;
        }

        /// <summary>
        /// Updates the fish caught label
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void FishCaught(object sender, ProgressChangedEventArgs e)
        {
            BitfishForm.instance.UpdateFishCaught(e.ProgressPercentage);
        }

        /// <summary>
        /// Update clock label
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ClockTick(object sender, ProgressChangedEventArgs e)
        {
            BitfishForm.instance.UpdateTimer(session.seconds);
        }

        /// <summary>
        /// Ticks the clock 1 sec
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void ClockWork(object sender, DoWorkEventArgs e)
        {
            while (true)
            {
                clock.ReportProgress(session.seconds);
                if (CancellationPending(clock, e))
                    break;
                Thread.Sleep(1000);
                session.seconds++;
            }
        }

        /// <summary>
        /// Routine when bot has finished fishing. In this state we can be either safe,
        /// in combat or dead. If we are in combat we should just wait and die, release spirit
        /// and check if logout.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void Finished(object sender, RunWorkerCompletedEventArgs e)
        {
            Console.WriteLine("Bot has been stopped.");
            BitfishForm.instance.UpdateStatus(false);

            if (clock.IsBusy)
                clock.CancelAsync();

            if (failed)
                Console.WriteLine("The bot has been stopped due to too many failed fishing attempts!");

            bool dead = func.IsPlayerDead();

            if (dead)
                func.ReleaseAndLogout(random.Next(1000) + 500);
            else
            {
                // we are alive, but are we in combat?
                bool combat = func.IsPlayerInCombat();
                if (combat)
                {
                    // yea, let's wait till we die
                    // warning: this could potentially get stuck in a loop
                    Console.WriteLine("We are in combat! Waiting to die...");
                    while (!func.IsPlayerDead())
                        Thread.Sleep(1000);

                    Console.WriteLine("Player has died.");
                    func.ReleaseAndLogout(random.Next(1300) + 500);
                }
            }

            if (config.HearthstoneWhenDone)
            {
                Console.WriteLine("Casting Hearthstone");
                mem.LuaDoString("UseItemByName(\"Hearthstone\")");
                if (config.LogoutWhenDone)
                {
                    // wait 20s for hearthstone and loading
                    Console.WriteLine("Waiting 20s for casting and loading screen until logout ...");
                    Thread.Sleep(20000);
                    mem.LuaDoString("Logout()");
                }
            }
            else if (config.LogoutWhenDone)
                mem.LuaDoString("Logout()");
        }

        /// <summary>
        /// Check if we have a cancel pending
        /// </summary>
        /// <param name="e"></param>
        /// <returns>true if worker is cancelled</returns>
        private bool CancellationPending(BackgroundWorker w, DoWorkEventArgs e)
        {
            // Check if we have a cancel pending
            if (w.CancellationPending)
            {
                e.Cancel = true;
                return true;
            }
            return false;
        }
    }
}
