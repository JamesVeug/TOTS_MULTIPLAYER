using System;
using System.Collections.Generic;
using TotS;
using TotS.Character.NPCCharacter;
using UnityEngine;
using UnityEngine.AI;

namespace Multiplayer;

/// <summary>
/// A villager this game does not drive (backlog A-02, <see cref="NpcSync"/>): it shows its driver's villager (the host's, or
/// the game of the player talking to it). The driver's packets are played back a little behind
/// (<see cref="InterpolationDelay"/>), interpolated as <see cref="RemoteHobbitMotion"/> does a hobbit's; a new warp count
/// puts the villager at the new place at once.
///
/// While it is a puppet the villager's own AI does not run (<see cref="NpcSync"/> skips its registry and cancelled its
/// scenario), its <c>NavMeshAgent</c> is off (it would hold the root where it is) and a child <c>NavMeshObstacle</c> keeps
/// other agents (the local hobbit, other villagers) walking round it. The game's own <see cref="CharacterAnimator"/> keeps
/// running, fed what it reads on the driver's game: <c>NPCMovement</c>'s velocities, the generic animation with its props,
/// and the art's offset (<c>Npc_Patches</c> puts it on after the game's own art update).
/// </summary>
public sealed class NpcPuppet : MonoBehaviour
{
    /// <summary>How far behind the driver's clock the villager is shown, on top of the network's own delay.</summary>
    public const float InterpolationDelay = 0.3f;

    /// <summary>How long the villager carries on past the newest packet before it waits for the next.</summary>
    public const float MaxExtrapolation = 0.3f;

    private const double OffsetWindowSeconds = 3.0;
    private const double OffsetFollowRate = 0.1;
    private const double OffsetJump = 0.5;
    private const int MaxSnapshots = 64;

    private struct Snapshot
    {
        public double Time;
        public Vector3 Position;
        public float Yaw;
        public Vector3 Velocity;
        public NpcAnimationState Animation;
    }

    private readonly List<Snapshot> m_Snapshots = new List<Snapshot>();
    private readonly Queue<KeyValuePair<double, double>> m_OffsetSamples = new Queue<KeyValuePair<double, double>>();

    private NPCHub m_Hub;
    private NPCMovement m_Movement;
    private NavMeshAgent m_Agent;
    private NavMeshObstacle m_Obstacle;
    private int m_Driver = -1;
    private int m_WarpCount = -1;
    private bool m_HasOffset;
    private double m_Offset;
    private double m_LastRenderAt;

    // Held at one place until the next packet (the host taking a villager back where its talker's game left it)
    private bool m_Holding;
    private Vector3 m_HoldPosition;
    private float m_HoldYaw;

    // The generic animation started here for the driver's, and its number
    private CharacterAnimator.GenericAnimationHandle m_Generic;
    private byte m_GenericNumber;

    /// <summary>Whether this villager is shown from its driver's packets now.</summary>
    public bool Active { get; private set; }

    public int Packets { get; private set; }
    public int Late { get; private set; }
    public int Warps { get; private set; }
    public int GenericsStarted { get; private set; }
    public double LastPacketAt { get; private set; }
    public double Buffered { get; private set; }
    public bool Extrapolating { get; private set; }

    /// <summary>The driver's newest packet: where it has the villager.</summary>
    public Vector3 LatestPosition { get; private set; }
    public float LatestYaw { get; private set; }

    /// <summary>The animation state shown now.</summary>
    public NpcAnimationState Shown { get; private set; }

    /// <summary>The art's offset to put on after the game's own art update (<c>NPCMovement.UpdateArtPosition</c>), if any.</summary>
    public bool HasArtOffset => Active && Shown.HasArtOffset;

    // The activity runners of the villagers shown as puppets now: they run nothing (Background_Patches). A villager's runner can be
    // left with a broken activity by a world reloaded in place (its scenario started while the old world went, BUG-50's swap) and
    // would throw every frame once its driver's packets take it out of the pool again.
    private static readonly HashSet<TotS.Activities.NPCActivityRunner> s_Runners = new HashSet<TotS.Activities.NPCActivityRunner>();

