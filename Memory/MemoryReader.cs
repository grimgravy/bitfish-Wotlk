using System;
using System.Collections.Generic;
using System.Diagnostics;
using Magic;

namespace Bitfish
{
    public class MemoryReader
    {
        private readonly BlackMagic blackMagic;
        private ObjectManager objManager;

        private Hook hook;
        private Lua lua;

        private bool ready;
        private int processId;

        public MemoryReader()
        {
            blackMagic = new BlackMagic();
        }

        internal bool OpenProcess(int id)
        {
            processId = id;
            objManager = new ObjectManager(blackMagic);
            return blackMagic.Open(id);
        }

        internal bool Init()
        {
            Console.WriteLine("Initializing Memory Reader ...");

            // find the object manager list
            // Na tela de login / loading o endereço do Object Manager ainda
            // não é válido e o ReadUInt lança exceção. Isso não é erro fatal,
            // só significa "ainda não entrou no mundo".
            try
            {
                ready = objManager.Init();
            }
            catch (Exception ex)
            {
                Console.WriteLine("Object Manager init() failed: " + ex.Message);
                ready = false;
            }

            if (!ready)
            {
                Console.WriteLine("Object Manager init() failed! Please retry when entered world.");
                // Não instala o hook antes de entrar no mundo: injetar Lua
                // na tela de login / loading pode derrubar o WoW com #132
                // (o cliente tenta usar um ponteiro que ainda não existe).
                return false;
            }

            // hook - só depois de confirmar que o jogador está no mundo
            if (hook == null)
            {
                hook = new Hook(blackMagic);
                lua = new Lua(hook, blackMagic);
            }
            if (!hook.isHooked)
                hook.InitHook();
            if (!hook.isHooked)
                Console.WriteLine("Bitfish will not fish: hook not installed (see reason above). Wow was not closed or modified.");

            ready = ready && hook.isHooked;
            return ready;
        }

        /// <summary>
        /// Reconecta ao WoW quando o processo antigo fechou (logout / fechou o jogo
        /// e abriu de novo) ou quando o Object Manager sumiu.
        /// Procura um Wow.exe novo, abre ele, recria o ObjectManager e o Hook/Lua,
        /// que estavam presos ao processo antigo.
        /// Retorna true quando o WoW está aberto e o jogador está no mundo.
        /// </summary>
        internal bool Reconnect()
        {
            // Mesmo processo, só precisamos achar o Object Manager de novo
            // (caso de logout/login sem fechar o jogo).
            // IsProcessOpen pode ficar "true" com o handle antigo, então
            // confirma se o processo realmente ainda existe.
            if (processId != 0 && blackMagic.IsProcessOpen)
            {
                try
                {
                    Process old = Process.GetProcessById(processId);
                    if (!old.HasExited)
                        // Init() (not just the object-manager check) so
                        // the Hook/Lua also get installed when the first
                        // connection happened on the login screen.
                        return Init();
                }
                catch
                {
                    // Processo antigo morreu, cai para a busca do processo novo.
                }
            }

            // Procura o processo novo do WoW 3.3.5
            Process[] wow = Process.GetProcessesByName("Wow");
            if (wow.Length == 0)
                return false;

            int newId = wow[0].Id;

            // Processo novo: descarta tudo que pertencia ao antigo.
            // O Hook/Lua foram injetados no processo antigo, por isso
            // precisam ser recriados no Init().
            try { blackMagic.Close(); } catch { }
            processId = newId;
            objManager = new ObjectManager(blackMagic);
            hook = null;
            lua = null;

            if (!blackMagic.Open(newId))
                return false;

            return Init();
        }

        /// <summary>
        /// Tries to find the Fishing Bobber object in the object list
        /// </summary>
        /// <returns>GameObject with guid and pos if found, otherwise null</returns>
        internal GameObject FindBobber(Queue<ulong> blacklist)
        {
            // Wow closed/logged out mid-search: report "no bobber"
            // instead of throwing out of the fishing loop. The loop
            // top then runs the reconnect/stop handling.
            if (!IsInWorld())
                return null;
            try
            {
                Point player = ReadPlayerPosition();
                return objManager.Dump(blacklist, player);
            }
            catch (Exception ex)
            {
                Console.WriteLine("FindBobber failed: " + ex.Message);
                return null;
            }
        }

