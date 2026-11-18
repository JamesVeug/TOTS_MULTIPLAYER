using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TotS;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// What a hobbit's animation depends on, as its owner sends it in the animation block of every movement packet
/// (backlog G-07, <c>HobbitMoveNetworkEvent.Animation</c>). These are the inputs of the game's own
/// <see cref="CharacterAnimator"/>, not its output: a remote hobbit's animator runs as the owner's does, fed with these
/// (<see cref="RemoteHobbitAnimation"/>), so blends, layers and tool poses come out as the game makes them.
/// <list type="bullet">
/// <item>How it moves: the move mode (walk, strafe, skip) and the speed the player asked for. Its actual speed is the
/// packet's velocity.</item>
/// <item>The hold and use animations (<c>CharacterAnimator.m_HoldAnim</c>, <c>m_UseAnim</c>): a tool held, and the
/// tool's use pose (watering).</item>
/// <item>The tool in hand, by its item type, and the tool's blend between its hold and use poses (the animator float a
/// <see cref="Tool"/> sets, <c>ToolActive</c>); whether a watering can pours.</item>
/// <item>The first generic animation playing (<c>CharacterAnimator.m_GenericAnimations</c>: gathering, a failed use, and
/// the like), with a number that changes when a new one starts.</item>
/// </list>
/// Not sent: emotes, fidgets (each game picks its own), where the head looks, the barrow lean.
/// <code>
/// [version: byte = 1][flags: byte][move mode: byte][desired velocity x, z: 2 x short, cm/s]
/// [hold animation: int][use animation: int][tool item type: uint, FNV-1a of its SerialisedID, 0 = none]
/// [tool blend parameter: int][tool blend: byte, 0..255]
/// flags &amp; Generic: [number: byte][logical state: int][start state: int][layer: byte][blend: ushort, ms]
/// </code>
/// </summary>
public struct HobbitAnimationState : IEquatable<HobbitAnimationState>
{
    public const byte Version = 1;

    [Flags]
    private enum Flags : byte
    {
        Generic = 1,
        GenericCanMove = 2,
        Pouring = 4,
    }

    public CharacterMovement.Move MoveMode;

    /// <summary>The speed the player asked for (input), on the ground plane: x and z.</summary>
    public Vector2 DesiredVelocity;

    public int HoldAnim;
    public int UseAnim;

    /// <summary>The tool in hand: <see cref="ToolTypeHash"/> of its item type, 0 for none.</summary>
    public uint Tool;

    /// <summary>The animator float the tool blends its hold and use poses with (its name hash), and its value.</summary>
    public int ToolBlendParameter;
    public float ToolBlend;

    /// <summary>A watering can in hand is pouring.</summary>
    public bool Pouring;

    /// <summary>0: no generic animation. Otherwise changes each time a new one starts on the owner's hobbit.</summary>
    public byte GenericNumber;
    public int GenericLogicalState;
    public int GenericStartState;
    public int GenericLayer;
    public float GenericBlend;
    public bool GenericCanMove;

