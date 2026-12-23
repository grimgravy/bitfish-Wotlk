using System;
using System.Collections.Generic;
using Magic;

namespace Bitfish
{
    public class ObjectManager
    {
        public enum WowObjectType : int
        {
            None = 0,
            Item = 1,
            Container = 2,
            Unit = 3,
            Player = 4,
            GameObject = 5,
            DynamicObject = 6,
            Corpse = 7,
            AiGroup = 8,
            AreaTrigger = 9
        }

        // Wintergrasp has far more than 512 objects around the fortress;
        // the bobber sat beyond the old limit and was never found there,
        // while quiet fishing spots worked. Scan deeper, with cycle
        // protection below.
        public const int SIZE = 8192;

        private readonly BlackMagic blackMagic;
        private uint listStart;
        private uint playerPtr;

        public ObjectManager(BlackMagic mem)
        {
            blackMagic = mem;
        }

        internal bool Init()
        {
            uint clientConnection = blackMagic.ReadUInt(Offsets.ObjManager.CLIENT_CONNECTION);
            uint objectManagerPtr = clientConnection + Offsets.ObjManager.OBJ_MANAGER;
            uint objectManager = blackMagic.ReadUInt(objectManagerPtr);
            listStart = objectManager + Offsets.ObjManager.LIST_START;

            Console.WriteLine("Object Manager: {0}, List start at: {1}",
                objectManager.ToString("X"),
                listStart.ToString("X"));

            if (objectManager == 0)
                return false;
            else
            {
                FindPlayerPointer();
                return true;
            }
        }

        // The bobber name is localized in non-English clients
        // (ptBR: "Boia de Pesca"), so match more than the English name.
        private static bool IsBobberName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;
            string n = name.Trim();
            return n == "Fishing Bobber"
                || n.IndexOf("Bobber", StringComparison.OrdinalIgnoreCase) >= 0
                || n.IndexOf("Boia", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal GameObject Dump(Queue<ulong> blacklist, Point player)
        {
            uint curr = blackMagic.ReadUInt(listStart);
            var seen = new HashSet<uint>();
            GameObject nearest = null;
            double nearestDistance = double.MaxValue;
            GameObject nearestOwn = null;
            double nearestOwnDistance = double.MaxValue;
            ulong playerGuid = playerPtr != 0
                ? blackMagic.ReadUInt64(playerPtr + Offsets.ObjManager.GUID)
                : 0;

            for(int i = 0; i < SIZE; i++)
            {
                if (curr == 0 || !seen.Add(curr))
                    break;
                int type = blackMagic.ReadInt(curr + Offsets.ObjManager.TYPE);

                if (type < 0 || type > 40)
                    break;

                if(type == (int)WowObjectType.GameObject)
                {
                    Point pos = new Point(
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.POS_X),
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.POS_Y),
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.POS_Z));

                    // Bobber can land up to ~30 yards away on a long cast;
                    // 22 was too tight and missed it entirely.
                    double d = Point.Distance(player, pos);
                    if (d < 40)
                    {
                        // Read the object name
                        uint pName = blackMagic.ReadUInt(curr + 0x1A4);
                        uint pStr = blackMagic.ReadUInt(pName + 0x90);
                        string objectName = blackMagic.ReadASCIIString(pStr, 32);

                        if (IsBobberName(objectName))
                        {
                            ulong guid = blackMagic.ReadUInt64(curr + Offsets.ObjManager.GUID);
                            if (!blacklist.Contains(guid))
                            {
                                // Crowded spots (Dalaran sewers / Circle
                                // of Wills) can have other players'
                                // bobbers in range. The first one in the
                                // object list is not always ours, and
                                // watching someone else's bobber means
                                // the bite never registers. Keep the
                                // nearest bobber instead of returning
                                // the first match.
                                if (d < nearestDistance)
                                {
                                    nearestDistance = d;
                                    nearest = new GameObject(curr, guid, pos);
                                }

                                // The bobber's descriptor records who
                                // created it (GAMEOBJECT_FIELD_CREATED_BY
                                // at descriptor + 0x18). Only our own
                                // bobber counts when we can read it:
                                // in crowded spots the nearest bobber
                                // can still be someone else's.
                                uint descriptor = blackMagic.ReadUInt(curr + Offsets.ObjManager.DESC);
                                ulong creator = descriptor != 0
                                    ? blackMagic.ReadUInt64(descriptor + 0x18)
                                    : 0;
                                if (playerGuid != 0 && creator == playerGuid &&
                                    d < nearestOwnDistance)
                                {
                                    nearestOwnDistance = d;
                                    nearestOwn = new GameObject(curr, guid, pos);
                                }
                            }
                        }
                    }
                }