        /// <summary>
        /// True while the Wow process we attached to still exists.
        /// blackMagic.IsProcessOpen stays true on the stale handle
        /// after Wow is closed, so ask the OS about the PID itself.
        /// This is how "Wow was closed" is told apart from a plain
        /// logout (process alive, just out of world).
        /// </summary>
        internal bool IsWowProcessAlive()
        {
            if (processId == 0)
                return false;
            try
            {
                using (Process wow = Process.GetProcessById(processId))
                    return !wow.HasExited;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Reads the bobbing status of the bobber.
        /// </summary>
        /// <param name="bobber"></param>
        /// <returns>true if fish is hooked, otherwise false</returns>
        internal bool ReadBobberStatus(GameObject bobber)
        {
            try
            {
                byte bobbing = blackMagic.ReadByte(bobber.address + Offsets.ObjManager.BOBBING);
                return bobbing == 1;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Cheap check that the bobber object is still the same live
        /// object before clicking it: two single reads (type + guid)
        /// instead of re-scanning the whole object list. Clicking a
        /// despawned bobber crashes WoW with ERROR #132 at 007225E7
        /// (null this), seen in Dalaran sewers on 2026-12-22.
        /// </summary>
        internal bool IsBobberAlive(GameObject bobber)
        {
            try
            {
                if (bobber == null || bobber.address == 0 || bobber.guid == 0)
                    return false;
                int type = blackMagic.ReadInt(bobber.address + Offsets.ObjManager.TYPE);
                if (type != (int)ObjectManager.WowObjectType.GameObject)
                    return false;
                ulong guid = blackMagic.ReadUInt64(bobber.address + Offsets.ObjManager.GUID);
                return guid == bobber.guid;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Cheap in-world check (three reads, no object scan). False on
        /// login/character/loading screens and after logout.
        /// </summary>
        internal bool IsInWorld()
        {
            try
            {
                if (!blackMagic.IsProcessOpen)
                    return false;
                uint clientConnection = blackMagic.ReadUInt(Offsets.ObjManager.CLIENT_CONNECTION);
                if (clientConnection == 0)
                    return false;
                uint objectManager = blackMagic.ReadUInt(
                    clientConnection + Offsets.ObjManager.OBJ_MANAGER);
                if (objectManager == 0)
                    return false;
                return blackMagic.ReadUInt(
                    objectManager + Offsets.ObjManager.LIST_START) != 0;
            }
            catch
            {
                return false;
            }
        }

        internal void LuaDoString(string command)
        {
            // Injecting Lua while logged out / on a loading screen
            // crashes WoW (#132). Alan hit this logging out while
            // fishing on 2026-12-22; skip every Lua call out of world.
            if (!IsInWorld())
            {
                Console.WriteLine("LuaDoString skipped (not in world): " + command);
                return;
            }
            lua.DoString(command);
        }

        internal string LuaGetLocalizedText(string localVar)
        {
            // Same out-of-world injection guard as LuaDoString:
            // GetLocalizedText also injects code into WoW.
            if (!IsInWorld())
                return "";
            return lua.GetLocalizedText(localVar);
        }

        internal void LuaMouseoverInteract(GameObject obj)
        {
            // v4 — CORREÇÃO DA v3: o Lua.cs do Alan NÃO tinha
            // OnRightClickObject, então a v3 nem compilava — o crash
            // das 18:00 foi ainda com a v2 (InteractUnit). A v4 cria
            // o método de verdade no Lua.cs, com a assinatura certa.
            //
            // v3 — 3 crashes idênticos no InteractUnit('mouseover'):
            // 17:23, 17:39 e 17:50, todos em 007225E7 lendo 0x00000008,
            // todos na hora de pegar a isca, todos com o endereço de
            // retorno em código injetado (1FE70014, 05870014, 3C8C0014).
            // O 3º log trouxe o código em 007225E7:
            //   mov eax, [esi+8]  — com ESI = 0
            // Ou seja: a função recebeu um objeto nulo como 'this'.
            // O InteractUnit('mouseover') resolve o guid do mouseover
            // para um objeto — e a boia é um GameObject, não uma Unit.
            // Nesse cliente ele resolve para nulo e o WoW chama um
            // método em cima do nulo. Timing não resolve isso.
            //
            // Troca: não escreve mais o guid no MOUSEOVER e não chama
            // mais InteractUnit. Em vez disso, clica direto no objeto
            // pelo endereço dele na memória, que é o jeito que os
            // fishbots do GreyMagic usam para boia:
            //   lua.OnRightClickObject(bobber.address, 1)
            // O 2º parâmetro é autoLoot.
            if (obj == null || obj.guid == 0 || obj.address == 0)
            {
                Console.WriteLine("LuaMouseoverInteract ignorado: bobber inválido.");
                return;
            }
            if (!IsInWorld())
            {
                Console.WriteLine("LuaMouseoverInteract ignorado: fora do mundo.");
                return;
            }
            lua.OnRightClickObject(obj.address);

            // FALLBACK (v4: não use mais como primeira opção) — o
            // InteractUnit('mouseover') abaixo foi o caminho dos 4 crashes.
            // Só volte para ele se o OnRightClickObject (0x00711140)
            // não funcionar neste cliente minified:
            // blackMagic.WriteUInt64(Offsets.MOUSEOVER, obj.guid);
            // lua.DoString("InteractUnit(\'mouseover\')");
        }

        /// <summary>
        /// Finds the object manager list and player pointer again. Needed if we have done
        /// a logout since last initialization. The client might aswell been closed down so
        /// make sure it's open.
        /// </summary>
        internal bool StatusCheckObjectManager()
        {
            // ObjectManager.Init() lança "ReadUInt failed" quando o jogador
            // ainda está na tela de login / loading, porque o endereço lido
            // ainda não é válido. Antes essa exceção subia sem tratamento e
            // derrubava o aplicativo. Aqui ela vira só um "false":
            // ainda não está no mundo, tenta de novo depois.
            try
            {
                // Closed Wow: do not read through the stale handle.
                if (!IsWowProcessAlive())
                    return false;
                if (blackMagic.IsProcessOpen)
                    return objManager.Init();
                else
                    return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine("StatusCheckObjectManager failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Reads and returns local player position
        /// </summary>
        /// <returns></returns>
        internal Point ReadPlayerPosition()
        {
            return new Point(
                blackMagic.ReadFloat(Offsets.Player.POS_X),
                blackMagic.ReadFloat(Offsets.Player.POS_Y),
                blackMagic.ReadFloat(Offsets.Player.POS_Z));
        }

        /// <summary>
        /// Reads and returns the local player health
        /// </summary>
        /// <returns></returns>
        internal int ReadPlayerHealth()
        {
            // Returns -1 when health cannot be read (logged out, loading
            // screen, WoW closed). Callers must not treat -1 as dead.
            // Before this, ReadInt threw "ReadInt failed" and crashed the
            // app when the bot stopped after leaving the world.
            try
            {
                uint ptr = objManager.GetPlayerPointer();
                if (ptr == 0)
                    return -1;
                int health = blackMagic.ReadInt(ptr + Offsets.ObjManager.HEALTH_OFFSET);
                if (health < 0 || health > 55000)
                {
                    Console.WriteLine("Player health seems off, getting new player pointer.");
                    objManager.FindPlayerPointer();
                    ptr = objManager.GetPlayerPointer();
                    if (ptr == 0)
                        return -1;
                    health = blackMagic.ReadInt(ptr + Offsets.ObjManager.HEALTH_OFFSET);
                    if (health < 0 || health > 55000)
                        return -1;
                }
                return health;
            }
            catch (Exception ex)
            {
                Console.WriteLine("ReadPlayerHealth failed: " + ex.Message);
                return -1;
            }
        }

        /// <summary>
        /// Searches for nearby players which are within a specified radius. Each player is a GameObject
        /// in the array which is returned. If array is empty there is no close players.
        /// </summary>
        /// <param name="radius"></param>
        /// <returns>An array of GameObjects which are nearby players</returns>
        internal GameObject[] GetNearbyPlayers(double radius)
        {
            // Same guard as FindBobber: closing Wow during this
            // check must not throw out of the fishing loop.
            if (!IsInWorld())
                return new GameObject[0];
            try
            {
                Point p = ReadPlayerPosition();
                return objManager.NearbyPlayers(p, radius);
            }
            catch (Exception ex)
            {
                Console.WriteLine("GetNearbyPlayers failed: " + ex.Message);
                return new GameObject[0];
            }
        }

        internal int GetProcessId()
        {
            if (processId == 0)
                Console.WriteLine("Warning: Process ID is 0");
            return processId;
        }

        internal bool IsReady() { return ready; }
    }
}
