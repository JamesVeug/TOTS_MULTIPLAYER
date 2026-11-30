using System;
using System.IO;
using System.Text;

namespace Multiplayer;

/// <summary>What a world action does. Each kind has one <see cref="IWorldActionHandler"/>.</summary>
public enum WorldActionKind : byte
{
    None = 0,

    /// <summary>Pick a forageable (G-13): its plant goes for everyone, the item to the picker's backpack.</summary>
    ForagePick = 1,

    /// <summary>
    /// Move items into, out of or between the household's inventories (storage, pantry, chicken trough...), or throw them
    /// away from one (G-15, <see cref="StorageMoveHandler"/>). A global action: no area, the host decides.
    /// </summary>
    StorageMove = 2,

    /// <summary>
    /// Give items from one player's backpack to another player's (G-16, <see cref="GiftHandler"/>). A global action: the host
    /// checks the giver has them and the receiver has room, and moves them between the two players' records.
    /// </summary>
    Gift = 3,

    /// <summary>
    /// Plant a seed in a garden bed (G-17, <see cref="GardenPlantHandler"/>): the bed's area authority makes the plant (in its
    /// own ID range) and everyone shows it; the seed came out of the planter's own seed bag.
    /// </summary>
    GardenPlant = 4,

    /// <summary>
    /// Water a garden bed (G-17, <see cref="GardenWaterHandler"/>): a few frames of the can's pour, added by the bed's area
    /// authority; every game takes the bed's new water level. The can's own water stays each player's.
    /// </summary>
    GardenWater = 5,

    /// <summary>
    /// Harvest a ripe plant, or dig one up with the removal tool (G-17, <see cref="GardenHarvestHandler"/>): the bed's area
    /// authority decides, the produce goes to the harvester's backpack.
    /// </summary>
    GardenHarvest = 6,

    /// <summary>
    /// A garden bed's state after a date change (G-17, <see cref="GardenDayHandler"/>): its water and its plants' growth as
    /// the bed's area authority grew them. Only announced; nobody asks for it.
    /// </summary>
    GardenDay = 7,

    /// <summary>
    /// Take a placeable out of a household inventory into a player's hand in decorate mode (G-18, <see cref="DecorTakeHandler"/>).
    /// A global action: the host decides, the first to ask gets it.
    /// </summary>
    DecorTake = 8,

    /// <summary>
    /// Put a placeable at a place in the world: placed from the hand, or moved (G-18, <see cref="DecorPlaceHandler"/>), decided
    /// by the authority of the area the place is in.
    /// </summary>
    DecorPlace = 9,

    /// <summary>
    /// Put a placeable away into a household inventory, from the world or the hand (G-18, <see cref="DecorStashHandler"/>). A
    /// global action: the host decides.
    /// </summary>
    DecorStash = 10,

    /// <summary>
    /// A forage spawner's refresh at a date or season change (G-19, BUG-61, <see cref="ForageRefreshHandler"/>): its new
    /// forageables as the area's authority drew them. Only announced; every other game skips its own refresh.
    /// </summary>
    ForageRefresh = 11,

    /// <summary>
    /// Buy stock items from a shop (A-04, <see cref="ShopBuyHandler"/>). A global action: the shops' stock is the host's, so
    /// the host decides; the coins are the buyer's own.
    /// </summary>
    ShopBuy = 12,

    /// <summary>
    /// A shop's stock after the host's date change or restock (A-04, BUG-63, <see cref="ShopRestockHandler"/>). Only
    /// announced; every other game skips its own restock and takes the host's.
    /// </summary>
    ShopStock = 13,

    /// <summary>
    /// A styling screen's commit: a style category's shape and colour saved on some of the home's surfaces, maybe everywhere,
    /// and the category's universal style (A-12, <see cref="StylingHandler"/>). A global action: the host orders the changes;
    /// the player's own game has made it already.
    /// </summary>
    Styling = 14,

    /// <summary>
    /// Cooking (A-06, <see cref="CookingHandler"/>): a player starts or ends cooking at a kitchen (one cook at a time), takes a
    /// meal's ingredients or a seasoning out of the pantry, or stores a meal there. A global action: the host decides the
    /// kitchen and the household; the meal and its minigames are the cook's game's.
    /// </summary>
    Cooking = 15,

    /// <summary>
    /// A fishing location's fish shadows as its area's authority has them (A-07, <see cref="FishingSpotsHandler"/>): their fish,
    /// places, holders and the location's catch count. Only announced; every other game skips its own spawning and takes these.
    /// </summary>
    FishingSpots = 16,

