using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using RealtimeService.Scripts;
using TotS;
using TotS.Audio;
using TotS.Character.NPCCharacter;
using TotS.Cooking;
using TotS.Items;
using TotS.SharedMeals;
using TotS.Streaming;
using TotS.UI;
using UnityEngine;
using UnityEngine.AI;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>
/// What a shared-meal action asks or did (backlog A-08, the data of a <see cref="WorldActionKind.SharedMeal"/>).
/// <code>
/// [format: byte = 1][op: byte][reason: byte][uuid: string][replaces: string][venue: string][year: int64][month: int32][day: int32]
/// [runner actor: int32][runner name: string]
/// [guest count: int32]([guest ID: string])...
/// [dish count: int32]([item ID: uint64][item type: string][x, y, z: float][rotation x, y, z, w: float])...
/// [seated count: int32]([actor: int32][user ID: string][name: string][chair: int32])...
/// [XP count: int32]([guest ID: string][XP: int32])...
/// [cravings count: int32]([guest ID: string][count: int32]([meal: string][flavour: int32])...)...
/// [at a home: bool][home: string] (format 2, A-18e)
/// [planner: string][invited count: int32]([user ID: string][name: string][answer: byte])... (format 3, A-20)
/// </code>
/// </summary>
public sealed class MealAction
{
    private const byte Format = 3;

    public enum Op : byte
    {
        /// <summary>A meal queued (the letter desk's invitation, a story step, the test aid): the household's one meal.</summary>
        Invite = 1,

        /// <summary>A player rang the bell and confirmed: they run the meal; their game drives the guests.</summary>
        Start = 2,

        /// <summary>The runner's table: the dishes on it now (every other game shows a copy of each).</summary>
        Table = 3,

        /// <summary>The runner's Start Meal: the household's dishes are eaten; the players inside the circle sit at the table.</summary>
        Eat = 4,

        /// <summary>The meal is over (or its runner left): the guests go back to the host, the queued meal is cleared.</summary>
        End = 5,

        /// <summary>An invited player's answer to the invitation (A-20): coming or not (told; <see cref="Invited"/> holds the answer).</summary>
        Answer = 6,
    }

    public enum EndReason : byte
    {
        None = 0,

        /// <summary>Eaten: the cutscene ran; the friendship is given and the queued meal cleared.</summary>
        Eaten = 1,

        /// <summary>Over without eating (the runner walked out of the circle): the game clears the queued meal.</summary>
        Cancelled = 2,

        /// <summary>The runner left the room (or gave the meal up before it started): the meal stays queued, the bell rings again.</summary>
        Left = 3,
    }

    public sealed class Dish
    {
        public ulong Id;
        public string Type = "";
        public Vector3 Position;
        public Quaternion Rotation = Quaternion.identity;
    }

    public sealed class Seat
    {
        public int Actor;
        public string UserId = "";
        public string Name = "";

        /// <summary>The venue's chair (an index into its chairs), or -1: beside the table.</summary>
        public int Chair = -1;
    }

    /// <summary>A player invited to the meal (A-20): their user ID, name and answer.</summary>
    public sealed class Invitee
    {
        public string UserId = "";
        public string Name = "";
        public MealInvites.Reply Answer;
    }

    public sealed class GuestCravings
    {
        public string Guest = "";
        public readonly List<(string meal, int flavour)> Cravings = new List<(string, int)>();
    }

    public Op Kind;
    public EndReason Reason;
    public string Uuid = "";

    /// <summary>Invite: the meal this one replaces (the test aid's move to today), or empty.</summary>
    public string Replaces = "";

    /// <summary>The venue's <c>SharedMealLocationConfig.LocationNameKey</c>.</summary>
    public string Venue = "";

    public long Year;
    public int Month;
    public int Day;
    public int Runner;
    public string RunnerName = "";
    public readonly List<string> Guests = new List<string>();
    public readonly List<Dish> Dishes = new List<Dish>();
    public readonly List<Seat> Seated = new List<Seat>();
    public readonly List<(string guest, int xp)> Xp = new List<(string, int)>();
    public readonly List<GuestCravings> Cravings = new List<GuestCravings>();

    /// <summary>
    /// Invite (A-18e): the home the meal takes place in, for a venue at the home (the home the planner's game showed: "" the
    /// host's, else its owner's user ID), or null (another venue).
    /// </summary>
    public string Home;

    /// <summary>Invite and Answer (A-20): the planner's user ID (the player who planned the meal at the letter desk), or empty.</summary>
    public string PlannerId = "";

    /// <summary>Invite: the players invited (A-20); Answer: the one answering, with the answer.</summary>
    public readonly List<Invitee> Invited = new List<Invitee>();

    public TotS.DateTime.ShireDate Date
    {
        get => new TotS.DateTime.ShireDate(Year, Month, Day);
        set
        {
            Year = value.Year;
            Month = value.Month;
            Day = value.Day;
        }
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write((byte)Kind);
            writer.Write((byte)Reason);
            writer.Write(Uuid ?? "");
            writer.Write(Replaces ?? "");
            writer.Write(Venue ?? "");
            writer.Write(Year);
            writer.Write(Month);
            writer.Write(Day);
            writer.Write(Runner);
            writer.Write(RunnerName ?? "");
            writer.Write(Guests.Count);
            foreach (string guest in Guests)
            {
                writer.Write(guest ?? "");
            }

            writer.Write(Dishes.Count);
            foreach (Dish dish in Dishes)
            {
                writer.Write(dish.Id);
                writer.Write(dish.Type ?? "");
                writer.Write(dish.Position.x);
                writer.Write(dish.Position.y);
                writer.Write(dish.Position.z);
                writer.Write(dish.Rotation.x);
                writer.Write(dish.Rotation.y);
                writer.Write(dish.Rotation.z);
                writer.Write(dish.Rotation.w);
            }

            writer.Write(Seated.Count);
            foreach (Seat seat in Seated)
            {
                writer.Write(seat.Actor);
                writer.Write(seat.UserId ?? "");
                writer.Write(seat.Name ?? "");
                writer.Write(seat.Chair);
            }

            writer.Write(Xp.Count);
            foreach ((string guest, int xp) in Xp)
            {
                writer.Write(guest ?? "");
                writer.Write(xp);
            }

            writer.Write(Cravings.Count);
            foreach (GuestCravings guest in Cravings)
            {
                writer.Write(guest.Guest ?? "");
                writer.Write(guest.Cravings.Count);
                foreach ((string meal, int flavour) in guest.Cravings)
                {
                    writer.Write(meal ?? "");
                    writer.Write(flavour);
                }
            }

            writer.Write(Home != null);
            if (Home != null)
            {
                writer.Write(Home);
            }

            writer.Write(PlannerId ?? "");
            writer.Write(Invited.Count);
            foreach (Invitee invitee in Invited)
            {
                writer.Write(invitee.UserId ?? "");
                writer.Write(invitee.Name ?? "");
                writer.Write((byte)invitee.Answer);
            }
        }

        return stream.ToArray();
    }

    public static MealAction Deserialize(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format < 1 || format > Format)
        {
            throw new InvalidDataException($"shared meal action format {format}, this version reads 1 to {Format}");
        }

        MealAction action = new MealAction
        {
            Kind = (Op)reader.ReadByte(),
            Reason = (EndReason)reader.ReadByte(),
            Uuid = reader.ReadString(),
            Replaces = reader.ReadString(),
            Venue = reader.ReadString(),
            Year = reader.ReadInt64(),
            Month = reader.ReadInt32(),
            Day = reader.ReadInt32(),
            Runner = reader.ReadInt32(),
            RunnerName = reader.ReadString(),
        };

        int guests = Count(reader, bytes.Length);
        for (int i = 0; i < guests; i++)
        {
            action.Guests.Add(reader.ReadString());
        }

        int dishes = Count(reader, bytes.Length);
        for (int i = 0; i < dishes; i++)
        {
            action.Dishes.Add(new Dish
            {
                Id = reader.ReadUInt64(),
                Type = reader.ReadString(),
                Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
                Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            });
        }

        int seated = Count(reader, bytes.Length);
        for (int i = 0; i < seated; i++)
        {
            action.Seated.Add(new Seat { Actor = reader.ReadInt32(), UserId = reader.ReadString(), Name = reader.ReadString(), Chair = reader.ReadInt32() });
        }

        int xp = Count(reader, bytes.Length);
        for (int i = 0; i < xp; i++)
        {
            action.Xp.Add((reader.ReadString(), reader.ReadInt32()));
        }

        int cravings = Count(reader, bytes.Length);
        for (int i = 0; i < cravings; i++)
        {
            GuestCravings guest = new GuestCravings { Guest = reader.ReadString() };
            int count = Count(reader, bytes.Length);
            for (int j = 0; j < count; j++)
            {
                guest.Cravings.Add((reader.ReadString(), reader.ReadInt32()));
            }

            action.Cravings.Add(guest);
        }

        if (format >= 2 && reader.ReadBoolean())
        {
            action.Home = reader.ReadString();
        }

        if (format >= 3)
        {
            action.PlannerId = reader.ReadString();
            int invited = Count(reader, bytes.Length);
            for (int i = 0; i < invited; i++)
            {
                action.Invited.Add(new Invitee { UserId = reader.ReadString(), Name = reader.ReadString(), Answer = (MealInvites.Reply)reader.ReadByte() });
            }
        }

        return action;
    }

    private static int Count(BinaryReader reader, int total)
    {
        int count = reader.ReadInt32();
        if (count < 0 || count > total)
        {
            throw new InvalidDataException($"{count} entries in {total} bytes");
        }

        return count;
    }

    public override string ToString() => Kind switch
    {
        Op.Invite => $"a meal at {SharedMealSync.VenueName(Venue)}{(Home != null ? $" ({HomeRules.HomeName(Home)})" : "")} on {Date} with {string.Join(", ", Guests.Select(SharedMealSync.GuestName))}" +
                     (Invited.Count > 0 ? $", players invited: {string.Join(", ", Invited.Select(i => i.Name))}" : ""),
        Op.Answer => $"{string.Join(", ", Invited.Select(i => $"{i.Name} {MealInvites.Words(i.Answer)}"))} (the meal {(Uuid.Length > 8 ? Uuid.Substring(0, 8) : Uuid)})",
        Op.Start => $"{Who} runs the meal at {SharedMealSync.VenueName(Venue)}",
        Op.Table => $"{Who}'s table: {Dishes.Count} dish(es)",
        Op.Eat => $"{Who} starts eating: {Dishes.Count} dish(es), {Seated.Count} other player(s) at the table" +
                  (Seated.Count > 0 ? $" ({string.Join(", ", Seated.Select(s => s.Name + (s.Chair >= 0 ? $" in chair {s.Chair}" : " beside it")))})" : ""),
        _ => $"{Who}'s meal at {SharedMealSync.VenueName(Venue)} is over ({Reason})" + (Xp.Count > 0 ? $": {string.Join(", ", Xp.Select(x => $"{SharedMealSync.GuestName(x.guest)} +{x.xp}"))}" : ""),
    };

    private string Who => string.IsNullOrEmpty(RunnerName) ? "a player" : RunnerName;
}