    /// <summary>Prefix of a villager's <c>NPCActivityRunner.Run</c> and <c>ScriptUpdate</c>: true for a villager shown as a puppet now.</summary>
    public static bool RunsNoActivities(TotS.Activities.NPCActivityRunner runner) => runner != null && s_Runners.Count > 0 && s_Runners.Contains(runner);

    private void HoldRunner()
    {
        TotS.Activities.NPCActivityRunner runner = m_Hub != null ? m_Hub.ActivityRunner : null;
        if (runner == null || !s_Runners.Add(runner))
        {
            return;
        }

        try
        {
            runner.Cancel();
        }
        catch (Exception)
        {
            // a broken activity's cancel throws too
        }

        runner.m_Runner = null;
        s_Runners.RemoveWhere(r => r == null);
    }

    private void FreeRunner()
    {
        if (m_Hub != null && m_Hub.ActivityRunner != null)
        {
            s_Runners.Remove(m_Hub.ActivityRunner);
        }
    }

    public static NpcPuppet For(NPCHub hub)
    {
        NpcPuppet puppet = hub.GetComponent<NpcPuppet>();
        if (puppet == null)
        {
            puppet = hub.gameObject.AddComponent<NpcPuppet>();
        }

        puppet.Setup(hub);
        return puppet;
    }

    private void Setup(NPCHub hub)
    {
        if (m_Hub == hub)
        {
            return;
        }

        m_Hub = hub;
        m_Movement = hub.NPCMovement;
        m_Agent = m_Movement != null ? m_Movement.m_NavMeshAgent : hub.GetComponent<NavMeshAgent>();
        if (m_Agent != null && m_Obstacle == null)
        {
            GameObject avoidance = new GameObject("NpcPuppetAvoidance");
            avoidance.transform.SetParent(hub.transform, false);
            m_Obstacle = avoidance.AddComponent<NavMeshObstacle>();
            m_Obstacle.shape = NavMeshObstacleShape.Capsule;
            m_Obstacle.radius = m_Agent.radius;
            m_Obstacle.height = m_Agent.height;
            m_Obstacle.center = new Vector3(0f, m_Agent.height / 2f, 0f);
            m_Obstacle.carving = false;
            m_Obstacle.enabled = false;
        }
    }

    /// <summary>Starts showing the driver's villager: the agent goes off, the obstacle on, until <see cref="Deactivate"/>.</summary>
    public void Activate()
    {
        if (Active)
        {
            return;
        }

        Active = true;
        Clear();
        HoldAgentOff();
        HoldRunner();
    }

    /// <summary>
    /// This game drives the villager again (or it went back to the pool): the agent is switched back on where the villager
    /// stands, so its own AI goes on from there.
    /// </summary>
    public void Deactivate()
    {
        if (!Active)
        {
            return;
        }

        Active = false;
        FreeRunner();
        Clear();
        StopGeneric();
        if (m_Obstacle != null)
        {
            m_Obstacle.enabled = false;
        }

        if (m_Agent != null && m_Movement != null && m_Movement.isActiveAndEnabled)
        {
            m_Agent.enabled = true;
            if (m_Agent.isOnNavMesh || NavMesh.SamplePosition(transform.position, out _, 2f, NavMesh.AllAreas))
            {
                m_Agent.Warp(transform.position);
            }
        }

        if (m_Movement != null)
        {
            m_Movement.m_PreviousPosition = transform.position;
            m_Movement.m_SmoothedMovementVelocity = Vector3.zero;
            m_Movement.m_SmoothedDesiredVelocity = Vector3.zero;
            m_Movement.m_CurrentSpeed = 0f;
        }
    }

    /// <summary>Shows the villager at this place until the next packet (or until it is driven here again).</summary>
    public void Hold(Vector3 position, float yaw)
    {
        m_Snapshots.Clear();
        m_Holding = true;
        m_HoldPosition = position;
        m_HoldYaw = yaw;
        Place(position, yaw);
    }

    /// <summary>The villager went back to the pool: nothing is shown or held (the pool keeps the instance where it wants it).</summary>
    public void Release()
    {
        if (!Active)
        {
            return;
        }

        Active = false;
        FreeRunner();
        StopGeneric();
        Clear();
        if (m_Obstacle != null)
        {
            m_Obstacle.enabled = false;
        }
    }

