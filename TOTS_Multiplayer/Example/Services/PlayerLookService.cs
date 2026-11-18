using System;
using System.Collections.Generic;
using System.IO;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;
using TotSPlayer = TotS.Player;
using TotSPlayerManager = TotS.PlayerManager;

namespace RealtimeService
{
    /// <summary>
    /// How every player's hobbit looks (backlog G-08). Each player owns their look and sends it
    /// (<see cref="PlayerLookNetworkEvent"/>, Host-sequenced): a joiner once its world has loaded, anyone after changing
    /// clothes at a wardrobe. The host keeps every look (here, and in that player's record, so its save has it) and passes
    /// it on; everyone dresses that player's remote hobbit in it.
    /// <para>
    /// The join snapshot carries every look the host has, its own read from its hobbit at that moment, so a joiner makes
    /// each remote hobbit in its owner's look straight away. A joiner's own look does not come from the host: it takes it
    /// from one of its own saves (<see cref="PlayerLook.ReadFromSave"/>) and wears it in the host's world
    /// (<c>PlayerManager_Patches</c>).
    /// </para>
    /// </summary>
    public class PlayerLookService : ANetworkService
    {
        /// <summary>After a change of clothes, the look is sent this long after the wardrobe closes.</summary>
        private const float SendAfterChangeSeconds = 1f;

        private static PlayerLookService s_Local;

        // Every other player's look by user ID, as their owner last sent it
        private readonly Dictionary<string, PlayerLook> m_Looks = new Dictionary<string, PlayerLook>(StringComparer.OrdinalIgnoreCase);

        // Whether this game's look has gone out since it last synced
        private bool m_SentSinceSync;
        private float m_ChangedAt = -1f;

        public override ServiceTypes ServiceType => ServiceTypes.PlayerLookService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static PlayerLookService Local => s_Local;

        /// <summary>Whether this service dresses this game's hobbits and sends its look. A test bot's does neither.</summary>
        protected virtual bool IsGame => true;

        /// <summary>Looks sent by this game since it started.</summary>
        public int Sent { get; private set; }

        /// <summary>Looks received from other players since this game started.</summary>
        public int Received { get; private set; }

        /// <summary>The look this game sent last, and when (realtimeSinceStartup).</summary>
        public PlayerLook LastSent { get; private set; }
        public float LastSentAt { get; private set; } = -1f;

        /// <summary>Every other player's look, by user ID.</summary>
        public IReadOnlyDictionary<string, PlayerLook> Looks => m_Looks;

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
            OnPreSendPacket<PlayerLookNetworkEvent>(_ => true);
            OnReceivedPacket<PlayerLookNetworkEvent>(OnPlayerLook);
        }

        /// <summary>The look another player sent, if this game has it.</summary>
        public PlayerLook GetLook(string userID)
        {
            return !string.IsNullOrEmpty(userID) && m_Looks.TryGetValue(userID, out PlayerLook look) ? look : null;
        }

        /// <summary>This game's hobbit changed clothes (a wardrobe closed): its look goes out again shortly.</summary>
        public static void OnLocalLookChanged()
        {
            if (s_Local != null)
            {
                s_Local.m_ChangedAt = Time.realtimeSinceStartup;
            }
        }

        private void LateUpdate()
        {
            if (!IsGame)
            {
                return;
            }

            if (!IsSynced || !m_RealtimeLayer.HasJoinedRoom)
            {
                m_SentSinceSync = false;
                return;
            }

            // A joiner sends its look once its world has loaded (the host's is in every join snapshot), and anyone sends it
            // again after changing clothes
            bool joined = !m_SentSinceSync && !m_RealtimeLayer.LocalPlayerIsHost;
            bool changed = m_ChangedAt >= 0f && Time.realtimeSinceStartup - m_ChangedAt >= SendAfterChangeSeconds;
            if (!joined && !changed)
            {
                m_SentSinceSync = true; // the host: nothing to send until it changes clothes
                return;
            }

            if (!TotSPlayerManager.TryGetActivePlayer(out TotSPlayer hobbit) || hobbit == null)
            {
                return; // no hobbit yet: try again next frame
            }

            m_ChangedAt = -1f;
            m_SentSinceSync = true;
            SendLocalLook(hobbit, joined ? "joined" : "changed clothes");
        }