/// <summary>
/// Shared meals in a shared world (backlog A-08; <c>docs/systems/16-world-actions.md</c>, Shared meals): the household's one
/// queued meal, who runs it, the runner's table on the other games, the players at the table. The world action itself is
/// <see cref="SharedMealHandler"/>.
/// </summary>
public static class SharedMealSync
{
    public const string AreaName = "the household";

    private const float TableSendInterval = 0.25f;

    public sealed class Running
    {
        public int Actor;
        public string Name = "";
        public string Uuid = "";
        public string Venue = "";
        public readonly List<string> Guests = new List<string>();
        public float Since;
        public int Dishes;
        public bool Eating;
        public readonly List<MealAction.Seat> Seated = new List<MealAction.Seat>();
    }

    // The meal running now (the host's; every other game follows the results)
    private static Running s_Running;

    // The runner's table shown on this game: dish ID → this game's display copy
    private static readonly Dictionary<ulong, Item> s_Copies = new Dictionary<ulong, Item>();

    // The runner's last table told (A-18e: shown once this game comes to show the meal's home)
    private static MealAction s_LastTable;

    // ---- on the runner's game
    // Dish ID → the inventory it came out of (decorate mode's take during the meal)
    private static readonly Dictionary<ulong, string> s_Origins = new Dictionary<ulong, string>();

    // Guest → the friendship XP this game's meal gave them
    private static readonly Dictionary<string, int> s_Xp = new Dictionary<string, int>();
    private static string s_EndTold = "";
    private static bool s_TableDirty;
    private static float s_NextTableSend;
    private static string s_LastTableSent = "";

    // ---- this player at another player's table
    private static string s_SeatedAt = "";
    private static int s_SeatedChair = -1;
    private static CharacterAnimator.GenericAnimationHandle s_SitHandle;

    private static float s_NextLeaverTick;
    private static bool s_WasShared;
    private static ulong s_NextTarget;

    /// <summary>This mod repeats another game's change with the game's own code: nothing is told.</summary>
    public static bool Applying { get; set; }

    /// <summary>The game reads its <c>SharedMealManager</c> block: its queue is no one's invitation.</summary>
    public static bool Reading { get; set; }

    public static Running Current => s_Running;
    public static IReadOnlyDictionary<ulong, Item> Copies => s_Copies;
    public static IReadOnlyDictionary<ulong, string> Origins => s_Origins;
    public static IReadOnlyDictionary<string, int> XpGiven => s_Xp;
    public static string SeatedAt => s_SeatedAt;
    public static int SeatedChair => s_SeatedChair;

    // ---- counts for the status
    public static int CopiesMade { get; private set; }
    public static int CopiesDestroyed { get; private set; }
    public static int TablesSent { get; private set; }
    public static int TablesShown { get; private set; }
    public static int HouseholdDishesEaten { get; private set; }
    public static int CopiesKeptOutOfSaves { get; private set; }
    public static int EndedAtTable { get; private set; }
    public static int CravingsTaken { get; private set; }
    public static int Seated { get; private set; }

    private static readonly List<string> s_Log = new List<string>();
    public static IReadOnlyList<string> Log => s_Log;

    public static bool Shared => WorldActionService.InSharedWorld;

    private static int LocalActor => WorldActionService.LocalActorNumber;

    public static string LocalName => WorldActionService.PlayersInRoom().FirstOrDefault(p => p.ActorID == LocalActor)?.Name ?? "this player";

    public static SharedMealManager Manager => Singleton<SharedMealManager>.TryGetInstance(out SharedMealManager manager) ? manager : null;

    // ------------------------------------------------------------------ names and lookups

    public static SharedMealLocationConfig VenueConfig(string key)
    {
        SharedMealManager manager = Manager;
        return manager == null || manager.LocationConfigs == null || string.IsNullOrEmpty(key)
            ? null
            : manager.LocationConfigs.FirstOrDefault(c => c != null && c.LocationNameKey == key);
    }

    public static string VenueName(string key)
    {
        SharedMealLocationConfig config = VenueConfig(key);
        if (config == null)
        {
            return string.IsNullOrEmpty(key) ? "?" : key;
        }

        try
        {
            string name = config.DisplayNameLocalised;
            return string.IsNullOrEmpty(name) ? key : name;
        }
        catch (Exception)
        {
            return key;
        }
    }

    public static NPCConfig GuestConfig(string id)
    {
        try
        {
            return Singleton<NPCManager>.Exists && !string.IsNullOrEmpty(id) ? Singleton<NPCManager>.Instance.GetNPCID(id) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string GuestName(string id)
    {
        NPCConfig config = GuestConfig(id);
        if (config == null)
        {
            return id ?? "?";
        }

        try
        {
            string name = config.DisplayNameEditor;
            return string.IsNullOrEmpty(name) ? id : name;
        }
        catch (Exception)
        {
            return id;
        }
    }

    /// <summary>The venue's scene object on this game, if it is loaded.</summary>
    public static SharedMealLocation LocationOf(string venue)
    {
        SharedMealManager manager = Manager;
        SharedMealLocationConfig config = VenueConfig(venue);
        return manager != null && config != null && manager.m_RegisteredLocations != null &&
               manager.m_RegisteredLocations.TryGetValue(config, out SharedMealLocation location) && location != null
            ? location
            : null;
    }

    public static string UuidOf(SharedMealManager manager) => manager != null && manager.m_SharedMealUUID != default ? manager.m_SharedMealUUID.ToString() : "";

    /// <summary>
    /// BUG-88: the game writes a queued meal with what this player knows of each guest's craving, and cannot read that list
    /// back empty (its save format reads an empty list as none, and the read throws before it queues the meal, silently).
    /// The game itself queues a meal only at the letter desk, whose guest list asks it about the townsfolk it shows, which
    /// adds an entry (unknown) for each, so its list is never empty. A meal this mod queues (another player's invitation,
    /// on the host and every other game) never passes the desk. So every guest of a queued meal is asked here as the desk
    /// asks: one not in the list gets an unknown entry, and nothing else changes.
    /// </summary>
    public static void NoteGuestsKnowledge(SharedMealManager manager)
    {
        if (manager == null || !manager.SharedMealQueued || manager.QueuedSharedMealAttendees == null)
        {
            return;
        }

        foreach (NPCConfig guest in manager.QueuedSharedMealAttendees)
        {
            if (guest != null)
            {
                manager.KnowsCraving(guest);
            }
        }
    }

    public static bool IsToday(TotS.DateTime.ShireDate date) =>
        Singleton<TotS.DateTime.DateTimeManager>.Exists && Singleton<TotS.DateTime.DateTimeManager>.Instance.CurrentDateTime.Date.Equals(date);

    public static ulong TargetOf(string key)
    {
        ulong hash = 14695981039346656037UL;
        foreach (char c in key ?? "")
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        return hash;
    }

    public static ulong NextTarget() => TargetOf("meal#" + ++s_NextTarget + "#" + Time.realtimeSinceStartup);

    // ------------------------------------------------------------------ who runs the meal

    /// <summary>Another player than this game's runs the meal now.</summary>
    public static bool RunByOther(out Running running)
    {
        running = s_Running;
        return Shared && running != null && running.Actor != LocalActor;
    }

    /// <summary>This game's player runs the household's meal.</summary>
    public static bool RunHere => Shared && s_Running != null && s_Running.Actor == LocalActor;

    public static void SetRunning(MealAction start, int actor, string name)
    {
        Running old = s_Running;
        if (old != null && old.Actor == actor && old.Uuid == start.Uuid)
        {
            return;
        }

        Running running = new Running { Actor = actor, Name = name ?? "", Uuid = start.Uuid, Venue = start.Venue, Since = Time.realtimeSinceStartup };
        running.Guests.AddRange(start.Guests);
        s_Running = running;
        foreach (string guest in start.Guests)
        {
            NpcSync.SetMealHolder(guest, GuestName(guest), actor, name);
        }

        if (actor != LocalActor)
        {
            // The bell is off here while another player runs the meal
            SharedMealLocation location = LocationOf(start.Venue);
            if (location != null && location.m_LocationActive)
            {
                location.DisableInteractable();
            }
        }

        Note($"{name} runs the meal at {VenueName(start.Venue)} ({start.Guests.Count} guest(s)).");
    }

    public static void ClearRunning(int actor)
    {
        Running running = s_Running;
        if (running == null || (actor != 0 && running.Actor != actor))
        {
            return;
        }

        foreach (string guest in running.Guests)
        {
            NpcSync.ClearMealHolder(guest, running.Actor);
        }

        s_Running = null;
    }

    /// <summary>Postfix of <c>SharedMealLocation.SetLocationActive</c>: a venue loaded while another player runs its meal keeps its bell off.</summary>
    public static void AfterLocationActive(SharedMealLocation location)
    {
        SharedMealHome.NoteVenue(location); // A-18e: whether the venue is at the home
        if (location != null && RunByOther(out Running running) && location.Config != null && location.Config.LocationNameKey == running.Venue)
        {
            location.DisableInteractable();
        }
    }

    // ------------------------------------------------------------------ the runner's table, on the other games

    /// <summary>The runner's game: its table changed (the game's <c>OnMealsChanged</c>); it is told with the next tick.</summary>
    public static void TableChanged()
    {
        if (RunHere)
        {
            s_TableDirty = true;
        }
    }

    public static MealAction TableOf(SharedMealController controller)
    {
        MealAction table = new MealAction { Kind = MealAction.Op.Table };
        if (controller?.m_MealsOnTable == null)
        {
            return table;
        }

        foreach (KeyValuePair<Placeable, Item> pair in controller.m_MealsOnTable)
        {
            if (pair.Key == null || pair.Value?.ItemType == null)
            {
                continue;
            }

            table.Dishes.Add(new MealAction.Dish
            {
                Id = pair.Value.ID,
                Type = pair.Value.ItemType.SerialisedID.ToString(),
                Position = pair.Key.transform.position,
                Rotation = pair.Key.transform.rotation,
            });
        }

        return table;
    }

    private static string TableKey(MealAction table) =>
        string.Join(";", table.Dishes.Select(d => $"{d.Id}@{d.Position.x:0.00},{d.Position.y:0.00},{d.Position.z:0.00}"));

    /// <summary>
    /// Every other game: shows a copy of each of the runner's dishes, at its place; the others go. A-18e: only on a game that
    /// shows the meal's home (the table is kept, and shown as this game comes to show that home).
    /// </summary>
    public static void ShowTable(MealAction table)
    {
        s_LastTable = table;
        if (!SharedMealHome.ShowsMealHome(table.Uuid))
        {
            DestroyCopies();
            return;
        }

        HashSet<ulong> wanted = new HashSet<ulong>(table.Dishes.Select(d => d.Id));
        foreach (ulong id in s_Copies.Keys.Where(id => !wanted.Contains(id)).ToList())
        {
            DestroyCopy(id);
        }

        if (!Singleton<ItemManager>.TryGetInstance(out ItemManager items) || items == null)
        {
            return;
        }

        foreach (MealAction.Dish dish in table.Dishes)
        {
            if (s_Copies.TryGetValue(dish.Id, out Item copy) && copy != null && copy.ContextGameObject != null)
            {
                copy.ContextGameObject.transform.SetPositionAndRotation(dish.Position, dish.Rotation);
                continue;
            }

            s_Copies.Remove(dish.Id);
            if (!items.TryGetItemType(SerialisedID.Create(dish.Type), out ItemType type) || type == null)
            {
                Note($"The runner's dish {dish.Id} is of a type this game does not know ({dish.Type}); not shown.");
                continue;
            }

            try
            {
                copy = items.CreateItem(type, PlaceableAspect.ContextId, dish.Position, dish.Rotation);
                GameObject shown = copy.ContextGameObject;
                if (shown != null)
                {
                    // A picture of the dish: nothing touches it, nothing walks round it
                    foreach (Collider collider in shown.GetComponentsInChildren<Collider>(true))
                    {
                        collider.enabled = false;
                    }

                    foreach (NavMeshObstacle obstacle in shown.GetComponentsInChildren<NavMeshObstacle>(true))
                    {
                        obstacle.enabled = false;
                    }
                }

                s_Copies[dish.Id] = copy;
                CopiesMade++;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SharedMeal] Could not show the runner's {type.name}: {e.Message}");
            }
        }

        TablesShown++;
    }

    /// <summary>
    /// A-18e: this game now shows another home: the runner's table is shown if it is the meal's home, taken away if not.
    /// </summary>
    public static void HomeSwitched()
    {
        MealAction table = s_LastTable;
        Running running = s_Running;
        if (table == null || running == null || running.Uuid != table.Uuid || running.Actor == LocalActor)
        {
            return;
        }

        ShowTable(table);
        Note(s_Copies.Count > 0
            ? $"This game now shows the meal's home: {running.Name}'s table shown ({s_Copies.Count} dish(es))."
            : "This game no longer shows the meal's home: the table's copies are gone here.");
    }

    private static void DestroyCopy(ulong id)
    {
        if (!s_Copies.TryGetValue(id, out Item copy))
        {
            return;
        }

        s_Copies.Remove(id);
        if (copy != null && Singleton<ItemManager>.TryGetInstance(out ItemManager items) && items != null)
        {
            try
            {
                items.DestroyItem(copy);
                CopiesDestroyed++;
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SharedMeal] Could not destroy a copy of the runner's dish: {e.Message}");
            }
        }
    }

