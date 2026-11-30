using System;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Character.NPCCharacter;
using UnityEngine;

namespace Multiplayer;

/// <summary>A player starts or ends talking to a villager (backlog A-02, <see cref="NpcTalkHandler"/>), as world action data.</summary>
public sealed class NpcTalkAction
{
    private const byte Format = 2;

    public enum Op : byte
    {
        /// <summary>A player talks to the villager: their game drives it until the dialogue ends.</summary>
        Start = 1,

        /// <summary>The dialogue is over: the host drives the villager again, from where the talker's game left it.</summary>
        End = 2,
    }

    /// <summary>How the player came to the villager (format 2, BUG-72).</summary>
    public enum Route : byte
    {
        /// <summary>Use on the villager (its Talk), or a dialogue the game started by itself.</summary>
        Use = 0,

        /// <summary>A shop counter's service bell (<see cref="NpcBells"/>): the ringing game drives the villager from the ring.</summary>
        Bell = 1,
    }

    public Op Kind;
    public string Npc = "";
    public string NpcName = "";
    public int Actor;
    public string ActorName = "";

    /// <summary>A Start the talker's game made by itself (its story's dialogue, not its player's Use): told, not asked.</summary>
    public bool Told;

    public Route Via;

    /// <summary>End: where the talker's game left the villager, so the host goes on from there.</summary>
    public bool HasFinal;
    public Vector3 FinalPosition;
    public float FinalYaw;

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write((byte)Kind);
            writer.Write(Npc ?? "");
            writer.Write(NpcName ?? "");
            writer.Write(Actor);
            writer.Write(ActorName ?? "");
            writer.Write(Told);
            writer.Write((byte)Via);
            writer.Write(HasFinal);
            if (HasFinal)
            {
                writer.Write(FinalPosition.x);
                writer.Write(FinalPosition.y);
                writer.Write(FinalPosition.z);
                writer.Write(FinalYaw);
            }
        }

        return stream.ToArray();
    }

    public static NpcTalkAction Deserialize(byte[] data)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(data ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"NPC talk format {format} (this game reads {Format})");
        }

        NpcTalkAction action = new NpcTalkAction
        {
            Kind = (Op)reader.ReadByte(),
            Npc = reader.ReadString(),
            NpcName = reader.ReadString(),
            Actor = reader.ReadInt32(),
            ActorName = reader.ReadString(),
            Told = reader.ReadBoolean(),
            Via = (Route)reader.ReadByte(),
            HasFinal = reader.ReadBoolean(),
        };
        if (action.HasFinal)
        {
            action.FinalPosition = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle());
            action.FinalYaw = reader.ReadSingle();
        }

        return action;
    }

    public override string ToString() => Kind == Op.Start
        ? $"{(string.IsNullOrEmpty(ActorName) ? "a player" : ActorName)} {(Via == Route.Bell ? "rings for" : "talks to")} {NpcName}{(Told ? " (told)" : "")}"
        : $"{(string.IsNullOrEmpty(ActorName) ? "a player" : ActorName)} stops talking to {NpcName}";
}

/// <summary>
/// One talker per villager (backlog A-02): a global world action (<see cref="WorldActionKind.NpcTalk"/>) the host decides, as
/// A-06's kitchen.
/// <list type="bullet">
/// <item>A villager another player talks to is refused at once (its Talk prompt disabled, <see cref="NpcSync.RefreshPrompts"/>).</item>
/// <item>The host's own Use runs; its dialogue taking the villager is announced (<see cref="BeginTalk"/>).</item>
/// <item>A client's Use asks the host (<see cref="BeforeTalk"/>) and runs the game's own Use only when granted
/// (<see cref="Grant"/>); a dialogue its game starts by itself is told, not asked.</item>
/// <item>The talker's game drives the villager for the dialogue (<see cref="NpcSync.DrivesHere"/>); at its end it gives the
/// villager back to the host with where it left it (<see cref="EndTalk"/>); the host frees a leaver's.</item>
/// </list>
/// </summary>
public sealed class NpcTalkHandler : IWorldActionHandler, IWorldActionLateGrant
{
    public const string AreaName = "the village";

    private sealed class StartContext
    {
        public NPCDialogue Dialogue;
        public Interactable Sender;
        public Interactable.QuickInteractingArgs Args;
        public string Npc;
    }

    // The game's own Use runs for a granted talk (its prefix lets it through)
    [ThreadStatic] private static bool s_Granting;

    // A client: villagers it told the host it let go of, whose End has not come back yet (since when). A dialogue that starts on
    // one meanwhile (the next of a quest's chain, BUG-72) is told again, as the host clears this player's talk at the End.
    private static readonly System.Collections.Generic.Dictionary<string, float> s_EndsInFlight = new System.Collections.Generic.Dictionary<string, float>();
    private const float EndInFlightSeconds = 10f;

