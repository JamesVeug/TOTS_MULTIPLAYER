using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using TotS;
using TotS.Decoration;
using TotS.Items;
using TotS.SaveGame;
using TotS.Streaming;
using TotS.Styling;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// Which home this game shows (A-18b, <c>docs/systems/22-homes.md</c>), laid over the game's own. The game's own home (the
/// <b>base</b>: the world tiles' placed items inside the homestead, <c>HouseInterior</c>'s buffer, the Storage, Pantry and
/// ChickenTrough, <c>StylingManager</c>'s universal styles) is the host's, and every game's blocks keep holding it whatever this
/// game shows, so the host's save, a join snapshot and an area copy are the host's home as an unmodded game would write them.
/// Another player's home (<see cref="HomeRecord"/>, in their record) is shown over it:
/// <list type="bullet">
/// <item><b>Placed items</b> (furniture, garden beds, plants, outdoor decorations inside <c>HomeDecorationHomesteadBoundary</c>):
/// the base's are switched off (their objects inactive, still the tiles' items, so the tiles still write them); the shown
/// home's are made with the game's <c>Item.SwitchContext</c> in the context they kept and put in place with decorating's
/// calls (G-18), and left out of every tile's write (<see cref="BeforeSceneWrite"/>). A home not shown keeps its items in the
/// <c>ItemManager</c> as an unloaded tile keeps its own: in their placed context with no object, so a bed keeps growing
/// (A-18b's first question).</item>
/// <item><b>The interior</b>: <c>HouseInterior</c> is unloaded and loaded again with the shown home's buffer; its buffer field
/// keeps the base's all the while, but for the load's read.</item>
/// <item><b>The stores and universal styles</b>: the game's inventories and styles hold the shown home's; their writes write the
/// base's.</item>
/// </list>
/// In a room every game shows the home its player chose; a client fetches the host's copy of a home before it shows it
/// (<see cref="HomeHandler"/>), and its own copy of the host's home before it shows that again (it applies only the changes of
/// the home it shows, <see cref="HomeRules"/>).
/// </summary>
internal static class HomeLayer
{
    /// <summary>The home's interior scenes' keys begin with this (<c>HouseInterior</c>, <c>HouseInterior_Room03</c>).</summary>
    public const string InteriorPrefix = "assets/tots/scenes/world/houseinterior";

    /// <summary>The stores that are each home's (the user, 2026-11-27: everything per home).</summary>
    public static readonly string[] StoreIds =
    {
        GameInventoryManager.kStorageInventoryID,
        GameInventoryManager.kPantryInventoryID,
        GameInventoryManager.kChickenTroughInventoryID,
    };

    private static string s_ShownOwner;
    private static HomeRecord s_Shown;
    private static readonly HashSet<ulong> s_ShownIds = new HashSet<ulong>();
    private static readonly Dictionary<string, byte[]> s_BaseInteriors = new Dictionary<string, byte[]>();
    private static readonly Dictionary<string, List<ulong>> s_BaseStores = new Dictionary<string, List<ulong>>();
    private static byte[] s_BaseStyles;
    private static readonly List<GameObject> s_HiddenBase = new List<GameObject>();
    private static readonly HashSet<ulong> s_HiddenBaseIds = new HashSet<ulong>();
    private static readonly List<string> s_Log = new List<string>();
    private static Vector2[] s_Shape;
    private static bool s_Busy;
    private static int s_Capturing;

