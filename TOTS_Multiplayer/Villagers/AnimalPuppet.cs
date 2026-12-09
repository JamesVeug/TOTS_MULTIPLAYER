using System;
using System.Collections.Generic;
using TotS;
using TotS.Animals;
using UnityEngine;
using UnityEngine.AI;

namespace Multiplayer;

/// <summary>
/// A background animal on a client in a shared world (backlog A-14, <see cref="BackgroundSync"/>): it shows the host's, played back
/// a little behind (<see cref="NpcPuppet.InterpolationDelay"/>) and interpolated as a villager puppet is. Its own AI does not run:
/// its state machine is left (<c>StateMachine.Enter</c> is skipped for it, <see cref="IsHeld"/>), its movement request cancelled
/// and its <c>NavMeshAgent</c> off. The game's own <see cref="AnimalAnimator"/> keeps running (fidgets are each game's), fed the
/// host's locomotion (its <c>GroundVelocity</c> and <c>VelocityDirection</c>, which <c>AnimalMovement</c> sets only while its agent
/// moves it), its blend substate (grazing, looking round) and its startles; an animal of the water keeps its water layers on.
/// </summary>
public sealed class AnimalPuppet : MonoBehaviour
{
    private const double OffsetWindowSeconds = 3.0;
    private const double OffsetFollowRate = 0.1;
    private const double OffsetJump = 0.5;
    private const int MaxSnapshots = 64;
    private const float SpeedSmoothing = 0.125f;

    private static readonly int s_GroundVelocity = Animator.StringToHash("GroundVelocity");
    private static readonly int s_VelocityDirection = Animator.StringToHash("VelocityDirection");
    private static readonly int s_Startle = Animator.StringToHash("Startle");

    // The state machines of animals shown from the host's packets: the game's Enter is skipped for them
    private static readonly HashSet<StateMachine> s_Held = new HashSet<StateMachine>();

    private struct Snapshot
    {
        public double Time;
        public Vector3 Position;
        public float Yaw;
        public Vector3 Velocity;
        public AnimalAnimationState Animation;
    }

    private readonly List<Snapshot> m_Snapshots = new List<Snapshot>();
    private readonly Queue<KeyValuePair<double, double>> m_OffsetSamples = new Queue<KeyValuePair<double, double>>();
    private readonly Dictionary<uint, string> m_BlendNames = new Dictionary<uint, string>();
    private HashSet<int> m_Parameters;

    private AnimalHub m_Hub;
    private AnimalMovement m_Movement;
    private NavMeshAgent m_Agent;
    private StateMachine m_StateMachine;
    private int m_WarpCount = -1;
    private bool m_HasOffset;
    private double m_Offset;
    private double m_LastRenderAt;
    private float m_Speed;
    private float m_SpeedVelocity;
    private float m_Direction;
    private float m_DirectionVelocity;
    private uint m_Blend;
    private int m_Startles = -1;

    /// <summary>Whether this animal is shown from the host's packets now.</summary>
    public bool Active { get; private set; }

    public int Packets { get; private set; }
    public int Late { get; private set; }
    public int Warps { get; private set; }
    public int BlendsStarted { get; private set; }
    public int StartlesPlayed { get; private set; }
    public double LastPacketAt { get; private set; }
    public double Buffered { get; private set; }
    public Vector3 LatestPosition { get; private set; }
    public AnimalAnimationState Shown { get; private set; }

    /// <summary>Prefix of <c>StateMachine.Enter</c>: false (skip) for an animal shown from the host's packets.</summary>
    public static bool IsHeld(StateMachine machine) => machine != null && s_Held.Contains(machine);

    public static AnimalPuppet For(AnimalHub hub)
    {
        AnimalPuppet puppet = hub.GetComponent<AnimalPuppet>();
        if (puppet == null)
        {
            puppet = hub.gameObject.AddComponent<AnimalPuppet>();
        }

        puppet.Setup(hub);
        return puppet;
    }

    private void Setup(AnimalHub hub)
    {
        if (m_Hub == hub)
        {
            return;
        }

        m_Hub = hub;
        m_Movement = hub.Movement;
        m_Agent = m_Movement != null ? m_Movement.NavMeshAgent : hub.GetComponent<NavMeshAgent>();
        m_StateMachine = hub.StateMachine;
    }

