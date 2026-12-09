using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TotS;
using TotS.Animations;
using TotS.Character.NPCCharacter;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// What a villager's animation depends on, as its driver sends it (backlog A-02, <see cref="NpcStatePacket"/>). Like a hobbit's
/// (G-07, <see cref="HobbitAnimationState"/>) these are the inputs of the game's own <see cref="CharacterAnimator"/>, not its
/// output: a puppet's animator runs as the driver's does (<see cref="NpcPuppet"/>), fed with these.
/// <list type="bullet">
/// <item>The first generic animation playing (<c>CharacterAnimator.m_GenericAnimations</c>: an operatable's start and end
/// animations, <c>PlayAnimationActivity</c>, the greeting), with a number that changes when a new one starts, and the prefabs of
/// its props (<c>AnimationProp</c>: a broom, a mug), by a hash of their names.</item>
/// <item>The art's offset from the villager's root (<c>NPCMovement.ApplyOffsetToCharacterArt</c>: sitting on a bench).</item>
/// </list>
/// Not sent: emotes (a dialogue's gestures, a bark's), fidgets (each game picks its own), where the head looks.
/// </summary>
public struct NpcAnimationState : IEquatable<NpcAnimationState>
{
    /// <summary>0: no generic animation. Otherwise changes each time a new one starts on the driver's villager.</summary>
    public byte GenericNumber;
    public int GenericLogicalState;
    public int GenericStartState;
    public int GenericLayer;
    public float GenericBlend;
    public bool GenericCanMove;

    /// <summary>The generic animation's props: <see cref="NpcProps.Hash"/> of each prefab's name.</summary>
    public uint[] Props;

    public bool HasArtOffset;
    public Vector3 ArtPosition;
    public Vector3 ArtEuler;

    public bool HasGeneric => GenericNumber != 0;

    public bool Equals(NpcAnimationState other)
    {
        return GenericNumber == other.GenericNumber && GenericLogicalState == other.GenericLogicalState &&
               GenericStartState == other.GenericStartState && GenericLayer == other.GenericLayer &&
               Mathf.Approximately(GenericBlend, other.GenericBlend) && GenericCanMove == other.GenericCanMove &&
               (Props ?? Array.Empty<uint>()).SequenceEqual(other.Props ?? Array.Empty<uint>()) &&
               HasArtOffset == other.HasArtOffset &&
               (!HasArtOffset || ((ArtPosition - other.ArtPosition).sqrMagnitude < 1e-6f && (ArtEuler - other.ArtEuler).sqrMagnitude < 0.01f));
    }

    public override bool Equals(object obj) => obj is NpcAnimationState other && Equals(other);

    public override int GetHashCode() => GenericNumber ^ GenericStartState;

    public override string ToString()
    {
        StringBuilder text = new StringBuilder();
        if (HasGeneric)
        {
            text.Append($"generic #{GenericNumber} {GenericStartState} on layer {GenericLayer}");
            if (Props != null && Props.Length > 0)
            {
                text.Append($" with {Props.Length} prop(s)");
            }
        }

        if (HasArtOffset)
        {
            text.Append(text.Length > 0 ? ", " : "").Append($"art offset {ArtPosition}");
        }

        return text.Length > 0 ? text.ToString() : "locomotion";
    }
}

/// <summary>One villager in an <see cref="NpcStatePacket"/>: where its driver has it at the packet's moment.</summary>
public struct NpcEntry
{
    /// <summary><see cref="NpcSync.KeyOf"/> its <c>NPCConfig.ID</c>.</summary>
    public uint Key;

    /// <summary>The villager is out of the pool (instantiated) on the driver's game. When false nothing else but the version is set.</summary>
    public bool Out;

    /// <summary>The driver's active <c>NPCVersion</c> index (its story's: A-01).</summary>
    public byte Version;

    /// <summary>Goes up by one every time the villager jumps instead of walking (a warp, a spawn).</summary>
    public byte WarpCount;

    public Vector3 Position;
    public float Yaw;
    public Vector3 Velocity;
    public NpcAnimationState Animation;

    /// <summary>The shop the villager keeps on the driver's game (<see cref="NpcShops.KeyOf"/>; 0: none, BUG-72).</summary>
    public uint Shop;
}

/// <summary>
/// The payload of <c>NpcStateNetworkEvent</c> (backlog A-02): several villagers at one moment of the driver's clock.
/// <code>
/// [layout: byte = 2][driver's clock: double, seconds][count: byte]
/// per villager: [key: uint][flags: byte][version: byte][warp count: byte]
///   flags &amp; Out: [position: 3 x float][yaw: ushort, 1/65536 turn][velocity: 3 x short, cm/s]
///     flags &amp; Generic: [number: byte][logical state: int][start state: int][layer: byte][blend: ushort, ms][props: byte]([prop: uint])...
///     flags &amp; ArtOffset: [art position: 3 x short, mm][art rotation: 3 x short, hundredths of a degree]
///     flags &amp; Shop: [the shop it keeps: uint, <see cref="NpcShops.KeyOf"/>] (layout 2, BUG-72)
/// </code>
/// About 30 bytes for a walking villager, 45 with a generic animation.
/// </summary>
public static class NpcStatePacket
{
    public const byte Layout = 2;

