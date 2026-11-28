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
/// This game shows another home only offline or hosting alone (serving a home to a client is A-18b's next slice).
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

    /// <summary>A new world: nothing shown over the game's home.</summary>
    public static void ResetWorld()
    {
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
        Forcing.Clear();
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
        else if (boundary == null && s_Shape == null)
        {
            boundary = UnityEngine.Object.FindObjectsOfType<HomeDecorationHomesteadBoundary>(true).FirstOrDefault();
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
        return IsHomeContext(item) && InShape(RootPosition(streamed.gameObject));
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

    private static NetworkPlayerData RecordOf(string owner) =>
        NetworkPlayerSaveDataManager.Instance?.AllPlayerData.FirstOrDefault(d => d?.UserID != null && d.UserID.Equals(owner, StringComparison.OrdinalIgnoreCase));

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
                if (!live.ContainsKey(old.Id) && IsHomeContext(item) && item.ContextGameObject == null)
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

            s_Shown.Styles = CaptureStyles();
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
               (streamed.gameObject.activeSelf && !s_HiddenBaseIds.Contains(id) && IsHomeContext(item) && InShape(RootPosition(streamed.gameObject)));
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

    /// <summary>An interior about to unload while another home shows: its live state is the shown home's.</summary>
    public static void BeforeUnload(StreamingScene scene)
    {
        if (s_Shown != null && IsInterior(scene) && scene.StreamedScene != null)
        {
            s_Shown.Interiors[scene.m_Key] = CaptureScene(scene);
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
        if (scene == null || IsInterior(scene))
        {
            return;
        }

        if (s_Shape == null && scene.m_Loader != null && scene.m_Loader.Scene.IsValid() && scene.m_Loader.Scene.isLoaded)
        {
            NoteShape(scene.m_Loader.Scene.GetRootGameObjects());
        }

        if (s_Shown == null || s_Busy)
        {
            return;
        }

        int hidden = HideBase(scene);
        ShowAfterLoad(scene.Name, hidden).Forget();
    }

    /// <summary>The shown home's items in a scene just loaded, once the scene counts as live (a frame after its post-load).</summary>
    private static async UniTaskVoid ShowAfterLoad(string scene, int hidden)
    {
        await UniTask.Yield();
        HomeRecord home = s_Shown;
        if (home == null || s_Busy)
        {
            return;
        }

        int shown = ShowItems(home, out _);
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
            }
            else
            {
                continue;
            }

            if (item.ContextGameObject != null)
            {
                shown++;
            }
            else if (why != null && !why.Contains("not loaded"))
            {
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
    private static bool RestoreContext(Item item, HomeItem entry)
    {
        if (item == null || item.CurrentContext != CommonContexts.Null || item.ContextGameObject != null || string.IsNullOrEmpty(entry.Context))
        {
            return false;
        }

        ContextID context = new ContextID(entry.Context);
        if (context != PlaceableAspect.ContextId && context != GardenableAspect.ContextId)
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

    /// <summary>Destroys the objects of a home's items, as a tile's unload does: each item keeps its context and place.</summary>
    private static int HideItems(HomeRecord home)
    {
        int count = 0;
        foreach (HomeItem entry in home.Items)
        {
            Item item = DecorSync.FindItem(entry.Id);
            if (item?.ContextGameObject != null)
            {
                UnityEngine.Object.Destroy(item.ContextGameObject);
                count++;
            }
        }

        return count;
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

    /// <summary>
    /// Shows a home on this game: <paramref name="owner"/> a record's user ID, or null for the game's own (the host's). Offline
    /// or hosting alone; the player at the home (its homestead loaded).
    /// </summary>
    public static async UniTask<object> Show(string owner)
    {
        if (s_Busy)
        {
            throw new InvalidOperationException("A switch is under way");
        }

        if (WorldActionService.InSharedWorld)
        {
            throw new InvalidOperationException("Homes are switched offline or hosting alone for now (serving a home to another player's game is A-18b's next slice)");
        }

        HomeRecord target = null;
        if (owner != null)
        {
            NetworkPlayerData record = RecordOf(owner) ?? throw new ArgumentException($"No player record '{owner}' in this world");
            target = record.Home ?? throw new InvalidOperationException($"{Name(owner)} has no home yet (make one first)");
            owner = record.UserID;
        }

        if (string.Equals(owner, s_ShownOwner, StringComparison.OrdinalIgnoreCase))
        {
            return new { switched = false, note = "already shown", report = Report() };
        }

        if (!NoteShape() || !Loaded(Centre()))
        {
            throw new InvalidOperationException("The homestead is not loaded here: stand at the home");
        }

        s_Busy = true;
        float start = Time.realtimeSinceStartup;
        List<string> log = new List<string>();
        try
        {
            string fromName = Name(s_ShownOwner);

            // 1. What this game shows now goes: the shown home's state into its record and its objects destroyed, or the base's switched off
            if (s_Shown != null)
            {
                RefreshShown();
                log.Add($"{HideItems(s_Shown)} placed item(s) of {fromName}'s home taken out of the world");
            }
            else
            {
                foreach (string id in StoreIds)
                {
                    s_BaseStores[id] = LiveStore(id);
                }

                s_BaseStyles = CaptureStyles();
                log.Add($"{HideBase()} placed item(s) of the host's home switched off");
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
            s_ShownIds.Clear();
            if (target != null)
            {
                s_ShownIds.UnionWith(target.Items.Select(i => i.Id));
            }

            foreach (string id in StoreIds)
            {
                PutStore(id, target != null ? target.Stores.TryGetValue(id, out List<ulong> ids) ? ids : new List<ulong>() : s_BaseStores.TryGetValue(id, out List<ulong> own) ? own : LiveStore(id));
            }

            ApplyStyles(target != null ? target.Styles : s_BaseStyles);
            if (target == null)
            {
                s_BaseStores.Clear();
                s_BaseStyles = null;
            }

            log.Add($"interiors unloaded in {Time.realtimeSinceStartup - unloadStart:0.00} s; stores and universal styles now {Name(owner)}'s");

            // 4. The interiors load again (the shown home's buffer read), then the shown home's items
            Forcing.Clear();
            float loadStart = Time.realtimeSinceStartup;
            while (reload.Any(s => !WorldActionService.IsAreaLive(s.m_Key)) && Time.realtimeSinceStartup - loadStart < 30f)
            {
                await UniTask.Yield();
            }

            await UniTask.Yield(); // the destroyed objects are gone
            List<string> failed = new List<string>();
            if (target != null)
            {
                log.Add($"interiors loaded in {Time.realtimeSinceStartup - loadStart:0.00} s; {ShowItems(target, out failed)} of {target.Items.Count} placed item(s) of {Name(owner)}'s home made");
            }
            else
            {
                if (s_BaseInteriors.Count > 0)
                {
                    s_BaseInteriors.Clear();
                }

                log.Add($"interiors loaded in {Time.realtimeSinceStartup - loadStart:0.00} s; {ShowBase()} placed item(s) of the host's home back");
            }

            Record($"Now showing {Name(owner)}'s home ({Time.realtimeSinceStartup - start:0.00} s): {string.Join("; ", log)}" +
                   (failed.Count > 0 ? $"; not shown: {string.Join(", ", failed.Take(10))}" : ""));
            return new { switched = true, seconds = Math.Round(Time.realtimeSinceStartup - start, 2), log, failed, report = Report() };
        }
        finally
        {
            Forcing.Clear();
            s_Busy = false;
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
