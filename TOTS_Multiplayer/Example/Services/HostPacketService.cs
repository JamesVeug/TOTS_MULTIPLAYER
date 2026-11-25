using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using RealtimeService.Events;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;

namespace RealtimeService
{
    /// <summary>
    /// The host's removal of a player from the room (BACKLOG 5.5, the Lorebook's Players tab's Remove: <see cref="Multiplayer.LorebookPlayersPage"/>).
    /// The host sends <see cref="KickPlayerNetworkEvent"/> to the player alone; that player's game leaves the room and carries
    /// on offline in its copy of the world, told so on screen (as when the host leaves, 4.3a). On the host the player then goes
    /// as any leaver does (G-21: the hobbit gone, the record kept). With block, the host also refuses that player's joins
    /// (<see cref="IsBlocked"/>, checked in the join handshake) until this room ends. Neither transport can force a player
    /// out without a server of its own, so the leave is the removed game's (as 4.9's build check and the room password are
    /// cooperative): a game that stayed would be logged (<see cref="PendingRemovals"/>).
    /// </summary>
    public class HostPacketService : ANetworkService
    {
        public override ServiceTypes ServiceType => ServiceTypes.HostPacketService;

        // How long the host waits for a removed player to leave before it logs that they have not
        private const float LeaveWaitSeconds = 10f;

        // The game's own stack (a test bot has the same service with no RealtimeManager beside it)
        private bool IsGame => GetComponent<RealtimeManager>() != null;

        /// <summary>The user IDs this host refuses until its room ends (removed with block).</summary>
        private static readonly HashSet<string> s_Blocked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // Host: removals sent and not yet seen leaving (actor → user ID, name, when sent)
        private readonly Dictionary<int, Removal> m_Pending = new Dictionary<int, Removal>();
        private string m_BlockRoom; // the room the block list belongs to

        public sealed class Removal
        {
            public int ActorID;
            public string UserID;
            public string Name;
            public bool Block;
            public float SentAt;
            public bool Warned;
        }

        /// <summary>Removals this host sent (all) and the last one, for the status and the panel.</summary>
        public static int RemovalsSent { get; private set; }
        public static string LastRemoval { get; private set; } = "";

        /// <summary>A removed game: times it was removed, and the room it was removed from last.</summary>
        public static int RemovedFromRooms { get; private set; }
        public static string LastRemovedFrom { get; private set; } = "";

        /// <summary>The user IDs blocked from this host's room now.</summary>
        public static IReadOnlyCollection<string> Blocked => s_Blocked;

        /// <summary>Removals sent whose player is still in the room.</summary>
        public IEnumerable<Removal> PendingRemovals => m_Pending.Values;

        /// <summary>Whether the host refuses this user's joins (removed with block from the room it hosts now).</summary>
        public static bool IsBlocked(string userID) => !string.IsNullOrEmpty(userID) && s_Blocked.Contains(userID);

        protected override void StartListeningForPackets()
        {
            // Without a pre-send callback the dispatcher drops the packet before it is sent
            OnPreSendPacket<KickPlayerNetworkEvent>(OnPreSendKickPlayer);
            OnReceivedPacket<KickPlayerNetworkEvent>(OnKickPlayer);
        }

        /// <summary>
        /// Host: removes a player from the room (the Lorebook's Players tab's Remove); with block, refuses their joins until this room
        /// ends. Returns why not, or null.
        /// </summary>
        public string Remove(int actorID, bool block)
        {
            if (!IsGame)
            {
                return "a test bot cannot remove players";
            }

            if (!m_RealtimeLayer.HasJoinedRoom || !m_RealtimeLayer.LocalPlayerIsHost)
            {
                return "only the host can remove a player";
            }

            PlayerManager players = PlayerManager.Instance;
            Player target = players != null ? players.GetPlayerByActorID(actorID) : null;
            if (target == null)
            {
                return "that player is not in the room";
            }

            if (target.IsLocal)
            {
                return "the host cannot remove itself";
            }

            EnsureBlockRoom();
            if (block && !string.IsNullOrEmpty(target.UserID))
            {
                s_Blocked.Add(target.UserID);
            }

            m_Pending[actorID] = new Removal
            {
                ActorID = actorID, UserID = target.UserID, Name = target.Name, Block = block, SentAt = Time.realtimeSinceStartup,
            };
            RemovalsSent++;
            LastRemoval = $"{target.Name} ({actorID}){(block ? ", blocked" : "")}";
            Log($"Removing {target.Name} (actor {actorID}, user {target.UserID}) from the room{(block ? " and refusing their joins until it ends" : "")}.");
            KickPlayerNetworkEvent.Broadcast(actorID);
            return null;
        }

