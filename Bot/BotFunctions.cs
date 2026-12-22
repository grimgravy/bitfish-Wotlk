using System;
using System.Collections.Generic;

namespace Bitfish
{
    /// <summary>
    /// This class stores functions used by the bot
    /// It needs to read memory and the current config.
    /// </summary>
    public class BotFunctions
    {
        private readonly MemoryReader mem;
        private Config config;

        // Tracks players which have been close to us. The key(ulong) is an unique 
        // identifier for each player. The value(int) holds the time when the player
        // was spotted first time.
        private readonly Dictionary<ulong, int> playerTracker;

        public BotFunctions(MemoryReader mem)
        {
            this.mem = mem;
            playerTracker = new Dictionary<ulong, int>();
        }

        /// <summary>
        /// Sets current config for functions to use
        /// </summary>
        /// <param name="config"></param>
        public void SetConfig(Config config)
        {
            this.config = config;
        }

        /// <summary>
        /// Checks wheter the session timers for afk has been exceeded. The afk
        /// time is hardcoded as 5 min (300s). This function also updates the
        /// nextAfkTime field in session.
        /// </summary>
        internal bool IsPlayerAfk(ref Bot.Stats session)
        {
            if (session.seconds >= session.nextAfkTime)
            {
                session.nextAfkTime = session.seconds + Bot.Stats.afkTime;
                Console.WriteLine($"[{session.seconds}] Ação anti-AFK executada.");
                return true;
            }

            return false;
        }

        /// <summary>
        /// Searches for nearby players and adds them to the playerTracker dict.
        /// If a player has been close to us for too long we return true. Otherwise
        /// we return false.
        /// </summary>
        /// <param name="radius"></param>
        /// <param name="maxTime"></param>
        /// <param name="session"></param>
        /// <returns></returns>
        internal bool NearbyPlayers(int radius, int maxTime, Bot.Stats session)
        {
            if (!config.NearbyPlayer)
                return false;

            // Track which players have left the nearby radius. These are keys which
            // will be removed from the tracker dict.
            List<ulong> keysToRemove = new List<ulong>();

            GameObject[] nearby = mem.GetNearbyPlayers(radius);
            foreach (GameObject player in nearby)
            {
                if (player == null)
                    break;

                if (!playerTracker.ContainsKey(player.guid))
                    playerTracker.Add(player.guid, session.seconds);
            }

            foreach (ulong key in playerTracker.Keys)
            {
                // search nearby list
                bool seen = false;
                foreach (GameObject player in nearby)
                {
                    if (player == null)
                        break;

                    if (player.guid == key)
                    {
                        playerTracker.TryGetValue(key, out int lastSeen);
                        seen = true;
                        Console.WriteLine($"[{session.seconds}] Nearby player: {key:X} {lastSeen}");
                        int time = session.seconds - lastSeen;
                        if (time > maxTime) return true;
                    }
                }
                // key is not close anymore, remove it
                if (!seen) keysToRemove.Add(key);
            }

            foreach (ulong key in keysToRemove)
            {
                playerTracker.TryGetValue(key, out int value);
                Console.WriteLine($"[{session.seconds}] Player left, removing key: {key:X} {value}");
                playerTracker.Remove(key);
            }

            return false;
        }


        /// <summary>
        /// Checks if the timer has expired
        /// </summary>
        /// <returns></returns>
        /// <summary>
        /// True when the Dungeon Finder proposal popup is showing.
        /// Fishing through the teleport/loading despawns the bobber
        /// mid-click and crashed WoW (#132, Dalaran sewers 2026-12-22),
        /// so the bot stops as soon as the call comes in.
        /// </summary>
        internal bool IsDungeonFinderCalling()
        {
            try
            {
                // Dungeon Finder proposal OR battleground invite
                // (GetBattlefieldStatus returns "confirm" on invite).
                mem.LuaDoString(
                    "BITFISH_LFG = 0 " +
                    "if select(1, GetLFGProposal()) then BITFISH_LFG = 1 end " +
                    "for i=1,MAX_BATTLEFIELD_QUEUES do " +
                    "if GetBattlefieldStatus(i) == 'confirm' then BITFISH_LFG = 1 end end");
                string res = mem.LuaGetLocalizedText("BITFISH_LFG");
                return !string.IsNullOrWhiteSpace(res) && res.Trim() == "1";
            }
            catch (Exception ex)
            {
                Console.WriteLine("IsDungeonFinderCalling failed: " + ex.Message);
                return false;
            }
        }

        internal bool HasTimerExpired(Bot.Stats session)
        {
            if (!config.EnableTimer)
                return false;

            if (session.seconds > config.TimerDuration * 60 + session.startTime)
                return true;
            else
                return false;
        }

