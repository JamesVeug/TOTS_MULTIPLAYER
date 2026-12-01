using System.Collections.Generic;
using System.IO;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;
using TotSPlayer = TotS.Player;
using TotSPlayerManager = TotS.PlayerManager;

namespace RealtimeService
{
    /// <summary>
    /// Each player's hobbit, moved on everyone else's screen (backlog G-05). Every player owns their hobbit: it samples
    /// its own hobbit every frame and sends where it is, which way it faces and how fast it goes
    /// (<see cref="HobbitMoveNetworkEvent"/>) unreliably and unsequenced, 10 times a second while it moves and once a
    /// second while it stands still. A client sends to the host; the host sends its own to everyone and relays each
    /// client's to everyone else. A receiver hands each one to that player's remote hobbit, whose
    /// <see cref="RemoteHobbitMotion"/> plays them back a little behind, interpolated.
    ///
    /// Nothing is in the join snapshot: a joiner drops the movement packets that arrive before its world has loaded
    /// (<see cref="KeepUntilSynced"/>) and places each hobbit from the next one, at most a second later.
    /// </summary>
    public class HobbitMovementService : ANetworkService
    {
        /// <summary>How often a moving hobbit is sent.</summary>
        public const float SendInterval = 0.1f;

        /// <summary>How often a hobbit that stands still is sent, so a lost packet or a joiner catches up.</summary>
        public const float IdleSendInterval = 1f;

        /// <summary>After the last change, the hobbit is still sent 10 times a second this long, so its stop gets through.</summary>
        public const float SettleSeconds = 0.5f;

        // What counts as a change worth sending at the fast rate
        private const float MinMove = 0.005f;
        private const float MinTurnDegrees = 0.5f;
        private const float MinVelocityChange = 0.05f;

        // A jump in one frame larger than this is a warp, not a step: at least 3 m, and more than 15 m/s
        private const float WarpDistance = 3f;
        private const float WarpSpeed = 15f;

        private static HobbitMovementService s_Local;

        // The local hobbit as last sampled and as last sent
        private bool m_HasSample;
        private Vector3 m_LastPosition;
        private bool m_HasSent;
        private Vector3 m_SentPosition;
        private float m_SentYaw;
        private Vector3 m_SentVelocity;
        private double m_LastSentAt;
        private double m_LastChangeAt;
        private byte m_WarpCount;
        private bool m_WarpPending;

        // The local hobbit's animation state (G-07): read every frame, and as last sent
        private readonly HobbitAnimationRecorder m_AnimationRecorder = new HobbitAnimationRecorder();
        private HobbitAnimationState m_SentAnimation;

        // Remote hobbits by user ID; looked up again when the hobbit is gone
        private readonly Dictionary<string, RemoteHobbitMotion> m_Motions = new Dictionary<string, RemoteHobbitMotion>();

        // Packets received per owner (player name), relayed ones included
        private readonly Dictionary<string, int> m_ReceivedByOwner = new Dictionary<string, int>();

        public override ServiceTypes ServiceType => ServiceTypes.HobbitMovementService;

        /// <summary>The game's own service (not a test bot's), which sends the local hobbit. Null until it exists.</summary>
        public static HobbitMovementService Local => s_Local;

        /// <summary>Packets sent for the local hobbit (a bot: its own) since joining the room.</summary>
        public int Sent { get; private set; }

        /// <summary>Movement packets received from other players since joining the room.</summary>
        public int Received { get; private set; }

        /// <summary>Movement packets received since joining the room, by whose hobbit they move (the player's name).</summary>
        public IReadOnlyDictionary<string, int> ReceivedByOwner => m_ReceivedByOwner;

        /// <summary>Host: clients' packets passed on to the other clients.</summary>
        public int Relayed { get; private set; }

        /// <summary>Packets for a player who has no hobbit here (yet).</summary>
        public int WithoutHobbit { get; private set; }

        /// <summary>Times the local hobbit warped (the warp count it sends).</summary>
        public int Warps { get; private set; }

        /// <summary>The local clock when the last packet was sent, or 0.</summary>
        public double LastSentAt => m_HasSent ? m_LastSentAt : 0;

        /// <summary>The animation state sent last (G-07).</summary>
        public HobbitAnimationState SentAnimation => m_SentAnimation;

        /// <summary>Whether this service sends the local game's hobbit. A test bot's does not: the hobbit is not its own.</summary>
        protected virtual bool SendsLocalHobbit => true;