    /// <summary>Packets are kept under this many bytes (Photon's unreliable datagram); more villagers go in another packet.</summary>
    public const int MaxBytes = 1000;

    [Flags]
    private enum Flags : byte
    {
        Out = 1,
        Generic = 2,
        GenericCanMove = 4,
        ArtOffset = 8,
        Shop = 16,
    }

    public static void WriteHeader(BinaryWriter writer, double time, int count)
    {
        writer.Write(Layout);
        writer.Write(time);
        writer.Write((byte)count);
    }

    public static void WriteEntry(BinaryWriter writer, NpcEntry entry)
    {
        NpcAnimationState animation = entry.Animation;
        Flags flags = 0;
        if (entry.Out)
        {
            flags |= Flags.Out;
            if (animation.HasGeneric)
            {
                flags |= Flags.Generic;
                if (animation.GenericCanMove)
                {
                    flags |= Flags.GenericCanMove;
                }
            }

            if (animation.HasArtOffset)
            {
                flags |= Flags.ArtOffset;
            }

            if (entry.Shop != 0)
            {
                flags |= Flags.Shop;
            }
        }

        writer.Write(entry.Key);
        writer.Write((byte)flags);
        writer.Write(entry.Version);
        writer.Write(entry.WarpCount);
        if (!entry.Out)
        {
            return;
        }

        writer.Write(entry.Position.x);
        writer.Write(entry.Position.y);
        writer.Write(entry.Position.z);
        writer.Write((ushort)Mathf.RoundToInt(Mathf.Repeat(entry.Yaw, 360f) / 360f * 65536f));
        writer.Write(ToShort(entry.Velocity.x * 100f));
        writer.Write(ToShort(entry.Velocity.y * 100f));
        writer.Write(ToShort(entry.Velocity.z * 100f));
        if ((flags & Flags.Generic) != 0)
        {
            writer.Write(animation.GenericNumber);
            writer.Write(animation.GenericLogicalState);
            writer.Write(animation.GenericStartState);
            writer.Write((byte)Mathf.Clamp(animation.GenericLayer, 0, 255));
            writer.Write((ushort)Mathf.Clamp(Mathf.RoundToInt(animation.GenericBlend * 1000f), 0, ushort.MaxValue));
            uint[] props = animation.Props ?? Array.Empty<uint>();
            int count = Math.Min(props.Length, 8);
            writer.Write((byte)count);
            for (int i = 0; i < count; i++)
            {
                writer.Write(props[i]);
            }
        }

        if ((flags & Flags.ArtOffset) != 0)
        {
            writer.Write(ToShort(animation.ArtPosition.x * 1000f));
            writer.Write(ToShort(animation.ArtPosition.y * 1000f));
            writer.Write(ToShort(animation.ArtPosition.z * 1000f));
            writer.Write(ToShort(Mathf.DeltaAngle(0f, animation.ArtEuler.x) * 100f));
            writer.Write(ToShort(Mathf.DeltaAngle(0f, animation.ArtEuler.y) * 100f));
            writer.Write(ToShort(Mathf.DeltaAngle(0f, animation.ArtEuler.z) * 100f));
        }

        if ((flags & Flags.Shop) != 0)
        {
            writer.Write(entry.Shop);
        }
    }

    public static bool TryRead(byte[] data, out double time, out List<NpcEntry> entries, out string error)
    {
        time = 0;
        entries = new List<NpcEntry>();
        error = null;
        try
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(data));
            byte layout = reader.ReadByte();
            if (layout != Layout)
            {
                error = $"layout {layout} (this game reads {Layout})";
                return false;
            }

            time = reader.ReadDouble();
            int count = reader.ReadByte();
            for (int i = 0; i < count; i++)
            {
                NpcEntry entry = new NpcEntry { Key = reader.ReadUInt32() };
                Flags flags = (Flags)reader.ReadByte();
                entry.Version = reader.ReadByte();
                entry.WarpCount = reader.ReadByte();
                entry.Out = (flags & Flags.Out) != 0;
                if (entry.Out)
                {
                    entry.Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
                    entry.Yaw = reader.ReadUInt16() / 65536f * 360f;
                    entry.Velocity = new Vector3(reader.ReadInt16() / 100f, reader.ReadInt16() / 100f, reader.ReadInt16() / 100f);
                    NpcAnimationState animation = default;
                    if ((flags & Flags.Generic) != 0)
                    {
                        animation.GenericNumber = reader.ReadByte();
                        animation.GenericLogicalState = reader.ReadInt32();
                        animation.GenericStartState = reader.ReadInt32();
                        animation.GenericLayer = reader.ReadByte();
                        animation.GenericBlend = reader.ReadUInt16() / 1000f;
                        animation.GenericCanMove = (flags & Flags.GenericCanMove) != 0;
                        int props = reader.ReadByte();
                        animation.Props = new uint[props];
                        for (int p = 0; p < props; p++)
                        {
                            animation.Props[p] = reader.ReadUInt32();
                        }
                    }

                    if ((flags & Flags.ArtOffset) != 0)
                    {
                        animation.HasArtOffset = true;
                        animation.ArtPosition = new Vector3(reader.ReadInt16() / 1000f, reader.ReadInt16() / 1000f, reader.ReadInt16() / 1000f);
                        animation.ArtEuler = new Vector3(reader.ReadInt16() / 100f, reader.ReadInt16() / 100f, reader.ReadInt16() / 100f);
                    }

                    entry.Animation = animation;
                    if ((flags & Flags.Shop) != 0)
                    {
                        entry.Shop = reader.ReadUInt32();
                    }
                }

                entries.Add(entry);
            }