    public static void DestroyCopies()
    {
        foreach (ulong id in s_Copies.Keys.ToList())
        {
            DestroyCopy(id);
        }
    }

    /// <summary>
    /// The copies are pictures: never in a scene (a placeable joins the streamed scene it stands in as it starts) so no area's
    /// state or save carries them.
    /// </summary>
    private static void KeepCopiesOutOfScenes()
    {
        foreach (Item copy in s_Copies.Values)
        {
            GameObject shown = copy?.ContextGameObject;
            DynamicStreamedItem streamed = shown != null ? shown.GetComponent<DynamicStreamedItem>() : null;
            if (streamed != null && streamed.StreamingScene != null)
            {
                streamed.SetScene(null);
            }
        }
    }

    private static readonly List<ItemManager.ManagerOwnedItem> s_HiddenForWrite = new List<ItemManager.ManagerOwnedItem>();

    /// <summary>Prefix of the game's item save: the copies are left out (taken out of the item table for the write).</summary>
    public static void BeforeWriteItems(ItemManager items)
    {
        s_HiddenForWrite.Clear();
        if (s_Copies.Count == 0 || items?.m_ItemInstances == null)
        {
            return;
        }

        KeepCopiesOutOfScenes();
        foreach (Item copy in s_Copies.Values)
        {
            if (copy != null && items.m_ItemInstances.TryGetValue(copy.ID, out ItemManager.ManagerOwnedItem owned))
            {
                items.m_ItemInstances.Remove(copy.ID);
                s_HiddenForWrite.Add(owned);
            }
        }

        CopiesKeptOutOfSaves += s_HiddenForWrite.Count;
    }

    /// <summary>Finalizer of the game's item save: the copies go back into the item table.</summary>
    public static void AfterWriteItems(ItemManager items)
    {
        if (items?.m_ItemInstances != null)
        {
            foreach (ItemManager.ManagerOwnedItem owned in s_HiddenForWrite)
            {
                items.m_ItemInstances[owned.ID] = owned;
            }
        }

        s_HiddenForWrite.Clear();
    }

    // ------------------------------------------------------------------ the runner's game: dishes and friendship

    /// <summary>Postfix of decorate mode's take (<c>DecorationUtils.UnstashAndDecorate</c>) during this game's meal: where the dish came from.</summary>
    public static void AfterUnstash(Item item, GameInventory inventory, bool taken)
    {
        if (taken && item != null && inventory != null && DecorSync.InSharedMeal)
        {
            s_Origins[item.ID] = inventory.ID;
        }
    }

    /// <summary>
    /// G-14's inventory message: dishes on this game's table that came out of this player's backpack are still theirs until
    /// they are eaten (as A-06's slots), so the host's mirror does not lose them meanwhile.
    /// </summary>
    public static PlayerInventory WithTable(PlayerInventory state)
    {
        SharedMealController controller = Manager?.Controller;
        if (s_Origins.Count == 0 || controller?.m_MealsOnTable == null || !Shared || !Singleton<GameInventoryManager>.TryGetInstance(out GameInventoryManager manager))
        {
            return state;
        }

        string backpack = manager.Backpack?.ID;
        if (backpack == null || !state.Ids.TryGetValue(backpack, out List<ulong> ids))
        {
            return state;
        }

        foreach (Item dish in controller.m_MealsOnTable.Values)
        {
            if (dish != null && s_Origins.TryGetValue(dish.ID, out string from) && from == backpack && !ids.Contains(dish.ID) &&
                !manager.TryGetInventory(dish, out _))
            {
                ids.Add(dish.ID);
            }
        }

        return state;
    }

    /// <summary>Postfix of <c>SharedMealController.AddXPToSharedMealGuestRelationship</c>: the XP this game's meal gave the guest.</summary>
    public static void AfterXp(SharedMealController controller, string guest)
    {
        Participant participant = controller?.GetParticipantByConfig(guest);
        if (participant?.EntireMealOpinion == null)
        {
            return;
        }

        int xp = (int)participant.EntireMealOpinion.TotalXPEarned;
        s_Xp[guest] = (s_Xp.TryGetValue(guest, out int before) ? before : 0) + xp;
    }

    public static List<MealAction.GuestCravings> CravingsOf(IEnumerable<string> guests)
    {
        List<MealAction.GuestCravings> list = new List<MealAction.GuestCravings>();
        foreach (string guest in guests)
        {
            NPCConfig config = GuestConfig(guest);
            if (config == null || !Singleton<NPCManager>.Instance.TryGetNPCCraving(config, out Cravings cravings) || cravings == null)
            {
                continue;
            }

            MealAction.GuestCravings entry = new MealAction.GuestCravings { Guest = guest };
            foreach (MealCraving craving in cravings.Current)
            {
                entry.Cravings.Add((craving.MealID != null ? craving.MealID.ToString() : "", (int)craving.FlavourCraving));
            }

            list.Add(entry);
        }

        return list;
    }

    /// <summary>Every other game takes the guests' next cravings as the runner's game rolled them.</summary>
    public static void TakeCravings(IEnumerable<MealAction.GuestCravings> list)
    {
        foreach (MealAction.GuestCravings entry in list)
        {
            NPCConfig config = GuestConfig(entry.Guest);
            if (config == null || !Singleton<NPCManager>.Instance.TryGetNPCCraving(config, out Cravings cravings) || cravings == null)
            {
                continue;
            }

            cravings.m_CurrentCravings.Clear();
            foreach ((string meal, int flavour) in entry.Cravings)
            {
                SerialisedID id = string.IsNullOrEmpty(meal) || meal == "(null)" ? null : SerialisedID.Create(meal);
                cravings.m_CurrentCravings.Add(new MealCraving(id, (FlavourProfile.FlavourType)flavour));
            }

            CravingsTaken++;
        }
    }

    /// <summary>Every villager's cravings, for comparing games.</summary>
    public static string CravingsFingerprint(out List<object> list)
    {
        list = new List<object>();
        if (!Singleton<NPCManager>.Exists || Singleton<NPCManager>.Instance.m_NPCLookup == null)
        {
            return "";
        }

        StringBuilder all = new StringBuilder();
        foreach (NPCManager.NPCLookup lookup in Singleton<NPCManager>.Instance.m_NPCLookup.OrderBy(l => l?.ID?.ID))
        {
            Cravings cravings = lookup?.Data?.Cravings;
            if (cravings == null)
            {
                continue;
            }

            string line = string.Join(",", cravings.Current.Select(c => (c.MealID != null ? c.MealID.ToString() : "-") + "/" + c.FlavourCraving));
            all.Append(lookup.ID.ID).Append('=').Append(line).Append(';');
            list.Add(new { guest = lookup.ID.ID, cravings = line });
        }

        return Fingerprint(all.ToString());
    }