        /// <summary>
        /// Checks if player has moved away from its fishing position
        /// </summary>
        /// <returns>True if distance moved greater than 1, otherwise false</returns>
        internal bool HasPlayerMoved(Point fishPos)
        {
            try
            {
                double d = Point.Distance(fishPos, mem.ReadPlayerPosition());
                return d > 1;
            }
            catch (Exception ex)
            {
                // Out of world: the reconnect check at the top of the
                // fishing loop handles it; do not crash here.
                Console.WriteLine("HasPlayerMoved failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Compares previous health with current.
        /// </summary>
        /// <param name="health"></param>
        /// <returns>True if current < previous</returns>
        internal bool IsPlayerInCombat()
        {
            try
            {
                mem.LuaDoString("combat = UnitAffectingCombat('player')");
                string combat = mem.LuaGetLocalizedText("combat");
                return !string.IsNullOrEmpty(combat) && combat.Trim().Length >= 1
                    && combat.Trim() != "nil" && combat.Trim() != "false";
            }
            catch (Exception ex)
            {
                Console.WriteLine("IsPlayerInCombat failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// </summary>
        /// <returns>True if player is dead</returns>
        internal bool IsPlayerDead()
        {
            int health = mem.ReadPlayerHealth();
            // -1 means "could not read" (out of world), not dead.
            return health >= 0 && health <= 1;
        }

        /// <summary>
        /// Reads the number of free inventory slots available
        /// </summary>
        /// <returns>slots available in bag</returns>
        internal int GetFreeInventorySlots()
        {
            int slots = 0;
            int validResults = 0;

            for (int i = 0; i < 5; i++)
            {
                mem.LuaDoString($"freeSlots = GetContainerNumFreeSlots({i})");

                string result = mem.LuaGetLocalizedText("freeSlots");
                if (int.TryParse(result?.Trim(), out int freeSlots))
                {
                    slots += freeSlots;
                    validResults++;
                }
                else
                {
                    Console.WriteLine(
                        $"Não foi possível ler os espaços livres da bolsa {i}. Valor recebido: [{result}]");
                }

                System.Threading.Thread.Sleep(10);
            }

            // -1 indica falha na leitura; não tratar como inventário cheio.
            return validResults == 0 ? -1 : slots;
        }

        /// <summary>
        /// Get the number of seconds until the next Wintergrasp battle. <br></br>
        /// </summary>
        /// <returns>The number of seconds until the next Wintergrasp battle, or nil if currently in progress.</returns>
        internal int GetWGTimer()
        {
            // Returns -1 when unknown (battle in progress returns nil,
            // or the read fails). Returning 0 made the bot think the
            // battle starts right now and stop immediately in
            // Wintergrasp; Convert.ToInt32 also threw on "nil".
            try
            {
                mem.LuaDoString("seconds = GetWintergraspWaitTime()");
                string res = mem.LuaGetLocalizedText("seconds");
                int seconds;
                if (!string.IsNullOrWhiteSpace(res)
                    && int.TryParse(res.Trim(), out seconds) && seconds > 0)
                    return seconds;
            }
            catch (Exception ex)
            {
                Console.WriteLine("GetWGTimer failed: " + ex.Message);
            }
            return -1;
        }

        /// <summary>
        /// Reads what zone player is in and determine wheter we are in WG or not.
        /// </summary>
        /// <returns>The Zone name</returns>
        internal bool IsPlayerInWG()
        {
            try
            {
                mem.LuaDoString("zone = GetZoneText()");
                string currentZone = mem.LuaGetLocalizedText("zone");
                Console.WriteLine($"We are in: [{currentZone}]");
                return currentZone != null && currentZone.Trim() == "Wintergrasp";
            }
            catch (Exception ex)
            {
                Console.WriteLine("IsPlayerInWG failed: " + ex.Message);
                return false;
            }
        }

        /// <summary>
        /// Equipps the fishing pole if we option enabled.
        /// </summary>
        internal void EquipFishingPole()
        {
            if (config.AutoEquip)
            {
                // equip selected fishing pole
                string pole = BitfishForm.instance.GetFishingPole();
                Console.WriteLine($"Equipping: [{pole}]");
                mem.LuaDoString($"EquipItemByName(\"{pole}\")");
            }
        }

        /// <summary>
        /// Releases spirit and check if we should logout
        /// </summary>
        /// <param name="randomLag"></param>
        internal void ReleaseAndLogout(int randomLag)
        {
            Console.WriteLine("Releasing spirit");
            System.Threading.Thread.Sleep(randomLag);
            mem.LuaDoString("RepopMe()");
            System.Threading.Thread.Sleep(5000);
            if (config.HearthstoneWhenDone)
                Console.WriteLine("Can't cast hearthstone when dead!");
            if (config.LogoutWhenDone || config.LogoutWhenDead)
                mem.LuaDoString("Logout()");
        }
    }
}