    public WorldActionKind Kind => WorldActionKind.NpcTalk;

    public static int RefusedOwn { get; private set; }
    public static int Requested { get; private set; }
    public static int Granted { get; private set; }
    /// <summary>Answers that came after this game had given up on them, acted on late (BUG-89).</summary>
    public static int GrantedLate { get; private set; }
    public static int Refused { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }
    public static string LastAction { get; private set; } = "";
    public static string LastRefusal { get; private set; } = "";

    private static int LocalActor => WorldActionService.LocalActorNumber;

    private static string LocalName => WorldActionService.PlayersInRoom().FirstOrDefault(p => p.ActorID == LocalActor)?.Name ?? "this player";

    // ------------------------------------------------------------------ the game's side

    /// <summary>
    /// Prefix of the villager's Use (<c>NPCDialogue.QuickInteractEnd</c>, Used) in a shared world. A villager another player talks
    /// to is refused at once; the host's own Use runs; a client asks the host. Returns whether the game's own Use should run.
    /// </summary>
    public static bool BeforeTalk(NPCDialogue dialogue, Interactable sender, Interactable.QuickInteractingArgs args)
    {
        if (s_Granting || dialogue == null || !NpcSync.Shared)
        {
            return true;
        }

        NpcSync.Villager villager = NpcSync.VillagerOf(dialogue.m_Hub);
        if (villager == null)
        {
            return true;
        }

        string npcName = NpcSync.NameOf(villager);
        if (NpcSync.TalkedToByOther(villager.Id, out NpcSync.Talker talker))
        {
            RefusedOwn++;
            LastRefusal = $"{npcName}: {talker.Name} is talking to them";
            NpcSync.Note($"{LastRefusal}; this player's Use is refused.");
            CookingSync.PlayFailedSound();
            return false;
        }

        if (NpcSync.AtOthersMeal(villager.Id, out NpcSync.Talker host))
        {
            RefusedOwn++;
            LastRefusal = $"{npcName}: a guest at {host.Name}'s shared meal";
            NpcSync.Note($"{LastRefusal}; this player's Use is refused.");
            CookingSync.PlayFailedSound();
            return false;
        }

        NpcTalkAction start = new NpcTalkAction { Kind = NpcTalkAction.Op.Start, Npc = villager.Id, NpcName = npcName, Actor = LocalActor, ActorName = LocalName };
        if (WorldActionService.LocalIsHost)
        {
            // The host's own talk holds the villager from its Use, not only once its dialogue scenario registers a few frames
            // later: a client's request arriving meanwhile is refused (if the dialogue never starts, Tick lets it go)
            NpcSync.SetTalker(villager.Id, npcName, LocalActor, LocalName);
            NpcSync.NoteGranted(villager.Id);
            Announce(start, NpcSync.TargetOf(villager.Id, NpcTalkAction.Op.Start));
            return true;
        }

        StartContext context = new StartContext { Dialogue = dialogue, Sender = sender, Args = args, Npc = villager.Id };
        if (WorldActionService.Request(WorldActionKind.NpcTalk, "", AreaName, NpcSync.TargetOf(villager.Id, NpcTalkAction.Op.Start), start.Serialize(), context))
        {
            Requested++;
            LastAction = $"asked the host: {start}";
            NpcSync.Note($"Asked the host to talk to {npcName}.");
        }

        return false;
    }

    /// <summary>
    /// This game's dialogue took a villager (its dialogue scenario registered): the host holds it for its player and tells
    /// everyone; a client that was not granted it (its story started the dialogue) tells the host.
    /// </summary>
    public static void BeginTalk(NpcSync.Villager villager)
    {
        string npcName = NpcSync.NameOf(villager);
        NpcSync.Talker talker = NpcSync.TalkerOf(villager.Id);
        bool endInFlight = s_EndsInFlight.TryGetValue(villager.Id, out float endSentAt) && Time.realtimeSinceStartup - endSentAt < EndInFlightSeconds;
        if (talker != null && talker.Actor == LocalActor && !endInFlight)
        {
            return; // granted (or already told)
        }

        if (endInFlight)
        {
            NpcSync.Note($"{npcName}: this game's next dialogue took them before the host had its last one's end; telling the host again.");
        }

        if (talker != null && talker.Actor != LocalActor)
        {
            NpcSync.Note($"{npcName}: this game's dialogue took them while {talker.Name} talks to them (a dialogue the game started by itself); this game shows its own dialogue.");
        }

        NpcTalkAction start = new NpcTalkAction { Kind = NpcTalkAction.Op.Start, Npc = villager.Id, NpcName = npcName, Actor = LocalActor, ActorName = LocalName, Told = true };
        if (WorldActionService.LocalIsHost)
        {
            NpcSync.SetTalker(villager.Id, npcName, LocalActor, LocalName);
            Announce(start, NpcSync.TargetOf(villager.Id, NpcTalkAction.Op.Start));
            return;
        }

        NpcSync.SetTalker(villager.Id, npcName, LocalActor, LocalName);
        if (WorldActionService.Request(WorldActionKind.NpcTalk, "", AreaName, NpcSync.TargetOf(villager.Id, NpcTalkAction.Op.Start), start.Serialize(), null))
        {
            Requested++;
            LastAction = $"told the host: {start}";
        }
    }