    public static string Fingerprint(string text)
    {
        ulong hash = TargetOf(text);
        return hash.ToString("x16").Substring(0, 12);
    }

    // ------------------------------------------------------------------ this player at another player's table

    /// <summary>The runner's game: the other players inside the venue's circle now, and the chair each gets.</summary>
    public static List<MealAction.Seat> PlayersAtTable(SharedMealLocation location)
    {
        List<MealAction.Seat> seats = new List<MealAction.Seat>();
        if (location == null)
        {
            return seats;
        }

        int next = location.AttendeeConfigs != null ? location.AttendeeConfigs.Length : 0;
        int runnerChair = location.ChairNPCPairs != null ? location.ChairNPCPairs.Length - 1 : -1;
        List<IPlayer> players = WorldActionService.PlayersInRoom();
        foreach (RemotePlayer remote in RemotePlayer.All.Where(r => r != null).OrderBy(r => MealInvites.SeatOrder(r.UserID)).ThenBy(r => r.UserID))
        {
            if (Vector3.Distance(remote.transform.position, location.transform.position) > location.ExitRadius)
            {
                continue;
            }

            if (!SharedMealHome.AtMealHome(remote, s_Running?.Uuid ?? UuidOf(Manager)))
            {
                continue; // A-18e: in another home, at that home's table
            }

            IPlayer player = players.FirstOrDefault(p => string.Equals(p.UserID, remote.UserID, StringComparison.OrdinalIgnoreCase));
            if (player == null)
            {
                continue;
            }

            int chair = next < runnerChair ? next++ : -1;
            seats.Add(new MealAction.Seat { Actor = player.ActorID, UserId = player.UserID ?? "", Name = player.Name ?? "", Chair = chair });
        }

        return seats;
    }

    /// <summary>This game's player is at another player's table: seated in their chair (or beside the table) with the game's sit.</summary>
    public static void SitDown(MealAction eat, MealAction.Seat seat)
    {
        s_SeatedAt = eat.Uuid;
        s_SeatedChair = seat.Chair;
        Seated++;
        SharedMealLocation location = LocationOf(eat.Venue);
        TotS.Player player = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) ? players.ActivePlayer : null;
        if (location == null || player == null)
        {
            Note($"At {eat.RunnerName}'s table ({VenueName(eat.Venue)}), but the venue is not loaded here: not seated.");
            return;
        }

        if (!InTheWorld())
        {
            Note($"At {eat.RunnerName}'s table, but this player is busy ({StateName()}): not seated.");
            return;
        }

        if (!SharedMealHome.ShowsMealHome(eat.Uuid))
        {
            Note($"At {eat.RunnerName}'s table, but this game shows another home than the meal's: not seated (A-18e).");
            return;
        }