                curr += Offsets.ObjManager.NEXT;
                curr = blackMagic.ReadUInt(curr);
            }
            return nearestOwn ?? nearest;
        }

        /// <summary>
        /// Searches for nearby players which are within a specified radius. Each player is a GameObject
        /// in the array which is returned. If array is empty there is no close players.
        /// </summary>
        /// <param name="radius"></param>
        /// <returns>An array of GameObjects which are nearby players</returns>
        internal GameObject[] NearbyPlayers(Point player, double radius)
        {
            GameObject[] players = new GameObject[32];
            int playerCount = 0;

            uint curr = blackMagic.ReadUInt(listStart);
            var seen = new HashSet<uint>();

            for (int i = 0; i < SIZE; i++)
            {
                if (curr == 0 || !seen.Add(curr))
                    break;
                int type = blackMagic.ReadInt(curr + Offsets.ObjManager.TYPE);

                if (type < 0 || type > 40)
                    break;

                if (type == (int)WowObjectType.Player)
                {
                    Point pos = new Point(
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.X_OFFSET),
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.Y_OFFSET),
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.Z_OFFSET));

                    // only search object close to player
                    double d = Point.Distance(player, pos);
                    if(d < radius && curr != playerPtr)
                    {
                        ulong guid = blackMagic.ReadUInt64(curr + Offsets.ObjManager.DESC);
                        players[playerCount] = new GameObject(curr, guid, pos);
                        playerCount++;
                    }
                }

                curr += Offsets.ObjManager.NEXT;
                curr = blackMagic.ReadUInt(curr);
            }
            return players;
        }

        internal void FindPlayerPointer()
        {
            uint curr = blackMagic.ReadUInt(listStart);
            var seen = new HashSet<uint>();

            for (int i = 0; i < SIZE; i++)
            {
                if (curr == 0 || !seen.Add(curr))
                    break;
                int type = blackMagic.ReadInt(curr + Offsets.ObjManager.TYPE);

                if (type < 0 || type > 40)
                    break;

                if (type == (int)WowObjectType.Player)
                {
                    // check if this player has same pos as us, if so we can say its us
                    Point player = new Point(
                        blackMagic.ReadFloat(Offsets.Player.POS_X),
                        blackMagic.ReadFloat(Offsets.Player.POS_Y),
                        blackMagic.ReadFloat(Offsets.Player.POS_Z));

                    Point other = new Point(
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.X_OFFSET),
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.Y_OFFSET),
                        blackMagic.ReadFloat(curr + Offsets.ObjManager.Z_OFFSET));

                    if(Point.Distance(player, other) < 0.1)
                    {
                        Console.WriteLine($"Found player pointer: [{curr:X}]");
                        playerPtr = curr;
                        return;
                    }
                }

                curr += Offsets.ObjManager.NEXT;
                curr = blackMagic.ReadUInt(curr);
            }
            Console.WriteLine("Player pointer was not found!");
            playerPtr = 0;
        }

        internal uint GetPlayerPointer()
        {
            return playerPtr;
        }
    }
}