    private void Clear()
    {
        m_Holding = false;
        m_Snapshots.Clear();
        m_OffsetSamples.Clear();
        m_HasOffset = false;
        m_WarpCount = -1;
        m_Driver = -1;
        m_LastRenderAt = 0;
    }

    private void HoldAgentOff()
    {
        if (m_Agent != null && m_Agent.enabled)
        {
            m_Agent.enabled = false;
        }

        if (m_Obstacle != null && !m_Obstacle.enabled && m_Hub != null && m_Hub.isActiveAndEnabled)
        {
            m_Obstacle.enabled = true;
        }
    }

    /// <summary>Takes one villager from its driver's packet.</summary>
    /// <param name="driver">The driver's actor number: a new driver's clock is another, so the playback starts afresh.</param>
    /// <param name="time">The driver's clock when the villager was there.</param>
    public void Receive(int driver, double time, NpcEntry entry)
    {
        if (!Active)
        {
            return;
        }

        m_Holding = false;
        double now = Time.realtimeSinceStartupAsDouble;
        Snapshot snapshot = new Snapshot { Time = time, Position = entry.Position, Yaw = entry.Yaw, Velocity = entry.Velocity, Animation = entry.Animation };
        if (driver != m_Driver || entry.WarpCount != m_WarpCount)
        {
            if (m_WarpCount >= 0)
            {
                Warps++;
            }

            m_Driver = driver;
            m_WarpCount = entry.WarpCount;
            m_Snapshots.Clear();
            m_OffsetSamples.Clear();
            m_HasOffset = false;
            m_Snapshots.Add(snapshot);
            AddOffsetSample(now, now - time);
            Accept(now, snapshot);
            Place(snapshot.Position, snapshot.Yaw);
            Animate(snapshot.Animation, Vector3.zero);
            return;
        }

        if (m_Snapshots.Count > 0 && time <= m_Snapshots[m_Snapshots.Count - 1].Time)
        {
            Late++;
            return;
        }

        m_Snapshots.Add(snapshot);
        if (m_Snapshots.Count > MaxSnapshots)
        {
            m_Snapshots.RemoveAt(0);
        }

        AddOffsetSample(now, now - time);
        Accept(now, snapshot);
    }

    private void Accept(double now, Snapshot snapshot)
    {
        Packets++;
        LastPacketAt = now;
        LatestPosition = snapshot.Position;
        LatestYaw = snapshot.Yaw;
    }

    private void AddOffsetSample(double now, double offset)
    {
        m_OffsetSamples.Enqueue(new KeyValuePair<double, double>(now, offset));
        while (m_OffsetSamples.Count > 1 && now - m_OffsetSamples.Peek().Key > OffsetWindowSeconds)
        {
            m_OffsetSamples.Dequeue();
        }
    }

    private double MeasuredOffset()
    {
        double smallest = double.MaxValue;
        foreach (KeyValuePair<double, double> sample in m_OffsetSamples)
        {
            smallest = Math.Min(smallest, sample.Value);
        }

        return smallest;
    }