        protected override void Awake()
        {
            base.Awake();
            if (SendsLocalHobbit)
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
            // This service sends its packets itself (unreliably, in LateUpdate). The pre-send callback exists because
            // the dispatcher drops a packet nobody pre-sends; a HobbitMove broadcast through it is sent the same way.
            OnPreSendPacket<HobbitMoveNetworkEvent>(OnPreSendHobbitMove);
            OnReceivedPacket<HobbitMoveNetworkEvent>(OnHobbitMove);
        }

        protected override bool KeepUntilSynced(PacketCodes code) => code != PacketCodes.HobbitMove;

        /// <summary>
        /// Called by the warp patches (<c>PlayerMovement_Patches</c>) after a hobbit warped. If it is the local
        /// hobbit, the next packet goes out at once with a new warp count, so the others put it there without sliding.
        /// </summary>
        public static void OnHobbitWarped(TotSPlayer hobbit)
        {
            HobbitMovementService service = s_Local;
            if (service == null || hobbit == null)
            {
                return;
            }

            if (TotSPlayerManager.TryGetActivePlayer(out TotSPlayer local) && local == hobbit)
            {
                service.m_WarpPending = true;
            }
        }

        private bool OnPreSendHobbitMove(HobbitMoveNetworkEvent hobbitMove)
        {
            if (IsSynced && TryGetTargets(out int[] targets))
            {
                m_RealtimeLayer.SendUnreliablePacket(PacketCodes.HobbitMove, hobbitMove.Serialize(), targets);
            }

            return false; // sent; nothing to process locally
        }

        /// <summary>Samples this game's hobbit every frame and sends it when due. A test bot overrides it to walk its path.</summary>
        protected virtual void LateUpdate()
        {
            if (!SendsLocalHobbit)
            {
                return;
            }

            if (!TotSPlayerManager.TryGetActivePlayer(out TotSPlayer hobbit) || hobbit == null || hobbit.GetComponent<RemotePlayer>() != null)
            {
                // No world (main menu, loading): start afresh with the next hobbit
                m_HasSample = false;
                m_WarpPending = false;
                return;
            }

            Transform transform = hobbit.transform;
            Vector3 position = transform.position;
            float yaw = transform.eulerAngles.y;

            // The hobbit's own speed this frame, and whether it jumped instead
            Vector3 velocity = Vector3.zero;
            bool warped = m_WarpPending;
            if (m_HasSample)
            {
                Vector3 step = position - m_LastPosition;
                float deltaTime = Time.deltaTime;
                float jump = Mathf.Max(WarpDistance, WarpSpeed * deltaTime);
                if (step.sqrMagnitude > jump * jump)
                {
                    warped = true;
                }
                else if (deltaTime > 0f)
                {
                    velocity = step / deltaTime;
                }
            }

            m_HasSample = true;
            m_LastPosition = position;
            m_WarpPending = false;
            SendIfDue(position, yaw, velocity, warped, m_AnimationRecorder.Capture(hobbit));
        }

        /// <summary>
        /// Where the hobbit this service sends is this frame. Counts a warp, then sends a packet if one is due: at
        /// once after a warp or for the first packet, every <see cref="SendInterval"/> while anything changed in the
        /// last <see cref="SettleSeconds"/>, every <see cref="IdleSendInterval"/> otherwise. Sends nothing while
        /// alone in the room or still joining. A change of the animation state counts as a change (G-07).
        /// </summary>
        protected void SendIfDue(Vector3 position, float yaw, Vector3 velocity, bool warped, HobbitAnimationState animation = default)
        {
            if (Multiplayer.HeadlessServer.IsServer && GetComponent<RealtimeManager>() != null)
            {
                return; // 6.9: the server's hobbit is nobody's: the clients make none for it
            }

            double now = Time.realtimeSinceStartupAsDouble;
            if (warped)
            {
                m_WarpCount++;
                Warps++;
            }

            if (!IsSynced || !TryGetTargets(out int[] targets))
            {
                m_HasSent = false; // alone, or still joining: the first packet afterwards goes out at once
                return;
            }

            bool changed = !m_HasSent || warped ||
                           (position - m_SentPosition).sqrMagnitude > MinMove * MinMove ||
                           Mathf.Abs(Mathf.DeltaAngle(yaw, m_SentYaw)) > MinTurnDegrees ||
                           (velocity - m_SentVelocity).sqrMagnitude > MinVelocityChange * MinVelocityChange ||
                           !animation.Equals(m_SentAnimation);
            if (changed)
            {
                m_LastChangeAt = now;
            }

            double interval = now - m_LastChangeAt < SettleSeconds ? SendInterval : IdleSendInterval;
            double due = m_LastSentAt + interval;
            if (m_HasSent && !warped && now < due)
            {
                return;
            }

            var hobbitMove = new HobbitMoveNetworkEvent(null, m_WarpCount, now, position, yaw, velocity, animation.Serialize());
            m_RealtimeLayer.SendUnreliablePacket(PacketCodes.HobbitMove, hobbitMove.Serialize(), targets);

            // Keep the beat when on time, so a 60 fps game still sends 10 a second, not 8 or 9
            m_LastSentAt = m_HasSent && !warped && now - due < SendInterval * 0.5 ? due : now;
            m_HasSent = true;
            m_SentPosition = position;
            m_SentYaw = yaw;
            m_SentVelocity = velocity;
            m_SentAnimation = animation;
            Sent++;
        }

