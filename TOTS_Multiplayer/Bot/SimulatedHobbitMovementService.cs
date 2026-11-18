using System;
using System.Collections.Generic;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scripts;
using RealtimeService.Service;
using UnityEngine;
using UnityEngine.AI;
using TotSPlayer = TotS.Player;
using TotSPlayerManager = TotS.PlayerManager;

namespace RealtimeService
{
    /// <summary>
    /// A test bot's movement service. The bot needs one so that it can take the host's join snapshot, which has a part
    /// for every service. It runs in the host's process, whose hobbit is the host's, so it moves no hobbits here.
    /// <para>
    /// It can walk a hobbit of its own that exists only in its packets (backlog H-02): given a path (points, or a
    /// circle) it moves a position along it every frame and sends it through <see cref="HobbitMovementService.SendIfDue"/>,
    /// exactly as a player's game sends its hobbit (10 a second while moving, once a second standing, at once after a
    /// warp), to the host through its own connection. Every other game shows the bot's remote hobbit walking. Until it
    /// is first told to move or warp it sends nothing, and its remote hobbit stays where it was made.
    /// </para>
    /// </summary>
    public class SimulatedHobbitMovementService : HobbitMovementService
    {
        /// <summary>The game's walking speed (<c>PlayerMovement.m_MovementSpeed</c>), metres a second.</summary>
        public const float DefaultSpeed = 3f;

        /// <summary>Without a collider under it, how far the ground is looked for on the navigation mesh.</summary>
        private const float GroundSearch = 10f;

        /// <summary>How far beside the path (across) the ground found may be, to take its height.</summary>
        private const float GroundBeside = 3f;

        /// <summary>The steepest the ground may rise or fall from the last ground found (metres up per metre across).</summary>
        private const float MaxSlope = 1.5f;

        /// <summary>A step up or down the ground may take on top of the slope.</summary>
        private const float MaxStep = 0.1f;

        /// <summary>The ray for the ground starts this far above the last height on the ground (the highest step up)...</summary>
        private const float ProbeAbove = 1.5f;

        /// <summary>...and reaches this far below it (the deepest step down).</summary>
        private const float ProbeBelow = 3f;

        public enum PathMode
        {
            /// <summary>Never told to move: sends nothing.</summary>
            None,

            /// <summary>Stands where it is, sent once a second.</summary>
            Standing,

            /// <summary>Walks through <see cref="Points"/> in order.</summary>
            Points,

            /// <summary>Walks round <see cref="Center"/>.</summary>
            Circle,
        }

        // The path position (on the line or circle) and the position sent (on the ground when it is found)
        private Vector3 m_PathPosition;
        private Vector3 m_Position;
        private float m_Yaw;
        private bool m_WarpPending;

        // The last height found on the ground, and the metres walked across since
        private bool m_HasGround;
        private float m_GroundY;
        private float m_AcrossSinceGround;

        private readonly List<Vector3> m_Points = new List<Vector3>();

        // Circle: the angle is measured from +z towards +x, as Unity's yaw, so a growing angle goes clockwise seen from above
        private bool m_OnCircle;
        private float m_Angle;
        private float m_AngleTravelled;

        public PathMode Mode { get; private set; }

        /// <summary>Metres a second along the path.</summary>
        public float Speed { get; private set; } = DefaultSpeed;

        /// <summary>Whether heights follow the ground (the navigation mesh) where it is loaded.</summary>
        public bool FollowGround { get; private set; } = true;

        /// <summary>Where the bot's hobbit is: the last position it sent, or will send next.</summary>
        public Vector3 Position => m_Position;

        public float Yaw => m_Yaw;

        public bool HasPosition => Mode != PathMode.None;

        /// <summary>Points mode: the points, and the index of the one it walks to.</summary>
        public IReadOnlyList<Vector3> Points => m_Points;

        public int NextPoint { get; private set; }

        public bool Loop { get; private set; }

        /// <summary>Circle mode.</summary>
        public Vector3 Center { get; private set; }

        public float Radius { get; private set; }

        public bool Clockwise { get; private set; }