            return true;
        }
        catch (Exception e)
        {
            error = e.GetType().Name + ": " + e.Message;
            return false;
        }
    }

    private static short ToShort(float value) => (short)Mathf.Clamp(Mathf.RoundToInt(value), short.MinValue, short.MaxValue);
}

/// <summary>Reads a villager's animation inputs on its driver's game (A-02), keeping the generic animation's number.</summary>
public sealed class NpcAnimationRecorder
{
    private CharacterAnimator.GenericAnimationHandle m_LastGeneric;
    private byte m_GenericNumber;

    public NpcAnimationState Capture(NPCHub hub)
    {
        NpcAnimationState state = default;
        CharacterAnimator animator = hub != null ? hub.Animator : null;
        if (animator != null)
        {
            CharacterAnimator.GenericAnimationHandle generic = animator.m_GenericAnimations.Count > 0 ? animator.m_GenericAnimations[0] : null;
            if (generic != m_LastGeneric)
            {
                m_LastGeneric = generic;
                if (generic != null)
                {
                    m_GenericNumber = (byte)(m_GenericNumber % 255 + 1); // 1..255, never 0
                }
            }

            if (generic != null)
            {
                state.GenericNumber = m_GenericNumber;
                state.GenericLogicalState = generic.m_LogicalState != null ? generic.m_LogicalState.m_Id : 0;
                state.GenericStartState = generic.StartStateID;
                state.GenericLayer = generic.LayerIndex;
                state.GenericBlend = generic.BlendDuration;
                state.GenericCanMove = generic.CanMove;
                Dictionary<GameObject, GameObject> props = generic.m_AnimationProps;
                if (props != null && props.Count > 0)
                {
                    state.Props = props.Keys.Where(p => p != null).Select(p => NpcProps.Hash(p.name)).ToArray();
                }
            }
        }

        NPCMovement movement = hub != null ? hub.NPCMovement : null;
        Transform art = movement != null ? movement.m_ArtTransform : null;
        if (art != null && (art.localPosition.sqrMagnitude > 1e-6f || Quaternion.Angle(art.localRotation, Quaternion.identity) > 0.1f))
        {
            state.HasArtOffset = true;
            state.ArtPosition = art.localPosition;
            state.ArtEuler = art.localRotation.eulerAngles;
        }

        return state;
    }

    /// <summary>The villager went back to the pool: its next generic animation is a new one.</summary>
    public void Reset()
    {
        m_LastGeneric = null;
    }
}

/// <summary>
/// The prefabs of the props a generic animation holds (<c>AnimationProp</c>, A-02), by a hash of their names: a puppet asks the
/// game to play the driver's generic animation with the same props, so it holds the same broom. A prop prefab is in memory when
/// something loaded refers to it (the operatable's scene); one not found is left out.
/// </summary>
public static class NpcProps
{
    private static readonly Dictionary<uint, GameObject> s_Prefabs = new Dictionary<uint, GameObject>();
    private static float s_LastScan = -100f;

    public static int Missing { get; private set; }

    public static uint Hash(string name)
    {
        uint hash = 2166136261;
        foreach (char c in name ?? "")
        {
            hash ^= c;
            hash *= 16777619;
        }

        return hash;
    }

    public static GameObject[] Resolve(uint[] hashes)
    {
        if (hashes == null || hashes.Length == 0)
        {
            return null;
        }

        List<GameObject> prefabs = new List<GameObject>();
        foreach (uint hash in hashes)
        {
            if (TryGet(hash, out GameObject prefab))
            {
                prefabs.Add(prefab);
            }
            else
            {
                Missing++;
            }
        }

        return prefabs.Count > 0 ? prefabs.ToArray() : null;
    }

    private static bool TryGet(uint hash, out GameObject prefab)
    {
        if (s_Prefabs.TryGetValue(hash, out prefab) && prefab != null)
        {
            return true;
        }

        // Not known yet: look through the props in memory again, at most every few seconds
        if (Time.realtimeSinceStartup - s_LastScan < 5f)
        {
            return false;
        }

        s_LastScan = Time.realtimeSinceStartup;
        foreach (AnimationProp prop in Resources.FindObjectsOfTypeAll<AnimationProp>())
        {
            if (prop == null || prop.gameObject.scene.IsValid())
            {
                continue; // an instance in a scene, not a prefab
            }

            s_Prefabs[Hash(prop.gameObject.name)] = prop.gameObject;
        }

        return s_Prefabs.TryGetValue(hash, out prefab) && prefab != null;
    }
}
