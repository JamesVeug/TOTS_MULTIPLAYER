using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using TotS;
using TotS.Inventory;
using TotS.Items;
using TotS.AddressableUtils;
using TotS.Streaming;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.SceneManagement;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// Make a new home (A-18b; the user's decision 1, 2026-11-27; <c>docs/systems/22-homes.md</c>, section 2): the game's starting
/// homestead, as a new game starts. A world tile with no buffer makes its items from a scene of its own (its initial items,
/// <c>StreamingScene.ProcessInitialItems</c>); this loads that scene of every tile under the homestead and makes items (in
/// this game's ID range) of the objects inside the homestead only, as the game's processing does, then destroys their objects:
/// the items stay in their placed context with no object, as a hidden home's do. The stores get a new game's Storage, Pantry
/// and ChickenTrough items; the interior has no buffer (the game's new-game styling) and no universal style.
/// </summary>
internal static class NewHome
{
    private static bool s_Busy;

    /// <summary>The host or offline (a test aid): makes a player record a new home, kept in their record.</summary>
    public static async UniTask<object> Make(string owner)
    {
        if (WorldActionService.InSharedWorld && !WorldActionService.LocalIsHost)
        {
            throw new InvalidOperationException("A client makes its own home only (MakeOwn)");
        }

        NetworkPlayerData record = NetworkPlayerSaveDataManager.Instance?.AllPlayerData
            .FirstOrDefault(d => d?.UserID != null && d.UserID.Equals(owner, StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"No player record '{owner}' in this world");
        if (record.Home != null)
        {
            throw new InvalidOperationException("That player has a home already (one home per player)");
        }

        float start = Time.realtimeSinceStartup;
        List<string> log = new List<string>();
        HomeRecord home = await Build(log);
        record.Home = home;
        HomeRules.NoteHomeMade(record.UserID);
        HomeAccess.ForNewHome(record); // A-18d: the host's default
        float seconds = Time.realtimeSinceStartup - start;
        Debug.Log($"[Homes] Made a new home for {owner} ({seconds:0.00} s): {home.Summary}; {string.Join("; ", log)}");
        return new { made = true, seconds = Math.Round(seconds, 2), home = home.Summary, log };
    }

    /// <summary>
    /// A client at the letterbox: makes its player a new home (its items in this game's ID range), gives it to the host, which
    /// keeps it in the player's record, and keeps a copy here. One home per player.
    /// </summary>
    public static async UniTask<object> MakeOwn()
    {
        string local = NetworkPlayerSaveDataManager.LocalUserID;
        if (!WorldActionService.InSharedWorld || WorldActionService.LocalIsHost || local == null)
        {
            throw new InvalidOperationException("Only a player who joined a host's world makes a home of their own (the host's home is the game's own)");
        }

        if (HomeRules.HasHome(local))
        {
            throw new InvalidOperationException("You have a home already (one home per player)");
        }

        float start = Time.realtimeSinceStartup;
        List<string> log = new List<string>();
        HomeRecord home = await Build(log);
        HomeCopy made = new HomeCopy { Owner = local, Home = home };
        made.AddRecords();
        try
        {
            await HomeHandler.SendNewHome(made);
        }
        catch (Exception)
        {
            // The host did not keep it: its items go
            foreach (ulong id in home.AllItemIds.ToList())
            {
                Item item = DecorSync.FindItem(id);
                if (item != null)
                {
                    Singleton<ItemManager>.Instance.DestroyItem(item);
                }
            }

            throw;
        }

        HomeLayer.KeepCopy(local, home);
        HomeRules.NoteHomeMade(local);
        float seconds = Time.realtimeSinceStartup - start;
        Debug.Log($"[Homes] Made this player a new home ({seconds:0.00} s), kept by the host: {home.Summary}; {string.Join("; ", log)}");
        return new { made = true, seconds = Math.Round(seconds, 2), home = home.Summary, log };
    }

    /// <summary>The game's starting homestead, made here (this game's ID range); the player at the home.</summary>
    private static async UniTask<HomeRecord> Build(List<string> log)
    {
        if (s_Busy)
        {
            throw new InvalidOperationException("A new home is being made");
        }

        if (!HomeLayer.NoteShape() || !Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) || streaming == null)
        {
            throw new InvalidOperationException("The homestead is not loaded here: stand at the home");
        }

        List<StreamingScene> tiles = HomeLayer.HomesteadTiles(streaming);
        if (tiles.Count == 0 || tiles.Any(t => t.StreamedScene == null))
        {
            throw new InvalidOperationException("The homestead is not loaded here: stand at the home");
        }

        s_Busy = true;
        try
        {
            HomeRecord home = new HomeRecord();
            foreach (StreamingScene tile in tiles)
            {
                StreamedScene streamed = tile.StreamedScene;
                if (streamed == null)
                {
                    log.Add($"{tile.Name}: not loaded, left out");
                    continue;
                }

                int before = home.Items.Count;
                int other = 0;
                void Process(Scene scene)
                {
                    foreach (GameObject root in scene.GetRootGameObjects())
                    {
                        if (root.GetComponent<DynamicStreamedItem>() != null && HomeLayer.InShape(root.transform.position))
                        {
                            MakeItems(root, home, ref other);
                        }

                        // Nothing of the scene may start (a placed item's Start files it into the tile under it)
                        root.SetActive(false);
                        UnityEngine.Object.Destroy(root);
                    }
                }

                AssetReferenceScene reference = streamed.InitialItemsSceneReference;
                if (reference != null && reference.RuntimeKeyIsValid())
                {
                    AsyncOperationHandle<SceneInstance> handle = reference.LoadSceneAsync(LoadSceneMode.Additive);
                    UniTaskCompletionSource loaded = new UniTaskCompletionSource();
                    handle.Completed += h =>
                    {
                        try
                        {
                            if (h.Status == AsyncOperationStatus.Succeeded)
                            {
                                Process(h.Result.Scene);
                            }
                        }
                        finally
                        {
                            loaded.TrySetResult();
                        }
                    };
                    await loaded.Task;
                    if (handle.Status == AsyncOperationStatus.Succeeded)
                    {
                        await Addressables.UnloadSceneAsync(handle.Result).ToUniTask();
                    }
                }
                else if (!string.IsNullOrEmpty(streamed.InitialItemsScenePath))
                {
                    string path = streamed.InitialItemsScenePath;
                    int buildIndex = StreamingManager.GetBuildIndex(path);
                    if (buildIndex < 0)
                    {
                        log.Add($"{tile.Name}: its initial items' scene is not in the build");
                        continue;
                    }

                    AsyncOperation operation = SceneManager.LoadSceneAsync(buildIndex, LoadSceneMode.Additive);
                    UniTaskCompletionSource loaded = new UniTaskCompletionSource();
                    operation.completed += _ =>
                    {
                        try
                        {
                            Scene scene = SceneManager.GetSceneByPath(path);
                            if (scene.IsValid())
                            {
                                Process(scene);
                            }
                        }
                        finally
                        {
                            loaded.TrySetResult();
                        }
                    };
                    await loaded.Task;
                    Scene done = SceneManager.GetSceneByPath(path);
                    if (done.IsValid() && done.isLoaded)
                    {
                        await SceneManager.UnloadSceneAsync(done).ToUniTask();
                    }
                }
                else
                {
                    log.Add($"{tile.Name}: no initial items");
                    continue;
                }

                log.Add($"{tile.Name}: {home.Items.Count - before} placed item(s) made" + (other > 0 ? $" ({other} not placed, destroyed)" : ""));
            }

            MakeStores(home, log);
            return home;
        }
        finally
        {
            s_Busy = false;
        }
    }