        /// <summary>Who the local hobbit's packets go to: the host from a client, everyone else from the host.</summary>
        private bool TryGetTargets(out int[] targets)
        {
            targets = null;
            if (!m_RealtimeLayer.HasJoinedRoom || m_RealtimeLayer.ActivePlayers == null || m_RealtimeLayer.ActivePlayers.Count < 2)
            {
                return false;
            }

            if (m_RealtimeLayer.LocalPlayerIsHost)
            {
                return true; // null: everyone else
            }

            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return false;
            }

            targets = new[] { host.ActorID };
            return true;
        }

        private void OnHobbitMove(HobbitMoveNetworkEvent hobbitMove)
        {
            Packet packet = hobbitMove.Packet;
            IPlayer sender = packet?.Sender;
            IPlayer owner = packet?.OriginalSender ?? sender;
            if (owner == null || owner.IsLocal)
            {
                return;
            }

            Received++;
            string ownerName = owner.Name ?? ("actor " + owner.ActorID);
            m_ReceivedByOwner[ownerName] = m_ReceivedByOwner.TryGetValue(ownerName, out int count) ? count + 1 : 1;

            // The host passes a client's hobbit on to everyone else. Only what came straight from its owner is
            // relayed: the transports attribute a packet to whoever sent it unless the host relayed it.
            if (m_RealtimeLayer.LocalPlayerIsHost && sender != null && sender.ActorID == owner.ActorID)
            {
                Relay(hobbitMove, owner);
            }

            Apply(owner, hobbitMove);
        }

        private void Relay(HobbitMoveNetworkEvent hobbitMove, IPlayer owner)
        {
            List<IPlayer> players = m_RealtimeLayer.ActivePlayers;
            if (players == null)
            {
                return;
            }

            List<int> targets = null;
            foreach (IPlayer player in players)
            {
                if (player == null || player.IsLocal || player.ActorID == owner.ActorID)
                {
                    continue;
                }

                (targets ??= new List<int>()).Add(player.ActorID);
            }

            if (targets == null)
            {
                return;
            }

            m_RealtimeLayer.SendUnreliablePacket(PacketCodes.HobbitMove, hobbitMove.Serialize(), targets.ToArray(), owner.ActorID);
            Relayed++;
        }

        /// <summary>Hands a player's movement to their remote hobbit here. A test bot has no hobbits to move.</summary>
        protected virtual void Apply(IPlayer owner, HobbitMoveNetworkEvent hobbitMove)
        {
            RemoteHobbitMotion motion = FindMotion(owner.UserID);
            if (motion == null)
            {
                WithoutHobbit++;
                return;
            }

            motion.Receive(hobbitMove.Time, hobbitMove.Position, hobbitMove.Yaw, hobbitMove.Velocity, hobbitMove.WarpCount,
                hobbitMove.Animation);
        }

        private RemoteHobbitMotion FindMotion(string userID)
        {
            if (string.IsNullOrEmpty(userID))
            {
                return null;
            }

            if (m_Motions.TryGetValue(userID, out RemoteHobbitMotion motion) && motion != null)
            {
                return motion;
            }

            motion = null;
            NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
            if (players != null && players.TryGetRemoteHobbit(userID, out TotSPlayer hobbit))
            {
                motion = hobbit.GetComponent<RemoteHobbitMotion>();
            }

            if (motion != null)
            {
                m_Motions[userID] = motion;
            }
            else
            {
                m_Motions.Remove(userID);
            }

            return motion;
        }

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);
            if (roomChangeType == RoomChangeType.Left || roomChangeType == RoomChangeType.Joined)
            {
                m_HasSent = false;
                m_Motions.Clear();
                m_ReceivedByOwner.Clear();
                Sent = 0;
                Received = 0;
                Relayed = 0;
                WithoutHobbit = 0;
            }
        }

        public override void GetSyncPacketData(BinaryWriter writer)
        {
            // Nothing: positions arrive within a second of the joiner's world loading
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            return true;
        }
    }
}
