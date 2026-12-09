using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Multiplayer;

/// <summary>What an animal's animation depends on beyond its movement, as the host sends it (backlog A-14, <see cref="AnimalPuppet"/>).</summary>
public struct AnimalAnimationState : IEquatable<AnimalAnimationState>
{
    /// <summary>
    /// The blend substate playing (<c>AnimalAnimator.m_ActiveBlendHandle</c>: grazing, looking round, preening), by
    /// <see cref="NpcProps.Hash"/> of its blend variable's name; 0: none.
    /// </summary>
    public uint Blend;

    /// <summary>Goes up by one each time the animal is startled (a chicken taking flight from a hobbit: the animator's <c>Startle</c> trigger).</summary>
    public byte Startles;

    public bool Equals(AnimalAnimationState other) => Blend == other.Blend && Startles == other.Startles;

    public override bool Equals(object obj) => obj is AnimalAnimationState other && Equals(other);

    public override int GetHashCode() => (int)Blend ^ Startles;
}

/// <summary>One background villager or animal in a <see cref="BackgroundStatePacket"/>: where the host has it at the packet's moment.</summary>
public struct BackgroundEntry
{
    /// <summary><see cref="BackgroundSync.KeyOf"/> the pool instance: the same on every game.</summary>
    public uint Key;

    /// <summary>The instance is in use (out of the pool) on the host. When false nothing else but the warp count is set.</summary>
    public bool Out;

    /// <summary>Goes up by one every time the instance jumps instead of walking (a spawn, a relocation, a warp).</summary>
    public byte WarpCount;

    public Vector3 Position;
    public float Yaw;
    public Vector3 Velocity;

    /// <summary>A background villager's animation inputs (the same as a named villager's, A-02).</summary>
    public NpcAnimationState Villager;

    /// <summary>An animal's.</summary>
    public AnimalAnimationState Animal;
}

/// <summary>
/// The payload of <c>BackgroundStateNetworkEvent</c> (backlog A-14): several background villagers and animals at one moment of the
/// host's clock.
/// <code>
/// [layout: byte = 1][host's clock: double, seconds][count: byte]
/// per instance: [key: uint][flags: byte][warp count: byte]
///   flags &amp; Out: [position: 3 x float][yaw: ushort, 1/65536 turn][velocity: 3 x short, cm/s]
///     flags &amp; Generic: [number: byte][logical state: int][start state: int][layer: byte][blend: ushort, ms][props: byte]([prop: uint])...
///     flags &amp; ArtOffset: [art position: 3 x short, mm][art rotation: 3 x short, hundredths of a degree]
///     flags &amp; Animal: [blend substate: uint][startles: byte]
/// </code>
/// About 26 bytes for a walking villager or animal.
/// </summary>
public static class BackgroundStatePacket
{
    public const byte Layout = 1;

    /// <summary>Packets are kept under this many bytes (Photon's unreliable datagram); more instances go in another packet.</summary>
    public const int MaxBytes = 1000;

    [Flags]
    private enum Flags : byte
    {
        Out = 1,
        Generic = 2,
        GenericCanMove = 4,
        ArtOffset = 8,
        Animal = 16,
    }

    public static void WriteHeader(BinaryWriter writer, double time, int count)
    {
        writer.Write(Layout);
        writer.Write(time);
        writer.Write((byte)count);
    }

    public static void WriteEntry(BinaryWriter writer, BackgroundEntry entry, bool isAnimal)
    {
        NpcAnimationState animation = entry.Villager;
        Flags flags = 0;
        if (entry.Out)
        {
            flags |= Flags.Out;
            if (isAnimal)
            {
                flags |= Flags.Animal;
            }
            else
            {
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
            }
        }

        writer.Write(entry.Key);
        writer.Write((byte)flags);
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

        if ((flags & Flags.Animal) != 0)
        {
            writer.Write(entry.Animal.Blend);
            writer.Write(entry.Animal.Startles);
        }
    }

    public static bool TryRead(byte[] data, out double time, out List<BackgroundEntry> entries, out string error)
    {
        time = 0;
        entries = new List<BackgroundEntry>();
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
                BackgroundEntry entry = new BackgroundEntry { Key = reader.ReadUInt32() };
                Flags flags = (Flags)reader.ReadByte();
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

                    entry.Villager = animation;
                    if ((flags & Flags.Animal) != 0)
                    {
                        entry.Animal = new AnimalAnimationState { Blend = reader.ReadUInt32(), Startles = reader.ReadByte() };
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