        /// <summary>Host: lets a blocked user join again (not used by the panel yet; for the control tools).</summary>
        public static bool Unblock(string userID) => !string.IsNullOrEmpty(userID) && s_Blocked.Remove(userID);

        // The block list is the hosted room's: a new room starts with none
        private void EnsureBlockRoom()
        {
            if (!IsGame)
            {
                return;
            }

            string room = m_RealtimeLayer.HasJoinedRoom && m_RealtimeLayer.LocalPlayerIsHost ? m_RealtimeLayer.CurrentRoom?.Name : null;
            if (room != m_BlockRoom)
            {
                if (s_Blocked.Count > 0)
                {
                    Log($"Forgetting {s_Blocked.Count} blocked player(s): the room they were blocked from has ended.");
                }

                s_Blocked.Clear();
                m_BlockRoom = room;
            }
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);
            if (roomChangeType == RoomChangeType.Left || roomChangeType == RoomChangeType.Joined)
            {
                m_Pending.Clear();
                EnsureBlockRoom();
            }
        }

        // LateUpdate: the base class's Update drains the packet queues
        private void LateUpdate()
        {
            if (m_Pending.Count == 0)
            {
                return;
            }

            PlayerManager players = PlayerManager.Instance;
            List<int> gone = null;
            foreach (Removal removal in m_Pending.Values)
            {
                Player player = players != null ? players.GetPlayerByActorID(removal.ActorID) : null;
                if (player == null || !player.IsActive)
                {
                    Log($"{removal.Name} has left the room after being removed ({Time.realtimeSinceStartup - removal.SentAt:0.0} s).");
                    (gone ??= new List<int>()).Add(removal.ActorID);
                }
                else if (!removal.Warned && Time.realtimeSinceStartup - removal.SentAt > LeaveWaitSeconds)
                {
                    removal.Warned = true;
                    LogWarning($"{removal.Name} was removed {LeaveWaitSeconds:0} s ago and is still in the room: their game did not leave.");
                }
            }

            if (gone != null)
            {
                foreach (int actor in gone)
                {
                    m_Pending.Remove(actor);
                }
            }
        }

        private bool OnPreSendKickPlayer(KickPlayerNetworkEvent kickPlayer)
        {
            if (!m_RealtimeLayer.LocalPlayerIsHost)
            {
                m_RealtimeLayer.LogWarning("KickPlayerNetworkEvent: only the host can kick a player.");
                return false;
            }

            return true;
        }

        private void OnKickPlayer(KickPlayerNetworkEvent kickPlayer)
        {
            if (m_RealtimeLayer.LocalPlayerIsHost)
            {
                // Send it to the removed player alone
                m_RealtimeLayer.Log($"KickPlayerNetworkEvent: sending the removal to actor {kickPlayer.KickedActorNumber}.");
                m_RealtimeLayer.SendCustomPacket(kickPlayer.PacketCode, kickPlayer.Serialize(), kickPlayer.KickedActorNumber);
                return;
            }

            IPlayer local = m_RealtimeLayer.GetLocalPlayer();
            if (local != null && kickPlayer.KickedActorNumber != local.ActorID)
            {
                LogWarning($"KickPlayerNetworkEvent: a removal of actor {kickPlayer.KickedActorNumber} reached this game (actor {local.ActorID}): ignored.");
                return;
            }

            LeaveAfterRemoval().Forget();
        }

        // A removed game: out of the room (not as an inactive player: the room keeps nothing of it), then told on screen
        private async UniTaskVoid LeaveAfterRemoval()
        {
            string room = m_RealtimeLayer.CurrentRoom?.Name ?? "";
            bool game = IsGame;
            if (game)
            {
                RemovedFromRooms++;
                LastRemovedFrom = room;
            }

            LogWarning($"KickPlayerNetworkEvent: the host has removed this player from the room '{room}'. Leaving it.");
            Result result = await m_ConnectionController.LeaveRoom();
            if (!result.Successful)
            {
                LogError($"Could not leave the room after being removed: {result.ErrorCode} {result.Message}");
            }

            if (game)
            {
                Multiplayer.SessionNotice.TellRemoved(room);
            }
        }

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // Nothing to sync
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            return true; // This service does not use sync packets
        }
    }
}