    private void LateUpdate()
    {
        if (!Active || m_Hub == null)
        {
            return;
        }

        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            Playback();
        }
        finally
        {
            RealtimeService.NpcService.AddPuppetTicks(System.Diagnostics.Stopwatch.GetTimestamp() - started);
        }
    }

    private void Playback()
    {

        if (!m_Hub.enabled)
        {
            Release(); // back in the pool
            return;
        }

        HoldAgentOff();
        if (m_Holding)
        {
            Place(m_HoldPosition, m_HoldYaw);
            FeedMovement(Vector3.zero);
            return;
        }

        if (m_Snapshots.Count == 0)
        {
            FeedMovement(Vector3.zero);
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = m_LastRenderAt > 0 ? Math.Max(0, now - m_LastRenderAt) : 0;
        m_LastRenderAt = now;

        double measured = MeasuredOffset();
        if (!m_HasOffset || Math.Abs(measured - m_Offset) > OffsetJump)
        {
            m_Offset = measured;
            m_HasOffset = true;
        }
        else
        {
            double step = OffsetFollowRate * elapsed;
            m_Offset += Math.Max(-step, Math.Min(step, measured - m_Offset));
        }

        double shown = now - m_Offset - InterpolationDelay;
        while (m_Snapshots.Count >= 2 && m_Snapshots[1].Time <= shown)
        {
            m_Snapshots.RemoveAt(0);
        }

        Snapshot first = m_Snapshots[0];
        Snapshot newest = m_Snapshots[m_Snapshots.Count - 1];
        Buffered = newest.Time - shown;

        if (shown <= first.Time)
        {
            Extrapolating = false;
            Place(first.Position, first.Yaw);
            Animate(first.Animation, first.Velocity);
        }
        else if (m_Snapshots.Count >= 2)
        {
            Extrapolating = false;
            Snapshot next = m_Snapshots[1];
            float t = (float)((shown - first.Time) / (next.Time - first.Time));
            Place(Vector3.Lerp(first.Position, next.Position, t), Mathf.LerpAngle(first.Yaw, next.Yaw, t));
            Animate(first.Animation, Vector3.Lerp(first.Velocity, next.Velocity, t));
        }
        else
        {
            double ahead = shown - newest.Time;
            Extrapolating = ahead > 0 && ahead < MaxExtrapolation && newest.Velocity.sqrMagnitude > 0.0001f;
            Place(newest.Position + newest.Velocity * (float)Math.Min(ahead, MaxExtrapolation), newest.Yaw);
            Animate(newest.Animation, ahead < MaxExtrapolation ? newest.Velocity : Vector3.zero);
        }
    }

    private void Place(Vector3 position, float yaw)
    {
        transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
    }

    private void Animate(NpcAnimationState state, Vector3 velocity)
    {
        FeedMovement(velocity);
        Shown = state;

        CharacterAnimator animator = m_Hub.Animator;
        if (animator == null || !animator.m_activated)
        {
            return;
        }

        if (state.GenericNumber != m_GenericNumber)
        {
            StopGeneric();
            m_GenericNumber = state.GenericNumber;
            if (state.HasGeneric && state.GenericStartState != 0)
            {
                try
                {
                    m_Generic = animator.PlayGenericAnimation("Villager (driver's)", state.GenericLogicalState, state.GenericStartState,
                        state.GenericLayer, state.GenericBlend, (Vector3[])null, NpcProps.Resolve(state.Props), state.GenericCanMove);
                    GenericsStarted++;
                }
                catch (Exception e)
                {
                    Debug.LogWarning($"[NPCs] {m_Hub.name}: could not play the driver's generic animation {state.GenericStartState}: {e.Message}");
                }
            }
        }
    }

    // What CharacterAnimator.UpdateSpeed reads from the villager's NPCMovement, which does not update while its agent is off
    private void FeedMovement(Vector3 velocity)
    {
        if (m_Movement == null)
        {
            return;
        }

        m_Movement.m_SmoothedMovementVelocity = velocity;
        m_Movement.m_SmoothedDesiredVelocity = velocity;
        m_Movement.m_CurrentSpeed = velocity.magnitude;
        m_Movement.m_FacingDirection = transform.forward;
        m_Movement.m_PreviousPosition = transform.position;
    }

    private void StopGeneric()
    {
        if (m_Generic != null)
        {
            try
            {
                m_Generic.Cancel();
            }
            catch (Exception)
            {
                // the animator may be gone with the villager
            }

            m_Generic = null;
        }

        m_GenericNumber = 0;
    }

    /// <summary>Puts the driver's art offset on (after the game's own art update set it to the active request's or zero).</summary>
    public void ApplyArtOffset(Transform art)
    {
        if (art == null || !HasArtOffset)
        {
            return;
        }

        art.localPosition = Shown.ArtPosition;
        art.localRotation = Quaternion.Euler(Shown.ArtEuler);
    }

    private void OnDisable()
    {
        // Back to the pool (or the world unloads): nothing shown is kept; the next allocation starts afresh
        if (Active)
        {
            StopGeneric();
            Clear();
        }
    }

    private void OnDestroy()
    {
        FreeRunner();
        if (m_Obstacle != null)
        {
            Destroy(m_Obstacle.gameObject);
        }
    }
}
