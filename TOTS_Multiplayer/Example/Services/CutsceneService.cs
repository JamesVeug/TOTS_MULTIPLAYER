using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// Cutscenes (backlog A-09, <see cref="CutsceneSync"/>). Every frame this game works out what it plays and hides for it; when
    /// that changes it tells the others (<see cref="CutsceneStateNetworkEvent"/>, Host-sequenced: the host passes a client's on), and
    /// every game shows it on that player's name tag. The join snapshot carries what every player watches.
    /// </summary>
    public class CutsceneService : ANetworkService
    {
        private static CutsceneService s_Local;

        private bool m_HasSent;
        private CutsceneSync.Watching m_LastSent;

        public override ServiceTypes ServiceType => ServiceTypes.CutsceneService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static CutsceneService Local => s_Local;

        /// <summary>Whether this service watches this game's cutscenes. A test bot's does not: it has no game of its own.</summary>
        protected virtual bool IsGame => true;

        public int Sent { get; private set; }
        public int Received { get; private set; }
        public int Unreadable { get; private set; }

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
            OnPreSendPacket<CutsceneStateNetworkEvent>(_ => true);
            OnReceivedPacket<CutsceneStateNetworkEvent>(OnCutsceneState);
        }

        private void LateUpdate()
        {
            if (!IsGame)
            {
                return;
            }

            CutsceneSync.Tick();
            if (!IsSynced || !m_RealtimeLayer.HasJoinedRoom)
            {
                m_HasSent = false;
                return;
            }

            CutsceneSync.Watching now = CutsceneSync.Local;
            if (m_HasSent ? now.Equals(m_LastSent) : !now.IsWatching)
            {
                m_HasSent = true;
                m_LastSent = now;
                return; // nothing new (a joiner says nothing until it plays something)
            }

            m_HasSent = true;
            m_LastSent = now;
            try
            {
                CutsceneStateNetworkEvent.Broadcast(now.Serialize());
                Sent++;
                Log($"Told the room: this player watches {now}.");
            }
            catch (Exception e)
            {
                LogError("Could not send this game's cutscene state: " + e);
            }
        }

        private void OnCutsceneState(CutsceneStateNetworkEvent stateEvent)
        {
            Packet packet = stateEvent.Packet;
            IPlayer owner = packet?.OriginalSender ?? packet?.Sender;
            if (owner == null || owner.IsLocal)
            {
                return; // our own, back from the host
            }

            CutsceneSync.Watching watching;
            try
            {
                watching = CutsceneSync.Watching.Deserialize(stateEvent.State);
            }
            catch (Exception e)
            {
                Unreadable++;
                LogError($"Could not read the cutscene state {owner.Name} sent ({stateEvent.State?.Length ?? 0} bytes): {e.Message}");
                return;
            }

            Received++;
            if (IsGame)
            {
                CutsceneSync.SetPlayer(owner.UserID, owner.Name, watching);
            }
        }

        /// <summary>
        /// What every player watches, for a joiner: this game's own and every other player's in the room.
        /// [count: int32][(user ID: string, name: string, state length: int32, state: bytes, seconds played: float)...]
        /// </summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            List<(string userID, string name, CutsceneSync.Watching watching, float seconds)> entries = new List<(string, string, CutsceneSync.Watching, float)>();
            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            float now = Time.realtimeSinceStartup;
            if (IsGame && local != null && !string.IsNullOrEmpty(local.UserID) && CutsceneSync.Local.IsWatching)
            {
                entries.Add((local.UserID, local.Name, CutsceneSync.Local, now - CutsceneSync.LocalSince));
            }

            if (IsGame)
            {
                foreach (CutsceneSync.PlayerCutscene player in CutsceneSync.Players)
                {
                    bool present = m_RealtimeLayer.ActivePlayers?.Any(p => p != null && !p.IsLocal && string.Equals(p.UserID, player.UserID, StringComparison.OrdinalIgnoreCase)) == true;
                    if (present)
                    {
                        entries.Add((player.UserID, player.PlayerName, player.Watching, now - player.Since));
                    }
                }
            }

            writer.Write(entries.Count);
            foreach ((string userID, string name, CutsceneSync.Watching watching, float seconds) in entries)
            {
                byte[] state = watching.Serialize();
                writer.Write(userID);
                writer.Write(name ?? "");
                writer.Write(state.Length);
                writer.Write(state);
                writer.Write(seconds);
            }
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            if (IsGame)
            {
                CutsceneSync.ClearPlayers();
            }

            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                string userID = reader.ReadString();
                string name = reader.ReadString();
                byte[] state = reader.ReadBytes(reader.ReadInt32());
                float seconds = reader.ReadSingle();
                if (!IsGame || (local != null && string.Equals(userID, local.UserID, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }

                try
                {
                    CutsceneSync.SetPlayer(userID, name, CutsceneSync.Watching.Deserialize(state), seconds);
                }
                catch (Exception e)
                {
                    // One unreadable entry must not fail the join: that player's tag just says nothing
                    LogError($"Join snapshot: could not read what {name} watches: {e.Message}");
                }
            }

            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);

            // A new room (or none) starts with nobody watching; a joiner's come with the snapshot, which arrives after this
            if (IsGame)
            {
                CutsceneSync.ClearPlayers();
            }

            m_HasSent = false;
        }
    }
}