    public bool HasGeneric => GenericNumber != 0;

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream(40);
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            Flags flags = (HasGeneric ? Flags.Generic : 0) | (HasGeneric && GenericCanMove ? Flags.GenericCanMove : 0) | (Pouring ? Flags.Pouring : 0);
            writer.Write(Version);
            writer.Write((byte)flags);
            writer.Write((byte)MoveMode);
            writer.Write(CentimetresPerSecond(DesiredVelocity.x));
            writer.Write(CentimetresPerSecond(DesiredVelocity.y));
            writer.Write(HoldAnim);
            writer.Write(UseAnim);
            writer.Write(Tool);
            writer.Write(ToolBlendParameter);
            writer.Write((byte)Mathf.RoundToInt(Mathf.Clamp01(ToolBlend) * 255f));
            if (HasGeneric)
            {
                writer.Write(GenericNumber);
                writer.Write(GenericLogicalState);
                writer.Write(GenericStartState);
                writer.Write((byte)Mathf.Clamp(GenericLayer, 0, 255));
                writer.Write((ushort)Mathf.Clamp(Mathf.RoundToInt(GenericBlend * 1000f), 0, ushort.MaxValue));
            }
        }

        return stream.ToArray();
    }

    /// <summary>Reads an animation block. False (and the default state) for an empty block or one of an unknown version.</summary>
    public static bool TryParse(byte[] block, out HobbitAnimationState state)
    {
        state = default;
        if (block == null || block.Length < 2 || block[0] != Version)
        {
            return false;
        }

        try
        {
            using MemoryStream stream = new MemoryStream(block, false);
            using BinaryReader reader = new BinaryReader(stream);
            reader.ReadByte();
            Flags flags = (Flags)reader.ReadByte();
            state.MoveMode = (CharacterMovement.Move)reader.ReadByte();
            state.DesiredVelocity = new Vector2(reader.ReadInt16() / 100f, reader.ReadInt16() / 100f);
            state.HoldAnim = reader.ReadInt32();
            state.UseAnim = reader.ReadInt32();
            state.Tool = reader.ReadUInt32();
            state.ToolBlendParameter = reader.ReadInt32();
            state.ToolBlend = reader.ReadByte() / 255f;
            state.Pouring = (flags & Flags.Pouring) != 0;
            if ((flags & Flags.Generic) != 0)
            {
                state.GenericNumber = reader.ReadByte();
                state.GenericLogicalState = reader.ReadInt32();
                state.GenericStartState = reader.ReadInt32();
                state.GenericLayer = reader.ReadByte();
                state.GenericBlend = reader.ReadUInt16() / 1000f;
                state.GenericCanMove = (flags & Flags.GenericCanMove) != 0;
            }

            return true;
        }
        catch (EndOfStreamException)
        {
            state = default;
            return false;
        }
    }

    private static short CentimetresPerSecond(float metresPerSecond)
    {
        return (short)Mathf.Clamp(Mathf.RoundToInt(metresPerSecond * 100f), short.MinValue, short.MaxValue);
    }

    public bool Equals(HobbitAnimationState other)
    {
        return MoveMode == other.MoveMode && HoldAnim == other.HoldAnim && UseAnim == other.UseAnim && Tool == other.Tool &&
               ToolBlendParameter == other.ToolBlendParameter && Pouring == other.Pouring && GenericNumber == other.GenericNumber &&
               // what the packet keeps of them: centimetres a second, 1/255
               CentimetresPerSecond(DesiredVelocity.x) == CentimetresPerSecond(other.DesiredVelocity.x) &&
               CentimetresPerSecond(DesiredVelocity.y) == CentimetresPerSecond(other.DesiredVelocity.y) &&
               Mathf.RoundToInt(Mathf.Clamp01(ToolBlend) * 255f) == Mathf.RoundToInt(Mathf.Clamp01(other.ToolBlend) * 255f);
    }

    public override bool Equals(object obj) => obj is HobbitAnimationState other && Equals(other);

    public override int GetHashCode() => HoldAnim ^ (UseAnim << 3) ^ (int)Tool ^ GenericNumber;

    public override string ToString()
    {
        return $"{MoveMode}, hold {HoldAnim}, use {UseAnim}, tool {Tool:x8}" + (HasGeneric ? $", generic #{GenericNumber} {GenericStartState} on layer {GenericLayer}" : "");
    }

    // ---- tools by item type ----

    private static readonly Dictionary<uint, ItemType> s_ToolTypes = new Dictionary<uint, ItemType>();
    private static readonly HashSet<uint> s_UnknownTools = new HashSet<uint>();

    /// <summary>A number for an item type that is the same in every game: FNV-1a of its SerialisedID. 0 for none.</summary>
    public static uint ToolTypeHash(ItemType itemType)
    {
        string id = itemType != null && itemType.SerialisedID != null ? itemType.SerialisedID.ToString() : null;
        if (string.IsNullOrEmpty(id))
        {
            return 0;
        }

        uint hash = 2166136261;
        foreach (char c in id)
        {
            hash = (hash ^ c) * 16777619;
        }

        return hash == 0 ? 1u : hash;
    }

    /// <summary>The tool item type with this hash (the item types with a <see cref="ToolAspect"/>), or null.</summary>
    public static ItemType FindToolType(uint hash)
    {
        if (hash == 0)
        {
            return null;
        }

        if (s_ToolTypes.TryGetValue(hash, out ItemType found) && found != null)
        {
            return found;
        }

        if (s_UnknownTools.Contains(hash) || !Singleton<ItemManager>.Exists)
        {
            return null;
        }

        foreach (ItemType itemType in Singleton<ItemManager>.Instance.FindItemsWithAspect<ToolAspect>())
        {
            uint each = ToolTypeHash(itemType);
            if (each != 0)
            {
                s_ToolTypes[each] = itemType;
            }
        }

        if (s_ToolTypes.TryGetValue(hash, out found) && found != null)
        {
            return found;
        }

        s_UnknownTools.Add(hash);
        Debug.LogWarning($"Remote hobbits: no tool item type has the hash {hash:x8}; the tool is not shown");
        return null;
    }
}

/// <summary>
/// Reads the local hobbit's <see cref="HobbitAnimationState"/> for <c>HobbitMovementService</c> (G-07). Keeps the
/// generic animation last seen, to number each new one.
/// </summary>
public sealed class HobbitAnimationRecorder
{
    private CharacterAnimator.GenericAnimationHandle m_LastGeneric;
    private byte m_GenericNumber;

    public HobbitAnimationState Capture(Player hobbit)
    {
        HobbitAnimationState state = default;
        PlayerMovement movement = hobbit.PlayerHub != null ? hobbit.PlayerHub.PlayerMovement : null;
        if (movement != null)
        {
            state.MoveMode = movement.MoveMode;
            Vector3 desired = movement.DesiredVelocity;
            state.DesiredVelocity = new Vector2(desired.x, desired.z);
        }

        CharacterAnimator animator = hobbit.PlayerHub != null ? hobbit.PlayerHub.Animator : null;
        if (animator == null)
        {
            return state;
        }

        state.HoldAnim = animator.m_HoldAnim;
        state.UseAnim = animator.m_UseAnim;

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
        }

        // The tool in hand: an item in the tool context (PlayerHandManager.EquipTool), held by this hobbit's Holder
        Holder holder = hobbit.PlayerHub.Holder;
        TotS.Input.InputManager.IHoldable holding = holder != null ? holder.Holding : null;
        GameObject held = holding != null && !holding.IsObjectNullOrDestroyed ? holding.GameObject : null;
        Tool tool = held != null ? held.GetComponent<Tool>() : null;
        Item item = tool != null ? holding.Item : null;
        if (item != null && item.CurrentContext == ToolAspect.ContextId)
        {
            state.Tool = HobbitAnimationState.ToolTypeHash(item.ItemType);
            state.ToolBlendParameter = Animator.StringToHash(tool.m_ToolActiveParameterName);
            state.ToolBlend = tool.m_ToolActiveParameterValue;
            state.Pouring = tool is ToolWateringCan can && can.m_Watering;
        }

        return state;
    }
}