    /// <summary>
    /// A fisher's claim on a fish shadow, its release or retirement (landed or got away), or a request for a location's state
    /// (A-07, <see cref="FishingHandler"/>), decided by the area's authority: a shadow is one fisher's at a time.
    /// </summary>
    Fishing = 17,

    /// <summary>
    /// An unlock (A-11, <see cref="UnlockHandler"/>): a key the game's <c>UnlockManager</c> was asked to unlock on some game.
    /// A global action told, not asked: the unlocking game has done it, the host repeats a client's, every game repeats it.
    /// </summary>
    Unlock = 18,

    /// <summary>
    /// Village points, the fellowship meter (A-03, <see cref="VillagePointsHandler"/>): the household's. A global action told,
    /// not asked: the earning game has added them, the host adds a client's and announces its total, every game takes it.
    /// </summary>
    VillagePoints = 19,

    /// <summary>
    /// A player starts or ends talking to a villager (A-02, <see cref="NpcTalkHandler"/>): one talker per villager, and the
    /// talker's game drives the villager for the dialogue. A global action: the host decides.
    /// </summary>
    NpcTalk = 20,

    /// <summary>
    /// A shared meal (A-08, <see cref="SharedMealHandler"/>): the household's one queued meal, who runs it (their game drives the
    /// guests), the runner's table shown on the other games, the household's dishes it eats, its end. A global action: the host
    /// decides the meal and who runs it; the runner's game plays the meal.
    /// </summary>
    SharedMeal = 21,

    /// <summary>
    /// Quests and the story (A-01, <see cref="QuestHandler"/>): the host's story is everyone's. A client asks the host to start,
    /// complete, reset or cancel a quest, tells it a global its dialogue set, or asks for its whole story; the host does it with
    /// the game's own code and tells everyone the quest changes and globals it made, in order, with the player who caused them.
    /// The host also tells its own changes as they happen. A global action: the host decides.
    /// </summary>
    Quest = 22,

    /// <summary>
    /// Friendship with a villager (A-21, <see cref="FriendshipHandler"/>): the household's, one value for everyone. A global
    /// action told, not asked: the game whose player gained it has added it, the host adds a client's and announces the
    /// villager's XP, every game takes it.
    /// </summary>
    Friendship = 23,

    /// <summary>
    /// A tale's letter (A-18a, <see cref="Multiplayer.TaleLetterHandler"/>): a story step sent it to the acting player's
    /// mailbox; every other player gets a copy (the gift's personal items, no points), in their mailbox or their record. A
    /// global action told, not asked.
    /// </summary>
    TaleLetter = 24,

    /// <summary>
    /// A story reward's recipes (A-18b, <see cref="Multiplayer.StoryRecipeHandler"/>): the recipes are each player's, so the
    /// recipes a story script's reward gave the acting player are given to every other player who lacks them. A global action
    /// told, not asked.
    /// </summary>
    StoryRecipe = 25,

    /// <summary>
    /// Homes (A-18b, <see cref="Multiplayer.HomeHandler"/>): which home a player's game shows (told), a copy of a home the host
    /// keeps for a game about to show it (asked), a new home a player made (asked). Global: the host decides.
    /// </summary>
    Home = 26,

    /// <summary>
    /// A letter one player wrote to another (A-19, <see cref="Multiplayer.PlayerLetterHandler"/>): the host puts it into the
    /// recipient's mailbox (its own, a record's, a client's game). A global action told, not asked.
    /// </summary>
    PlayerLetter = 27,
}

/// <summary>Where a world action is in the request, apply, broadcast round (backlog G-13, <see cref="RealtimeService.WorldActionService"/>).</summary>
public enum WorldActionStage : byte
{
    /// <summary>A player asks the area's authority to do it.</summary>
    Request = 1,

    /// <summary>The area's authority did it: every game with the area applies it.</summary>
    Done = 2,

    /// <summary>The area's authority (or the host) refused it.</summary>
    Refused = 3,
}

/// <summary>
/// One change to an area of the world that the area's authority decides (backlog G-13; the rule is in
/// <c>docs/systems/14-authority-and-areas.md</c>, "How a player acts on an area it does not own", and the helper in
/// <c>docs/systems/16-world-actions.md</c>). The same object travels as the request, the result and the refusal.
/// <code>
/// [format: byte = 1][kind: byte][stage: byte][area key: string][area name: string][target: uint64]
/// [request ID: int32][requester actor: int32][requester name: string][done by actor: int32][done by name: string]
/// [hops: byte][to owner: bool][reason code: string][reason: string][data length: int32][data]
/// </code>
/// </summary>
public sealed class WorldAction
{
    private const byte Format = 2;

