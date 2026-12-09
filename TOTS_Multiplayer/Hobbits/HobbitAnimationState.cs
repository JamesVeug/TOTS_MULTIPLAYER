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
/// <item>While cooking (A-06): the animator parameters the game's cooking sets on the hobbit (<c>CookingState</c>,
/// <c>Cooking_AssemblyType</c>, the station triggers...): each integer and bool's value, and a count per trigger
/// (<see cref="AnimatorParameterLog"/>), so the cook's poses under the generic animation "Cooking Action" follow.</item>
/// <item>While fishing (A-07): the triggers, bools and floats the fishing controller sets on the hobbit's animator and the
/// rod's, and its last cross-fade between "Fishing Action" states, in the same list.</item>
/// <item>The emote playing (A-15: <c>CharacterAnimator.m_Emote</c>, from the emote wheel, a dialogue, a gift or a reward), by
/// <see cref="EmoteHash"/> of its <see cref="EmoteItemType"/>, with a number that changes when a new one starts.</item>
/// </list>
/// Not sent: bark emotes (the player's barker is off on a remote hobbit, BUG-58), fidgets (each game picks its own),
/// where the head looks, the barrow lean.
/// <code>
/// [version: byte = 1][flags: byte][move mode: byte][desired velocity x, z: 2 x short, cm/s]
/// [hold animation: int][use animation: int][tool item type: uint, FNV-1a of its SerialisedID, 0 = none]
/// [tool blend parameter: int][tool blend: byte, 0..255]
/// flags &amp; Generic: [number: byte][logical state: int][start state: int][layer: byte][blend: ushort, ms]
/// flags &amp; Parameters: [count: byte]([kind: byte, 0 int, 1 bool, 2 trigger, 3 float (thousandths), 4 cross-fade ((count &lt;&lt; 8) |
/// hundredths of a second), + 0x80 for the rod's animator][name hash: int][value or trigger count: int])...
/// flags &amp; Emote: [number: byte][emote: uint, FNV-1a of the emote item type's name]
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
        Parameters = 8,
        Emote = 16,
        EmoteCanMove = 32,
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

    /// <summary>The cooking (A-06) or fishing (A-07) animator values, or null.</summary>
    public AnimatorParameterLog.Entry[] Parameters;

    public bool HasParameters => Parameters != null && Parameters.Length > 0;

    /// <summary>0: no emote. Otherwise changes each time a new one starts on the owner's hobbit (A-15).</summary>
    public byte EmoteNumber;

    /// <summary>The emote playing: <see cref="EmoteHash"/> of its item type.</summary>
    public uint Emote;

    /// <summary>The emote stops when the hobbit moves (the emote wheel's do; a dialogue's and a gift's do not).</summary>
    public bool EmoteCanMove;

    public bool HasEmote => EmoteNumber != 0 && Emote != 0;

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream(40);
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            Flags flags = (HasGeneric ? Flags.Generic : 0) | (HasGeneric && GenericCanMove ? Flags.GenericCanMove : 0) | (Pouring ? Flags.Pouring : 0) |
                          (HasParameters ? Flags.Parameters : 0) | (HasEmote ? Flags.Emote : 0) | (HasEmote && EmoteCanMove ? Flags.EmoteCanMove : 0);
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

            if (HasParameters)
            {
                int count = Math.Min(Parameters.Length, byte.MaxValue);
                writer.Write((byte)count);
                for (int i = 0; i < count; i++)
                {
                    writer.Write((byte)Parameters[i].Kind);
                    writer.Write(Parameters[i].Hash);
                    writer.Write(Parameters[i].Value);
                }
            }

            if (HasEmote)
            {
                writer.Write(EmoteNumber);
                writer.Write(Emote);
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

            if ((flags & Flags.Parameters) != 0)
            {
                int count = reader.ReadByte();
                state.Parameters = new AnimatorParameterLog.Entry[count];
                for (int i = 0; i < count; i++)
                {
                    state.Parameters[i] = new AnimatorParameterLog.Entry((AnimatorParameterLog.Kind)reader.ReadByte(), reader.ReadInt32(), reader.ReadInt32());
                }
            }

            if ((flags & Flags.Emote) != 0)
            {
                state.EmoteNumber = reader.ReadByte();
                state.Emote = reader.ReadUInt32();
                state.EmoteCanMove = (flags & Flags.EmoteCanMove) != 0;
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
               EmoteNumber == other.EmoteNumber && Emote == other.Emote &&
               AnimatorParameterLog.Same(Parameters, other.Parameters) &&
               // what the packet keeps of them: centimetres a second, 1/255
               CentimetresPerSecond(DesiredVelocity.x) == CentimetresPerSecond(other.DesiredVelocity.x) &&
               CentimetresPerSecond(DesiredVelocity.y) == CentimetresPerSecond(other.DesiredVelocity.y) &&
               Mathf.RoundToInt(Mathf.Clamp01(ToolBlend) * 255f) == Mathf.RoundToInt(Mathf.Clamp01(other.ToolBlend) * 255f);
    }

    public override bool Equals(object obj) => obj is HobbitAnimationState other && Equals(other);

    public override int GetHashCode() => HoldAnim ^ (UseAnim << 3) ^ (int)Tool ^ GenericNumber;

    public override string ToString()
    {
        return $"{MoveMode}, hold {HoldAnim}, use {UseAnim}, tool {Tool:x8}" + (HasGeneric ? $", generic #{GenericNumber} {GenericStartState} on layer {GenericLayer}" : "") +
               (HasEmote ? $", emote #{EmoteNumber} {Emote:x8}" : "");
    }

    // ---- emotes by item type (A-15) ----

    private static readonly Dictionary<uint, EmoteItemType> s_Emotes = new Dictionary<uint, EmoteItemType>();
    private static readonly HashSet<uint> s_UnknownEmotes = new HashSet<uint>();

    /// <summary>A number for an emote that is the same in every game: FNV-1a of its item type's (asset's) name. 0 for none.</summary>
    public static uint EmoteHash(EmoteItemType emote)
    {
        string name = emote != null ? emote.name : null;
        if (string.IsNullOrEmpty(name))
        {
            return 0;
        }

        uint hash = 2166136261;
        foreach (char c in name)
        {
            hash = (hash ^ c) * 16777619;
        }

        return hash == 0 ? 1u : hash;
    }

    /// <summary>
    /// The emote with this hash: one the animator can play (its config's emotes, <c>CharacterAnimator.m_Emotes</c>), else one
    /// of the emote wheel's (<see cref="EmoteManager.AllEmotes"/>). Null if this game has none.
    /// </summary>
    public static EmoteItemType FindEmote(uint hash, CharacterAnimator animator)
    {
        if (hash == 0)
        {
            return null;
        }

        if (s_Emotes.TryGetValue(hash, out EmoteItemType found) && found != null)
        {
            return found;
        }

        if (animator != null && animator.m_Emotes != null)
        {
            foreach (EmoteItemType emote in animator.m_Emotes)
            {
                AddEmote(emote);
            }
        }

        if (Singleton<EmoteManager>.Exists && Singleton<EmoteManager>.Instance.AllEmotes != null)
        {
            foreach (EmoteItemType emote in Singleton<EmoteManager>.Instance.AllEmotes)
            {
                AddEmote(emote);
            }
        }

        if (s_Emotes.TryGetValue(hash, out found) && found != null)
        {
            return found;
        }

        if (s_UnknownEmotes.Add(hash))
        {
            Debug.LogWarning($"Remote hobbits: no emote has the hash {hash:x8}; it is not shown");
        }

        return null;
    }

    private static void AddEmote(EmoteItemType emote)
    {
        uint each = EmoteHash(emote);
        if (each != 0)
        {
            s_Emotes[each] = emote;
        }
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
    private CharacterAnimator.EmoteAnimationHandle m_LastEmote;
    private byte m_EmoteNumber;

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

        // The emote (A-15): the handle the emote wheel, a dialogue, a gift or a reward started; it ends by itself, or as the hobbit moves
        CharacterAnimator.EmoteAnimationHandle emote = animator.m_Emote;
        if (emote != m_LastEmote)
        {
            m_LastEmote = emote;
            if (emote != null)
            {
                m_EmoteNumber = (byte)(m_EmoteNumber % 255 + 1); // 1..255, never 0
            }
        }

        if (emote != null && emote.EmoteItem != null)
        {
            state.EmoteNumber = m_EmoteNumber;
            state.Emote = HobbitAnimationState.EmoteHash(emote.EmoteItem);
            state.EmoteCanMove = emote.CanMove;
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

        state.Parameters = AnimatorParameterLog.Current();
        return state;
    }
}

/// <summary>
/// The animator parameters the game's cooking sets on the local hobbit (A-06), for the animation block (G-07): the game
/// drives the cook's poses under its generic animation "Cooking Action" with integers, bools and triggers
/// (<c>CookingManager.SetAnimationCookingState</c>, <c>CharacterAnimationParameterDriver</c>, the seasoning grid), which
/// a remote hobbit's animator would never get otherwise. Recorded by postfixes on <c>CharacterAnimator.SetInteger</c>,
/// <c>SetBool</c> and <c>SetTrigger</c> (<c>CharacterAnimator_Patches</c>) for the local hobbit while the game state
/// "Cooking" is on, and forgotten a few seconds after it ends.
/// </summary>
public static class AnimatorParameterLog
{
    /// <summary>
    /// What an entry is. Fishing (A-07) adds floats and cross-fades, and entries for the rod's animator (<see cref="Rod"/> or'ed in).
    /// </summary>
    public enum Kind : byte
    {
        Int = 0,
        Bool = 1,
        Trigger = 2,

        /// <summary>A float, as thousandths.</summary>
        Float = 3,

        /// <summary>The last cross-fade (one entry): the state's hash, and (count &lt;&lt; 8) | the fade's hundredths of a second.</summary>
        CrossFade = 4,

        /// <summary>Or'ed into the kind: the entry is for the tool's (the rod's) own animator, not the hobbit's.</summary>
        Rod = 0x80,
    }

    public static Kind BaseKind(Kind kind) => kind & ~Kind.Rod;

    public static bool IsRod(Kind kind) => (kind & Kind.Rod) != 0;

    public readonly struct Entry : IEquatable<Entry>
    {
        public readonly Kind Kind;
        public readonly int Hash;

        /// <summary>The integer, the bool (0 or 1), or how many times the trigger was set.</summary>
        public readonly int Value;

        public Entry(Kind kind, int hash, int value)
        {
            Kind = kind;
            Hash = hash;
            Value = value;
        }

        public bool Equals(Entry other) => Kind == other.Kind && Hash == other.Hash && Value == other.Value;

        public override bool Equals(object obj) => obj is Entry other && Equals(other);

        public override int GetHashCode() => Hash ^ Value ^ (int)Kind;
    }

    private const int MaxEntries = 40;
    private const float ForgetAfterSeconds = 3f;

    private static readonly List<Entry> s_Entries = new List<Entry>();
    private static Entry[] s_Snapshot;
    private static float s_LastActiveAt = -100f;

    /// <summary>
    /// True while the local hobbit's parameters are recorded: the game state "Cooking" is on, or the rod is out of its idle
    /// (casting, waiting, reeling, a catch: A-07).
    /// </summary>
    public static bool Recording
    {
        get
        {
            if ((TotS.Cooking.CookingManager.Exists && TotS.Cooking.CookingManager.Instance.m_CookingGameState is { } state && state.Enabled) || Fishing)
            {
                s_LastActiveAt = Time.realtimeSinceStartup;
                return true;
            }

            return false;
        }
    }

    private static bool Fishing =>
        Singleton<TotS.Fishing.FishingController>.TryGetInstance(out TotS.Fishing.FishingController controller) && controller != null &&
        controller.m_FishingState != TotS.Fishing.FishingController.FishingStates.Inactive && controller.m_FishingState != TotS.Fishing.FishingController.FishingStates.Idle;

    /// <summary>
    /// The fishing controller set a value on the local hobbit's animator or the rod's (A-07, <c>FishingAnimation</c>): recorded
    /// whatever the rod's state (its first trigger is set as it leaves Idle). Triggers count up; the cross-fade is one entry.
    /// </summary>
    public static void RecordFishing(Kind kind, int hash, int value, bool rod)
    {
        s_LastActiveAt = Time.realtimeSinceStartup;
        Kind full = rod ? kind | Kind.Rod : kind;
        int index = kind == Kind.CrossFade ? s_Entries.FindIndex(e => e.Kind == full) : s_Entries.FindIndex(e => e.Hash == hash && e.Kind == full);
        if (kind == Kind.Trigger)
        {
            value = index >= 0 ? s_Entries[index].Value + 1 : 1;
        }
        else if (kind == Kind.CrossFade)
        {
            int count = index >= 0 ? (s_Entries[index].Value >> 8) + 1 : 1;
            value = ((count & 0xFFFFFF) << 8) | (value & 0xFF);
        }

        if (index >= 0)
        {
            if (s_Entries[index].Value == value && s_Entries[index].Hash == hash)
            {
                return;
            }

            s_Entries[index] = new Entry(full, hash, value);
        }
        else if (s_Entries.Count < MaxEntries)
        {
            s_Entries.Add(new Entry(full, hash, value));
        }

        s_Snapshot = null;
    }

    /// <summary>A postfix saw the local hobbit's animator get a parameter.</summary>
    public static void Record(CharacterAnimator animator, Kind kind, int hash, int value)
    {
        if (animator == null || Player.Instance == null || animator != Player.Instance.Animator || !Recording)
        {
            return;
        }

        int index = s_Entries.FindIndex(e => e.Hash == hash && e.Kind == kind);
        if (kind == Kind.Trigger)
        {
            value = index >= 0 ? s_Entries[index].Value + 1 : 1;
        }

        if (index >= 0)
        {
            if (s_Entries[index].Value == value)
            {
                return;
            }

            s_Entries[index] = new Entry(kind, hash, value);
        }
        else if (s_Entries.Count < MaxEntries)
        {
            s_Entries.Add(new Entry(kind, hash, value));
        }

        s_Snapshot = null;
    }

    /// <summary>What to send now, or null (nothing recorded, or cooking ended a while ago).</summary>
    public static Entry[] Current()
    {
        if (s_Entries.Count == 0)
        {
            return null;
        }

        if (!Recording && Time.realtimeSinceStartup - s_LastActiveAt > ForgetAfterSeconds)
        {
            s_Entries.Clear();
            s_Snapshot = null;
            return null;
        }

        return s_Snapshot ??= s_Entries.ToArray();
    }

    public static bool Same(Entry[] a, Entry[] b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        int lengthA = a?.Length ?? 0;
        int lengthB = b?.Length ?? 0;
        if (lengthA != lengthB)
        {
            return false;
        }

        for (int i = 0; i < lengthA; i++)
        {
            if (!a[i].Equals(b[i]))
            {
                return false;
            }
        }

        return true;
    }
}