    /// <summary>
    /// The game's processing of one initial item and the items under it (<c>StreamingScene.ProcessInitialItem</c>), without
    /// filing it into a tile: an item made for the object, its initial-item set-up run; then its place recorded.
    /// </summary>
    private static void MakeItems(GameObject go, HomeRecord home, ref int other)
    {
        DynamicStreamedItem component = go.GetComponent<DynamicStreamedItem>();
        if (component == null)
        {
            return;
        }

        ItemManager items = Singleton<ItemManager>.Instance;
        items.CreateItemAndAttach(component.SerialisedID, go);
        foreach (IInitialItem initial in component.GetComponentsInChildren<IInitialItem>(true))
        {
            try
            {
                initial.InitializeInitialItem();
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Homes] A new home's {go.name}: its initial set-up threw {e.Message}");
            }
        }

        Item item = component.IsAttachedToItem ? component.m_ItemClient.Item : null;
        if (HomeLayer.IsHomeContext(item))
        {
            HomeItem entry = HomeLayer.Describe(item);
            if (entry.ParentId == 0)
            {
                // In the initial items' scene an item standing on another is its child
                DynamicStreamedItem under = go.transform.parent != null ? go.transform.parent.GetComponentInParent<DynamicStreamedItem>() : null;
                if (under != null && under.IsAttachedToItem)
                {
                    entry.ParentId = (ulong)under.m_ItemClient.Item.ID;
                }
            }

            home.Items.Add(entry);
        }
        else if (item != null)
        {
            other++;
            items.DestroyItem(item);
        }

        for (int i = 0; i < component.transform.childCount; i++)
        {
            MakeItems(component.transform.GetChild(i).gameObject, home, ref other);
        }
    }

    /// <summary>A new game's items for the home's stores (the forced initial inventories and the initial-inventory database).</summary>
    private static void MakeStores(HomeRecord home, List<string> log)
    {
        foreach (string id in HomeLayer.StoreIds)
        {
            home.Stores[id] = new List<ulong>();
        }

        if (!GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) || inventories == null)
        {
            log.Add("no InventoryManager: the stores start empty");
            return;
        }

        void Keep(string id, Item item)
        {
            GameInventory store = inventories.GetInventory(id);
            store?.SetInventory(item);
            home.Stores[id].Add((ulong)item.ID);
        }

        foreach (InitialInventory forced in inventories.m_ForcedInventories)
        {
            string id = forced == null ? null : forced.m_Target.ToString();
            if (id == null || !home.Stores.ContainsKey(id) || forced.m_InitialItems == null)
            {
                continue;
            }

            foreach (InitialInventory.Item initial in forced.m_InitialItems)
            {
                if (initial == null || !initial.IsValid)
                {
                    continue;
                }

                Variation variation = initial.VariationConfig.Variation;
                for (int i = 0; i < initial.Count; i++)
                {
                    Keep(id, variation.CreateItem());
                }
            }
        }

        if (inventories.m_InitialInventoryDatabase != null)
        {
            foreach (TotS.Data.InitialInventoryDatabase.InitialInventoryDatabaseEntry entry in inventories.m_InitialInventoryDatabase.Entries)
            {
                if (entry?.ItemType == null || !home.Stores.ContainsKey(entry.Inventory))
                {
                    continue;
                }

                Variation variation = entry.ItemType.HasAspect<QualityAspect>() ? new Variation(entry.ItemType, entry.Quality) : Variation.Default(entry.ItemType);
                foreach (Item item in variation.CreateItems(entry.Count))
                {
                    Keep(entry.Inventory, item);
                }
            }
        }

        log.Add("stores: " + string.Join(", ", home.Stores.Select(s => $"{s.Key} {s.Value.Count}")));
    }
}