        /// <summary>Laps to walk; 0 = until stopped.</summary>
        public float Laps { get; private set; }

        /// <summary>Laps walked on the circle so far (after reaching it).</summary>
        public float LapsDone => m_AngleTravelled / (2f * Mathf.PI);

        /// <summary>Whether the bot is on the circle yet, or still walking to it.</summary>
        public bool OnCircle => m_OnCircle;

        /// <summary>Metres walked along the paths since joining the room (warps not counted).</summary>
        public float Travelled { get; private set; }

        /// <summary>Whether the ground was found under the last position (else it kept the last height, or the path's).</summary>
        public bool OnGround { get; private set; }

        protected override bool SendsLocalHobbit => false;

        protected override void Apply(IPlayer owner, HobbitMoveNetworkEvent hobbitMove)
        {
        }

        /// <summary>
        /// Where the bot's hobbit is now: its own position once it has one, else where its remote hobbit is shown in
        /// this game, else this game's hobbit. False when there is none of them (no world loaded).
        /// </summary>
        public bool TryGetStart(out Vector3 start)
        {
            if (HasPosition)
            {
                start = m_PathPosition;
                return true;
            }

            string userID = m_RealtimeLayer.GetLocalPlayer()?.UserID;
            NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
            if (players != null && players.TryGetRemoteHobbit(userID, out TotSPlayer remote))
            {
                start = remote.transform.position;
                return true;
            }

            if (TotSPlayerManager.TryGetActivePlayer(out TotSPlayer local) && local != null)
            {
                start = local.transform.position;
                return true;
            }

            start = default;
            return false;
        }

        /// <summary>Walks through the points in order from where the bot is (or jumps to the first), then stands.</summary>
        public void WalkThrough(IList<Vector3> points, float speed, bool loop, bool warpToFirst, bool followGround)
        {
            if (points == null || points.Count == 0)
            {
                throw new ArgumentException("no points");
            }

            if (loop && PathLength(points, true) < 0.1f)
            {
                throw new ArgumentException("a loop needs at least two points apart");
            }

            BeginPath(speed, followGround, warpToFirst ? points[0] : (Vector3?)null);
            m_Points.AddRange(points);
            NextPoint = warpToFirst && points.Count > 1 ? 1 : 0;
            Loop = loop;
            Mode = warpToFirst && points.Count == 1 && !loop ? PathMode.Standing : PathMode.Points;
        }

        /// <summary>Walks round a centre, from the nearest point of the circle (walked to, or jumped to), then stands.</summary>
        public void WalkCircle(Vector3 center, float radius, float speed, float laps, bool clockwise, bool warpToStart, bool followGround)
        {
            if (radius <= 0f)
            {
                throw new ArgumentException("the radius must be above 0");
            }

            TryGetStart(out Vector3 start);
            Vector3 fromCenter = start - center;
            fromCenter.y = 0f;
            float angle = fromCenter.sqrMagnitude > 1e-6f ? Mathf.Atan2(fromCenter.x, fromCenter.z) : 0f;
            Vector3 entry = PointOnCircle(center, radius, angle);

            BeginPath(speed, followGround, warpToStart ? entry : (Vector3?)null);
            Center = center;
            Radius = radius;
            Laps = Mathf.Max(0f, laps);
            Clockwise = clockwise;
            m_Angle = angle;
            m_AngleTravelled = 0f;
            m_OnCircle = warpToStart || m_PathPosition == entry;
            m_Points.Add(entry); // walked to first unless already there
            Mode = PathMode.Circle;
        }

        /// <summary>Jumps to the point at once (the others put the hobbit there without sliding), then stands.</summary>
        public void WarpTo(Vector3 point, bool followGround)
        {
            BeginPath(Speed, followGround, point);
            Mode = PathMode.Standing;
        }

        /// <summary>Stands still where it is (still sent once a second, as a player standing still is).</summary>
        public void Stop()
        {
            if (HasPosition)
            {
                Mode = PathMode.Standing;
            }
        }

