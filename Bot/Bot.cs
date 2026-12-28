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
        private string stopReason = "stopped by user";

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

            stopReason = "stopped by user";
            InstallChatWatcher();

            Point fishingPosition = mem.ReadPlayerPosition();

            bool inWintergrasp = func.IsPlayerInWG();
            int wgStartTime = -1;
            if (inWintergrasp)
            {
                int wgWait = func.GetWGTimer();
                if (wgWait > 0)
                {
                    wgStartTime = wgWait + session.startTime;
                    Console.WriteLine(
                        $"Wintergrasp: next battle in {wgWait / 60} min.");
                }
                else
                {
                    Console.WriteLine(
                        "Wintergrasp: battle timer unknown (in progress?), fishing normally.");
                }
            }

            // wait a global for fish pole equip
            if (config.AutoEquip)
                Thread.Sleep(1000);

            DateTime? outOfWorldSince = null;
            while (fails < maxFails)
            {
                // Item 3: se o jogador saiu do jogo no meio da pescaria,
                // não conta como falha. Pausa, tenta reconectar e continua.
                // Sem isso, 6 tentativas sem bobber paravam o bot sozinho.
                if (!mem.StatusCheckObjectManager())
                {
                    if (CancellationPending(worker, e))
                        break;
                    if (outOfWorldSince == null)
                    {
                        outOfWorldSince = DateTime.Now;
                        // Closed process vs logout: say which one it
                        // was. Either way fishing is paused now and
                        // the bot stops for good after the 60s below
                        // if Wow does not come back.
                        BitfishForm.instance.Log(mem.IsWowProcessAlive()
                            ? "Lost connection to Wow, waiting to reconnect..."
                            : "Wow was closed, waiting up to 60s to reconnect...");
                        BitfishForm.instance.SetWaitingReconnect(true);
                    }
                    // Game closed / logged out for good: stop after
                    // 60 seconds instead of waiting forever with the
                    // window still showing "Fishing".
                    if ((DateTime.Now - outOfWorldSince.Value).TotalSeconds > 60)
                    {
                        BitfishForm.instance.Log("Wow not found for 60s, stopping.");
                        stopReason = "lost connection to Wow";
                        break;
                    }
                    try
                    {
                        if (mem.Reconnect())
                        {
                            BitfishForm.instance.Log("Reconnected to Wow.");
                            BitfishForm.instance.SetWaitingReconnect(false);
                            outOfWorldSince = null;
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
                outOfWorldSince = null;

                #region BreakEvents

                if (CancellationPending(worker, e))
                {
                    Console.WriteLine("A cancellation is pending.");
                    break;
                }

                if (func.IsPlayerDead())
                {
                    Console.WriteLine("Player is dead.");
                    stopReason = "player died";
                    break;
                }

                if (func.HasPlayerMoved(fishingPosition))
                {
                    Console.WriteLine("Player has moved.");
                    stopReason = "player moved";
                    break;
                }

                if (func.IsDungeonFinderCalling())
                {
                    BitfishForm.instance.Log("Dungeon Finder / Battleground / Arena called, stopping fishing.");
                    stopReason = "dungeon finder / battleground / arena called";
                    break;
                }

                if (func.HasTimerExpired(session))
                {
                    Console.WriteLine("Timer has expired.");
                    stopReason = "timer expired";
                    break;
                }

                if (func.NearbyPlayers(40, 25, session))
                {
                    Console.WriteLine("Detected nearby players for too long");
                    stopReason = "player nearby for too long";
                    break;
                }

                if (inWintergrasp && config.Wintergrasp && wgStartTime > 0)
                {
                    if (session.seconds > wgStartTime - 300)
                    {
                        Console.WriteLine("Wintergrasp is starting soon!");
                    stopReason = "Wintergrasp starting soon";
                        break;
                    }
                }

                #endregion BreakEvents

                // Prevent <Away> tag
                if (config.PreventAfk && mem.IsInWorld() && func.IsPlayerAfk(ref session))
                {
                    KeyHandler.PressKey(0x25, 100); // Seta esquerda
                    Thread.Sleep(100);
                    KeyHandler.PressKey(0x27, 100); // Seta direita
                }

                PollChatWatcher();

                // Start cast
                DateTime castStart = DateTime.Now;
                BeginFishing();

                // Search for bobber, retrying for a few seconds: the
                // bobber object can take a moment to appear in the
                // object list after the cast lands.
                GameObject bobber = null;
                for (int attempt = 0; attempt < 8 && bobber == null; attempt++)
                {
                    bobber = mem.FindBobber(prevBobbers);
                    if (bobber == null)
                        Thread.Sleep(500);
                }
                if (bobber == null)
                {
                    // Wow closed/logged out while searching: not a
                    // failed cast. The loop top handles reconnect/stop.
                    if (!mem.IsInWorld())
                        continue;
                    fails++;
                    BitfishForm.instance.Log($"No bobber found (fail {fails}/{maxFails}).");
                    Thread.Sleep(2000);
                    continue;
                }

                bool fish = false;  // fish hooked?
                bool lostWorld = false;  // Wow closed/logged out mid-cast
                int timeout = 110;  // 110 x 200ms = 22s (full fishing channel)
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

                    // Dungeon Finder popup mid-cast: abandon this cast
                    // (the main loop stop check handles the rest).
                    if (ticks % 5 == 0 && func.IsDungeonFinderCalling())
                        break;

                    // Logout/teleport/Wow closed mid-cast: abandon
                    // immediately, never click or inject out of world.
                    if (!mem.IsInWorld())
                    {
                        lostWorld = true;
                        break;
                    }

                    Thread.Sleep(200);
                    fish = mem.ReadBobberStatus(bobber);
                    ticks++;
                }

                // Wow went away mid-cast: not a failed cast and not
                // "no bite". Loop top runs reconnect, then stops
                // after 60s if Wow stays closed.
                if (lostWorld)
                    continue;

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
                    // Fast alive check (two reads) instead of the old
                    // full object-list re-scan, which was slow in
                    // crowded Dalaran and let fish get away. Clicking
                    // a despawned bobber crashes WoW (#132), so never
                    // click without this check.
                    if (!mem.IsInWorld())
                        continue;
                    if (!mem.IsBobberAlive(bobber))
                    {
                        BitfishForm.instance.Log("Bobber gone before loot, skipping this fish.");
                        prevBobbers.Enqueue(bobber.guid);
                        if (prevBobbers.Count > 5)
                            prevBobbers.Dequeue();
                        fails++;
                        Thread.Sleep(1000);
                        continue;
                    }
                    Thread.Sleep(random.Next(100) + 50);
                    mem.LuaMouseoverInteract(bobber);

                    // Collect the loot ourselves: OnRightClickObject only
                    // opens the loot window unless the player has Auto
                    // Loot enabled in Interface options. Without this the
                    // fish stayed in the window and was lost on recast.
                    Thread.Sleep(500);
                    mem.LuaDoString("for i=1,GetNumLootItems() do LootSlot(i) ConfirmLootSlot(i) end");
                    Thread.Sleep(300);
                    mem.LuaDoString("CloseLoot()");
                    session.fishCaught++;
                    double lootSeconds = (DateTime.Now - castStart).TotalSeconds;
                    BitfishForm.instance.Log(
                        $"Fish caught! Total: {session.fishCaught} (loot collected in {lootSeconds:0.0}s)");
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
                            stopReason = "inventory full";
                            break;
                        }
                    }
                }
                else
                {
                    BitfishForm.instance.Log($"No bite this cast (fail {fails}/{maxFails}).");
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
                PollChatWatcher();
                Thread.Sleep(random.Next(500) + 1000);
            }

            if (fails == maxFails)
            {
                failed = true;
                stopReason = "too many failed casts";
            }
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
            // An unhandled error in DoWork (e.g. Wow closed at a
            // moment a memory read was not guarded) used to end
            // here silently as "stopped by user". Name it, and if
            // the Wow process is gone call it what it is so the
            // Reconnect button/status show up.
            if (e.Error != null)
            {
                BitfishForm.instance.Log("Fishing stopped with error: " + e.Error.Message);
                if (stopReason == "stopped by user")
                    stopReason = mem.IsWowProcessAlive()
                        ? "error while fishing"
                        : "lost connection to Wow";
            }
            BitfishForm.instance.SetWaitingReconnect(false);
            BitfishForm.instance.UpdateStatus(false);
            BitfishForm.instance.RegisterStop(stopReason);
            if (stopReason != "stopped by user")
                BitfishForm.instance.PlayAlert(failed || e.Error != null);

            if (clock.IsBusy)
                clock.CancelAsync();

            if (failed)
                Console.WriteLine("The bot has been stopped due to too many failed fishing attempts!");

            // If we are no longer in the world (logout, loading, WoW
            // closed), there is nothing to release/hearthstone/logout.
            // Reading player health here used to crash the app with
            // "ReadInt failed".
            if (!mem.StatusCheckObjectManager())
            {
                BitfishForm.instance.Log("Not in world anymore, skipping release/hearthstone/logout.");
                return;
            }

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
        /// Installs a small Lua frame in the game that records whispers
        /// and rare+ loot into globals we can poll. 1.1.0 sound alerts.
        /// </summary>
        private void InstallChatWatcher()
        {
            try
            {
                mem.LuaDoString(
                    "BITFISH_WHISPER=BITFISH_WHISPER or '' BITFISH_RARE=BITFISH_RARE or '' " +
                    "if not BITFISH_FRAME then BITFISH_FRAME=CreateFrame('Frame') " +
                    "BITFISH_FRAME:RegisterEvent('CHAT_MSG_WHISPER') " +
                    "BITFISH_FRAME:RegisterEvent('CHAT_MSG_LOOT') " +
                    "BITFISH_FRAME:SetScript('OnEvent',function(self,event,msg,sender) " +
                    "if event=='CHAT_MSG_WHISPER' then BITFISH_WHISPER=tostring(sender)..': '..tostring(msg) " +
                    "elseif event=='CHAT_MSG_LOOT' and msg and (msg:find('cff0070dd') or msg:find('cffa335ee') or msg:find('cffff8000')) then BITFISH_RARE=msg end end) end");
            }
            catch (Exception ex)
            {
                Console.WriteLine("Chat watcher install failed: " + ex.Message);
            }
        }

        private void PollChatWatcher()
        {
            try
            {
                // /reload wipes the watcher frame; reinstall it
                // (no-op when it still exists) so whisper/rare
                // alerts keep working after a UI reload.
                InstallChatWatcher();

                string whisper = mem.LuaGetLocalizedText("BITFISH_WHISPER")?.Trim();
                if (!string.IsNullOrEmpty(whisper))
                {
                    mem.LuaDoString("BITFISH_WHISPER=''");
                    BitfishForm.instance.Log("Whisper received: " + whisper);
                    BitfishForm.instance.PlayAlert(true);
                }

                string rare = mem.LuaGetLocalizedText("BITFISH_RARE")?.Trim();
                if (!string.IsNullOrEmpty(rare))
                {
                    mem.LuaDoString("BITFISH_RARE=''");
                    BitfishForm.instance.Log("Rare loot: " + rare);
                    BitfishForm.instance.PlayAlert();
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("Chat watcher poll failed: " + ex.Message);
            }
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