    // A client: the host's copies of homes whose owner has no record here (one who joined after this game)
    private static readonly Dictionary<string, HomeRecord> s_Copies = new Dictionary<string, HomeRecord>(StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> s_HomesteadTiles = new HashSet<string>(StringComparer.Ordinal);
    private static bool s_Refreshing;
    private static bool s_RefreshAgain;
    private static bool s_KeepFreshInteriors;

    /// <summary>A switch, or a refresh of the shown home, is under way.</summary>
    public static bool Busy => s_Busy;

    /// <summary>The home a switch has taken out of the world and not replaced yet ("" the host's), else null: its changes are not applied.</summary>
    public static string Leaving { get; private set; }

    // A client switching to a home (or taking it again): the results of that home newer than the host's copy wait for the end
    private static string s_DeferFor;
    private static readonly List<WorldAction> s_Deferred = new List<WorldAction>();

    /// <summary>A result of the home this game is switching to, sequenced after the host's copy: held until the switch is done.</summary>
    internal static bool Defers(WorldAction result)
    {
        if (s_DeferFor == null || !HomeRules.Same(result.Home, s_DeferFor))
        {
            return false;
        }

        s_Deferred.Add(result);
        return true;
    }

    private static void BeginDefer(string home)
    {
        s_DeferFor = home ?? "";
        s_Deferred.Clear();
    }

    private static int EndDefer()
    {
        List<WorldAction> held = s_Deferred.ToList();
        s_Deferred.Clear();
        s_DeferFor = null;
        foreach (WorldAction result in held)
        {
            WorldActionService.ApplyDeferred(result);
        }

        return held.Count;
    }

    /// <summary>The interiors' loaders while a switch holds them unloaded (a prefix on their update forces the unload).</summary>
    public static readonly HashSet<StreamingSceneLoaderRuntime> Forcing = new HashSet<StreamingSceneLoaderRuntime>();

    /// <summary>Whether this game shows another player's home now (not the game's own).</summary>
    public static bool ShowsOther => s_Shown != null;

    /// <summary>The user ID whose home this game shows, or null for the game's own (the host's).</summary>
    public static string ShownOwner => s_ShownOwner;

    public static bool IsInterior(StreamingScene scene) => scene?.m_Key != null && scene.m_Key.StartsWith(InteriorPrefix, StringComparison.OrdinalIgnoreCase);

    private static void Record(string text)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss} {text}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[Homes] " + text);
    }

    /// <summary>Counts the worlds: a switch or refresh started in one does not carry on in the next.</summary>
    private static int s_WorldGeneration;

    /// <summary>A client: the host's copy of the shown home as it came (this game's own captures of its interiors kept out), and its interiors.</summary>
    private static byte[] s_HostCopyBytes;
    private static readonly Dictionary<string, byte[]> s_HostInteriors = new Dictionary<string, byte[]>();

    /// <summary>When the homestead's outline may next be searched for (a search of every object is slow).</summary>
    private static float s_NextShapeSearch;

    /// <summary>
    /// A client back at the host's home: homestead tiles loaded here that the host's copy did not cover (the host has them
    /// unloaded). This game's items there may be behind the host's, so it claims none of them (G-11) until they unload; their
    /// next load takes the host's state (G-12).
    /// </summary>
    private static readonly HashSet<string> s_StaleTiles = new HashSet<string>(StringComparer.Ordinal);

    /// <summary>Whether this game must not claim an area: a homestead tile its copy of the host's home may be behind in.</summary>
    public static bool IsStaleTile(string key) => key != null && s_StaleTiles.Contains(key);

    private static void SameWorld(int generation)
    {
        if (generation != s_WorldGeneration)
        {
            throw new InvalidOperationException("The world changed meanwhile");
        }
    }

    private static void NoteHostCopy(HomeRecord home)
    {
        s_HostCopyBytes = Bytes(home);
        s_HostInteriors.Clear();
        if (home != null)
        {
            foreach (KeyValuePair<string, byte[]> pair in home.Interiors)
            {
                s_HostInteriors[pair.Key] = pair.Value;
            }
        }
    }

    /// <summary>A new world: nothing shown over the game's home.</summary>
    public static void ResetWorld()
    {
        s_WorldGeneration++;
        s_StaleTiles.Clear();
        s_HostCopyBytes = null;
        s_HostInteriors.Clear();
        s_NextShapeSearch = 0f;
        s_ShownOwner = null;
        s_Shown = null;
        s_ShownIds.Clear();
        s_BaseInteriors.Clear();
        s_BaseStores.Clear();
        s_BaseStyles = null;
        s_HiddenBase.Clear();
        s_HiddenBaseIds.Clear();
        s_Shape = null;
        s_Busy = false;
        s_Copies.Clear();
        s_HomesteadTiles.Clear();
        s_Refreshing = false;
        s_RefreshAgain = false;
        s_KeepFreshInteriors = false;
        Forcing.Clear();
        HomeRules.ResetWorld();
        HomeHobbits.ShowAll();
        SharedMealHome.ResetWorld(); // A-18e: the next world's save says where its meal is
        MealInvites.ResetWorld(); // A-20: the next world's save says who is invited to its meal
        HomeEggs.ResetWorld();
    }

    // ------------------------------------------------------------------ the homestead

    /// <summary>The homestead's polygon (world XZ), kept from the game's boundary once its scene has loaded.</summary>
    public static bool NoteShape(GameObject[] roots = null)
    {
        // The game's boundary is enabled only while decorating (its object is off otherwise): found switched off too
        BoundaryPolygon2D boundary = DecorationManager.Instance != null ? DecorationManager.Instance.HomesteadBoundary as BoundaryPolygon2D : null;
        if (boundary == null && roots != null)
        {
            boundary = roots.SelectMany(r => r.GetComponentsInChildren<HomeDecorationHomesteadBoundary>(true)).FirstOrDefault();
        }
        else if (boundary == null && s_Shape == null && Time.realtimeSinceStartup >= s_NextShapeSearch)
        {
            boundary = UnityEngine.Object.FindObjectsOfType<HomeDecorationHomesteadBoundary>(true).FirstOrDefault();
            s_NextShapeSearch = Time.realtimeSinceStartup + 5f;
        }

        if (boundary != null && boundary.Points != null && boundary.Points.Count > 2)
        {
            Transform transform = boundary.Transform != null ? boundary.Transform : boundary.transform;
            s_Shape = boundary.Points.Select(p => transform.TransformPoint(new Vector3(p.x, 0f, p.y))).Select(w => new Vector2(w.x, w.z)).ToArray();
        }

        return s_Shape != null;
    }

    public static List<Vector2> ShapePoints() => s_Shape != null ? s_Shape.ToList() : new List<Vector2>();

    public static bool InShape(Vector3 point)
    {
        if (s_Shape == null && !NoteShape())
        {
            return false;
        }

        bool inside = false;
        for (int i = 0, j = s_Shape.Length - 1; i < s_Shape.Length; j = i++)
        {
            Vector2 a = s_Shape[i];
            Vector2 b = s_Shape[j];
            if ((a.y > point.z) != (b.y > point.z) && point.x < (b.x - a.x) * (point.z - a.y) / (b.y - a.y) + a.x)
            {
                inside = !inside;
            }
        }

        return inside;
    }

    /// <summary>An item a home keeps: placed in the world, or a plant in a bed.</summary>
    public static bool IsHomeContext(Item item) =>
        item != null && (item.CurrentContext == PlaceableAspect.ContextId || item.CurrentContext == GardenableAspect.ContextId);

    /// <summary>An item a home keeps among its placed items: placed, a plant, or one of its chickens' eggs (A-18e, <see cref="HomeEggs"/>).</summary>
    public static bool IsKept(Item item) => IsHomeContext(item) || HomeEggs.IsEgg(item);

    private static Item ItemOf(DynamicStreamedItem streamed) => streamed != null && streamed.IsAttachedToItem ? streamed.m_ItemClient.Item : null;

    /// <summary>Where a shown item stands: the bottom of its stack (what decides the homestead), and its own place.</summary>
    private static Vector3 RootPosition(GameObject shown)
    {
        Kinetic kinetic = shown.GetComponent<Kinetic>();
        if (kinetic == null)
        {
            return shown.transform.position;
        }

        int depth = 0;
        while (kinetic.Parent != null && depth++ < 16)
        {
            kinetic = kinetic.Parent;
        }

        return kinetic.transform.position;
    }

    private static bool IsHomeItem(DynamicStreamedItem streamed, out Item item)
    {
        item = ItemOf(streamed);
        return (IsHomeContext(item) && InShape(RootPosition(streamed.gameObject))) || HomeEggs.IsEgg(item);
    }

    private static IEnumerable<StreamingScene> Scenes() =>
        Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming != null
            ? streaming.m_Scenes.Values.Where(s => s?.m_DynamicItems != null)
            : Enumerable.Empty<StreamingScene>();

    /// <summary>A shown item's place now.</summary>
    internal static HomeItem Describe(Item item)
    {
        GameObject shown = item.ContextGameObject;
        Kinetic kinetic = shown.GetComponent<Kinetic>();
        Transform root = kinetic != null ? kinetic.transform : shown.transform;
        Placeable placeable = shown.GetComponent<Placeable>();
        return new HomeItem
        {
            Id = (ulong)item.ID,
            Context = item.CurrentContext.ToString(),
            Position = root.position,
            Rotation = root.rotation,
            ParentId = kinetic != null ? DecorSync.ItemIdOf(kinetic.Parent) : 0UL,
            Display = placeable != null && placeable.DisplayState != null ? placeable.DisplayState.StateIndex : -1,
        };
    }

    internal static NetworkPlayerData RecordOf(string owner) =>
        string.IsNullOrEmpty(owner)
            ? null
            : NetworkPlayerSaveDataManager.Instance?.AllPlayerData.FirstOrDefault(d => d?.UserID != null && d.UserID.Equals(owner, StringComparison.OrdinalIgnoreCase));

    /// <summary>The home kept here for an owner: their record's (the host's copy is the truth), or the host's last copy (a client).</summary>
    public static HomeRecord HomeFor(string owner)
    {
        if (string.IsNullOrEmpty(owner))
        {
            return null;
        }

        return RecordOf(owner)?.Home ?? (s_Copies.TryGetValue(owner, out HomeRecord copy) ? copy : null);
    }

    /// <summary>Keeps a home for its owner here: in their record, or with the copies (a client without their record).</summary>
    private static void SetHomeFor(string owner, HomeRecord home)
    {
        NetworkPlayerData record = RecordOf(owner);
        if (record != null)
        {
            record.Home = home;
        }
        else
        {
            s_Copies[owner] = home;
        }
    }

    /// <summary>
    /// The homestead's areas: the world tiles under its polygon and the home's interiors. A client that shows another player's
    /// home does not decide them (its own copy of the host's home there is not kept up to date, <see cref="HomeRules"/>).
    /// </summary>
    public static bool IsHomesteadArea(string key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return false;
        }

        if (key.StartsWith(InteriorPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (s_HomesteadTiles.Count == 0 && Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming != null)
        {
            foreach (StreamingScene tile in HomesteadTiles(streaming))
            {
                s_HomesteadTiles.Add(tile.m_Key);
            }
        }

        return s_HomesteadTiles.Contains(key);
    }

    /// <summary>The world tiles under the homestead's polygon (by the game's grid), sampled every 8 m and at its corners.</summary>
    public static List<StreamingScene> HomesteadTiles(StreamingManager streaming)
    {
        HashSet<StreamingScene> tiles = new HashSet<StreamingScene>();
        if ((s_Shape == null && !NoteShape()) || streaming == null)
        {
            return tiles.ToList();
        }

        void Add(float x, float z)
        {
            StreamingScene scene = streaming.GetStreamingScene(new Vector3(x, 0f, z));
            if (scene != null)
            {
                tiles.Add(scene);
            }
        }

        foreach (Vector2 corner in s_Shape)
        {
            Add(corner.x, corner.y);
        }

        float minX = s_Shape.Min(p => p.x), maxX = s_Shape.Max(p => p.x), minZ = s_Shape.Min(p => p.y), maxZ = s_Shape.Max(p => p.y);
        for (float x = minX; x <= maxX; x += 8f)
        {
            for (float z = minZ; z <= maxZ; z += 8f)
            {
                if (InShape(new Vector3(x, 0f, z)))
                {
                    Add(x, z);
                }
            }
        }

        return tiles.ToList();
    }

    // ------------------------------------------------------------------ the shown home's state

    /// <summary>
    /// Takes the shown home's live state into its record: its placed items' places (and those placed in it since), its
    /// interiors, stores and universal styles. Before a save writes the records, and before the home is hidden.
    /// </summary>
    public static void RefreshShown()
    {
        if (s_Shown == null)
        {
            return;
        }

        try
        {
            Dictionary<ulong, HomeItem> live = new Dictionary<ulong, HomeItem>();
            foreach (StreamingScene scene in Scenes())
            {
                foreach (DynamicStreamedItem streamed in scene.m_DynamicItems)
                {
                    if (streamed != null && streamed.gameObject.activeSelf && IsHomeItem(streamed, out Item item) && !s_HiddenBaseIds.Contains((ulong)item.ID))
                    {
                        live[(ulong)item.ID] = Describe(item);
                    }
                }
            }

            // Kept: an item of the home with no object now (its tile not loaded), still placed
            List<HomeItem> items = live.Values.ToList();
            foreach (HomeItem old in s_Shown.Items)
            {
                Item item = DecorSync.FindItem(old.Id);
                if (!live.ContainsKey(old.Id) && IsKept(item) && item.ContextGameObject == null)
                {
                    items.Add(old);
                }
            }

            s_Shown.Items = items;
            s_ShownIds.Clear();
            s_ShownIds.UnionWith(items.Select(i => i.Id));

            foreach (StreamingScene scene in Scenes().Where(IsInterior))
            {
                if (scene.m_Loader != null && scene.m_Loader.IsLoaded && scene.StreamedScene != null)
                {
                    s_Shown.Interiors[scene.m_Key] = CaptureScene(scene);
                }
            }

            foreach (string id in StoreIds)
            {
                s_Shown.Stores[id] = LiveStore(id);
            }

            if (WorldActionService.LocalIsHost || HomeDeciders.DecidesShownHome)
            {
                // An item in another player's decorate hand came from the store of the home shown (the host does not switch
                // while one is held): written back into it, as the save writes the game's own (BUG-62); a home's decider
                // (A-18c) writes its snapshot so
                foreach (KeyValuePair<ulong, DecorWhere> hand in DecorSync.Hands)
                {
                    if (StoreIds.Contains(hand.Value.Inventory) && !s_Shown.Stores[hand.Value.Inventory].Contains(hand.Key) && !items.Any(i => i.Id == hand.Key))
                    {
                        s_Shown.Stores[hand.Value.Inventory].Add(hand.Key);
                    }
                }
            }

            s_Shown.Styles = CaptureStyles();
            s_Shown.Eggs = HomeEggs.CaptureInto(s_Shown.Eggs); // A-18e: its egg spawners (those live here)
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Record($"Could not take the shown home's state into its record: {e.Message}");
        }
    }

    private static byte[] CaptureScene(StreamingScene scene)
    {
        s_Capturing++;
        try
        {
            // As an area copy is taken (AreaStateService): the items' pre-write, the write, the post-write
            StreamContext context = new StreamContext();
            scene.PreWrite(context);
            context.UpdateAsyncTasks();
            using MemoryStream stream = new MemoryStream();
            scene.Write(context, stream);
            scene.PostWrite(context);
            return stream.ToArray();
        }
        finally
        {
            s_Capturing--;
        }
    }

    private static byte[] CaptureStyles()
    {
        if (!Singleton<StylingManager>.TryGetInstance(out StylingManager styling) || styling == null)
        {
            return null;
        }

        s_Capturing++;
        try
        {
            using MemoryStream stream = new MemoryStream();
            using BinaryWriter writer = new BinaryWriter(stream);
            ((ISaveGameSystem)styling).WriteSaveGame(null, writer);
            writer.Flush();
            return stream.ToArray();
        }
        finally
        {
            s_Capturing--;
        }
    }

    private static void ApplyStyles(byte[] styles)
    {
        if (!Singleton<StylingManager>.TryGetInstance(out StylingManager styling) || styling == null)
        {
            return;
        }

        if (styles == null)
        {
            ((ISaveGameSystem)styling).ReadEmptySaveGame(null);
            return;
        }

        using BinaryReader reader = new BinaryReader(new MemoryStream(styles));
        ((ISaveGameSystem)styling).ReadSaveGame(null, reader, 1);
    }

    private static GameInventory Store(string id) =>
        GameInventoryManager.TryGetInstance(out GameInventoryManager manager) && manager != null ? manager.GetInventory(id) : null;

    private static List<ulong> LiveStore(string id) =>
        Store(id)?.Items.Where(i => i != null).Select(i => (ulong)i.ID).ToList() ?? new List<ulong>();

    /// <summary>The stores' item IDs as they are now, as one string (A-18c: a decider notices a store change no world action told).</summary>
    public static string StoresFingerprint() => string.Join("|", StoreIds.Select(id => string.Join(",", LiveStore(id))));

    /// <summary>Puts a home's items into a store, with the game's own reader (its index kept right), and tells the screens.</summary>
    private static void PutStore(string id, List<ulong> ids)
    {
        GameInventory inventory = Store(id);
        if (inventory == null)
        {
            return;
        }

        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            WriteStore(writer, ids ?? new List<ulong>());
        }

        stream.Position = 0;
        using BinaryReader reader = new BinaryReader(stream);
        inventory.ReadSaveGame(reader);
        inventory.DoChanged();
    }

    /// <summary>A store as the game's <c>Inventory.WriteSaveGame</c> lays it out.</summary>
    private static void WriteStore(BinaryWriter writer, List<ulong> ids)
    {
        writer.Write(1);
        writer.Write(ids.Count);
        foreach (ulong id in ids)
        {
            ItemID.Create(id).Write(writer);
        }
    }

    // ------------------------------------------------------------------ the game's writes keep the base

    /// <summary>
    /// A prefix on <c>StreamingScene.Write</c>: while another home shows, a tile writes the base's items only (the shown home's
    /// are left out; the base's, switched off, are still its items) and an interior writes the base's buffer.
    /// </summary>
    public static bool BeforeSceneWrite(StreamingScene scene, MemoryStream stream, ref List<DynamicStreamedItem> original)
    {
        if (s_Shown == null || s_Capturing > 0 || scene == null)
        {
            return true;
        }

        if (IsInterior(scene))
        {
            if (s_BaseInteriors.TryGetValue(scene.m_Key, out byte[] baseBuffer) && baseBuffer != null)
            {
                stream.Write(baseBuffer, 0, baseBuffer.Length);
            }

            // No base buffer: the base's interior is the game's new-game one; the caller is left with an empty buffer
            return false;
        }

        List<DynamicStreamedItem> kept = null;
        for (int i = 0; i < scene.m_DynamicItems.Count; i++)
        {
            DynamicStreamedItem streamed = scene.m_DynamicItems[i];
            if (IsShownItem(streamed))
            {
                kept ??= scene.m_DynamicItems.Take(i).ToList();
            }
            else
            {
                kept?.Add(streamed);
            }
        }

        if (kept != null)
        {
            original = scene.m_DynamicItems;
            scene.m_DynamicItems = kept;
        }

        return true;
    }

    /// <summary>An item of the shown home: one of its items, or one placed in it since it was shown.</summary>
    private static bool IsShownItem(DynamicStreamedItem streamed)
    {
        Item item = ItemOf(streamed);
        if (item == null)
        {
            return false;
        }

        ulong id = (ulong)item.ID;
        return s_ShownIds.Contains(id) ||
               (streamed.gameObject.activeSelf && !s_HiddenBaseIds.Contains(id) &&
                ((IsHomeContext(item) && InShape(RootPosition(streamed.gameObject))) || HomeEggs.IsEgg(item)));
    }

    /// <summary>An interior's buffer field after the game wrote it (an unload, a save): the base's (none: null, never an empty buffer).</summary>
    public static void KeepBaseBuffer(StreamingScene scene)
    {
        if (!IsInterior(scene))
        {
            return;
        }

        if (s_Shown != null)
        {
            s_BaseInteriors.TryGetValue(scene.m_Key, out byte[] baseBuffer);
            scene.m_Buffer = baseBuffer;
        }
        else if (scene.m_Buffer != null && scene.m_Buffer.Length == 0)
        {
            scene.m_Buffer = null;
        }
    }

    /// <summary>
    /// A scene about to unload while another home shows: an interior's live state is the shown home's; a tile's shown items
    /// keep the places they have now (their objects go with the tile, and they are made again where the record says when it
    /// loads: A-18c, a move made before a walk away was otherwise lost).
    /// </summary>
    public static void BeforeUnload(StreamingScene scene)
    {
        if (scene?.m_Key != null && s_StaleTiles.Remove(scene.m_Key))
        {
            Record($"{scene.Name} unloads: its next load takes the host's state");
        }

        if (s_Shown != null && IsInterior(scene) && scene.StreamedScene != null && !s_KeepFreshInteriors)
        {
            s_Shown.Interiors[scene.m_Key] = CaptureScene(scene);
        }
        else if (s_Shown != null && !s_Busy && scene?.m_DynamicItems != null && !IsInterior(scene))
        {
            NoteShownItemsIn(scene);
            s_Shown.Eggs = HomeEggs.CaptureInto(s_Shown.Eggs, scene.m_Key); // A-18e: its egg spawners there, before they go
        }
    }

    /// <summary>The shown home's items in a tile, at their places now, into its record (added if placed since it was shown).</summary>
    private static void NoteShownItemsIn(StreamingScene scene)
    {
        try
        {
            int noted = 0;
            foreach (DynamicStreamedItem streamed in scene.m_DynamicItems)
            {
                if (streamed == null || !streamed.gameObject.activeSelf || !IsShownItem(streamed))
                {
                    continue;
                }

                HomeItem now = Describe(ItemOf(streamed));
                int index = s_Shown.Items.FindIndex(i => i.Id == now.Id);
                if (index >= 0)
                {
                    s_Shown.Items[index] = now;
                }
                else
                {
                    s_Shown.Items.Add(now);
                    s_ShownIds.Add(now.Id);
                }

                noted++;
            }

            if (noted > 0 && Configs.Debug_TraceLogging)
            {
                Record($"{scene.Name} unloads: {noted} item(s) of {HomeRules.HomeName(s_ShownOwner)} noted where they stand");
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[Homes] Could not note the shown home's items in {scene.Name} as it unloads: {e.Message}");
        }
    }

    /// <summary>An interior's load reads the shown home's buffer (<see cref="AfterLoadEnd"/> puts the base's back).</summary>
    public static void BeforeLoadEnd(StreamingScene scene)
    {
        if (s_Shown != null && IsInterior(scene))
        {
            s_BaseInteriors[scene.m_Key] = scene.m_Buffer;
            s_Shown.Interiors.TryGetValue(scene.m_Key, out byte[] shown);
            scene.m_Buffer = shown;
        }
    }

    public static void AfterLoadEnd(StreamingScene scene)
    {
        if (s_Shown != null && IsInterior(scene))
        {
            s_BaseInteriors.TryGetValue(scene.m_Key, out byte[] baseBuffer);
            scene.m_Buffer = baseBuffer;
        }
    }

    /// <summary>A store's write while another home shows: the base's items. True: written.</summary>
    public static bool WriteBaseStore(GameInventory inventory, BinaryWriter writer)
    {
        if (s_Shown == null || inventory == null || !StoreIds.Contains(inventory.ID) || !s_BaseStores.TryGetValue(inventory.ID, out List<ulong> ids))
        {
            return false;
        }

        WriteStore(writer, ids);
        return true;
    }

    /// <summary><c>StylingManager</c>'s write while another home shows: the base's universal styles. True: written.</summary>
    public static bool WriteBaseStyles(BinaryWriter writer)
    {
        if (s_Shown == null || s_Capturing > 0 || s_BaseStyles == null)
        {
            return false;
        }

        writer.Flush();
        writer.BaseStream.Write(s_BaseStyles, 0, s_BaseStyles.Length);
        return true;
    }

    /// <summary>
    /// A tile loaded while another home shows: its base items of the homestead are switched off and the shown home's in it
    /// made (an interior's load reads the shown home's buffer instead, <see cref="BeforeLoadEnd"/>).
    /// </summary>
    public static void AfterSceneLoaded(StreamingScene scene)
    {
        if (scene == null)
        {
            return;
        }

        if (IsInterior(scene))
        {
            AfterInteriorLoaded(scene);
            return;
        }

        if (s_Shape == null && scene.m_Loader != null && scene.m_Loader.Scene.IsValid() && scene.m_Loader.Scene.isLoaded)
        {
            NoteShape(scene.m_Loader.Scene.GetRootGameObjects());
        }

        if (s_Shown == null)
        {
            return;
        }

        // A-18e: the egg spawners there have just read the base's state (its buffer is the base's): kept, then the shown
        // home's put in once its items are made
        HomeEggs.KeepBase(scene.m_Key);

        // Even during a switch: the switch shows its home's items once its interiors are back
        int hidden = HideBase(scene);
        if (s_Busy)
        {
            return;
        }

        if (WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost && IsHomesteadArea(scene.m_Key) && !HomeDeciders.DecidesShownHome)
        {
            // A client's copy of the home it shows may be behind (it applies the changes of that home only where it has it
            // loaded): the host's copy first (its decider's live one, A-18c). The decider's own is the latest.
            RefreshShownFromHost($"{scene.Name} loaded", scene.m_Key).Forget();
            return;
        }

        ShowAfterLoad(scene.Name, scene.m_Key, hidden).Forget();
    }

    /// <summary>A client: an interior of the homestead loaded under another player's home: the host's copy, which may be newer.</summary>
    public static void AfterInteriorLoaded(StreamingScene scene)
    {
        if (s_Shown != null && !s_Busy && IsInterior(scene) && WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost && !HomeDeciders.DecidesShownHome)
        {
            RefreshShownFromHost($"{scene.Name} loaded").Forget();
        }
    }

    /// <summary>The shown home's items in a scene just loaded, once the scene counts as live (a frame after its post-load).</summary>
    private static async UniTaskVoid ShowAfterLoad(string scene, string key, int hidden)
    {
        await UniTask.Yield();
        HomeRecord home = s_Shown;
        if (home == null || s_Busy)
        {
            return;
        }

        int shown = ShowItems(home, out _);
        ShowEggs(home, $"{scene} loaded", key);
        if (hidden > 0 || shown > 0)
        {
            Record($"{scene} loaded under {Name(s_ShownOwner)}'s home: {hidden} base item(s) switched off, {shown} of the shown home's made");
        }
    }

    // ------------------------------------------------------------------ the switch

    private static string Name(string owner)
    {
        if (owner == null)
        {
            return "the host";
        }

        NetworkPlayerData record = RecordOf(owner);
        return record?.PlayerName != null ? PlayerLook.DisplayName(record.PlayerName, sanitise: false) : owner;
    }

    /// <summary>Switches off the base's homestead items (in one scene, or every loaded one).</summary>
    private static int HideBase(StreamingScene only = null)
    {
        int count = 0;
        foreach (StreamingScene scene in only != null ? new[] { only } : Scenes())
        {
            foreach (DynamicStreamedItem streamed in scene.m_DynamicItems.ToList())
            {
                if (streamed == null || !streamed.gameObject.activeSelf || !IsHomeItem(streamed, out Item item) || s_ShownIds.Contains((ulong)item.ID))
                {
                    continue;
                }

                streamed.gameObject.SetActive(false);
                s_HiddenBase.Add(streamed.gameObject);
                s_HiddenBaseIds.Add((ulong)item.ID);
                count++;
            }
        }

        return count;
    }

    private static int ShowBase()
    {
        int count = 0;
        foreach (GameObject hidden in s_HiddenBase)
        {
            if (hidden != null)
            {
                hidden.SetActive(true);
                count++;
            }
        }

        s_HiddenBase.Clear();
        s_HiddenBaseIds.Clear();
        return count;
    }

    /// <summary>Makes a home's items that have no object and whose place is loaded here: what others stand on first.</summary>
    private static int ShowItems(HomeRecord home, out List<string> failed)
    {
        failed = new List<string>();
        Dictionary<ulong, HomeItem> byId = home.Items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
        int Depth(HomeItem item)
        {
            int depth = 0;
            while (item != null && item.ParentId != 0 && depth < 16 && byId.TryGetValue(item.ParentId, out item))
            {
                depth++;
            }

            return depth;
        }

        int shown = 0;
        foreach (HomeItem entry in home.Items.OrderBy(Depth))
        {
            Item item = DecorSync.FindItem(entry.Id);
            if (item == null)
            {
                failed.Add($"item {entry.Id}: not in this game");
                continue;
            }

            if (item.CurrentContext.ToString() != entry.Context && !RestoreContext(item, entry))
            {
                failed.Add($"{DecorSync.NameOf(item)} ({entry.Id}): now in context {item.CurrentContext}, not {entry.Context}");
                continue;
            }

            if (item.ContextGameObject != null)
            {
                continue;
            }

            Placeable placeable = null;
            string why = null;
            if (item.CurrentContext == PlaceableAspect.ContextId)
            {
                placeable = DecorSync.Show(item, entry.ToWhere(), out why);
            }
            else if (Loaded(entry.Position))
            {
                GameObject made = item.SwitchContext(item.CurrentContext, entry.Position, entry.Rotation);
                if (made == null)
                {
                    why = "the game made no object for it";
                }
                else if (entry.ParentId != 0 && DecorSync.FindItem(entry.ParentId)?.ContextGameObject is GameObject under)
                {
                    // A plant stands in its bed, as the game's planting (GrowthMediumAspect.Instance.Plant) and a tile's read leave it
                    Kinetic kinetic = made.GetComponentInChildren<Kinetic>();
                    Kinetic bed = under.GetComponentInChildren<Kinetic>();
                    if (kinetic != null && bed != null && kinetic.Parent != bed)
                    {
                        kinetic.SetParent(bed);
                    }
                }
            }
            else
            {
                continue;
            }

            if (item.ContextGameObject != null)
            {
                shown++;
            }
            else if (why != null && !why.Contains("not loaded") && !(entry.ParentId != 0 && byId.ContainsKey(entry.ParentId) && DecorSync.FindItem(entry.ParentId)?.ContextGameObject == null))
            {
                // (an item on another of this home's items that is not made, its room not loaded or its own failure listed, is not listed)
                failed.Add($"{DecorSync.NameOf(item)} ({entry.Id}): {why}");
            }

            _ = placeable;
        }

        return shown;
    }

    private static Vector3 Centre()
    {
        Vector2 sum = Vector2.zero;
        foreach (Vector2 point in s_Shape)
        {
            sum += point;
        }

        return new Vector3(sum.x / s_Shape.Length, 0f, sum.y / s_Shape.Length);
    }

    /// <summary>
    /// Puts a home's item back into the context its record holds, with no object, as a tile that has loaded and unloaded
    /// leaves its items: the game's item save keeps no context (a tile's buffer gives it as the tile loads), so after a
    /// load a hidden home's items are in the null context. The context change is raised as the game raises it (a garden
    /// bed listens: placed, it grows at every date change). Only an item in the null context and in no inventory.
    /// </summary>
    internal static bool RestoreContext(Item item, HomeItem entry)
    {
        if (item == null || item.CurrentContext != CommonContexts.Null || item.ContextGameObject != null || string.IsNullOrEmpty(entry.Context))
        {
            return false;
        }

        // A-18e: a home's eggs are in its list too (the forageable context: a home's list holds no other forageables)
        ContextID context = new ContextID(entry.Context);
        if (context != PlaceableAspect.ContextId && context != GardenableAspect.ContextId && context != ForageableAspect.ContextId)
        {
            return false;
        }

        if (GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) && inventories != null && inventories.TryGetInventory(item, out _))
        {
            return false;
        }

        item.m_CurrentContext = context;
        item.ContextChannel.RaiseContextChanged(item, context);
        return true;
    }

    /// <summary>
    /// After a save's read (every system has read): every record's home that this game does not show has its items put back
    /// into their placed context with no object (<see cref="RestoreContext"/>), so its garden grows while hidden.
    /// </summary>
    public static void RestoreHiddenHomes()
    {
        NetworkPlayerSaveDataManager records = NetworkPlayerSaveDataManager.Instance;
        if (records == null)
        {
            return;
        }

        int restored = 0;
        int homes = 0;
        foreach (NetworkPlayerData record in records.AllPlayerData)
        {
            if (record?.Home == null || ReferenceEquals(record.Home, s_Shown))
            {
                continue;
            }

            homes++;
            foreach (HomeItem entry in record.Home.Items)
            {
                if (RestoreContext(DecorSync.FindItem(entry.Id), entry))
                {
                    restored++;
                }
            }
        }

        if (homes > 0)
        {
            Record($"After the save's read: {restored} item(s) of {homes} hidden home(s) placed again, with no object");
        }
    }

    private static bool Loaded(Vector3 position) =>
        Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming != null &&
        streaming.GetStreamingScene(position) is StreamingScene scene && WorldActionService.IsAreaLive(scene.m_Key);

    /// <summary>
    /// Destroys the objects of a home's items, as a tile's unload does: each item keeps its context and place. For the shown
    /// home also every live placed item of the homestead that is not the base's (one placed since this game's copy of it).
    /// </summary>
    private static int HideItems(HomeRecord home)
    {
        HashSet<GameObject> gone = new HashSet<GameObject>();
        foreach (HomeItem entry in home.Items)
        {
            Item item = DecorSync.FindItem(entry.Id);
            if (item?.ContextGameObject != null && gone.Add(item.ContextGameObject))
            {
                UnityEngine.Object.Destroy(item.ContextGameObject);
            }
        }

        if (ReferenceEquals(home, s_Shown))
        {
            foreach (StreamingScene scene in Scenes())
            {
                foreach (DynamicStreamedItem streamed in scene.m_DynamicItems.ToList())
                {
                    if (streamed != null && streamed.gameObject.activeSelf && IsHomeItem(streamed, out Item item) && !s_HiddenBaseIds.Contains((ulong)item.ID) &&
                        gone.Add(streamed.gameObject))
                    {
                        UnityEngine.Object.Destroy(streamed.gameObject);
                    }
                }
            }
        }

        return gone.Count;
    }

    /// <summary>
    /// A test aid: the placed items of the homestead this game shows now (live, switched-on objects), by item type and place
    /// (0.1 m), with a fingerprint of the list: to compare a home on two games, or a brought home with its save loaded on its own.
    /// </summary>
    public static object PlacedReport()
    {
        List<string> lines = new List<string>();
        foreach (StreamingScene scene in Scenes())
        {
            foreach (DynamicStreamedItem streamed in scene.m_DynamicItems)
            {
                if (streamed != null && streamed.gameObject.activeInHierarchy && IsHomeItem(streamed, out Item item))
                {
                    Vector3 p = streamed.transform.position;
                    lines.Add($"{item.ItemType?.name} {p.x:0.0} {p.y:0.0} {p.z:0.0}");
                }
            }
        }

        lines.Sort(StringComparer.Ordinal);
        using System.Security.Cryptography.SHA256 sha = System.Security.Cryptography.SHA256.Create();
        byte[] hash = sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", lines)));
        return new
        {
            shown = s_ShownOwner == null ? "the game's own" : HomeRules.HomeName(s_ShownOwner),
            count = lines.Count,
            fingerprint = BitConverter.ToString(hash, 0, 6).Replace("-", "").ToLowerInvariant(),
            items = lines,
        };
    }

    /// <summary>The homes this game can show: the game's own (null), and every record with a home.</summary>
    public static List<(string owner, string name, bool hasHome)> Homes()
    {
        List<(string, string, bool)> homes = new List<(string, string, bool)> { (null, "the host's (the game's own)", true) };
        NetworkPlayerSaveDataManager records = NetworkPlayerSaveDataManager.Instance;
        if (records != null)
        {
            foreach (NetworkPlayerData record in records.AllPlayerData)
            {
                if (record?.UserID != null && !NetworkPlayerSaveDataManager.IsLocalUser(record.UserID))
                {
                    homes.Add((record.UserID, Name(record.UserID), record.Home != null));
                }
            }
        }

        return homes;
    }

    // ------------------------------------------------------------------ copies between games

    /// <summary>
    /// The host: its copy of a home for a game about to show it: a record's home as kept (taken live first if the host shows
    /// it), or for "" the host's own home, the base, as its live tiles, interiors, stores and universal styles hold it. A
    /// client deciding a home (A-18c) makes its copy the same way; of the host's home only what it has live (a tile its copy
    /// may be behind in, or an interior not loaded here, may be older than the host's).
    /// </summary>
    internal static HomeCopy MakeCopy(string key)
    {
        bool client = WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost;
        HomeCopy copy = new HomeCopy { Owner = key ?? "" };
        if (!string.IsNullOrEmpty(key))
        {
            if (s_Shown != null && HomeRules.Same(s_ShownOwner, key))
            {
                RefreshShown();
            }

            copy.Home = HomeFor(key) ?? throw new InvalidOperationException($"{HomeRules.PlayerName(key)} has no home");
            copy.AddRecords();
            return copy;
        }

        HomeRecord home = new HomeRecord();
        foreach (StreamingScene scene in Scenes())
        {
            if (IsInterior(scene) || !IsHomesteadArea(scene.m_Key) || !WorldActionService.IsAreaLive(scene.m_Key) || (client && IsStaleTile(scene.m_Key)))
            {
                continue;
            }

            copy.Tiles.Add(scene.m_Key);
            foreach (DynamicStreamedItem streamed in scene.m_DynamicItems)
            {
                if (streamed == null || !IsHomeItem(streamed, out Item item))
                {
                    continue;
                }

                if (s_Shown != null && !s_HiddenBaseIds.Contains((ulong)item.ID))
                {
                    continue; // the shown home's
                }

                home.Items.Add(Describe(item));
            }
        }

        foreach (StreamingScene scene in Scenes().Where(IsInterior))
        {
            byte[] buffer;
            if (s_Shown == null && scene.m_Loader != null && scene.m_Loader.IsLoaded && scene.StreamedScene != null && WorldActionService.IsAreaLive(scene.m_Key))
            {
                buffer = CaptureScene(scene);
            }
            else if (client)
            {
                continue; // not live here: the host's own buffer (G-12's copy) stays the truth
            }
            else if (s_Shown != null && s_BaseInteriors.TryGetValue(scene.m_Key, out byte[] kept))
            {
                buffer = kept;
            }
            else
            {
                buffer = scene.m_Buffer;
            }

            home.Interiors[scene.m_Key] = buffer != null && buffer.Length > 0 ? buffer : null;
        }

        foreach (string id in StoreIds)
        {
            home.Stores[id] = s_Shown == null ? LiveStore(id) : s_BaseStores.TryGetValue(id, out List<ulong> ids) ? ids.ToList() : new List<ulong>();
        }

        home.Styles = s_Shown == null ? CaptureStyles() : s_BaseStyles;
        home.Eggs = s_Shown == null ? HomeEggs.CaptureInto(null) : HomeEggs.BaseStates(); // A-18e
        copy.Home = home;
        copy.AddRecords();
        return copy;
    }

    /// <summary>The host: a client's new home, made on its game: its items made here from their records, placed with no object, kept in its record.</summary>
    internal static void KeepNewHome(string owner, HomeCopy made)
    {
        NetworkPlayerData record = RecordOf(owner) ?? throw new InvalidOperationException($"no record {owner}");
        AreaState.ApplyItemRecords(made.Records);
        foreach (HomeItem entry in made.Home.Items)
        {
            RestoreContext(DecorSync.FindItem(entry.Id), entry);
        }

        NormaliseStored(made.Home);
        record.Home = made.Home;
        HomeAccess.ForNewHome(record); // A-18d: the host's default on who may change it, told to every game
        Record($"Kept {HomeRules.PlayerName(owner)}'s new home: {made.Home.Summary} (who may change it: {record.HomeAccess})");
    }

    /// <summary>
    /// The host: a home's decider sent its snapshot (A-18c, <see cref="HomeDeciders"/>): the home in the owner's record becomes
    /// it, and its items in this game's <c>ItemManager</c> follow: records applied (made, or their data updated), placed ones
    /// in their place with no object (so a bed grows), stored ones in no place, and those that left the home in no place either
    /// (a player's inventory message or a destruction tells the rest). Never for a home this game shows. Returns a summary.
    /// </summary>
    internal static string KeepSnapshot(string owner, HomeCopy copy)
    {
        if (string.IsNullOrEmpty(owner) || copy?.Home == null)
        {
            throw new InvalidOperationException("no home in the snapshot");
        }

        if (HomeRules.ShowsHere(owner) || HomeRules.Same(owner, s_ShownOwner))
        {
            throw new InvalidOperationException($"this game shows {HomeRules.HomeName(owner)}: its own state is the latest");
        }

        HomeRecord old = HomeFor(owner);
        AreaState.ApplyResult records = AreaState.ApplyItemRecords(copy.Records);
        int placed = 0;
        foreach (HomeItem entry in copy.Home.Items)
        {
            Item item = DecorSync.FindItem(entry.Id);
            if (item != null && item.ContextGameObject == null && IsKept(item) && item.CurrentContext.ToString() != entry.Context)
            {
                item.SwitchToNullContext(); // placed in the other way (a plant dug and planted again): placed again below
            }

            if (RestoreContext(item, entry))
            {
                placed++;
            }
        }

        NormaliseStored(copy.Home);
        HashSet<ulong> kept = new HashSet<ulong>(copy.Home.AllItemIds);
        int left = 0;
        foreach (HomeItem entry in old?.Items ?? new List<HomeItem>())
        {
            Item item = DecorSync.FindItem(entry.Id);
            if (!kept.Contains(entry.Id) && IsKept(item) && item.ContextGameObject == null)
            {
                LeftHome(item);
                left++;
            }
        }

        SetHomeFor(owner, copy.Home);
        string summary = $"{copy.Home.Summary}; {records}" + (placed > 0 ? $", {placed} placed again" : "") + (left > 0 ? $", {left} no longer in the home" : "");
        if (Configs.Debug_TraceLogging)
        {
            Record($"Kept a snapshot of {HomeRules.HomeName(owner)}: {summary}");
        }

        return summary;
    }

    private static int s_RebuildingBase;

    /// <summary>
    /// The host, showing another home: its own home's decider (a client showing the host's home, which has no special rule:
    /// the user, 2026-11-29) sent its snapshot, and the base, the game's own blocks hidden here, takes it: its stores,
    /// universal styles and the interiors the decider had live at once; its placed items in the tiles both games have live are
    /// made again from it a frame later (the old switched-off objects go first) and switched off; those in the decider's other
    /// live tiles are placed with no object (those tiles' buffers come from their owner, G-12: the decider, or another game
    /// showing the host's home). <paramref name="kept"/> is told a summary once the items are in.
    /// </summary>
    internal static void KeepBaseSnapshot(HomeCopy copy, Action<string> kept)
    {
        if (copy?.Home == null)
        {
            throw new InvalidOperationException("no home in the snapshot");
        }

        if (s_Shown == null)
        {
            throw new InvalidOperationException("this game shows the host's home: its own state is the latest");
        }

        AreaState.ApplyResult records = AreaState.ApplyItemRecords(copy.Records);
        foreach (string id in StoreIds)
        {
            s_BaseStores[id] = copy.Home.Stores.TryGetValue(id, out List<ulong> ids) ? ids.ToList() : new List<ulong>();
        }

        NormaliseStored(copy.Home);
        if (copy.Home.Styles != null)
        {
            s_BaseStyles = copy.Home.Styles;
        }

        HomeEggs.KeepBaseStates(copy.Home.Eggs); // A-18e: the base's spawners as its decider has them

        int interiors = 0;
        foreach (KeyValuePair<string, byte[]> pair in copy.Home.Interiors)
        {
            if (pair.Value == null)
            {
                continue;
            }

            // While another home shows, an interior's buffer field holds the base's (KeepBaseBuffer)
            s_BaseInteriors[pair.Key] = pair.Value;
            StreamingScene scene = Scenes().FirstOrDefault(s => s.m_Key == pair.Key);
            if (scene != null)
            {
                scene.m_Buffer = pair.Value;
            }

            interiors++;
        }

        string summary = $"{copy.Home.Summary}; {records}" + (interiors > 0 ? $", {interiors} interior(s)" : "");
        RebuildBase(copy, summary, kept).Forget();
    }

    /// <summary>
    /// The base's placed items in the snapshot's tiles live here made again from it: one rebuild at a time, never during a
    /// switch but the host's take-over of its own home (which waits for this snapshot).
    /// </summary>
    private static async UniTaskVoid RebuildBase(HomeCopy copy, string summary, Action<string> kept)
    {
        int generation = s_WorldGeneration;
        float start = Time.realtimeSinceStartup;
        while ((s_RebuildingBase > 0 || (s_Busy && !HomeDeciders.TakingOver(""))) && Time.realtimeSinceStartup - start < 30f)
        {
            await UniTask.Yield();
        }

        s_RebuildingBase++;
        try
        {
            SameWorld(generation);
            if (s_Shown == null)
            {
                summary += "; its placed items not made again (the host's home is shown now)";
                return;
            }

            HashSet<string> live = new HashSet<string>(copy.Tiles.Where(WorldActionService.IsAreaLive), StringComparer.Ordinal);
            Dictionary<ulong, HomeItem> wanted = copy.Home.Items.GroupBy(i => i.Id).ToDictionary(g => g.Key, g => g.First());
            HashSet<ulong> dropped = new HashSet<ulong>();
            int same = 0;
            foreach (GameObject off in s_HiddenBase)
            {
                DynamicStreamedItem streamed = off != null ? off.GetComponent<DynamicStreamedItem>() : null;
                Item item = ItemOf(streamed);
                if (item == null || streamed.StreamingScene == null || !live.Contains(streamed.StreamingScene.m_Key))
                {
                    continue;
                }

                // Only what changed is made again: an item where the snapshot has it keeps its switched-off object
                if (wanted.TryGetValue((ulong)item.ID, out HomeItem entry) && SamePlace(Describe(item), entry))
                {
                    same++;
                    continue;
                }

                dropped.Add((ulong)item.ID);
            }

            int gone = dropped.Count > 0 ? DropHiddenBase(live, dropped) : 0;
            if (gone > 0)
            {
                await UniTask.Yield(); // the old objects are gone
                SameWorld(generation);
                if (s_Shown == null)
                {
                    summary += "; its placed items not made again (the host's home is shown now)";
                    return;
                }
            }

            NormaliseStored(copy.Home);
            StreamingManager streaming = Singleton<StreamingManager>.TryGetInstance(out StreamingManager found) ? found : null;
            bool LiveHere(HomeItem entry) => streaming != null && streaming.GetStreamingScene(entry.Position) is StreamingScene scene && live.Contains(scene.m_Key);
            HomeRecord here = new HomeRecord { Items = copy.Home.Items.Where(LiveHere).ToList() };
            int placed = 0;
            foreach (HomeItem entry in copy.Home.Items.Where(e => !LiveHere(e)))
            {
                Item item = DecorSync.FindItem(entry.Id);
                if (item != null && item.ContextGameObject == null && IsKept(item) && item.CurrentContext.ToString() != entry.Context)
                {
                    item.SwitchToNullContext();
                }

                if (RestoreContext(item, entry))
                {
                    placed++;
                }
            }

            int made = ShowItems(here, out List<string> failed);
            int hidden = 0;
            foreach (HomeItem entry in here.Items)
            {
                GameObject shown = DecorSync.FindItem(entry.Id)?.ContextGameObject;
                if (shown == null || !shown.activeSelf)
                {
                    continue;
                }

                // Into its tile now (the game's Kinetic.Start does it, which a switched-off object does not run), so the tile
                // writes it
                DynamicStreamedItem streamed = shown.GetComponent<DynamicStreamedItem>();
                if (streamed != null && streamed.StreamingScene == null && streaming != null)
                {
                    streamed.SetScene(streaming.GetStreamingScene(RootPosition(shown)));
                }

                shown.SetActive(false);
                s_HiddenBase.Add(shown);
                s_HiddenBaseIds.Add(entry.Id);
                hidden++;
            }

            // An item whose switched-off object went and that the home no longer has: in no place (a hand, a destruction)
            HashSet<ulong> still = new HashSet<ulong>(copy.Home.AllItemIds);
            int left = 0;
            foreach (ulong id in dropped.Where(id => !still.Contains(id)))
            {
                Item item = DecorSync.FindItem(id);
                if (IsKept(item) && item.ContextGameObject == null)
                {
                    LeftHome(item);
                    left++;
                }
            }

            summary += $"; in {live.Count} tile(s) live here {same} switched-off item(s) unchanged, {gone} taken away, {hidden} made and switched off" +
                       (placed > 0 ? $", {placed} placed again elsewhere" : "") + (left > 0 ? $", {left} no longer in the home" : "") +
                       (failed.Count > 0 ? $"; not made: {string.Join(", ", failed.Take(5))}" : "");
            if (Configs.Debug_TraceLogging)
            {
                Record($"Kept a snapshot of the host's home: {summary}");
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            summary += "; its placed items not made again: " + e.Message;
        }
        finally
        {
            s_RebuildingBase--;
            kept?.Invoke(summary);
        }
    }

    /// <summary>
    /// The host stored an area owner's copy of a scene (G-12) as its buffer: while another home shows, an interior's buffer is
    /// the base's (a client showing the host's home may own it), so the base's kept buffer follows.
    /// </summary>
    public static void KeptAreaBuffer(StreamingScene scene)
    {
        if (s_Shown != null && IsInterior(scene) && WorldActionService.LocalIsHost)
        {
            s_BaseInteriors[scene.m_Key] = scene.m_Buffer != null && scene.m_Buffer.Length > 0 ? scene.m_Buffer : null;
        }
    }

    /// <summary>Whether this game has a home's interior loaded and live.</summary>
    public static bool InteriorLive() => Scenes().Any(s => IsInterior(s) && WorldActionService.IsAreaLive(s.m_Key));

    /// <summary>Whether an inventory is one of a home's stores (Storage, Pantry, ChickenTrough).</summary>
    public static bool IsHomeStore(string inventoryId) => inventoryId != null && StoreIds.Contains(inventoryId);

    /// <summary>
    /// Puts items into a store of a home this game does not show: the base's (while another home shows) or a record's (the
    /// host's own truth; a client's copy). False if this game keeps no such store.
    /// </summary>
    internal static bool AddToHiddenStore(string home, string storeId, IEnumerable<ulong> ids)
    {
        List<ulong> list;
        if (string.IsNullOrEmpty(home))
        {
            if (s_Shown == null)
            {
                return false;
            }

            if (!s_BaseStores.TryGetValue(storeId, out list))
            {
                s_BaseStores[storeId] = list = new List<ulong>();
            }
        }
        else
        {
            HomeRecord record = HomeFor(home);
            if (record == null)
            {
                return false;
            }

            if (!record.Stores.TryGetValue(storeId, out list))
            {
                record.Stores[storeId] = list = new List<ulong>();
            }
        }

        int added = 0;
        foreach (ulong id in ids)
        {
            if (!list.Contains(id))
            {
                list.Add(id);
                added++;
            }
        }

        Record($"{added} item(s) into the {storeId} of {HomeRules.HomeName(home)} (not shown here)");
        return true;
    }

    /// <summary>Takes items out of a store of a home this game does not show (the reverse of <see cref="AddToHiddenStore"/>): the IDs it held.</summary>
    internal static List<ulong> TakeFromHiddenStore(string home, string storeId, IEnumerable<ulong> ids)
    {
        List<ulong> list = null;
        if (string.IsNullOrEmpty(home))
        {
            if (s_Shown != null)
            {
                s_BaseStores.TryGetValue(storeId, out list);
            }
        }
        else
        {
            HomeFor(home)?.Stores.TryGetValue(storeId, out list);
        }

        List<ulong> taken = list == null ? new List<ulong>() : ids.Where(list.Contains).ToList();
        list?.RemoveAll(taken.Contains);
        return taken;
    }

    /// <summary>
    /// "The stores' other ways in" (A-18b): items the game's own code just put into a store shown here (a purchase's
    /// furniture, a reward's household items) belong in the player's own home: taken out of the store shown and put into
    /// that home's. Returns the home they are in now ("" the host's).
    /// </summary>
    internal static string MoveIntoOwnHome(GameInventory store, List<Item> items, string ownHome)
    {
        ownHome ??= "";
        if (store == null || items == null || items.Count == 0 || !IsHomeStore(store.ID) || HomeRules.ShowsHere(ownHome))
        {
            return HomeRules.ShownKey;
        }

        foreach (Item item in items)
        {
            store.Remove(item);
        }

        if (!AddToHiddenStore(ownHome, store.ID, items.Select(i => (ulong)i.ID)))
        {
            // No copy of that home here (a client's own home it never took): put back where the game put them
            foreach (Item item in items)
            {
                store.AddFromTransfer(item);
            }

            return HomeRules.ShownKey;
        }

        store.DoChanged();
        return ownHome;
    }

    /// <summary>A client: keeps the home it just made (the host keeps it too).</summary>
    internal static void KeepCopy(string owner, HomeRecord home) => SetHomeFor(owner, home);

    private static byte[] Bytes(HomeRecord home)
    {
        if (home == null)
        {
            return null;
        }

        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream))
        {
            home.Write(writer);
        }

        return stream.ToArray();
    }

    /// <summary>A home's stored items are in no place (a copy may hold one this game last had placed): taken out of it as the game's stash does.</summary>
    private static void NormaliseStored(HomeRecord home)
    {
        foreach (ulong id in home.Stores.Values.SelectMany(v => v))
        {
            Item item = DecorSync.FindItem(id);
            if (IsHomeContext(item) && item.ContextGameObject == null)
            {
                item.SwitchToNullContext();
            }
        }
    }

    /// <summary>
    /// An item a home's snapshot no longer has: in no place (a hand, a store, a destruction tells the rest). An egg no longer
    /// in the home was picked (its pick destroys it on the deciding game): destroyed here too (A-18e).
    /// </summary>
    private static void LeftHome(Item item)
    {
        if (HomeEggs.IsEgg(item))
        {
            Singleton<ItemManager>.Instance.DestroyItem(item);
            return;
        }

        item.SwitchToNullContext();
    }

    /// <summary>
    /// A-18e: the shown home's egg spawner state into the live spawners (those of one area, or all), once its items (its
    /// eggs among them) are made; then the game's own refresh on the game that lays for that home.
    /// </summary>
    private static void ShowEggs(HomeRecord home, string why, string onlyArea = null)
    {
        try
        {
            if (HomeEggs.ApplyAll(home?.Eggs, $"{HomeRules.HomeName(s_ShownOwner)}, {why}", onlyArea) > 0)
            {
                HomeEggs.CatchUp(why, onlyArea);
            }
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Record($"Could not put the eggs of {HomeRules.HomeName(s_ShownOwner)} in ({why}): {e.Message}");
        }
    }

    /// <summary>Whether a shown item stands where a home's entry has it (the same context, parent and display, within 1 cm and half a degree).</summary>
    private static bool SamePlace(HomeItem now, HomeItem entry) =>
        now.Context == entry.Context && now.ParentId == entry.ParentId && now.Display == entry.Display &&
        (now.Position - entry.Position).sqrMagnitude < 0.0001f && Quaternion.Angle(now.Rotation, entry.Rotation) < 0.5f;

    /// <summary>
    /// A client going back to the host's home: its switched-off copies of the base's items in the tiles the host's copy holds are
    /// destroyed (the copy replaces them); with <paramref name="only"/>, only those items' (the host keeping a snapshot).
    /// </summary>
    private static int DropHiddenBase(ICollection<string> tiles, ICollection<ulong> only = null)
    {
        int count = 0;
        for (int i = s_HiddenBase.Count - 1; i >= 0; i--)
        {
            GameObject hidden = s_HiddenBase[i];
            DynamicStreamedItem streamed = hidden != null ? hidden.GetComponent<DynamicStreamedItem>() : null;
            string key = streamed != null && streamed.StreamingScene != null ? streamed.StreamingScene.m_Key : null;
            if (key == null || !tiles.Contains(key))
            {
                continue;
            }

            Item item = ItemOf(streamed);
            if (only != null && (item == null || !only.Contains((ulong)item.ID)))
            {
                continue;
            }
            if (item != null)
            {
                s_HiddenBaseIds.Remove((ulong)item.ID);
            }

            s_HiddenBase.RemoveAt(i);
            UnityEngine.Object.Destroy(hidden);
            count++;
        }

        return count;
    }

    /// <summary>
    /// A client showing another player's home: takes the host's copy of it again and shows that (its own copy may be behind:
    /// it applied that home's changes only where it had them loaded). One at a time; asked again if needed meanwhile.
    /// </summary>
    private static async UniTaskVoid RefreshShownFromHost(string why, string sceneKey = null)
    {
        if (s_Refreshing)
        {
            s_RefreshAgain = true;
            return;
        }

        s_Refreshing = true;
        try
        {
            do
            {
                s_RefreshAgain = false;
                string owner = s_ShownOwner;
                int generation = s_WorldGeneration;
                if (owner == null || !WorldActionService.InSharedWorld || WorldActionService.LocalIsHost)
                {
                    return;
                }

                HomeCopy copy;
                try
                {
                    copy = await HomeHandler.RequestCopy(owner);
                    SameWorld(generation);
                }
                catch (Exception e)
                {
                    Record($"Could not take the host's copy of {HomeRules.HomeName(owner)} ({why}): {e.Message}; showing this game's own");
                    if (s_Shown != null && !s_Busy)
                    {
                        ShowItems(s_Shown, out _);
                        if (sceneKey != null)
                        {
                            ShowEggs(s_Shown, why, sceneKey);
                        }
                    }

                    return;
                }

                if (!HomeRules.Same(owner, s_ShownOwner) || s_Busy || s_Shown == null)
                {
                    continue; // switched meanwhile
                }

                if (SameBytes(s_HostCopyBytes, Bytes(copy.Home)))
                {
                    // The same home as shown (only the scene just loaded is new): its items' records, and the items not made yet
                    AreaState.ApplyResult same = AreaState.ApplyItemRecords(copy.Records);
                    int made = ShowItems(s_Shown, out List<string> notMade);
                    if (sceneKey != null)
                    {
                        ShowEggs(s_Shown, why, sceneKey); // its egg spawners read the base's state as it loaded
                    }
                    if (made > 0 || notMade.Count > 0 || same.Created > 0 || same.Updated > 0)
                    {
                        Record($"{HomeRules.HomeName(owner)} taken from the host again ({why}): unchanged, {same}, {made} made" +
                               (notMade.Count > 0 ? $"; not shown: {string.Join(", ", notMade.Take(5))}" : ""));
                    }

                    continue;
                }

                if (DecorSync.LocalMoving() != null)
                {
                    // The item in this player's hands is one of the objects a refresh remakes: once it is put down
                    await UniTask.Delay(TimeSpan.FromSeconds(1), ignoreTimeScale: true);
                    s_RefreshAgain = true;
                    continue;
                }

                s_Busy = true;
                BeginDefer(owner);
                try
                {
                    HomeRecord old = s_Shown;
                    int hidden = HideItems(old);
                    await UniTask.Yield();
                    SameWorld(generation);
                    AreaState.ApplyResult records = AreaState.ApplyItemRecords(copy.Records);
                    NormaliseStored(copy.Home);
                    SetHomeFor(owner, copy.Home);
                    s_Shown = copy.Home;
                    s_ShownIds.Clear();
                    s_ShownIds.UnionWith(copy.Home.Items.Select(i => i.Id));
                    foreach (string id in StoreIds)
                    {
                        PutStore(id, copy.Home.Stores.TryGetValue(id, out List<ulong> ids) ? ids : new List<ulong>());
                    }

                    ApplyStyles(copy.Home.Styles);

                    // An interior loaded with an older buffer than the host's (the host's last copy, not this game's own capture of it): loaded again
                    List<StreamingScene> stale = Scenes().Where(IsInterior).Where(scene =>
                        scene.m_Loader is StreamingSceneLoaderRuntime runtime && runtime.m_State != StreamingSceneLoaderRuntime.State.Unloaded &&
                        !SameBytes(s_HostInteriors.TryGetValue(scene.m_Key, out byte[] a) ? a : null, copy.Home.Interiors.TryGetValue(scene.m_Key, out byte[] b) ? b : null)).ToList();
                    NoteHostCopy(copy.Home);
                    if (stale.Count > 0)
                    {
                        s_KeepFreshInteriors = true;
                        try
                        {
                            await ReloadInteriors(stale);
                            SameWorld(generation);
                        }
                        finally
                        {
                            s_KeepFreshInteriors = false;
                        }
                    }

                    HideBase();
                    int shown = ShowItems(copy.Home, out List<string> failed);
                    ShowEggs(copy.Home, why);
                    Record($"{HomeRules.HomeName(owner)} taken from the host again ({why}): {hidden} item(s) taken out, {records}, {shown} shown" +
                           (stale.Count > 0 ? $", {stale.Count} interior(s) loaded again" : "") + (failed.Count > 0 ? $"; not shown: {string.Join(", ", failed.Take(5))}" : ""));
                }
                finally
                {
                    Forcing.Clear();
                    s_Busy = false;
                    EndDefer();
                }
            }
            while (s_RefreshAgain);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Record($"Taking the host's copy of the shown home again failed: {e.Message}");
        }
        finally
        {
            s_Refreshing = false;
        }
    }

    private static bool SameBytes(byte[] a, byte[] b)
    {
        if (a == null || b == null)
        {
            return a == null && b == null;
        }

        return a.Length == b.Length && a.SequenceEqual(b);
    }

    /// <summary>Whether the game's streaming wants a scene loaded now (the player near it): an interior left behind is not loaded again.</summary>
    private static bool Wanted(StreamingScene scene) => scene?.m_Loader is StreamingSceneLoaderRuntime runtime && (runtime.Load || runtime.Pinned);

    /// <summary>Unloads these interiors (a forced unload) and waits until those the streaming still wants are loaded and live again.</summary>
    private static async UniTask ReloadInteriors(List<StreamingScene> reload)
    {
        foreach (StreamingScene scene in reload)
        {
            Forcing.Add((StreamingSceneLoaderRuntime)scene.m_Loader);
        }

        float unloadStart = Time.realtimeSinceStartup;
        while (reload.Any(s => ((StreamingSceneLoaderRuntime)s.m_Loader).m_State != StreamingSceneLoaderRuntime.State.Unloaded) && Time.realtimeSinceStartup - unloadStart < 30f)
        {
            await UniTask.Yield();
        }

        Forcing.Clear();
        float loadStart = Time.realtimeSinceStartup;
        while (reload.Any(s => Wanted(s) && !WorldActionService.IsAreaLive(s.m_Key)) && Time.realtimeSinceStartup - loadStart < 30f)
        {
            await UniTask.Yield();
        }
    }

    // ------------------------------------------------------------------ the switch itself

    /// <summary>
    /// Shows a home on this game: <paramref name="owner"/> a player's user ID, or null for the host's (the game's own). Its
    /// parts that are loaded switch now, the others as they load. A client takes the host's copy of the home first; one
    /// leaving the host's home gives up deciding the homestead's areas (with a last snapshot each) first. The room is told.
    /// </summary>
    public static async UniTask<object> Show(string owner)
    {
        if (s_Busy)
        {
            throw new InvalidOperationException("A switch is under way");
        }

        owner = string.IsNullOrEmpty(owner) ? null : owner;
        bool shared = WorldActionService.InSharedWorld;
        bool client = shared && !WorldActionService.LocalIsHost;
        if (owner != null && HomeFor(owner) == null && !(client && HomeRules.HasHome(owner)))
        {
            throw new InvalidOperationException($"{HomeRules.PlayerName(owner)} has no home yet");
        }

        if (HomeRules.Same(owner, s_ShownOwner))
        {
            return new { switched = false, note = "already shown", report = Report() };
        }

        if (DecorSync.LocalMoving() != null)
        {
            throw new InvalidOperationException("Put the item in your hands down first");
        }

        if (shared && !client && DecorSync.Hands.Any(h => h.Value.Actor != WorldActionService.LocalActorNumber))
        {
            // An item in another player's hands belongs to the home shown: it could be placed or put away only there
            int actor = DecorSync.Hands.First(h => h.Value.Actor != WorldActionService.LocalActorNumber).Value.Actor;
            string user = WorldActionService.UserIdOf(actor);
            throw new InvalidOperationException($"{(user != null ? HomeRules.PlayerName(user) : "Another player")} is decorating: wait until they put the item down");
        }

        s_Busy = true;
        bool switched = false;
        int generation = s_WorldGeneration;
        float start = Time.realtimeSinceStartup;
        List<string> log = new List<string>();
        try
        {
            // A-18e: an egg spawner laying now (its feed taken from the trough shown, its egg not made yet) finishes first
            while (HomeEggs.Laying() && Time.realtimeSinceStartup - start < 3f)
            {
                await UniTask.Yield();
            }

            SameWorld(generation);

            string fromName = HomeRules.HomeName(s_ShownOwner);
            HomeRecord target = null;
            HomeCopy copy = null;
            if (client)
            {
                string current = HomeRules.ShownKey;
                if (HomeDeciders.DecidesHere(current))
                {
                    // A-18c: this game decides the home it leaves: its last snapshot, kept by the host, and the room told at
                    // once that this game leaves it, so the host hands it on
                    log.Add(await HomeDeciders.GiveUp(current));
                    SameWorld(generation);
                    HomeHandler.TellShown(owner ?? "");
                }

                copy = await HomeHandler.RequestCopy(owner ?? "");
                SameWorld(generation);
                BeginDefer(owner ?? "");
                log.Add($"the host's copy: {copy}");
                if (owner != null)
                {
                    target = copy.Home;
                    SetHomeFor(owner, target);
                }

                if (s_Shown == null && owner != null)
                {
                    // Leaving the host's home: this game's areas of the homestead go back to the host, with their state now,
                    // and the host hears of it before this game's copy of the host's home can fall behind
                    log.Add(await AreaStateService.GiveUpHomestead());
                    SameWorld(generation);
                    HomeHandler.TellShown(owner);
                }
            }
            else if (owner != null)
            {
                if (shared)
                {
                    // A-18c: a home a client decides: the host decides it from now, with that client's last snapshot
                    log.Add(await HomeDeciders.TakeOver(owner));
                    SameWorld(generation);
                }

                NetworkPlayerData record = RecordOf(owner);
                target = HomeFor(owner);
                owner = record?.UserID ?? owner;
            }
            else if (shared)
            {
                // Its own home, which a client may decide meanwhile as any other: that client's last snapshot into the base first
                log.Add(await HomeDeciders.TakeOver(""));
                SameWorld(generation);
            }

            // 1. What this game shows now goes: the shown home's state into its record (the host's, offline) and its objects
            // destroyed, or the base's switched off
            if (s_Shown != null)
            {
                RefreshShown(); // a client's copy too: it is what this game shows, until the host's comes again
                log.Add($"{HideItems(s_Shown)} placed item(s) of {fromName} taken out of the world");
            }
            else
            {
                foreach (string id in StoreIds)
                {
                    s_BaseStores[id] = LiveStore(id);
                }

                s_BaseStyles = CaptureStyles();
                HomeEggs.KeepBase(); // A-18e: the base's egg spawners, written while another home shows
                log.Add($"{HideBase()} placed item(s) of the host's home switched off");
            }

            Leaving = s_ShownOwner ?? "";
            if (copy != null && owner == null)
            {
                log.Add($"{DropHiddenBase(copy.Tiles)} of this game's switched-off items of the host's home dropped for the host's copy");
                if (Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming != null)
                {
                    List<string> behind = HomesteadTiles(streaming).Where(t => t.StreamedScene != null && !copy.Tiles.Contains(t.m_Key)).Select(t => t.m_Key).ToList();
                    if (behind.Count > 0)
                    {
                        s_StaleTiles.UnionWith(behind);
                        log.Add($"not claimed until they unload (the host has them unloaded, this game's copy may be behind): {string.Join(", ", behind)}");
                    }
                }
            }

            // 2. The interiors unload (an unload while another home shows takes that home's state; the buffer field keeps the base's)
            List<StreamingScene> interiors = Scenes().Where(IsInterior).ToList();
            List<StreamingScene> reload = interiors.Where(s => s.m_Loader is StreamingSceneLoaderRuntime runtime && runtime.m_State != StreamingSceneLoaderRuntime.State.Unloaded).ToList();
            foreach (StreamingScene scene in reload)
            {
                Forcing.Add((StreamingSceneLoaderRuntime)scene.m_Loader);
            }

            float unloadStart = Time.realtimeSinceStartup;
            while (reload.Any(s => ((StreamingSceneLoaderRuntime)s.m_Loader).m_State != StreamingSceneLoaderRuntime.State.Unloaded) && Time.realtimeSinceStartup - unloadStart < 30f)
            {
                await UniTask.Yield();
            }

            SameWorld(generation);
            if (reload.Any(s => ((StreamingSceneLoaderRuntime)s.m_Loader).m_State != StreamingSceneLoaderRuntime.State.Unloaded))
            {
                throw new InvalidOperationException("The home's interior did not unload in 30 s");
            }

            // 3. The other home is now the one shown: the base's buffers kept, the stores and universal styles changed
            if (s_Shown == null)
            {
                foreach (StreamingScene scene in interiors)
                {
                    s_BaseInteriors[scene.m_Key] = scene.m_Buffer != null && scene.m_Buffer.Length > 0 ? scene.m_Buffer : null;
                }
            }

            s_ShownOwner = owner;
            s_Shown = target;
            Leaving = null;
            if (copy != null)
            {
                NoteHostCopy(target);
            }
            s_ShownIds.Clear();
            if (target != null)
            {
                s_ShownIds.UnionWith(target.Items.Select(i => i.Id));
            }

            HomeRecord baseCopy = copy != null && owner == null ? copy.Home : null;
            foreach (string id in StoreIds)
            {
                List<ulong> ids = target != null
                    ? target.Stores.TryGetValue(id, out List<ulong> shown) ? shown : new List<ulong>()
                    : baseCopy != null
                        ? baseCopy.Stores.TryGetValue(id, out List<ulong> fresh) ? fresh : new List<ulong>()
                        : s_BaseStores.TryGetValue(id, out List<ulong> own) ? own : LiveStore(id);
                PutStore(id, ids);
            }

            ApplyStyles(target != null ? target.Styles : baseCopy != null ? baseCopy.Styles : s_BaseStyles);
            if (target == null)
            {
                // The base's interiors: the host's copy (a client), else as kept when this game left them
                foreach (StreamingScene scene in interiors)
                {
                    if (baseCopy != null ? baseCopy.Interiors.TryGetValue(scene.m_Key, out byte[] buffer) : s_BaseInteriors.TryGetValue(scene.m_Key, out buffer))
                    {
                        scene.m_Buffer = buffer;
                    }
                }

                s_BaseStores.Clear();
                s_BaseStyles = null;
            }

            log.Add($"interiors unloaded in {Time.realtimeSinceStartup - unloadStart:0.00} s; stores and universal styles now {HomeRules.HomeName(owner)}'s");

            // 4. The interiors load again (the shown home's buffer read), then the shown home's items
            Forcing.Clear();
            float loadStart = Time.realtimeSinceStartup;
            while (reload.Any(s => Wanted(s) && !WorldActionService.IsAreaLive(s.m_Key)) && Time.realtimeSinceStartup - loadStart < 30f)
            {
                await UniTask.Yield();
            }

            await UniTask.Yield(); // the destroyed objects are gone
            SameWorld(generation);
            if (copy != null)
            {
                log.Add($"item records: {AreaState.ApplyItemRecords(copy.Records)}");
                NormaliseStored(copy.Home);
            }

            List<string> failed = new List<string>();
            if (target != null)
            {
                HideBase(); // a tile that loaded during the switch
                log.Add($"interiors loaded in {Time.realtimeSinceStartup - loadStart:0.00} s; {ShowItems(target, out failed)} of {target.Items.Count} placed item(s) of {HomeRules.HomeName(owner)} made");
                log.Add($"{HomeEggs.ApplyAll(target.Eggs, $"{HomeRules.HomeName(owner)} shown")} egg spawner(s) now {HomeRules.HomeName(owner)}'s" +
                        (target.Eggs == null ? " (none kept yet: fresh)" : ""));
            }
            else
            {
                s_BaseInteriors.Clear();
                int back = ShowBase();
                int made = baseCopy != null ? ShowItems(baseCopy, out failed) : 0;
                log.Add($"interiors loaded in {Time.realtimeSinceStartup - loadStart:0.00} s; {back} placed item(s) of the host's home back" +
                        (baseCopy != null ? $", {made} made from the host's copy" : ""));
                log.Add($"{HomeEggs.ApplyBase(baseCopy?.Eggs, "the host's home shown")} egg spawner(s) of the host's home back");
            }

            int held = EndDefer();
            if (held > 0)
            {
                log.Add($"{held} change(s) made meanwhile applied");
            }

            HomeHandler.TellShown();
            switched = true;
            MailboxPeopleTab.Refresh();
            CookingSync.RefreshPrompts(); // A-18e: the kitchen shown is now this home's
            s_Busy = false;
            HomeEggs.CatchUp("shown"); // A-18e: on the game that lays for it (a client named its decider catches up then)
            Record($"Now showing {HomeRules.HomeName(owner)} ({Time.realtimeSinceStartup - start:0.00} s): {string.Join("; ", log)}" +
                   (failed.Count > 0 ? $"; not shown: {string.Join(", ", failed.Take(10))}" : ""));
            return new { switched = true, seconds = Math.Round(Time.realtimeSinceStartup - start, 2), log, failed, report = Report() };
        }
        finally
        {
            Forcing.Clear();
            s_Busy = false;
            Leaving = null;
            if (s_DeferFor != null)
            {
                // A switch that failed: what was held is for a home this game does not show
                s_Deferred.Clear();
                s_DeferFor = null;
            }

            if (!switched && shared)
            {
                HomeHandler.TellShown(); // the room may have heard of the switch before it failed
            }

            if (shared && !client)
            {
                HomeDeciders.EndTakeOver();
            }
        }
    }

    public static object Report()
    {
        int liveHome = 0;
        foreach (StreamingScene scene in Scenes())
        {
            liveHome += scene.m_DynamicItems.Count(d => d != null && d.gameObject.activeSelf && IsHomeItem(d, out _));
        }

        return new
        {
            shown = s_ShownOwner == null ? "the host's (the game's own)" : $"{Name(s_ShownOwner)} ({s_ShownOwner})",
            busy = s_Busy,
            homestead = s_Shape != null || NoteShape() ? $"{s_Shape.Length} points, centre {Centre()}" : "not seen yet",
            placedItemsShownNow = liveHome,
            baseSwitchedOff = s_HiddenBaseIds.Count,
            baseInteriors = s_BaseInteriors.ToDictionary(p => Path.GetFileNameWithoutExtension(p.Key), p => p.Value?.Length),
            baseStores = s_BaseStores.ToDictionary(p => p.Key, p => p.Value.Count),
            stores = StoreIds.ToDictionary(id => id, id => LiveStore(id).Count),
            rules = HomeRules.Report(),
            eggs = HomeEggs.Report(),
            hobbits = HomeHobbits.Report(),
            copiesKept = s_Copies.ToDictionary(p => p.Key, p => p.Value.Summary),
            homesteadAreas = Singleton<StreamingManager>.TryGetInstance(out StreamingManager streamingNow) && streamingNow != null
                ? HomesteadTiles(streamingNow).Select(t => t.Name).ToList()
                : new List<string>(),
            homes = Homes().Select(h => new
            {
                owner = h.owner,
                name = h.name,
                hasHome = h.hasHome,
                home = h.owner != null ? RecordOf(h.owner)?.Home?.Summary : null,
            }).ToList(),
            log = s_Log.Skip(Math.Max(0, s_Log.Count - 10)).ToList(),
        };
    }
}