        private void BeginPath(float speed, bool followGround, Vector3? warpTo)
        {
            if (!(speed > 0f))
            {
                throw new ArgumentException("the speed must be above 0");
            }

            if (!HasPosition)
            {
                if (!TryGetStart(out Vector3 start) && warpTo == null)
                {
                    throw new InvalidOperationException("the bot has no position yet and there is no hobbit to start from: warp it first");
                }

                m_PathPosition = warpTo ?? start;
                m_Position = m_PathPosition;
                Mode = PathMode.Standing; // has a position from now on
            }

            Speed = speed;
            FollowGround = followGround;
            m_Points.Clear();
            NextPoint = 0;
            Loop = false;
            m_OnCircle = false;
            if (warpTo != null)
            {
                m_PathPosition = warpTo.Value;
                m_Position = Ground(m_PathPosition, 0f, false);
                m_WarpPending = true;
            }
        }

        protected override void LateUpdate()
        {
            if (Mode == PathMode.None)
            {
                return;
            }

            // Real time: another player walks on while this game is paused
            float deltaTime = Time.unscaledDeltaTime;
            Vector3 before = m_Position;
            Vector3 pathBefore = m_PathPosition;
            float distance = Speed * deltaTime;
            switch (Mode)
            {
                case PathMode.Points:
                    distance = AdvancePoints(distance);
                    break;
                case PathMode.Circle:
                    distance = AdvanceCircle(distance);
                    break;
            }

            Travelled += distance;
            bool warped = m_WarpPending;
            m_WarpPending = false;
            float across = new Vector2(m_PathPosition.x - pathBefore.x, m_PathPosition.z - pathBefore.z).magnitude;
            m_Position = Ground(m_PathPosition, across, !warped);

            Vector3 velocity = Vector3.zero;
            if (!warped && deltaTime > 0f)
            {
                velocity = (m_Position - before) / deltaTime;
            }

            if (new Vector2(velocity.x, velocity.z).sqrMagnitude > 0.0001f)
            {
                m_Yaw = Mathf.Atan2(velocity.x, velocity.z) * Mathf.Rad2Deg;
                if (m_Yaw < 0f)
                {
                    m_Yaw += 360f;
                }
            }

            SendIfDue(m_Position, m_Yaw, velocity, warped);
        }

        /// <summary>Moves up to <paramref name="distance"/> towards the next points; returns the distance walked.</summary>
        private float AdvancePoints(float distance)
        {
            float walked = 0f;
            // Bounded: a loop's length is at least 0.1 m, so one frame passes each point a limited number of times
            for (int guard = 0; distance > 0f && NextPoint < m_Points.Count && guard < 10000; guard++)
            {
                float step = StepTowards(m_Points[NextPoint], distance);
                walked += step;
                distance -= step;
                if (m_PathPosition == m_Points[NextPoint])
                {
                    NextPoint++;
                    if (NextPoint == m_Points.Count && Loop)
                    {
                        NextPoint = 0;
                    }
                }
            }

            if (NextPoint >= m_Points.Count)
            {
                Mode = PathMode.Standing;
            }

            return walked;
        }

        private float AdvanceCircle(float distance)
        {
            float walked = 0f;
            if (!m_OnCircle)
            {
                // Walk to the circle first
                Vector3 entry = m_Points[0];
                walked = StepTowards(entry, distance);
                distance -= walked;
                if (m_PathPosition != entry)
                {
                    return walked;
                }

                m_OnCircle = true;
            }

            float turn = distance / Radius;
            if (Laps > 0f)
            {
                turn = Mathf.Min(turn, Laps * 2f * Mathf.PI - m_AngleTravelled);
            }

            m_AngleTravelled += turn;
            m_Angle += Clockwise ? turn : -turn;
            m_PathPosition = PointOnCircle(Center, Radius, m_Angle);
            walked += turn * Radius;
            if (Laps > 0f && m_AngleTravelled >= Laps * 2f * Mathf.PI - 1e-5f)
            {
                Mode = PathMode.Standing;
            }

            return walked;
        }