        try
        {
            Transform spot = seat.Chair >= 0 && seat.Chair < location.ChairNPCPairs.Length ? location.ChairNPCPairs[seat.Chair].Chair : location.m_HobbitStandPos;
            CharacterMovement.MovementRequestArgs args = new CharacterMovement.MovementRequestArgs(new global::Location(spot), applyDestinationRotation: true,
                CharacterMovement.MovementRequestArgs.DestinationMode.ExactPosition);
            int beside = seat.Chair >= 0 ? -1 : eat.Seated.Where(s => s.Chair < 0).ToList().FindIndex(s => s.Actor == seat.Actor);
            if (beside > 0)
            {
                // A-20: the second player beside the table and after stand to either side of the first, not on the same spot
                float side = (beside + 1) / 2 * 1.1f * (beside % 2 == 1 ? 1f : -1f);
                Vector3 position = NavMeshUtils.FindNearestNavMeshPosition(spot.position + spot.right * side);
                args = new CharacterMovement.MovementRequestArgs(new global::Location(position, spot.rotation), applyDestinationRotation: true,
                    CharacterMovement.MovementRequestArgs.DestinationMode.ExactPosition);
            }

            bool invited = MealInvites.IsInvited(seat.UserId);
            player.Movement.WarpToDestination(new SharedMealLocation.DerpThingToDoWarp(), args);
            if (seat.Chair >= 0)
            {
                s_SitHandle = player.Animator.PlayGenericAnimation(location.m_SharedMealSitAnimationInfo, canMove: false, null, continuouslyUpdateAim: false, null);
            }

            Note($"At {eat.RunnerName}'s table{(invited ? " (invited)" : "")}: {(seat.Chair >= 0 ? $"seated in chair {seat.Chair}" : $"beside it (no free chair{(beside > 0 ? $", spot {beside}" : "")})")}.");
        }
        catch (Exception e)
        {
            Debug.LogWarning("[SharedMeal] Could not seat this player at the table: " + e);
        }
    }

    /// <summary>The meal at whose table this player sat is over: up again, beside the table.</summary>
    public static void StandUp(MealAction end)
    {
        CharacterAnimator.GenericAnimationHandle handle = s_SitHandle;
        s_SitHandle = null;
        int chair = s_SeatedChair;
        s_SeatedAt = "";
        s_SeatedChair = -1;
        if (handle == null)
        {
            return;
        }

        try
        {
            handle.Cancel();
            SharedMealLocation location = LocationOf(end.Venue);
            TotS.Player player = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) ? players.ActivePlayer : null;
            if (location != null && player != null && chair >= 0 && InTheWorld())
            {
                Vector3 stand = NavMeshUtils.FindNearestNavMeshPosition(location.m_HobbitStandPos.position + location.m_HobbitStandPos.right * 1.2f);
                player.Movement.WarpToDestination(new SharedMealLocation.DerpThingToDoWarp(),
                    new CharacterMovement.MovementRequestArgs(new global::Location(stand, location.m_HobbitStandPos.rotation)));
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[SharedMeal] Could not stand this player up: " + e.Message);
        }
    }

    /// <summary>Whether this player is still inside the venue's circle (or the venue is not loaded here to say).</summary>
    private static bool StillAtTable(string venue)
    {
        SharedMealLocation location = LocationOf(venue);
        TotS.Player player = Singleton<TotS.PlayerManager>.TryGetInstance(out TotS.PlayerManager players) ? players.ActivePlayer : null;
        return location == null || player == null || Vector3.Distance(player.transform.position, location.transform.position) <= location.ExitRadius + 1f;
    }

    private static bool InTheWorld() =>
        Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) && states != null &&
        states.StateCapabilityTimeState == GameStateManager.IStateCapabilityTimeScale.TimeState.DateTimeRunning;

    private static string StateName() =>
        Singleton<GameStateManager>.TryGetInstance(out GameStateManager states) && states?.CurrentState != null ? states.CurrentState.DebugName : "?";

    // ------------------------------------------------------------------ queuing the same meal

    /// <summary>Queues the household's meal on this game with the game's own call (the same guests, venue, date and UUID).</summary>
    public static string Queue(MealAction invite)
    {
        SharedMealManager manager = Manager;
        SharedMealLocationConfig venue = VenueConfig(invite.Venue);
        if (manager == null || venue == null)
        {
            return $"cannot queue {invite}: {(manager == null ? "no world" : "no such venue")} here";
        }

        string here = UuidOf(manager);
        if (manager.SharedMealQueued && here == invite.Uuid)
        {
            return $"{invite}: queued here already";
        }

        NPCConfig[] guests = invite.Guests.Select(GuestConfig).ToArray();
        if (guests.Any(g => g == null))
        {
            return $"cannot queue {invite}: a guest this game does not know";
        }

        bool was = Applying;
        Applying = true;
        try
        {
            if (manager.SharedMealQueued)
            {
                // The host's meal replaces whatever this game had (the test aid's move to today)
                SharedMealLocation old = manager.QueuedSharedMealLocationConfig != null ? LocationOf(manager.QueuedSharedMealLocationConfig.LocationNameKey) : null;
                old?.DisableLocation();
                manager.SharedMealQueued = false;
            }

            manager.QueueSharedMeal(guests, venue, invite.Date, Guid.Parse(invite.Uuid), receiveLetters: true);
        }
        finally
        {
            Applying = was;
        }

        return manager.SharedMealQueued && UuidOf(manager) == invite.Uuid
            ? $"{invite}: queued here"
            : $"{invite}: the game did not queue it here (its date is past?)";
    }

    // ------------------------------------------------------------------ the end

    /// <summary>The runner's game: what its meal's end tells everyone.</summary>
    public static MealAction EndOf(SharedMealController controller, MealAction.EndReason reason)
    {
        Running running = s_Running;
        SharedMealManager manager = Manager;
        MealAction end = new MealAction
        {
            Kind = MealAction.Op.End,
            Reason = reason,
            Uuid = running?.Uuid ?? UuidOf(manager),
            Venue = running?.Venue ?? manager?.QueuedSharedMealLocationConfig?.LocationNameKey ?? "",
            Runner = LocalActor,
            RunnerName = LocalName,
        };

        if (running != null)
        {
            end.Guests.AddRange(running.Guests);
            end.Seated.AddRange(running.Seated);
        }
        else if (controller?.Location?.AttendeeConfigs != null)
        {
            end.Guests.AddRange(controller.Location.AttendeeConfigs.Where(c => c != null).Select(c => c.ID));
        }

        if (reason == MealAction.EndReason.Eaten)
        {
            end.Xp.AddRange(s_Xp.Select(p => (p.Key, p.Value)));
            end.Cravings.AddRange(CravingsOf(end.Guests));
        }

        return end;
    }

    /// <summary>The runner's game told the end of this meal already.</summary>
    public static bool EndTold(string uuid) => !string.IsNullOrEmpty(uuid) && s_EndTold == uuid;

    public static void NoteEndTold(string uuid) => s_EndTold = uuid ?? "";

    /// <summary>
    /// Every game but the runner's: the meal is over. The guests go back to the host (placed at their post-meal spots by the
    /// host), the cravings are the runner's, the table's copies go, a player at the table stands up (the friendship is the household's, A-21),
    /// and the queued meal is cleared with the game's own call (or, the runner gone, the bell rings again).
    /// </summary>
    public static void ApplyEnd(MealAction end)
    {
        Running running = s_Running;
        ClearRunning(0);
        DestroyCopies();
        s_LastTable = null;
        if (end.Reason == MealAction.EndReason.Eaten)
        {
            TakeCravings(end.Cravings);
            if (WorldActionService.LocalIsHost)
            {
                PlaceGuestsAfterMeal(end);
            }
        }

        // This player at the table
        if (s_SeatedAt == end.Uuid || end.Seated.Any(s => s.Actor == LocalActor))
        {
            bool still = StillAtTable(end.Venue);
            if (end.Reason == MealAction.EndReason.Eaten && still && end.Seated.Any(s => s.Actor == LocalActor))
            {
                GiveFriendship(end);
            }
            else if (end.Reason == MealAction.EndReason.Eaten)
            {
                Note("This player walked away from the table before the meal ended.");
            }

            StandUp(end);
        }

        SharedMealManager manager = Manager;
        if (manager == null || !manager.SharedMealQueued || (UuidOf(manager) != end.Uuid && !string.IsNullOrEmpty(end.Uuid)))
        {
            return;
        }

        SharedMealLocation location = manager.QueuedSharedMealLocationConfig != null ? LocationOf(manager.QueuedSharedMealLocationConfig.LocationNameKey) : null;
        if (end.Reason == MealAction.EndReason.Left)
        {
            if (location != null && IsToday(manager.QueuedSharedMealDate) && !location.m_LocationActive)
            {
                location.EnableInteractable();
            }

            Note($"{(string.IsNullOrEmpty(running?.Name) ? "the runner" : running.Name)} gave the meal up: it is still planned, the bell rings again.");
            return;
        }

        bool was = Applying;
        Applying = true;
        try
        {
            location?.DisableLocation();
            manager.ClearSharedMealState(MealEndReason.Completed);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[SharedMeal] Clearing the queued meal threw: " + e);
        }
        finally
        {
            Applying = was;
        }
    }

    /// <summary>
    /// This player sat at the table: the friendship the meal gave is the household's (A-21), added once by the runner's game
    /// and told to every game (<see cref="FriendshipSync"/>), so nothing is added here.
    /// </summary>
    private static void GiveFriendship(MealAction end)
    {
        EndedAtTable++;
        Note($"At {end.RunnerName}'s table: friendship {string.Join(", ", end.Xp.Select(x => $"{GuestName(x.guest)} +{x.xp}"))}, the household's, from the runner's game.");
    }

    /// <summary>The host takes the guests back where the runner's game sent them after the meal (each chair's post-meal spot).</summary>
    private static void PlaceGuestsAfterMeal(MealAction end)
    {
        SharedMealLocation location = LocationOf(end.Venue);
        if (location?.ChairNPCPairs == null)
        {
            return;
        }

        for (int i = 0; i < end.Guests.Count && i < location.ChairNPCPairs.Length; i++)
        {
            Transform spot = location.ChairNPCPairs[i].PostMealLocator;
            if (spot == null)
            {
                continue;
            }

            Vector3 position = NavMeshUtils.FindNearestNavMeshPosition(spot.position);
            NpcSync.PlaceAt(end.Guests[i], position, spot.rotation.eulerAngles.y);
        }
    }

    // ------------------------------------------------------------------ every frame

    /// <summary>
    /// Every frame (<see cref="WorldActionService.EveryFrame"/>): the runner tells its table as it changes; the host ends a
    /// meal whose runner left the room; outside a shared world everything of the shared meal here goes.
    /// </summary>
    public static void Tick()
    {
        bool shared = Shared;
        SharedMealHome.Tick(); // A-18e: a meal at a home this game does not show
        MealInvites.Tick(); // A-20: an invited player's reminder on the meal's day
        if (!shared)
        {
            if (s_WasShared)
            {
                // No longer shared (this game left, or every other player did): another player's meal is given up here
                // (the copies go, the bell rings again, this player stands up); this game's own meal goes on as the game's
                Running running = s_Running;
                if (running != null && running.Actor != LocalActor)
                {
                    MealAction end = new MealAction
                    {
                        Kind = MealAction.Op.End,
                        Reason = MealAction.EndReason.Left,
                        Uuid = running.Uuid,
                        Venue = running.Venue,
                        Runner = running.Actor,
                        RunnerName = running.Name,
                    };

                    end.Guests.AddRange(running.Guests);
                    Note($"{running.Name}'s meal is not shared any more: given up here.");
                    ApplyEnd(end);
                }

                DestroyCopies();
                if (s_SitHandle != null)
                {
                    StandUp(new MealAction { Venue = running?.Venue ?? "" });
                }

                s_Running = null;
                s_TableDirty = false;
                s_LastTable = null;
            }

            s_WasShared = false;
            return;
        }

        s_WasShared = true;
        if (s_Copies.Count > 0)
        {
            KeepCopiesOutOfScenes();
        }

        float now = Time.realtimeSinceStartup;
        if (s_TableDirty && now >= s_NextTableSend && RunHere)
        {
            s_TableDirty = false;
            s_NextTableSend = now + TableSendInterval;
            SendTable();
        }

        if (WorldActionService.LocalIsHost && s_Running != null && now >= s_NextLeaverTick)
        {
            s_NextLeaverTick = now + 1f;
            if (s_Running.Actor != LocalActor && WorldActionService.PlayersInRoom().All(p => p.ActorID != s_Running.Actor))
            {
                MealAction end = new MealAction
                {
                    Kind = MealAction.Op.End,
                    Reason = MealAction.EndReason.Left,
                    Uuid = s_Running.Uuid,
                    Venue = s_Running.Venue,
                    Runner = s_Running.Actor,
                    RunnerName = s_Running.Name,
                };

                end.Guests.AddRange(s_Running.Guests);
                end.Seated.AddRange(s_Running.Seated);
                Note($"{s_Running.Name} left the room while running the meal: the guests are the host's again.");
                ApplyEnd(end);
                SharedMealHandler.AnnounceHere(end);
            }
        }
    }

    private static void SendTable()
    {
        SharedMealController controller = Manager?.Controller;
        if (controller == null)
        {
            return;
        }

        MealAction table = TableOf(controller);
        Running running = s_Running;
        table.Uuid = running?.Uuid ?? "";
        table.Venue = running?.Venue ?? "";
        table.Runner = LocalActor;
        table.RunnerName = LocalName;
        string key = TableKey(table);
        if (key == s_LastTableSent)
        {
            return;
        }

        s_LastTableSent = key;
        if (running != null)
        {
            running.Dishes = table.Dishes.Count;
        }

        TablesSent++;
        SharedMealHandler.Tell(table);
    }

    /// <summary>This game's own meal is over (or never ran): the runner's bookkeeping goes.</summary>
    public static void ResetRunnerState()
    {
        s_Origins.Clear();
        s_Xp.Clear();
        s_TableDirty = false;
        s_LastTableSent = "";
    }

    internal static void NoteHouseholdEaten(int count) => HouseholdDishesEaten += count;

    public static void Note(string line)
    {
        s_Log.Add($"{System.DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 40)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[SharedMeal] " + line);
    }

    public static void PlayFailedSound()
    {
        try
        {
            Clip clip = Singleton<AudioManager>.Instance?.AudioLibrary?.SharedMealsSfxCollection?.StartSharedMealCutsceneFail;
            if (clip != null && SFXController.Instance != null)
            {
                SFXController.Instance.PlayGlobalUISound(clip);
            }
        }
        catch (Exception)
        {
            // a sound only
        }
    }
}

/// <summary>
/// Shared meals in a shared world (backlog A-08, <c>docs/systems/16-world-actions.md</c>, Shared meals), a global action the
/// host decides: the household's one queued meal (<see cref="MealAction.Op.Invite"/>), who runs it (<see cref="MealAction.Op.Start"/>),
/// the household's dishes it eats (<see cref="MealAction.Op.Eat"/>); the runner's table and the end are told, not asked.
/// <list type="bullet">
/// <item><b>The host's own player</b> acts with the game's code and it is announced.</item>
/// <item><b>A client</b> asks and its game waits for the answer: an invitation is queued, the bell's confirm starts the meal
/// and Start Meal starts eating only when granted (its <see cref="Grant"/> runs the game's own call).</item>
/// </list>
/// </summary>
public sealed class SharedMealHandler : IWorldActionHandler
{
    private sealed class InviteContext
    {
        public MealAction Invite;
    }

    private sealed class StartContext
    {
        public MealAction Start;
        public SharedMealLocation Location;
        public GenericConfirmPromptUI Prompt;
    }

    private sealed class EatContext
    {
        public MealAction Eat;
        public SharedMealController Controller;
    }

    private static StartContext s_PendingStart;
    private static EatContext s_PendingEat;
    private static bool s_Granting;
    private static readonly Dictionary<int, object> s_TimedOut = new Dictionary<int, object>();

    public WorldActionKind Kind => WorldActionKind.SharedMeal;

    public static bool Granting => s_Granting;