    /// <summary>Refusal codes every handler can use (<see cref="ReasonCode"/>).</summary>
    public static class Reasons
    {
        /// <summary>The target is no longer there (someone else got it first).</summary>
        public const string Gone = "gone";

        /// <summary>The target is there but cannot take this action now (a forageable not ready).</summary>
        public const string NotReady = "notReady";

        /// <summary>The player has no room for what the action gives (or the target inventory is full).</summary>
        public const string NoRoom = "noRoom";

        /// <summary>The game does not allow it (an item that does not belong in that inventory).</summary>
        public const string NotAllowed = "notAllowed";

        /// <summary>The player does not hold what the action gives away (a gift of items not in their backpack, G-16).</summary>
        public const string NotOwned = "notOwned";

        /// <summary>Nobody could decide the area in time (the host's load, an owner's grant).</summary>
        public const string NoAuthority = "noAuthority";

        /// <summary>The game asked does not decide the area (any more): the host asks the area's authority again.</summary>
        public const string NotAuthority = "notAuthority";

        /// <summary>No answer came in time.</summary>
        public const string NoAnswer = "noAnswer";

        /// <summary>No handler for the kind on the authority's game.</summary>
        public const string Unknown = "unknown";
    }

    public WorldActionKind Kind;
    public WorldActionStage Stage = WorldActionStage.Request;

    /// <summary>
    /// The area's scene key (the lower-cased scene path, as in <c>StreamingManager.m_Scenes</c>). Empty for a global action
    /// (the household's inventories, G-15): the host decides it.
    /// </summary>
    public string AreaKey = "";

    public bool IsGlobal => string.IsNullOrEmpty(AreaKey);

    /// <summary>The area's name, for logs (World_1_3).</summary>
    public string AreaName = "";

    /// <summary>What the action is done to: an item ID for the item actions.</summary>
    public ulong Target;

    /// <summary>The requester's number for its request (0 for an action the authority did on its own).</summary>
    public int RequestID;

    /// <summary>The player who asked (0 for an action the authority did on its own).</summary>
    public int RequesterActor;
    public string RequesterName = "";

    /// <summary>The game that decided and did it (in a <see cref="WorldActionStage.Done"/> or refusal).</summary>
    public int DoneByActor;
    public string DoneByName = "";

    /// <summary>How often the host has routed this request (it re-routes when an owner says it no longer decides the area).</summary>
    public byte Hops;

    /// <summary>The host passed this request on to the area's owner: the owner takes the host's word that it decides it.</summary>
    public bool ToOwner;

    /// <summary>A refusal's code (<see cref="Reasons"/>) and its text, for logs.</summary>
    public string ReasonCode = "";
    public string Reason = "";

    /// <summary>The handler's own data: what the request asks, or what the authority did.</summary>
    public byte[] Data = Array.Empty<byte>();

    /// <summary>
    /// The home the action changes (A-18b, <see cref="HomeRules"/>): "" for the host's (the game's own), a player's user ID for
    /// theirs, null for an action that changes no home. The actor's game shows that home; a game that shows another one does
    /// not apply the result (its copy of that home is fetched afresh when it shows it), and the game that decides it refuses
    /// it unless the edit rule holds.
    /// </summary>
    public string Home;

    public bool IsHomeAction => Home != null;

    public bool IsAuthorityOwn => RequesterActor == 0;

    public WorldAction Clone()
    {
        WorldAction copy = (WorldAction)MemberwiseClone();
        copy.Data = Data == null ? Array.Empty<byte>() : (byte[])Data.Clone();
        return copy;
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write((byte)Kind);
            writer.Write((byte)Stage);
            writer.Write(AreaKey ?? "");
            writer.Write(AreaName ?? "");
            writer.Write(Target);
            writer.Write(RequestID);
            writer.Write(RequesterActor);
            writer.Write(RequesterName ?? "");
            writer.Write(DoneByActor);
            writer.Write(DoneByName ?? "");
            writer.Write(Hops);
            writer.Write(ToOwner);
            writer.Write(ReasonCode ?? "");
            writer.Write(Reason ?? "");
            byte[] data = Data ?? Array.Empty<byte>();
            writer.Write(data.Length);
            writer.Write(data);
            writer.Write(Home != null);
            if (Home != null)
            {
                writer.Write(Home);
            }
        }