    /// <summary>Starts showing the host's animal: its own AI stops (state machine left, movement cancelled, agent off).</summary>
    public void Activate()
    {
        if (Active)
        {
            return;
        }

        Active = true;
        Clear();
        if (m_StateMachine != null)
        {
            s_Held.Add(m_StateMachine);
            try
            {
                m_StateMachine.Exit();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Background] {name}: leaving its state machine threw: {e.Message}");
            }

            m_StateMachine.enabled = false;
        }

        try
        {
            m_Movement?.CancelActiveMovementRequest();
        }
        catch (Exception)
        {
            // no request, or the agent is already off
        }

        HoldAgentOff();
        KeepWaterLayers();
    }

    /// <summary>The animal went back to the pool (or this game runs its own again): nothing is shown or held.</summary>
    public void Release()
    {
        if (m_StateMachine != null)
        {
            s_Held.Remove(m_StateMachine);
        }

        if (!Active)
        {
            return;
        }

        Active = false;
        Clear();
    }

    private void Clear()
    {
        m_Snapshots.Clear();
        m_OffsetSamples.Clear();
        m_HasOffset = false;
        m_WarpCount = -1;
        m_LastRenderAt = 0;
        m_Speed = 0f;
        m_SpeedVelocity = 0f;
        m_Direction = 0f;
        m_DirectionVelocity = 0f;
        m_Blend = 0;
        m_Startles = -1;
    }

    private void HoldAgentOff()
    {
        if (m_Agent != null && m_Agent.enabled)
        {
            m_Agent.enabled = false;
        }
    }

    // A duck of the water sets its water layers as its idle state starts, which never runs here
    private void KeepWaterLayers()
    {
        AnimalAnimator animator = m_Hub != null ? m_Hub.AnimalAnimator : null;
        if (animator == null || animator.Animator == null)
        {
            return;
        }

        foreach (AnimalWaterSurfaceIdleState water in m_Hub.GetComponentsInChildren<AnimalWaterSurfaceIdleState>(true))
        {
            try
            {
                if (!string.IsNullOrEmpty(water.m_WaterAdditiveLayerName))
                {
                    animator.SetLayerWeight(water.m_WaterAdditiveLayerName, 1f);
                }

                if (!string.IsNullOrEmpty(water.m_WaterOverrideLayerName))
                {
                    animator.SetLayerWeight(water.m_WaterOverrideLayerName, 1f);
                }
            }
            catch (Exception)
            {
                // a layer this animator lacks
            }
        }
    }

    /// <summary>Takes the animal from one of the host's packets.</summary>
    public void Receive(double time, BackgroundEntry entry)
    {
        if (!Active)
        {
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        Snapshot snapshot = new Snapshot { Time = time, Position = entry.Position, Yaw = entry.Yaw, Velocity = entry.Velocity, Animation = entry.Animal };
        if (entry.WarpCount != m_WarpCount)
        {
            if (m_WarpCount >= 0)
            {
                Warps++;
            }

            m_WarpCount = entry.WarpCount;
            m_Snapshots.Clear();
            m_OffsetSamples.Clear();
            m_HasOffset = false;
            m_Snapshots.Add(snapshot);
            AddOffsetSample(now, now - time);
            Accept(now, snapshot);
            Place(snapshot.Position, snapshot.Yaw);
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
            RealtimeService.BackgroundService.AddPuppetTicks(System.Diagnostics.Stopwatch.GetTimestamp() - started);
        }
    }

    private void Playback()
    {
        HoldAgentOff();
        if (m_StateMachine != null && m_StateMachine.IsActive)
        {
            m_StateMachine.Exit(); // the game's greeting cool-down may have entered it again
        }

        if (m_Snapshots.Count == 0)
        {
            Animate(Shown, Vector3.zero);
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

        double shown = now - m_Offset - NpcPuppet.InterpolationDelay;
        while (m_Snapshots.Count >= 2 && m_Snapshots[1].Time <= shown)
        {
            m_Snapshots.RemoveAt(0);
        }

        Snapshot first = m_Snapshots[0];
        Snapshot newest = m_Snapshots[m_Snapshots.Count - 1];
        Buffered = newest.Time - shown;

        if (shown <= first.Time)
        {
            Place(first.Position, first.Yaw);
            Animate(first.Animation, first.Velocity);
        }
        else if (m_Snapshots.Count >= 2)
        {
            Snapshot next = m_Snapshots[1];
            float t = (float)((shown - first.Time) / (next.Time - first.Time));
            Place(Vector3.Lerp(first.Position, next.Position, t), Mathf.LerpAngle(first.Yaw, next.Yaw, t));
            Animate(first.Animation, Vector3.Lerp(first.Velocity, next.Velocity, t));
        }
        else
        {
            double ahead = shown - newest.Time;
            Place(newest.Position + newest.Velocity * (float)Math.Min(ahead, NpcPuppet.MaxExtrapolation), newest.Yaw);
            Animate(newest.Animation, ahead < NpcPuppet.MaxExtrapolation ? newest.Velocity : Vector3.zero);
        }
    }

    private void Place(Vector3 position, float yaw)
    {
        transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
    }

    private void Animate(AnimalAnimationState state, Vector3 velocity)
    {
        Shown = state;
        Animator animator = m_Hub.Animator;
        if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
        {
            return;
        }

        if (m_Parameters == null)
        {
            m_Parameters = new HashSet<int>();
            foreach (AnimatorControllerParameter parameter in animator.parameters)
            {
                m_Parameters.Add(parameter.nameHash);
            }
        }

        // What AnimalMovement.UpdateSpeed sets while its agent moves the animal (the slopes are left as they are)
        Vector3 flat = new Vector3(velocity.x, 0f, velocity.z);
        float targetSpeed = flat.magnitude;
        float targetDirection = targetSpeed > 0.1f ? Vector3.SignedAngle(transform.forward, flat.normalized, Vector3.up) : 0f;
        m_Speed = Mathf.SmoothDamp(m_Speed, targetSpeed, ref m_SpeedVelocity, SpeedSmoothing);
        m_Direction = Mathf.SmoothDamp(m_Direction, targetDirection, ref m_DirectionVelocity, 0.1f);
        if (m_Parameters.Contains(s_GroundVelocity))
        {
            animator.SetFloat(s_GroundVelocity, m_Speed);
        }

        if (m_Parameters.Contains(s_VelocityDirection))
        {
            animator.SetFloat(s_VelocityDirection, m_Direction);
        }

        AnimalAnimator animalAnimator = m_Hub.AnimalAnimator;
        if (state.Blend != m_Blend && animalAnimator != null)
        {
            m_Blend = state.Blend;
            try
            {
                animalAnimator.ResetBlendState();
                string blend = BlendName(animalAnimator, state.Blend);
                if (blend != null)
                {
                    animalAnimator.SetBlendStateActive(blend);
                    BlendsStarted++;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Background] {name}: could not play the host's blend substate: {e.Message}");
            }
        }

        if (state.Startles != m_Startles)
        {
            bool first = m_Startles < 0;
            m_Startles = state.Startles;
            if (!first && m_Parameters.Contains(s_Startle))
            {
                animator.SetTrigger(s_Startle);
                StartlesPlayed++;
            }
        }
    }

    private string BlendName(AnimalAnimator animator, uint hash)
    {
        if (hash == 0)
        {
            return null;
        }

        if (m_BlendNames.TryGetValue(hash, out string name))
        {
            return name;
        }

        if (animator.m_BlendSubstates == null)
        {
            return null;
        }

        foreach (AnimalAnimator.BlendSubstate substate in animator.m_BlendSubstates)
        {
            string variable = substate?.BlendVaraible;
            if (!string.IsNullOrEmpty(variable))
            {
                m_BlendNames[NpcProps.Hash(variable)] = variable;
            }
        }

        return m_BlendNames.TryGetValue(hash, out name) ? name : null;
    }

    private void OnDisable()
    {
        if (Active)
        {
            Clear();
        }
    }

    private void OnDestroy()
    {
        if (m_StateMachine != null)
        {
            s_Held.Remove(m_StateMachine);
        }
    }
}