    // ---- counts for the status
    public static int Requested { get; private set; }
    public static int Told { get; private set; }
    public static int GrantedHere { get; private set; }
    public static int GrantedLate { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int RefusedOwn { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }
    public static string LastAction { get; private set; } = "";
    public static string LastRefusal { get; private set; } = "";

    private static int LocalActor => WorldActionService.LocalActorNumber;

    /// <summary>This game left or joined a room: what it was waiting for in the last one is forgotten.</summary>
    public static void OnRoomChanged()
    {
        s_PendingStart = null;
        s_PendingEat = null;
        s_TimedOut.Clear();
    }

    // ------------------------------------------------------------------ telling and announcing

    /// <summary>The host announces what it did; a client tells the host (told, not asked: the host repeats it for everyone).</summary>
    public static void Tell(MealAction action)
    {
        if (WorldActionService.LocalIsHost)
        {
            AnnounceHere(action);
            return;
        }

        if (WorldActionService.Request(WorldActionKind.SharedMeal, "", SharedMealSync.AreaName, SharedMealSync.NextTarget(), action.Serialize(), null))
        {
            Told++;
            LastAction = $"told the host: {action}";
        }
    }

    public static void AnnounceHere(MealAction action)
    {
        AnnouncedHere++;
        LastAction = $"done here (the host decides the household's meal): {action}";
        SharedMealSync.Note($"Done here, telling everyone: {action}.");
        WorldActionService.Announce(WorldActionKind.SharedMeal, "", SharedMealSync.AreaName, SharedMealSync.NextTarget(), action.Serialize());
    }

    // ------------------------------------------------------------------ the game's side: the invitation

    /// <summary>
    /// Prefix of <c>SharedMealManager.QueueSharedMeal</c> in a shared world (not the game's read, not this mod's repeat). The host
    /// queues as the game does (announced by the postfix); a client asks the host and queues nothing until the answer. Returns
    /// whether the game's own call should run.
    /// </summary>
    public static bool BeforeQueue(SharedMealManager manager, NPCConfig[] attendees, SharedMealLocationConfig location, TotS.DateTime.ShireDate date, Guid uuid,
        out string before)
    {
        before = null;
        if (manager == null || SharedMealSync.Applying || SharedMealSync.Reading || !SharedMealSync.Shared)
        {
            return true;
        }

        if (manager.SharedMealQueued)
        {
            return true; // the game refuses a second meal itself
        }

        before = SharedMealSync.UuidOf(manager);
        if (WorldActionService.IsAuthorityFor(""))
        {
            return true;
        }

        MealAction invite = new MealAction
        {
            Kind = MealAction.Op.Invite,
            Uuid = uuid.ToString(),
            Replaces = before,
            Venue = location != null ? location.LocationNameKey : "",
            Date = date,
            Runner = LocalActor,
            RunnerName = SharedMealSync.LocalName,
            Home = SharedMealHome.HomeForNewMeal(location != null ? location.LocationNameKey : ""), // A-18e: the home shown here
        };

        invite.Guests.AddRange((attendees ?? Array.Empty<NPCConfig>()).Where(a => a != null).Select(a => a.ID));
        MealInvites.Fill(invite); // A-20: the players chosen at the desk
        if (WorldActionService.Request(WorldActionKind.SharedMeal, "", SharedMealSync.AreaName, SharedMealSync.TargetOf(invite.Uuid + "#invite"), invite.Serialize(),
                new InviteContext { Invite = invite }))
        {
            Requested++;
            LastAction = $"asked the host: {invite}";
            SharedMealSync.Note($"Asked the host to plan {invite}.");
        }

        return false;
    }

    /// <summary>Postfix: the host queued a meal of its own: everyone queues the same.</summary>
    public static void AfterQueue(SharedMealManager manager, string before)
    {
        if (manager != null && !SharedMealSync.Applying && !SharedMealSync.Reading && !SharedMealSync.Shared && manager.SharedMealQueued &&
            manager.QueuedSharedMealLocationConfig != null)
        {
            // A-18e: offline (or hosting alone) a meal at the home takes place in the home this game shows
            string venue = manager.QueuedSharedMealLocationConfig.LocationNameKey;
            SharedMealHome.Set(SharedMealSync.UuidOf(manager), SharedMealHome.HomeForNewMeal(venue));
            if (MealInvites.Planning != null && MealInvites.Planning.Count > 0)
            {
                // A-20: offline (or hosting alone) the players invited get their letters into their records
                MealAction offline = new MealAction
                {
                    Kind = MealAction.Op.Invite,
                    Uuid = SharedMealSync.UuidOf(manager),
                    Venue = venue,
                    Date = manager.QueuedSharedMealDate,
                    Runner = LocalActor,
                    RunnerName = PlayerLetters.LocalName(),
                    Home = SharedMealHome.For(SharedMealSync.UuidOf(manager)),
                };

                offline.Guests.AddRange((manager.QueuedSharedMealAttendees ?? Array.Empty<NPCConfig>()).Where(a => a != null).Select(a => a.ID));
                MealInvites.Fill(offline);
                MealInvites.Set(offline);
                MealInvites.SendLetters(offline);
            }
        }

        if (manager == null || before == null || SharedMealSync.Applying || SharedMealSync.Reading || !SharedMealSync.Shared ||
            !WorldActionService.IsAuthorityFor("") || !manager.SharedMealQueued)
        {
            return;
        }

        string uuid = SharedMealSync.UuidOf(manager);
        if (uuid == before)
        {
            return; // nothing new was queued
        }

        MealAction invite = new MealAction
        {
            Kind = MealAction.Op.Invite,
            Uuid = uuid,
            Replaces = before,
            Venue = manager.QueuedSharedMealLocationConfig != null ? manager.QueuedSharedMealLocationConfig.LocationNameKey : "",
            Date = manager.QueuedSharedMealDate,
            Runner = LocalActor,
            RunnerName = SharedMealSync.LocalName,
        };

        invite.Home = SharedMealHome.HomeForNewMeal(invite.Venue); // A-18e: the home the host shows
        SharedMealHome.Set(uuid, invite.Home);
        invite.Guests.AddRange((manager.QueuedSharedMealAttendees ?? Array.Empty<NPCConfig>()).Where(a => a != null).Select(a => a.ID));
        MealInvites.Fill(invite); // A-20: the players the host chose at its desk
        MealInvites.Set(invite);
        AnnounceHere(invite);
        MealInvites.SendLetters(invite);
    }

    // ------------------------------------------------------------------ the game's side: the bell

    /// <summary>Prefix of the bell's Use (<c>SharedMealLocation.QuickInteractEnd</c>): another player's meal is refused at once.</summary>
    public static bool BeforeBell(SharedMealLocation location)
    {
        if (!s_Granting && location != null && SharedMealHome.Refusal(SharedMealSync.UuidOf(SharedMealSync.Manager)) != null)
        {
            // A-18e: the meal takes place in another home than this game shows (a toast says which)
            RefusedOwn++;
            LastRefusal = "the bell: " + SharedMealHome.LastRefusal;
            SharedMealSync.Note($"{LastRefusal}; this player's bell is refused.");
            SharedMealSync.PlayFailedSound();
            return false;
        }

        if (s_Granting || location == null || !SharedMealSync.RunByOther(out SharedMealSync.Running running))
        {
            return true;
        }

        RefusedOwn++;
        LastRefusal = $"the bell: {running.Name} runs the meal";
        SharedMealSync.Note($"{LastRefusal}; this player's bell is refused.");
        SharedMealSync.PlayFailedSound();
        return false;
    }

    /// <summary>
    /// Prefix of the start prompt's confirm (<c>SharedMealLocation.PromptConfirm</c>) in a shared world. Another player's meal is
    /// refused (the prompt cancelled); the host's own runs (announced by the postfix); a client asks the host, the prompt stays
    /// open until the answer. Returns whether the game's own confirm should run.
    /// </summary>
    public static bool BeforeConfirm(SharedMealLocation location, GenericConfirmPromptUI prompt)
    {
        if (s_Granting || location == null || !SharedMealSync.Shared)
        {
            return true;
        }

        SharedMealManager manager = SharedMealSync.Manager;
        if (SharedMealSync.RunByOther(out SharedMealSync.Running running))
        {
            RefusedOwn++;
            LastRefusal = $"the meal: {running.Name} runs it";
            SharedMealSync.Note($"{LastRefusal}; this player's start is refused.");
            Cancel(location, prompt);
            return false;
        }

        if (SharedMealHome.Refusal(SharedMealSync.UuidOf(manager)) != null)
        {
            // A-18e: the meal takes place in another home than this game shows
            RefusedOwn++;
            LastRefusal = "the meal: " + SharedMealHome.LastRefusal;
            SharedMealSync.Note($"{LastRefusal}; this player's start is refused.");
            Cancel(location, prompt);
            return false;
        }

        if (WorldActionService.IsAuthorityFor(""))
        {
            return true;
        }

        if (s_PendingStart != null)
        {
            return false; // asked already; the answer starts it
        }

        MealAction start = StartOf(manager, location);
        StartContext context = new StartContext { Start = start, Location = location, Prompt = prompt };
        if (WorldActionService.Request(WorldActionKind.SharedMeal, "", SharedMealSync.AreaName, SharedMealSync.TargetOf(start.Uuid + "#start"), start.Serialize(), context))
        {
            s_PendingStart = context;
            Requested++;
            LastAction = $"asked the host: {start}";
            SharedMealSync.Note($"Asked the host to run the meal at {SharedMealSync.VenueName(start.Venue)}.");
        }

        return false;
    }

    private static MealAction StartOf(SharedMealManager manager, SharedMealLocation location)
    {
        MealAction start = new MealAction
        {
            Kind = MealAction.Op.Start,
            Uuid = SharedMealSync.UuidOf(manager),
            Venue = location.Config != null ? location.Config.LocationNameKey : "",
            Runner = LocalActor,
            RunnerName = SharedMealSync.LocalName,
        };

        start.Guests.AddRange((location.AttendeeConfigs ?? manager?.QueuedSharedMealAttendees ?? Array.Empty<NPCConfig>()).Where(a => a != null).Select(a => a.ID));
        return start;
    }

    /// <summary>Postfix: the host's own player confirmed: it runs the meal; everyone is told.</summary>
    public static void AfterConfirm(SharedMealLocation location)
    {
        if (s_Granting || location == null || !SharedMealSync.Shared || !WorldActionService.IsAuthorityFor("") || !location.m_SharedMealActivated)
        {
            return;
        }

        SharedMealSync.ResetRunnerState();
        MealAction start = StartOf(SharedMealSync.Manager, location);
        SharedMealSync.SetRunning(start, LocalActor, start.RunnerName);
        AnnounceHere(start);
    }

    private static void Cancel(SharedMealLocation location, GenericConfirmPromptUI prompt)
    {
        SharedMealSync.PlayFailedSound();
        try
        {
            if (prompt != null)
            {
                location.PromptCancel(prompt);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[SharedMeal] Could not close the start prompt: " + e.Message);
        }
    }

    // ------------------------------------------------------------------ the game's side: Start Meal

    /// <summary>
    /// Prefix of Start Meal (<c>SharedMealController.EnterCutsceneState</c>) in a shared world. The host eats at once (announced
    /// by the postfix); a client asks the host for the household's dishes and eats when granted. Returns whether the game's own
    /// call should run.
    /// </summary>
    public static bool BeforeEat(SharedMealController controller)
    {
        if (s_Granting || controller == null || !SharedMealSync.RunHere)
        {
            return true;
        }

        if (WorldActionService.IsAuthorityFor(""))
        {
            return true;
        }

        if (s_PendingEat != null)
        {
            return false;
        }

        MealAction eat = EatOf(controller);
        EatContext context = new EatContext { Eat = eat, Controller = controller };
        if (WorldActionService.Request(WorldActionKind.SharedMeal, "", SharedMealSync.AreaName, SharedMealSync.TargetOf(eat.Uuid + "#eat"), eat.Serialize(), context))
        {
            s_PendingEat = context;
            Requested++;
            LastAction = $"asked the host: {eat}";
            SharedMealSync.Note($"Asked the host to start eating: {eat}.");
        }

        return false;
    }

    private static MealAction EatOf(SharedMealController controller)
    {
        SharedMealSync.Running running = SharedMealSync.Current;
        MealAction eat = SharedMealSync.TableOf(controller);
        eat.Kind = MealAction.Op.Eat;
        eat.Uuid = running?.Uuid ?? SharedMealSync.UuidOf(SharedMealSync.Manager);
        eat.Venue = running?.Venue ?? controller.Location?.Config?.LocationNameKey ?? "";
        eat.Runner = LocalActor;
        eat.RunnerName = SharedMealSync.LocalName;
        if (running != null)
        {
            eat.Guests.AddRange(running.Guests);
        }

        eat.Seated.AddRange(SharedMealSync.PlayersAtTable(controller.Location));
        return eat;
    }

    /// <summary>Postfix: the host's own player started eating: the household's dishes are eaten on every game; the others at the table sit.</summary>
    public static void AfterEat(SharedMealController controller)
    {
        if (s_Granting || controller == null || !SharedMealSync.RunHere || !WorldActionService.IsAuthorityFor(""))
        {
            return;
        }

        MealAction eat = EatOf(controller);
        NoteEating(eat);
        AnnounceHere(eat);
    }

    private static void NoteEating(MealAction eat)
    {
        SharedMealSync.Running running = SharedMealSync.Current;
        if (running != null && running.Uuid == eat.Uuid)
        {
            running.Eating = true;
            running.Seated.Clear();
            running.Seated.AddRange(eat.Seated);
        }
    }

    // ------------------------------------------------------------------ the game's side: the end

    /// <summary>Postfix of <c>SharedMealController.ReleaseNPCs</c> on the runner's game: the guests are free; the meal's end is told.</summary>
    public static void AfterRelease(SharedMealController controller)
    {
        if (!SharedMealSync.RunHere)
        {
            return;
        }

        SharedMealSync.Running running = SharedMealSync.Current;
        MealAction end = SharedMealSync.EndOf(controller, running != null && running.Eating ? MealAction.EndReason.Eaten : MealAction.EndReason.Cancelled);
        if (SharedMealSync.EndTold(end.Uuid))
        {
            return;
        }

        SharedMealSync.NoteEndTold(end.Uuid);
        TellEnd(end);
    }

    /// <summary>
    /// Prefix of <c>SharedMealManager.ClearSharedMealState</c> (not this mod's repeat): a meal that ends here without its end told
    /// yet is told now (the runner's meal ended before the guests were released; the test aid's quick meal).
    /// </summary>
    public static void BeforeClear(SharedMealManager manager, MealEndReason reason)
    {
        if (manager == null || SharedMealSync.Applying || !SharedMealSync.Shared)
        {
            SharedMealSync.ResetRunnerState();
            return;
        }

        string uuid = SharedMealSync.UuidOf(manager);
        bool runHere = SharedMealSync.RunHere;
        bool quickMeal = !runHere && SharedMealSync.Current == null && reason == MealEndReason.Completed && manager.SharedMealQueued && manager.Controller != null;
        if ((runHere || quickMeal) && !SharedMealSync.EndTold(uuid))
        {
            SharedMealSync.Running running = SharedMealSync.Current;
            MealAction end = SharedMealSync.EndOf(manager.Controller,
                quickMeal || (running != null && running.Eating) ? MealAction.EndReason.Eaten : MealAction.EndReason.Cancelled);
            end.Uuid = uuid;
            SharedMealSync.NoteEndTold(uuid);
            TellEnd(end);
        }

        SharedMealSync.ResetRunnerState();
    }

    private static void TellEnd(MealAction end)
    {
        if (WorldActionService.LocalIsHost)
        {
            // The host's own meal: its game ends it (guests, cravings, the queue); the others are told
            SharedMealSync.ClearRunning(0);
            AnnounceHere(end);
            return;
        }

        SharedMealSync.Note($"This game's meal is over, telling the host: {end}.");
        SharedMealSync.ClearRunning(0);
        Tell(end);
    }

    // ------------------------------------------------------------------ the host

    private static string Check(WorldAction action, MealAction meal, out string code)
    {
        code = null;
        SharedMealManager manager = SharedMealSync.Manager;
        if (manager == null)
        {
            code = WorldAction.Reasons.NoAuthority;
            return "no world loaded on the host";
        }

        string uuid = SharedMealSync.UuidOf(manager);
        switch (meal.Kind)
        {
            case MealAction.Op.Invite:
                if (manager.SharedMealQueued && uuid != meal.Replaces)
                {
                    code = WorldAction.Reasons.NotReady;
                    return $"a meal is planned already: {SharedMealSync.VenueName(manager.QueuedSharedMealLocationConfig?.LocationNameKey)} on {manager.QueuedSharedMealDate}";
                }

                if (SharedMealSync.VenueConfig(meal.Venue) == null || meal.Guests.Count == 0 || meal.Guests.Any(g => SharedMealSync.GuestConfig(g) == null))
                {
                    code = WorldAction.Reasons.Unknown;
                    return "no such venue or guest here";
                }

                if (Singleton<TotS.DateTime.DateTimeManager>.Instance.CurrentDateTime.Date.CompareTo(meal.Date) > 0)
                {
                    code = WorldAction.Reasons.NotAllowed;
                    return $"its day {meal.Date} is past";
                }

                return null;

            case MealAction.Op.Start:
                if (!manager.SharedMealQueued || uuid != meal.Uuid || manager.QueuedSharedMealLocationConfig?.LocationNameKey != meal.Venue)
                {
                    code = WorldAction.Reasons.Gone;
                    return "that meal is not planned any more";
                }

                if (!SharedMealSync.IsToday(manager.QueuedSharedMealDate))
                {
                    code = WorldAction.Reasons.NotReady;
                    return $"the meal is on {manager.QueuedSharedMealDate}, not today";
                }

                SharedMealSync.Running running = SharedMealSync.Current;
                if (running != null && running.Actor != action.RequesterActor)
                {
                    code = WorldAction.Reasons.NotReady;
                    return $"{running.Name} runs the meal";
                }

                string elsewhere = SharedMealHome.RefusalFor(action.RequesterActor, meal.Uuid);
                if (elsewhere != null)
                {
                    code = HomeRules.RefusedCode; // A-18e: the requester's game shows another home than the meal's
                    return elsewhere;
                }

                foreach (string guest in meal.Guests)
                {
                    NpcSync.Talker talker = NpcSync.TalkerOf(guest);
                    if (talker != null && talker.Actor != action.RequesterActor)
                    {
                        code = WorldAction.Reasons.NotReady;
                        return $"{talker.Name} is talking to {SharedMealSync.GuestName(guest)}";
                    }
                }

                return null;

            case MealAction.Op.Eat:
                if (SharedMealSync.Current == null || SharedMealSync.Current.Actor != action.RequesterActor)
                {
                    code = WorldAction.Reasons.Unknown;
                    return "this player does not run the meal";
                }

                List<ulong> gone = GoneDishes(action, meal);
                if (gone.Count > 0)
                {
                    code = WorldAction.Reasons.Gone;
                    return "gone: " + string.Join(",", gone);
                }

                return null;

            default:
                return null; // the table and the end are told
        }
    }

    /// <summary>The table's dishes another player holds now on the host (its own player's inventories, another player's record).</summary>
    private static List<ulong> GoneDishes(WorldAction action, MealAction eat)
    {
        List<ulong> gone = new List<ulong>();
        if (!Singleton<GameInventoryManager>.TryGetInstance(out GameInventoryManager manager))
        {
            return gone;
        }

        string requester = WorldActionService.UserIdOf(action.RequesterActor);
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        foreach (MealAction.Dish dish in eat.Dishes)
        {
            Item item = ForagePickHandler.FindItem(dish.Id);
            if (item == null)
            {
                continue; // the requester's own new meal the host has not heard of yet
            }

            if (manager.TryGetInventory(item, out GameInventory held) && !StorageMoveHandler.IsHousehold(manager, held))
            {
                gone.Add(dish.Id); // in the host's own player's inventory
                continue;
            }

            if (players != null && players.AllPlayerData.Any(p => p != null && p.HasInventory &&
                    !string.Equals(p.UserID, requester, StringComparison.OrdinalIgnoreCase) && p.Inventory.AllIds.Contains(dish.Id)))
            {
                gone.Add(dish.Id);
            }
        }

        return gone;
    }

    public string Validate(WorldAction action, out string reasonCode)
    {
        MealAction meal;
        try
        {
            meal = MealAction.Deserialize(action.Data);
        }
        catch (Exception e)
        {
            reasonCode = WorldAction.Reasons.Unknown;
            return "unreadable: " + e.Message;
        }

        return Check(action, meal, out reasonCode);
    }

    public byte[] Apply(WorldAction request)
    {
        MealAction meal = MealAction.Deserialize(request.Data);
        meal.Runner = request.RequesterActor;
        meal.RunnerName = request.RequesterName;
        switch (meal.Kind)
        {
            case MealAction.Op.Invite:
                SharedMealHome.Set(meal.Uuid, meal.Home);
                SharedMealSync.Note(SharedMealSync.Queue(meal));
                if (meal.Invited.Count > 0 || meal.PlannerId.Length > 0)
                {
                    // A-20: the planner is the requester; the players invited get their letters from the host
                    meal.PlannerId = WorldActionService.UserIdOf(request.RequesterActor) ?? meal.PlannerId;
                    MealInvites.Set(meal);
                    MealInvites.SendLetters(meal);
                }

                break;

            case MealAction.Op.Answer:
                MealInvites.ApplyAnswer(meal); // A-20
                break;

            case MealAction.Op.Start:
                SharedMealSync.SetRunning(meal, request.RequesterActor, request.RequesterName);
                break;

            case MealAction.Op.Table:
                if (SharedMealSync.Current != null && SharedMealSync.Current.Actor == request.RequesterActor)
                {
                    SharedMealSync.Current.Dishes = meal.Dishes.Count;
                    SharedMealSync.ShowTable(meal);
                }

                break;

            case MealAction.Op.Eat:
                EatHere(meal, mine: false);
                break;

            case MealAction.Op.End:
                SharedMealSync.ApplyEnd(meal);
                break;
        }

        DecidedForOthers++;
        LastAction = $"done here for {request.RequesterName}: {meal}";
        SharedMealSync.Note($"Done here for {request.RequesterName}: {meal}.");
        return meal.Serialize();
    }

    /// <summary>
    /// Every game but the runner's: the household's dishes (any of the table's this game holds in a household inventory) are
    /// eaten; the players at the table sit down.
    /// </summary>
    private static void EatHere(MealAction eat, bool mine)
    {
        NoteEating(eat);
        if (mine)
        {
            return;
        }

        if (Singleton<GameInventoryManager>.TryGetInstance(out GameInventoryManager manager) && Singleton<ItemManager>.TryGetInstance(out ItemManager items))
        {
            int eaten = 0;
            foreach (MealAction.Dish dish in eat.Dishes)
            {
                Item item = ForagePickHandler.FindItem(dish.Id);
                if (item != null && manager.TryGetInventory(item, out GameInventory held) && StorageMoveHandler.IsHousehold(manager, held))
                {
                    held.Remove(item);
                    items.DestroyItem(item);
                    eaten++;
                }
            }

            if (eaten > 0)
            {
                SharedMealSync.NoteHouseholdEaten(eaten);
                SharedMealSync.Note($"{eaten} of {eat.RunnerName}'s dishes came from the household: eaten here too.");
            }
        }

        MealAction.Seat seat = eat.Seated.FirstOrDefault(s => s.Actor == LocalActor);
        if (seat != null)
        {
            SharedMealSync.SitDown(eat, seat);
        }
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        if (result.DoneByActor == LocalActor)
        {
            return; // the host: did it here already (its own, or the requester's in Apply)
        }

        MealAction meal = MealAction.Deserialize(result.Data);
        bool mine = result.RequesterActor != 0 && result.RequesterActor == LocalActor;
        if (mine && s_TimedOut.TryGetValue(result.RequestID, out object late))
        {
            s_TimedOut.Remove(result.RequestID);
            GrantedLate++;
            SharedMealSync.Note($"{meal}: the host's answer came after this game had given up on it.");
            ApplyLate(meal, late);
        }

        string who = result.IsAuthorityOwn ? result.DoneByName : result.RequesterName;
        switch (meal.Kind)
        {
            case MealAction.Op.Invite:
                SharedMealHome.Set(meal.Uuid, meal.Home);
                SharedMealSync.Note(SharedMealSync.Queue(meal));
                MealInvites.Set(meal); // A-20: the players invited
                break;

            case MealAction.Op.Answer:
                if (!mine)
                {
                    MealInvites.ApplyAnswer(meal); // A-20
                }

                break;

            case MealAction.Op.Start:
                SharedMealSync.SetRunning(meal, meal.Runner != 0 ? meal.Runner : result.DoneByActor, string.IsNullOrEmpty(meal.RunnerName) ? who : meal.RunnerName);
                break;

            case MealAction.Op.Table:
                if (!mine)
                {
                    if (SharedMealSync.Current != null)
                    {
                        SharedMealSync.Current.Dishes = meal.Dishes.Count;
                    }

                    SharedMealSync.ShowTable(meal);
                }

                break;

            case MealAction.Op.Eat:
                EatHere(meal, mine);
                break;

            case MealAction.Op.End:
                if (mine)
                {
                    SharedMealSync.ClearRunning(0);
                }
                else
                {
                    SharedMealSync.ApplyEnd(meal);
                }

                break;
        }

        if (!mine)
        {
            AppliedFromOthers++;
            LastAction = $"applied ({who}): {meal}";
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        GrantedHere++;
        MealAction meal = MealAction.Deserialize(result.Data);
        switch (requestContext)
        {
            case InviteContext:
                LastAction = $"planned after the host's answer: {meal}";
                break;

            case StartContext start:
                if (s_PendingStart == start)
                {
                    s_PendingStart = null;
                }

                GrantStart(meal, start);
                break;

            case EatContext eat:
                if (s_PendingEat == eat)
                {
                    s_PendingEat = null;
                }

                GrantEat(meal, eat);
                break;
        }
    }

    private static void GrantStart(MealAction meal, StartContext start)
    {
        SharedMealSync.ResetRunnerState();
        SharedMealSync.SetRunning(meal, LocalActor, SharedMealSync.LocalName);
        if (start.Location == null || !start.Location.isActiveAndEnabled || start.Prompt == null || !start.Prompt.isActiveAndEnabled)
        {
            SharedMealSync.Note($"{meal}: granted, but the start prompt is gone; giving the meal up.");
            GiveUp(meal);
            return;
        }

        s_Granting = true;
        try
        {
            start.Location.PromptConfirm(start.Prompt);
        }
        catch (Exception e)
        {
            Debug.LogError($"[SharedMeal] {meal}: the game's start failed: {e}");
        }
        finally
        {
            s_Granting = false;
        }

        LastAction = $"running the meal after the host's grant: {meal}";
        SharedMealSync.Note($"The host granted the meal at {SharedMealSync.VenueName(meal.Venue)}: the guests come to the table.");
    }

    private static void GrantEat(MealAction meal, EatContext eat)
    {
        SharedMealController controller = eat.Controller;
        if (controller == null || controller != SharedMealSync.Manager?.Controller || !controller.EnoughMealsOnTable())
        {
            SharedMealSync.Note($"{meal}: granted, but the table changed meanwhile; Start Meal again.");
            return;
        }

        NoteEating(meal);
        s_Granting = true;
        try
        {
            controller.EnterCutsceneState();
        }
        catch (Exception e)
        {
            Debug.LogError($"[SharedMeal] {meal}: the game's Start Meal failed: {e}");
        }
        finally
        {
            s_Granting = false;
        }

        LastAction = $"eating after the host's grant: {meal}";
        SharedMealSync.Note("The host granted Start Meal: the meal's cutscene.");
    }

    /// <summary>A start this game cannot use any more: the meal goes back to the household (the bell rings again).</summary>
    private static void GiveUp(MealAction meal)
    {
        MealAction end = new MealAction
        {
            Kind = MealAction.Op.End,
            Reason = MealAction.EndReason.Left,
            Uuid = meal.Uuid,
            Venue = meal.Venue,
            Runner = LocalActor,
            RunnerName = SharedMealSync.LocalName,
        };

        end.Guests.AddRange(meal.Guests);
        SharedMealSync.ClearRunning(0);
        Tell(end);
    }

    private static void ApplyLate(MealAction meal, object context)
    {
        switch (context)
        {
            case StartContext:
                // Granted after this game gave up: the meal goes back
                GiveUp(meal);
                break;

            case EatContext eat:
                GrantEat(meal, eat);
                break;
        }
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        bool timedOut = refusal.ReasonCode == WorldAction.Reasons.NoAnswer;
        if (timedOut && requestContext != null && !(requestContext is InviteContext))
        {
            s_TimedOut[refusal.RequestID] = requestContext;
        }

        string why = $"{refusal.ReasonCode} ({refusal.Reason}" + (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        switch (requestContext)
        {
            case InviteContext invite:
                RefusedHere++;
                LastRefusal = $"{invite.Invite}: {why}";
                SharedMealSync.Note($"This player's invitation was refused: {LastRefusal}.");
                SharedMealSync.PlayFailedSound();
                break;

            case StartContext start:
                if (s_PendingStart == start)
                {
                    s_PendingStart = null;
                }

                RefusedHere++;
                LastRefusal = $"the meal: {why}";
                SharedMealSync.Note($"This player's start of the meal was refused: {why}.");
                if (start.Location != null && start.Prompt != null && start.Prompt.isActiveAndEnabled)
                {
                    Cancel(start.Location, start.Prompt);
                }
                else
                {
                    SharedMealSync.PlayFailedSound();
                }

                break;

            case EatContext eat:
                if (s_PendingEat == eat)
                {
                    s_PendingEat = null;
                }

                RefusedHere++;
                LastRefusal = $"Start Meal: {why}";
                SharedMealSync.Note($"This player's Start Meal was refused: {why}.");
                SharedMealSync.PlayFailedSound();
                if (refusal.ReasonCode == WorldAction.Reasons.Gone)
                {
                    TakeOffTable(eat.Controller, refusal.Reason);
                }

                break;

            case null:
                SharedMealSync.Note($"The host did not take this game's news of the meal: {why}.");
                break;
        }
    }

    /// <summary>A refused Start Meal: the dishes another player took meanwhile leave this game's table.</summary>
    private static void TakeOffTable(SharedMealController controller, string reason)
    {
        if (controller?.m_MealsOnTable == null || reason == null || !reason.StartsWith("gone: ", StringComparison.Ordinal))
        {
            return;
        }

        HashSet<ulong> gone = new HashSet<ulong>();
        foreach (string part in reason.Substring(6).Split(','))
        {
            if (ulong.TryParse(part.Trim(), out ulong id))
            {
                gone.Add(id);
            }
        }

        foreach (KeyValuePair<Placeable, Item> pair in controller.m_MealsOnTable.Where(p => p.Value != null && gone.Contains(p.Value.ID)).ToList())
        {
            controller.m_MealsOnTable.Remove(pair.Key);
            controller.UnsubscribeMealPlaceable(pair.Key);
            try
            {
                pair.Value.SwitchToNullContext();
            }
            catch (Exception e)
            {
                Debug.LogWarning("[SharedMeal] Could not take a dish off the table: " + e.Message);
            }

            SharedMealSync.Note($"{ShopSync.NameOf(pair.Value)} {pair.Value.ID} left the table: another player took it meanwhile.");
        }

        controller.MealRemovedUpdateParticipantsOpinions();
        controller.OnMealsChanged();
    }
}