        private void SendLocalLook(TotSPlayer hobbit, string why)
        {
            try
            {
                PlayerLook look = PlayerLook.FromHobbit(hobbit, TotSPlayerManager.Instance.PlayerName, LocalLookSource());
                byte[] data = look.Serialize();
                Log($"Sending this player's look ({why}): {look}, {data.Length} bytes.");
                PlayerLookNetworkEvent.Broadcast(data);
                LastSent = look;
                LastSentAt = Time.realtimeSinceStartup;
                Sent++;
            }
            catch (Exception e)
            {
                LogError("Could not send this player's look: " + e);
            }
        }

        /// <summary>Where this game's look came from, for the others' logs and status.</summary>
        private string LocalLookSource()
        {
            if (m_RealtimeLayer.LocalPlayerIsHost)
            {
                return "host's save";
            }

            PlayerLook own = PlayerManager_Patches.JoinerLook;
            return own != null ? own.Source : "hobbit";
        }

        private void OnPlayerLook(PlayerLookNetworkEvent lookEvent)
        {
            Packet packet = lookEvent.Packet;
            IPlayer owner = packet?.OriginalSender ?? packet?.Sender;
            if (owner == null || owner.IsLocal)
            {
                return; // our own, back from the host
            }

            PlayerLook look;
            try
            {
                look = PlayerLook.Deserialize(lookEvent.Look);
            }
            catch (Exception e)
            {
                LogError($"Could not read the look {owner.Name} sent ({lookEvent.Look?.Length ?? 0} bytes): {e.Message}");
                return;
            }

            Received++;
            Log($"{owner.Name} ({owner.UserID}) looks like this now: {look}.");
            Store(owner.UserID, look);
        }

        private void Store(string userID, PlayerLook look)
        {
            if (string.IsNullOrEmpty(userID) || look == null)
            {
                return;
            }

            m_Looks[userID] = look;
            if (IsGame && NetworkPlayerSaveDataManager.Instance != null)
            {
                // Into their record (the host's save keeps it), and onto their hobbit if they have one here
                NetworkPlayerSaveDataManager.Instance.OnPlayerLook(userID, look);
            }
        }

        /// <summary>
        /// Every player's look for a joiner: this game's own, read from its hobbit now, and every other player's in the
        /// room. [count: int32][(user ID: string, length: int32, look: bytes)...]
        /// </summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            List<KeyValuePair<string, byte[]>> entries = new List<KeyValuePair<string, byte[]>>();
            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            if (IsGame && local != null && !string.IsNullOrEmpty(local.UserID) &&
                TotSPlayerManager.TryGetActivePlayer(out TotSPlayer hobbit) && hobbit != null)
            {
                try
                {
                    PlayerLook own = PlayerLook.FromHobbit(hobbit, TotSPlayerManager.Instance.PlayerName, LocalLookSource());
                    entries.Add(new KeyValuePair<string, byte[]>(local.UserID, own.Serialize()));
                }
                catch (Exception e)
                {
                    LogError("Could not read this player's look for the join snapshot: " + e);
                }
            }

            foreach (KeyValuePair<string, PlayerLook> pair in m_Looks)
            {
                IPlayer player = m_RealtimeLayer.ActivePlayers?.Find(p => p != null && string.Equals(p.UserID, pair.Key, StringComparison.OrdinalIgnoreCase));
                if (player == null || player.IsLocal)
                {
                    continue; // left the room
                }

                entries.Add(new KeyValuePair<string, byte[]>(pair.Key, pair.Value.Serialize()));
            }

            writer.Write(entries.Count);
            foreach (KeyValuePair<string, byte[]> entry in entries)
            {
                writer.Write(entry.Key);
                writer.Write(entry.Value.Length);
                writer.Write(entry.Value);
            }
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            m_Looks.Clear();
            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string userID = reader.ReadString();
                byte[] data = reader.ReadBytes(reader.ReadInt32());
                if (local != null && string.Equals(userID, local.UserID, StringComparison.OrdinalIgnoreCase))
                {
                    continue; // a joiner's own look comes from its own save, not the host
                }

                try
                {
                    PlayerLook look = PlayerLook.Deserialize(data);
                    Log($"Join snapshot: {userID} looks like this: {look}.");
                    Store(userID, look);
                }
                catch (Exception e)
                {
                    // One unreadable look must not fail the join: that hobbit keeps the default look
                    LogError($"Join snapshot: could not read the look of {userID}: {e.Message}");
                }
            }

            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);

            // A new room (or none) starts with no looks: a joiner's come with the snapshot, which arrives after this
            m_Looks.Clear();
            m_SentSinceSync = false;
        }
    }
}