        /// <summary>Moves the path position up to <paramref name="distance"/> straight towards the target; returns how far.</summary>
        private float StepTowards(Vector3 target, float distance)
        {
            Vector3 toTarget = target - m_PathPosition;
            float length = toTarget.magnitude;
            if (length <= distance)
            {
                m_PathPosition = target;
                return length;
            }

            m_PathPosition += toTarget * (distance / length);
            return distance;
        }

        private static Vector3 PointOnCircle(Vector3 center, float radius, float angle) =>
            new Vector3(center.x + radius * Mathf.Sin(angle), center.y, center.z + radius * Mathf.Cos(angle));

        private static float PathLength(IList<Vector3> points, bool closed)
        {
            float length = 0f;
            for (int i = 1; i < points.Count; i++)
            {
                length += Vector3.Distance(points[i - 1], points[i]);
            }

            return closed && points.Count > 1 ? length + Vector3.Distance(points[points.Count - 1], points[0]) : length;
        }

        /// <summary>
        /// The point with its height taken from the ground under it. The bot walks straight, through walls and over
        /// drops, so only the height is taken, and it carries on from the last ground found (<paramref name="carryOn"/>):
        /// first a ray straight down from <see cref="ProbeAbove"/> above that height to <see cref="ProbeBelow"/> under
        /// it (the colliders the hobbit would stand on: steps, a raised bed, a bridge; not a cellar under the square
        /// or a roof above), then the navigation mesh beside the path, no steeper from the last ground than
        /// <see cref="MaxSlope"/> over the metres walked since. Neither: it keeps the last height. Where nothing is
        /// loaded near at all, the path's own height.
        /// </summary>
        private Vector3 Ground(Vector3 point, float across, bool carryOn)
        {
            OnGround = false;
            if (!FollowGround)
            {
                m_HasGround = false;
                return point;
            }

            if (!carryOn)
            {
                m_HasGround = false;
            }

            m_AcrossSinceGround += across;
            float fromY = m_HasGround ? m_GroundY : point.y;
            if (TryGroundBelow(new Vector3(point.x, fromY, point.z), out float groundY))
            {
                return OnGroundAt(point, groundY);
            }

            if (!NavMesh.SamplePosition(new Vector3(point.x, fromY, point.z), out NavMeshHit hit, GroundSearch, NavMesh.AllAreas))
            {
                m_HasGround = false; // nothing loaded here
                return point;
            }

            bool beside = Sq(hit.position.x - point.x) + Sq(hit.position.z - point.z) <= GroundBeside * GroundBeside;
            bool level = !m_HasGround || Mathf.Abs(hit.position.y - m_GroundY) <= MaxSlope * m_AcrossSinceGround + MaxStep;
            if (beside && level)
            {
                return OnGroundAt(point, hit.position.y);
            }

            return m_HasGround ? new Vector3(point.x, m_GroundY, point.z) : point;
        }

        private Vector3 OnGroundAt(Vector3 point, float groundY)
        {
            OnGround = true;
            m_HasGround = true;
            m_GroundY = groundY;
            m_AcrossSinceGround = 0f;
            return new Vector3(point.x, groundY, point.z);
        }

        /// <summary>The highest collider under the point, within the probe, that is not a hobbit (the bot's own among them).</summary>
        private static bool TryGroundBelow(Vector3 point, out float groundY)
        {
            groundY = float.NegativeInfinity;
            RaycastHit[] hits = Physics.RaycastAll(point + Vector3.up * ProbeAbove, Vector3.down, ProbeAbove + ProbeBelow,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            foreach (RaycastHit hit in hits)
            {
                if (hit.point.y > groundY && hit.collider.GetComponentInParent<TotSPlayer>() == null)
                {
                    groundY = hit.point.y;
                }
            }

            return !float.IsNegativeInfinity(groundY);
        }

        private static float Sq(float value) => value * value;

        public override void OnRoomStatusChanged(IRoom Room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(Room, roomChangeType);
            if (roomChangeType == RoomChangeType.Left || roomChangeType == RoomChangeType.Joined)
            {
                // A new room: no position until told again, so its hobbit there starts where it is made
                Mode = PathMode.None;
                m_Points.Clear();
                m_WarpPending = false;
                Travelled = 0f;
            }
        }
    }
}
