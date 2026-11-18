using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Multiplayer;
using RealtimeService.Scripts;
using RealtimeService.Service;

namespace RealtimeService
{
    /// <summary>
    /// Gives every player a range of item IDs of their own (backlog G-09, <see cref="ItemIdRanges"/>). The host decides:
    /// it is slot 0, and gives each other player the next free slot when it takes the snapshot for their join, at the
    /// latest, keyed by user ID for as long as it hosts the room (a player who leaves and comes back gets the same one;
    /// a slot is never given to two players). The slot table goes to the joiner as this service's part of the join
    /// snapshot, which is applied before the world: the joiner's world load then picks up its counter in that slot.
    /// No packets: a slot only changes at a join.
    /// </summary>
    public class ItemIdService : ANetworkService
    {
        public override ServiceTypes ServiceType => ServiceTypes.ItemIdService;

        private static ItemIdService s_Local;

        // Host: every player given a slot while it hosts this room. Client: the table from its join snapshot.
        private readonly Dictionary<string, int> m_Slots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> m_Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private int m_NextSlot = 1;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static ItemIdService Local => s_Local;

        /// <summary>Whether this service sets this game's item counter. A test bot's does not: it has no world.</summary>
        protected virtual bool IsGame => true;

        /// <summary>This player's slot in the room it is in (0 when hosting); -1 when not in a room or not given one yet.</summary>
        public int Slot { get; private set; } = -1;

        /// <summary>Every player given a slot, by user ID, as this game knows it (the host: all of them).</summary>
        public IReadOnlyDictionary<string, int> Slots => m_Slots;

        /// <summary>The name a player had when given their slot, by user ID.</summary>
        public string NameOf(string userID) => userID != null && m_Names.TryGetValue(userID, out string name) ? name : null;

        protected override void Awake()
        {
            base.Awake();
            if (IsGame)
            {
                s_Local = this;
            }
        }

        private void OnDestroy()
        {
            if (s_Local == this)
            {
                s_Local = null;
            }
        }

        protected override void StartListeningForPackets()
        {
            // None: the slot comes with the join snapshot
        }

        /// <summary>
        /// The slot table, after giving every player in the room who has none a slot (the joiner asking for this snapshot
        /// among them). [count: int32][(user ID: string, slot: int32, name: string)...]
        /// </summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            if (local != null && !string.IsNullOrEmpty(local.UserID))
            {
                m_Slots[local.UserID] = 0;
                m_Names[local.UserID] = local.Name;
            }

            List<IPlayer> players = m_RealtimeLayer.ActivePlayers ?? new List<IPlayer>();
            foreach (IPlayer player in players.Where(p => p != null && !p.IsLocal).OrderBy(p => p.ActorID))
            {
                if (string.IsNullOrEmpty(player.UserID))
                {
                    LogWarning($"{player.Name} (actor {player.ActorID}) has no user ID, so no item ID range: their join will fail.");
                    continue;
                }

                m_Names[player.UserID] = player.Name;
                if (m_Slots.ContainsKey(player.UserID))
                {
                    continue;
                }

                if (m_NextSlot > ItemIdRanges.MaxSlot)
                {
                    LogError($"No item ID slot left for {player.Name}: {ItemIdRanges.MaxSlot} have been given in this room. Their join will fail.");
                    continue;
                }

                int slot = m_NextSlot++;
                m_Slots[player.UserID] = slot;
                Log($"{player.Name} ({player.UserID}) makes item IDs in slot {slot}: {ItemIdRanges.Start(slot)} to {ItemIdRanges.Last(slot)}.");
            }

            writer.Write(m_Slots.Count);
            foreach (KeyValuePair<string, int> pair in m_Slots)
            {
                writer.Write(pair.Key);
                writer.Write(pair.Value);
                writer.Write(NameOf(pair.Key) ?? "");
            }
        }

        /// <summary>
        /// Takes this player's slot from the host's table. A join without one fails: its items would get IDs the host's
        /// game also makes.
        /// </summary>
        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            m_Slots.Clear();
            m_Names.Clear();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string userID = reader.ReadString();
                int slot = reader.ReadInt32();
                string name = reader.ReadString();
                m_Slots[userID] = slot;
                if (!string.IsNullOrEmpty(name))
                {
                    m_Names[userID] = name;
                }
            }

            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            if (local == null || string.IsNullOrEmpty(local.UserID) || !m_Slots.TryGetValue(local.UserID, out int own))
            {
                LogError($"The host's snapshot gives this player ({local?.UserID ?? "no user ID"}) no item ID range ({count} player(s) in its table).");
                return false;
            }

            if (own <= 0 || own > ItemIdRanges.MaxSlot)
            {
                LogError($"The host's snapshot gives this player item ID slot {own}, which is not a joiner's (1 to {ItemIdRanges.MaxSlot}).");
                return false;
            }

            Slot = own;
            Log($"The host gave this player item ID slot {own}: {ItemIdRanges.Start(own)} to {ItemIdRanges.Last(own)} ({count} player(s) have slots).");
            if (IsGame)
            {
                ItemIdRanges.OnAssignedByHost(own);
            }

            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);
            if (roomChangeType == RoomChangeType.Joined)
            {
                m_Slots.Clear();
                m_Names.Clear();
                m_NextSlot = 1;
                if (m_RealtimeLayer.LocalPlayerIsHost)
                {
                    Slot = 0;
                    IPlayer local = m_RealtimeLayer.GetLocalPlayer();
                    if (local != null && !string.IsNullOrEmpty(local.UserID))
                    {
                        m_Slots[local.UserID] = 0;
                        m_Names[local.UserID] = local.Name;
                    }

                    if (IsGame)
                    {
                        ItemIdRanges.OnHosting();
                    }
                }
                else
                {
                    Slot = -1;
                    if (IsGame)
                    {
                        ItemIdRanges.OnJoining();
                    }
                }
            }
            else if (roomChangeType == RoomChangeType.Left)
            {
                // The world stays loaded and its counter where it is: a player who leaves goes on in their slot until
                // the next world is read
                Slot = -1;
                m_Slots.Clear();
                m_Names.Clear();
                m_NextSlot = 1;
            }
        }
    }
}