        return stream.ToArray();
    }

    public static WorldAction Deserialize(byte[] bytes)
    {
        using MemoryStream stream = new MemoryStream(bytes ?? Array.Empty<byte>());
        using BinaryReader reader = new BinaryReader(stream, Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"world action format {format}, expected {Format}");
        }

        WorldAction action = new WorldAction
        {
            Kind = (WorldActionKind)reader.ReadByte(),
            Stage = (WorldActionStage)reader.ReadByte(),
            AreaKey = reader.ReadString(),
            AreaName = reader.ReadString(),
            Target = reader.ReadUInt64(),
            RequestID = reader.ReadInt32(),
            RequesterActor = reader.ReadInt32(),
            RequesterName = reader.ReadString(),
            DoneByActor = reader.ReadInt32(),
            DoneByName = reader.ReadString(),
            Hops = reader.ReadByte(),
            ToOwner = reader.ReadBoolean(),
            ReasonCode = reader.ReadString(),
            Reason = reader.ReadString(),
        };

        int length = reader.ReadInt32();
        action.Data = length > 0 ? reader.ReadBytes(length) : Array.Empty<byte>();
        action.Home = reader.ReadBoolean() ? reader.ReadString() : null;
        return action;
    }

    /// <summary>For logs: "ForagePick of item 4294967401 in World_1_3, request 3 from Player2" ("in the household" for a storage move).</summary>
    public override string ToString()
    {
        string who = IsAuthorityOwn ? (string.IsNullOrEmpty(DoneByName) ? "" : $" by {DoneByName}") : $", request {RequestID} from {RequesterName}";
        string home = Home == null ? "" : Home.Length == 0 ? " (the host's home)" : $" ({Home}'s home)";
        return $"{Kind} of item {Target} in {(string.IsNullOrEmpty(AreaName) ? AreaKey : AreaName)}{home}{who}";
    }
}

/// <summary>
/// The game-specific half of one kind of world action (backlog G-13; <c>docs/systems/16-world-actions.md</c>). The
/// <see cref="RealtimeService.WorldActionService"/> does the routing; a handler does what only the game knows: whether the
/// action can be done now, the change to the world, and what the player who asked gets.
/// </summary>
public interface IWorldActionHandler
{
    WorldActionKind Kind { get; }

    /// <summary>
    /// On the area's authority, against its live objects: null when the action can be done now, else a refusal
    /// (<paramref name="reasonCode"/> from <see cref="WorldAction.Reasons"/> and a text for logs).
    /// </summary>
    string Validate(WorldAction action, out string reasonCode);

    /// <summary>
    /// On the area's authority, after <see cref="Validate"/>: does the world half of the action with the game's own code
    /// (never the requester's half: that is <see cref="Grant"/>, on the requester's game) and returns what the other games
    /// need to repeat it (<see cref="WorldAction.Data"/> of the result).
    /// </summary>
    byte[] Apply(WorldAction request);

    /// <summary>
    /// On every game that receives a result, the authority's own included: repeats the world half if this game has the
    /// target and has not done it yet. Must be safe to call more than once.
    /// </summary>
    void ApplyResult(WorldAction result);

    /// <summary>On the requester's game, before <see cref="ApplyResult"/>: the requester's half (the picked item).</summary>
    void Grant(WorldAction result, object requestContext);

    /// <summary>On the requester's game: the request was refused (or no answer came). Shows it the way the game would.</summary>
    void OnRefused(WorldAction refusal, object requestContext);
}

/// <summary>
/// A handler whose requester can still get its share when the authority's result comes after the requester gave up on it
/// (E-6.2, BUG-89): the requester counted it refused at <see cref="RealtimeService.WorldActionService.RequestTimeoutSeconds"/>
/// (<see cref="IWorldActionHandler.OnRefused"/> with <see cref="WorldAction.Reasons.NoAnswer"/>), but the authority did it, and
/// the world half is applied everywhere. A handler without it (gifts, purchases, cooking, meals) has its own late path in
/// <see cref="IWorldActionHandler.ApplyResult"/>, or none.
/// </summary>
public interface IWorldActionLateGrant
{
    /// <summary>
    /// On the requester's game, before <see cref="IWorldActionHandler.ApplyResult"/>, as <see cref="IWorldActionHandler.Grant"/>:
    /// gives the requester its share now, or lets go of what the result holds for it (a villager it no longer talks to).
    /// </summary>
    void GrantLate(WorldAction result, object requestContext);
}
