using System;
using System.Collections.Generic;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Moves a remote hobbit from its owner's movement packets (backlog G-05, <c>HobbitMovementService</c>).
/// The packets are played back a little behind (<see cref="InterpolationDelay"/>), so there is nearly always one
/// before and one after the moment shown, and the hobbit is placed between them. Past the newest it carries on at that
/// packet's velocity for at most <see cref="MaxExtrapolation"/>, then waits. A new warp count puts it at the new place
/// at once.
///
/// It sets the hobbit's root transform, which nothing else moves on a remote hobbit: <c>RemotePlayer</c> switches off
/// the hobbit's <c>PlayerMovement</c> and <c>NavMeshAgent</c>, which would otherwise pull it back every frame.
/// </summary>
public sealed class RemoteHobbitMotion : MonoBehaviour
{
    /// <summary>How far behind the owner's clock the hobbit is shown, on top of the network's own delay.</summary>
    public const float InterpolationDelay = 0.15f;

    /// <summary>How long the hobbit carries on past the newest packet before it waits for the next.</summary>
    public const float MaxExtrapolation = 0.2f;

    // The clock offset is the smallest (arrival - owner's clock) over this window: the quickest packet's delay
    private const double OffsetWindowSeconds = 2.0;

    // How fast the offset in use follows the measured one (seconds per second), and beyond what gap it jumps
    private const double OffsetFollowRate = 0.1;
    private const double OffsetJump = 0.5;

    private const int MaxSnapshots = 64;

    private struct Snapshot
    {
        public double Time;
        public Vector3 Position;
        public float Yaw;
        public Vector3 Velocity;
        public HobbitAnimationState Animation;
    }

    private readonly List<Snapshot> m_Snapshots = new List<Snapshot>();
    private readonly Queue<KeyValuePair<double, double>> m_OffsetSamples = new Queue<KeyValuePair<double, double>>(); // (arrival, offset)

    private int m_WarpCount = -1;
    private bool m_HasOffset;
    private double m_Offset;
    private double m_LastRenderAt;
    private RemoteHobbitAnimation m_Animation;

    /// <summary>Movement packets applied.</summary>
    public int Packets { get; private set; }

    /// <summary>Packets that came after a newer one and were dropped.</summary>
    public int Late { get; private set; }

    /// <summary>Warps seen (a new warp count, not counting the first packet).</summary>
    public int Warps { get; private set; }

    /// <summary>The local clock (realtimeSinceStartup) when the last packet arrived, or 0.</summary>
    public double LastPacketAt { get; private set; }

    /// <summary>The local clock when the last warp put the hobbit somewhere new, or 0.</summary>
    public double LastWarpAt { get; private set; }

    /// <summary>
    /// The newest packet's time minus the moment shown, in the owner's clock: how much is buffered. Negative while the
    /// hobbit is carried on past the newest packet.
    /// </summary>
    public double Buffered { get; private set; }

    /// <summary>The hobbit is being carried on past the newest packet, which said it was moving.</summary>
    public bool Extrapolating { get; private set; }

    /// <summary>The newest packet's position, yaw and velocity (what the owner sent last).</summary>
    public Vector3 LatestPosition { get; private set; }

    public float LatestYaw { get; private set; }

    public Vector3 LatestVelocity { get; private set; }

    /// <summary>The newest packet's animation block (<see cref="HobbitAnimationState"/>, G-07). Empty, never null.</summary>
    public byte[] LatestAnimation { get; private set; } = Array.Empty<byte>();

    /// <summary>Takes one movement packet from the hobbit's owner.</summary>
    /// <param name="time">The owner's clock when the hobbit was there.</param>
    public void Receive(double time, Vector3 position, float yaw, Vector3 velocity, byte warpCount, byte[] animation)
    {
        double now = Time.realtimeSinceStartupAsDouble;
        HobbitAnimationState.TryParse(animation, out HobbitAnimationState animationState);
        Snapshot snapshot = new Snapshot { Time = time, Position = position, Yaw = yaw, Velocity = velocity, Animation = animationState };

        if (warpCount != m_WarpCount)
        {
            // The first packet, or the hobbit jumped: start again from here, and put it here now
            if (m_WarpCount >= 0)
            {
                Warps++;
                LastWarpAt = now;
            }

            m_WarpCount = warpCount;
            m_Snapshots.Clear();
            m_OffsetSamples.Clear();
            m_HasOffset = false;
            m_Snapshots.Add(snapshot);
            AddOffsetSample(now, now - time);
            Accept(now, snapshot, animation);
            Place(position, yaw);
            Animate(snapshot.Animation, Vector3.zero);
            return;
        }

        if (m_Snapshots.Count > 0 && time <= m_Snapshots[m_Snapshots.Count - 1].Time)
        {
            Late++; // older than one already here
            return;
        }

        m_Snapshots.Add(snapshot);
        if (m_Snapshots.Count > MaxSnapshots)
        {
            m_Snapshots.RemoveAt(0);
        }

        AddOffsetSample(now, now - time);
        Accept(now, snapshot, animation);
    }

    private void Accept(double now, Snapshot snapshot, byte[] animation)
    {
        Packets++;
        LastPacketAt = now;
        LatestPosition = snapshot.Position;
        LatestYaw = snapshot.Yaw;
        LatestVelocity = snapshot.Velocity;
        LatestAnimation = animation ?? Array.Empty<byte>();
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
        if (m_Snapshots.Count == 0)
        {
            return;
        }

        double now = Time.realtimeSinceStartupAsDouble;
        double elapsed = m_LastRenderAt > 0 ? Math.Max(0, now - m_LastRenderAt) : 0;
        m_LastRenderAt = now;

        // Follow the measured offset slowly, so the playback speeds up or slows down by at most a tenth instead of
        // jumping; a large change (a long stall) is taken at once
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

        // Keep one snapshot at or before the moment shown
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
            // Past the carry-on the hobbit waits where it is: standing, as far as the animator is concerned
            Animate(newest.Animation, ahead < MaxExtrapolation ? newest.Velocity : Vector3.zero);
        }
    }

    private void Place(Vector3 position, float yaw)
    {
        transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
    }

    // The owner's animation state at the moment shown, and the speed the hobbit goes there (G-07)
    private void Animate(HobbitAnimationState state, Vector3 velocity)
    {
        if (m_Animation == null)
        {
            m_Animation = GetComponent<RemoteHobbitAnimation>();
            if (m_Animation == null)
            {
                return;
            }
        }

        m_Animation.Show(state, velocity);
    }
}