    /// <summary>This game's dialogue let a villager go (or a granted one never started): the host drives it again.</summary>
    public static void EndTalk(string npc, NpcEntry? final)
    {
        NpcSync.Talker talker = NpcSync.TalkerOf(npc);
        if (talker == null || talker.Actor != LocalActor)
        {
            return;
        }

        string npcName = talker.NpcName;
        if (WorldActionService.LocalIsHost)
        {
            NpcSync.ClearTalker(npc, LocalActor);
            AnnounceEnd(npc, npcName, LocalActor, LocalName, null);
            return;
        }

        NpcTalkAction end = new NpcTalkAction { Kind = NpcTalkAction.Op.End, Npc = npc, NpcName = npcName, Actor = LocalActor, ActorName = LocalName };
        if (final.HasValue && final.Value.Out)
        {
            end.HasFinal = true;
            end.FinalPosition = final.Value.Position;
            end.FinalYaw = final.Value.Yaw;
        }

        if (WorldActionService.Request(WorldActionKind.NpcTalk, "", AreaName, NpcSync.TargetOf(npc, NpcTalkAction.Op.End), end.Serialize(), null))
        {
            Requested++;
            LastAction = $"told the host: {end}";
            s_EndsInFlight[npc] = Time.realtimeSinceStartup;
        }
    }

    /// <summary>The host: its own player takes a villager (its ring of a bell, <see cref="NpcBells"/>).</summary>
    public static void AnnounceStart(NpcTalkAction start)
    {
        Announce(start, NpcSync.TargetOf(start.Npc, NpcTalkAction.Op.Start));
    }

    /// <summary>The host: a villager is its own again (its own dialogue ended, or the talker left the room).</summary>
    public static void AnnounceEnd(string npc, string npcName, int actor, string name, NpcEntry? final)
    {
        NpcTalkAction end = new NpcTalkAction { Kind = NpcTalkAction.Op.End, Npc = npc, NpcName = npcName, Actor = actor, ActorName = name };
        Announce(end, NpcSync.TargetOf(npc, NpcTalkAction.Op.End));
    }

    private static void Announce(NpcTalkAction action, ulong target)
    {
        AnnouncedHere++;
        LastAction = $"announced: {action}";
        WorldActionService.Announce(WorldActionKind.NpcTalk, "", AreaName, target, action.Serialize());
    }

    // ------------------------------------------------------------------ the handler

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        NpcTalkAction talk;
        try
        {
            talk = NpcTalkAction.Deserialize(action.Data);
        }
        catch (Exception e)
        {
            reasonCode = WorldAction.Reasons.Unknown;
            return "unreadable: " + e.Message;
        }

        if (talk.Kind == NpcTalkAction.Op.Start)
        {
            NpcSync.Talker talker = NpcSync.TalkerOf(talk.Npc);
            if (talker != null && talker.Actor != action.RequesterActor)
            {
                reasonCode = WorldAction.Reasons.NotReady;
                return $"{talker.Name} is talking to {talk.NpcName}";
            }

            NpcSync.Talker meal = NpcSync.MealHolderOf(talk.Npc);
            if (meal != null && meal.Actor != action.RequesterActor)
            {
                reasonCode = WorldAction.Reasons.NotReady;
                return $"{talk.NpcName} is a guest at {meal.Name}'s shared meal";
            }

            if (!NpcSync.TryGetVillager(talk.Npc, out _))
            {
                reasonCode = WorldAction.Reasons.Gone;
                return $"no villager {talk.Npc} in this world";
            }

            // A ring (BUG-72): the host's own villager must be free for the bell, as the game checks before a ring
            string busy = talk.Via == NpcTalkAction.Route.Bell && !talk.Told ? NpcBells.BusyOnHost(talk.Npc) : null;
            if (busy != null)
            {
                reasonCode = WorldAction.Reasons.NotReady;
                return busy;
            }
        }

        return null;
    }

    public byte[] Apply(WorldAction request)
    {
        NpcTalkAction talk = NpcTalkAction.Deserialize(request.Data);
        talk.Actor = request.RequesterActor;
        talk.ActorName = request.RequesterName;
        DecidedForOthers++;
        if (talk.Kind == NpcTalkAction.Op.Start)
        {
            NpcSync.SetTalker(talk.Npc, talk.NpcName, talk.Actor, talk.ActorName);
        }
        else
        {
            if (talk.HasFinal && NpcSync.TalkerOf(talk.Npc)?.Actor == talk.Actor)
            {
                NpcSync.PlaceAt(talk.Npc, talk.FinalPosition, talk.FinalYaw);
            }

            NpcSync.ClearTalker(talk.Npc, talk.Actor);
        }

        LastAction = $"decided: {talk}";
        return talk.Serialize();
    }

    public void ApplyResult(WorldAction result)
    {
        NpcTalkAction talk;
        try
        {
            talk = NpcTalkAction.Deserialize(result.Data);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[NPCs] An unreadable talk result: " + e.Message);
            return;
        }

        if (result.DoneByActor != LocalActor)
        {
            AppliedFromOthers++;
        }

        if (talk.Kind == NpcTalkAction.Op.Start)
        {
            NpcSync.SetTalker(talk.Npc, talk.NpcName, talk.Actor, talk.ActorName);
        }
        else
        {
            if (talk.Actor == LocalActor)
            {
                s_EndsInFlight.Remove(talk.Npc);
            }

            NpcSync.ClearTalker(talk.Npc, talk.Actor);
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        NpcTalkAction talk = NpcTalkAction.Deserialize(result.Data);
        if (talk.Kind != NpcTalkAction.Op.Start)
        {
            return;
        }

        NpcSync.SetTalker(talk.Npc, talk.NpcName, LocalActor, LocalName);
        if (requestContext is NpcBells.RingContext ring)
        {
            NpcBells.RunGranted(ring, talk);
            return;
        }

        Granted++;
        if (!(requestContext is StartContext start) || start.Dialogue == null)
        {
            return; // told: the dialogue is already under way
        }

        NpcSync.NoteGranted(talk.Npc);
        NpcSync.Note($"The host granted the talk: talking to {talk.NpcName}.");
        s_Granting = true;
        try
        {
            ((Interactable.IVerbQuickInteract)start.Dialogue).QuickInteractEnd(start.Sender, Holdable.QuickUsingEndReason.Used, start.Args);
        }
        catch (Exception e)
        {
            Debug.LogError($"[NPCs] {talk}: the game's Use failed: {e}");
        }
        finally
        {
            s_Granting = false;
        }
    }

    /// <summary>
    /// BUG-89 (E-6.2): the host gave this player the villager after this game had given up on the answer (the failed sound
    /// has played, the player has moved on). No dialogue starts this late: the talk is ended at once, so the host drives the
    /// villager again instead of holding it for a dialogue that never comes.
    /// </summary>
    public void GrantLate(WorldAction result, object requestContext)
    {
        NpcTalkAction talk = NpcTalkAction.Deserialize(result.Data);
        if (talk.Kind != NpcTalkAction.Op.Start)
        {
            return;
        }

        GrantedLate++;
        NpcSync.SetTalker(talk.Npc, talk.NpcName, LocalActor, LocalName);
        NpcSync.Note($"The host granted the talk to {talk.NpcName} after this game had given up on it; letting the villager go.");
        Debug.LogWarning($"[NPCs] {result}: the host's answer came after this game had given up on it; ending the talk.");
        EndTalk(talk.Npc, null);
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        Refused++;
        string why = string.IsNullOrEmpty(refusal.Reason) ? refusal.ReasonCode : refusal.Reason;
        NpcTalkAction talk = null;
        try
        {
            talk = NpcTalkAction.Deserialize(refusal.Data);
        }
        catch (Exception)
        {
            // the reason is enough for the log
        }

        LastRefusal = why;
        if (talk != null && talk.Kind == NpcTalkAction.Op.Start)
        {
            if (requestContext is NpcBells.RingContext)
            {
                NpcBells.OnRefused(talk, why);
            }
            else if (requestContext is StartContext)
            {
                NpcSync.Note($"This player's talk to {talk.NpcName} was refused: {why}.");
                CookingSync.PlayFailedSound();
            }
            else
            {
                NpcSync.Note($"The host refused this game's dialogue with {talk.NpcName} ({why}); this game shows its own dialogue meanwhile.");
            }

            NpcSync.ClearTalker(talk.Npc, LocalActor);
        }
    }
}
