using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using TotS;
using TotS.Inventory;
using TotS.Items;
using TotS.SaveGame;
using TotS.UI;
using TotS.Units;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnofficialPatch.Patches;

/// <summary>
/// U-02: the Peculiarly Stacked Wood Pile (<c>Ground_Woodstack_Planks</c>, a garden decoration) is also a store for
/// Windfall Wood and picked flowers, which otherwise only fit in the backpack. Use it to open a storage screen as the
/// pantry's, between the backpack and the woodpile store; every wood pile opens the one store, as every pantry the one
/// Pantry. The first time a world loads with this mod and has no wood pile, one is put in the household Storage.
/// <list type="bullet">
/// <item>The store is an inventory of this mod's own (<see cref="InventoryName"/>, 30 stacks), made as the game makes its
/// inventories. The game writes every inventory into its own block and, without this mod, would throw on this one as it
/// reads (losing the inventories after it), so it is left out of the game's block and written into a block of this mod's
/// (<see cref="WoodpileSave"/>). Its items stay in the game's item records, so without this mod they wait in the save
/// unseen, and come back with it.</item>
/// <item>Windfall Wood and the picked flowers (<c>Flower_*</c>, not their vases) get the store in their valid inventories,
/// after the backpack (so a new one still goes to the backpack); the game's storage screen checks exactly that.</item>
/// <item>The wood pile's placeable prefab is a copy with the game's own store parts added (<see cref="PhysicalStorage"/>,
/// <see cref="StorageInventory"/>); its storage screen is a copy of the chicken trough's (or the pantry's), set to this
/// store, made the first time a wood pile is used (the trough is in the homestead's world tile, not loaded at start).
/// Without this mod the wood pile is the decoration it was.</item>
/// </list>
/// The words shown (the store's name, the Use prompt, the tab) are passed as the game's text keys: the game shows a key it
/// has no translation for as it is.
/// </summary>
[HarmonyPatch]
public static class Woodpile_Patches
{
    public const string InventoryName = "UnofficialPatch_Woodpile";
    private const int StoreCapacity = 30;
    private const string WoodpileTypeId = "Ground_Woodstack_Planks";
    private const string WoodTypeId = "Wood_Windfall";
    private const string StoreName = "Woodpile";
    private const string OpenTip = "Open woodpile";
    private const string TabName = "Wood and flowers";

    private static readonly List<string> s_Allowed = new();
    private static readonly Dictionary<StorageAspect, StorageAspect> s_StorageCopies = new();
    private static readonly WoodpileSave s_Save = new();

    /// <summary>Inactive and kept across loads: the copied prefabs live under it, so they never wake.</summary>
    private static GameObject s_PrefabRoot;

    private static GameObject s_WoodpilePrefab;
    private static GameObject s_ScreenPrefab;
    private static PhysicalStorage s_Template;
    private static TotS.Audio.UIMusicConfiguration s_Music;
    private static IInventoryDisplayFilter[] s_Filters;
    private static string s_Problem;
    private static int s_Opened;

    private static GameObject PrefabRoot
    {
        get
        {
            if (s_PrefabRoot == null)
            {
                s_PrefabRoot = new GameObject("UnofficialPatch_WoodpilePrefabs");
                s_PrefabRoot.SetActive(false);
                Object.DontDestroyOnLoad(s_PrefabRoot);
            }

            return s_PrefabRoot;
        }
    }

    private static Inventory Store => Singleton<InventoryManager>.TryGetInstance(out InventoryManager manager) && manager != null && manager.FindInventory(InventoryName, out Inventory inventory) ? inventory : null;

    // ------------------------------------------------------------------ the store's inventory

    [HarmonyPatch(typeof(InventoryManager), "Awake")]
    [HarmonyPostfix]
    private static void InventoryManager_Awake_Postfix(InventoryManager __instance)
    {
        if (!__instance.FindInventory(InventoryName, out _))
        {
            __instance.m_Inventories.Add(InventoryName, new Inventory(InventoryName, Capacity.Make(StoreCapacity), StoreName, new ItemStore()));
        }
    }

    [HarmonyPatch(typeof(InventoryManager), "OnEnable")]
    [HarmonyPostfix]
    private static void InventoryManager_OnEnable_Postfix()
    {
        SaveGameManager.Instance?.AddSystem(s_Save);
    }

    [HarmonyPatch(typeof(InventoryManager), "OnDisable")]
    [HarmonyPostfix]
    private static void InventoryManager_OnDisable_Postfix()
    {
        SaveGameManager.Instance?.RemoveSystem(s_Save);
    }

    /// <summary>The game's inventory block is written without the store: the game alone could not read it back.</summary>
    [HarmonyPatch(typeof(InventoryManager), "TotS.SaveGame.ISaveGameSystem.WriteSaveGame")]
    [HarmonyPrefix]
    private static void WriteSaveGame_Prefix(InventoryManager __instance, out Inventory __state)
    {
        __state = __instance.m_Inventories.TryGetValue(InventoryName, out Inventory store) ? store : null;
        if (__state != null)
        {
            __instance.m_Inventories.Remove(InventoryName);
        }
    }

    [HarmonyPatch(typeof(InventoryManager), "TotS.SaveGame.ISaveGameSystem.WriteSaveGame")]
    [HarmonyFinalizer]
    private static void WriteSaveGame_Finalizer(InventoryManager __instance, Inventory __state)
    {
        if (__state != null && !__instance.m_Inventories.ContainsKey(InventoryName))
        {
            __instance.m_Inventories.Add(InventoryName, __state);
        }
    }

    [HarmonyPatch(typeof(InventoryManager), "TotS.SaveGame.ISaveGameSystem.PostReadSaveGame")]
    [HarmonyPostfix]
    private static void InventoryManager_PostRead_Postfix() => s_Save.Apply("the inventories' read");

    /// <summary>The store's block: its items (by item ID, as the game writes an inventory) and whether a wood pile was given.</summary>
    private sealed class WoodpileSave : ISaveGameSystem
    {
        private byte[] m_Pending;
        public bool Given;
        public string LastEvent;

        public int GetSystemVersion => 1;

        public string GetSystemKey => "UnofficialPatch.Woodpile";

        public void PreWriteSaveGame(SaveGameContext context)
        {
        }

        public void WriteSaveGame(SaveGameContext context, BinaryWriter writer)
        {
            Apply("a save");
            Inventory store = Store;
            using MemoryStream stream = new();
            using (BinaryWriter inner = new(stream))
            {
                if (store != null)
                {
                    store.WriteSaveGame(inner);
                }
                else
                {
                    inner.Write(1);
                    inner.Write(0);
                }
            }

            byte[] bytes = stream.ToArray();
            writer.Write(bytes.Length);
            writer.Write(bytes);
            writer.Write(Given);
        }

        public void PostWriteSaveGame(SaveGameContext context)
        {
        }

        public void PreReadSaveGame(SaveGameContext context)
        {
        }

        public void ReadEmptySaveGame(SaveGameContext context)
        {
            m_Pending = null;
            Given = false;
            Store?.ClearSaveGame();
            LastEvent = "a new game: the store is empty";
        }

        public void ReadSaveGame(SaveGameContext context, BinaryReader reader, int version)
        {
            int length = reader.ReadInt32();
            m_Pending = reader.ReadBytes(length);
            Given = reader.ReadBoolean();
            LastEvent = $"read {length} bytes";
        }

        public void PostReadSaveGame(SaveGameContext context)
        {
            Apply("the save's read");
            GiveWoodpile();
        }

        /// <summary>Puts the read items into the store, once the game's items are in (after every system's read).</summary>
        public void Apply(string when)
        {
            Inventory store = Store;
            if (m_Pending == null || store == null || !Singleton<ItemManager>.TryGetInstance(out ItemManager items) || items == null)
            {
                return;
            }

            using (BinaryReader reader = new(new MemoryStream(m_Pending)))
            {
                store.ReadSaveGame(reader);
            }

            m_Pending = null;
            LastEvent = $"{store.Items.Count()} item(s) back in the store ({when})";
            Plugin.Log.LogInfo($"[Woodpile] {LastEvent}.");
        }
    }

    /// <summary>A world with no wood pile anywhere gets one in the household Storage, once.</summary>
    private static void GiveWoodpile()
    {
        if (s_Save.Given || !Singleton<ItemManager>.TryGetInstance(out ItemManager items) || items == null ||
            !Singleton<InventoryManager>.TryGetInstance(out InventoryManager inventories) || inventories == null)
        {
            return;
        }

        ItemType type = items.m_ItemTypes.Values.FirstOrDefault(t => t != null && IdOf(t) == WoodpileTypeId);
        if (type == null)
        {
            s_Problem = "the wood pile's item type was not found";
            return;
        }

        s_Save.Given = true;
        if (items.m_ItemInstances.Values.Any(owned => owned != null && owned.ItemType == type))
        {
            s_Save.LastEvent = "this world has a wood pile already";
            return;
        }

        Item woodpile = items.CreateItem(type);
        bool added = inventories.Storage.Add(woodpile);
        s_Save.LastEvent = added ? "a wood pile put in the Storage" : "the Storage had no room for a wood pile";
        Plugin.Log.LogInfo($"[Woodpile] {s_Save.LastEvent}.");
    }

    // ------------------------------------------------------------------ what may go in, and the wood pile's prefab

    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.RegisterItemTypes))]
    [HarmonyPostfix]
    private static void RegisterItemTypes_Postfix(ItemManager __instance)
    {
        List<ItemType> types = __instance.m_ItemTypes.Values.Where(t => t != null).ToList();
        HashSet<ItemType> allowed = new(types.Where(IsAllowed));

        // A storage aspect an item type outside the allowed ones uses is copied before it changes
        HashSet<StorageAspect> usedByOthers = new();
        foreach (ItemType type in types.Where(t => !allowed.Contains(t)))
        {
            if (type.TryGetAspect(out StorageAspect storage) && storage != null)
            {
                usedByOthers.Add(storage);
            }
        }

        int added = 0;
        foreach (ItemType type in allowed)
        {
            int index = type.m_Aspects.FindIndex(a => a is StorageAspect);
            StorageAspect storage = (StorageAspect)type.m_Aspects[index];
            if (usedByOthers.Contains(storage))
            {
                if (!s_StorageCopies.TryGetValue(storage, out StorageAspect copy))
                {
                    copy = Object.Instantiate(storage);
                    copy.name = storage.name + " (woodpile)";
                    s_StorageCopies[storage] = copy;
                }

                type.m_Aspects[index] = copy;
                storage = copy;
            }

            if (!storage.m_ValidInventories.Contains(InventoryName))
            {
                storage.m_ValidInventories = storage.m_ValidInventories.Append(InventoryName).ToArray();
                added++;
            }

            if (!s_Allowed.Contains(IdOf(type)))
            {
                s_Allowed.Add(IdOf(type));
            }
        }

        if (added > 0)
        {
            Plugin.Log.LogInfo($"[Woodpile] {added} item type(s) may go in the woodpile store: {string.Join(", ", s_Allowed)}.");
        }

        MakeWoodpile(types.FirstOrDefault(t => IdOf(t) == WoodpileTypeId), types);
    }

    /// <summary>An item type's ID as the game's data names it (the asset's name, e.g. Wood_Windfall).</summary>
    private static string IdOf(ItemType type) => type != null ? type.name : null;

    private static bool IsAllowed(ItemType type)
    {
        string id = IdOf(type) ?? "";
        if (!type.TryGetAspect(out StorageAspect storage) || storage == null || storage.m_ValidInventories == null)
        {
            return false;
        }

        return id == WoodTypeId || (id.StartsWith("Flower_", StringComparison.Ordinal) && !id.EndsWith("_Vase", StringComparison.Ordinal) && storage.m_ValidInventories.Contains("Backpack"));
    }

    /// <summary>The wood pile's placeable prefab: a copy with the game's own store parts added.</summary>
    private static void MakeWoodpile(ItemType type, List<ItemType> types)
    {
        if (type == null)
        {
            s_Problem = $"no item type {WoodpileTypeId}";
            return;
        }

        int index = type.m_Aspects.FindIndex(a => a is PlaceableAspect);
        if (index < 0)
        {
            s_Problem = "the wood pile is not placeable";
            return;
        }

        PlaceableAspect placeable = (PlaceableAspect)type.m_Aspects[index];
        if (s_WoodpilePrefab != null && placeable.m_Prefab == s_WoodpilePrefab)
        {
            return; // a world loaded again: done already
        }

        if (placeable.m_Prefab == null)
        {
            s_Problem = "the wood pile has no prefab";
            return;
        }

        if (s_WoodpilePrefab == null)
        {
            GameObject copy = Object.Instantiate(placeable.m_Prefab, PrefabRoot.transform);
            copy.name = placeable.m_Prefab.name;
            // A decoration has the hub its colliders report to, but nothing to use: an Interactable is added for the store
            InteractableHub hub = copy.GetComponent<InteractableHub>();
            if (hub == null)
            {
                Object.Destroy(copy);
                s_Problem = "the wood pile's prefab has no InteractableHub";
                return;
            }

            Interactable interactable = copy.GetComponent<Interactable>() ?? copy.AddComponent<Interactable>();
            if (hub.m_Interactable == null)
            {
                hub.m_Interactable = interactable;
            }

            StorageInventory storageInventory = copy.AddComponent<StorageInventory>();
            storageInventory.m_InventoryName = InventoryName;
            PhysicalStorage storage = copy.AddComponent<PhysicalStorage>();
            storage.m_Interactable = interactable;
            storage.m_StorageInventory = storageInventory;
            storage.m_OpenPantryTipKey = OpenTip;
            s_WoodpilePrefab = copy;
        }

        if (types.Any(t => t != type && t.m_Aspects.Contains(placeable)))
        {
            placeable = Object.Instantiate(placeable);
            type.m_Aspects[index] = placeable;
        }

        placeable.m_Prefab = s_WoodpilePrefab;
        Plugin.Log.LogInfo("[Woodpile] The wood pile is a store too.");
    }

    // ------------------------------------------------------------------ its storage screen

    /// <summary>The first use of a wood pile: its storage screen made from the chicken trough's (or the pantry's).</summary>
    [HarmonyPatch]
    private static class QuickInteractEndPatch
    {
        private static MethodBase TargetMethod() =>
            AccessTools.GetDeclaredMethods(typeof(PhysicalStorage)).First(m => m.Name.EndsWith("QuickInteractEnd", StringComparison.Ordinal));

        private static bool Prefix(PhysicalStorage __instance, Holdable.QuickUsingEndReason reason) => QuickInteractEnd_Prefix(__instance, reason);
    }

    private static bool QuickInteractEnd_Prefix(PhysicalStorage __instance, Holdable.QuickUsingEndReason reason)
    {
        if (reason != Holdable.QuickUsingEndReason.Used || __instance.m_StorageInventory == null || __instance.m_StorageInventory.m_InventoryName != InventoryName)
        {
            return true;
        }

        if (__instance.m_UIPrefab == null)
        {
            __instance.m_UIPrefab = ScreenPrefab();
            __instance.m_UIMusicConfiguration = s_Music;
        }

        if (__instance.m_UIPrefab == null)
        {
            Plugin.Log.LogWarning($"[Woodpile] The store cannot open: {s_Problem}.");
            return false;
        }

        s_Opened++;
        return true;
    }

    private static GameObject ScreenPrefab()
    {
        if (s_ScreenPrefab != null)
        {
            return s_ScreenPrefab;
        }

        List<PhysicalStorage> stores = Resources.FindObjectsOfTypeAll<PhysicalStorage>()
            .Where(s => s != null && s.m_UIPrefab != null && s.m_StorageInventory != null && s.m_StorageInventory.m_InventoryName != InventoryName)
            .ToList();
        s_Template = stores.FirstOrDefault(s => s.m_StorageInventory.m_InventoryName == "ChickenTrough")
                     ?? stores.FirstOrDefault(s => s.m_StorageInventory.m_InventoryName == "Pantry")
                     ?? stores.FirstOrDefault();
        if (s_Template == null)
        {
            s_Problem = "no store of the game's is loaded to copy its storage screen from";
            return null;
        }

        s_Music = s_Template.m_UIMusicConfiguration;
        GameObject copy = Object.Instantiate(s_Template.m_UIPrefab, PrefabRoot.transform);
        copy.name = "Woodpile" + s_Template.m_UIPrefab.name;
        StorageUIScreen screen = copy.GetComponentInChildren<StorageUIScreen>(true);
        if (screen == null)
        {
            Object.Destroy(copy);
            s_Problem = $"{s_Template.m_UIPrefab.name} has no storage screen";
            return null;
        }

        screen.m_StorageInventoryName = InventoryName;
        screen.m_StorageNameLocKey = StoreName;
        screen.m_IsPantry = false;
        IInventoryDisplayFilter first = screen.m_NavBar != null && screen.m_NavBar.m_DisplayFilters != null ? screen.m_NavBar.m_DisplayFilters.FirstOrDefault(f => f != null) : null;
        s_Filters = new IInventoryDisplayFilter[] { new StoreFilter(first) };
        s_ScreenPrefab = copy;
        Plugin.Log.LogInfo($"[Woodpile] Its storage screen is made from the {s_Template.m_StorageInventory.m_InventoryName}'s ({s_Template.m_UIPrefab.name}).");
        return copy;
    }

    /// <summary>The woodpile's screen has one tab with everything in it (set as its tabs are made, not on the prefab).</summary>
    [HarmonyPatch(typeof(StorageNavBar), nameof(StorageNavBar.Init))]
    [HarmonyPrefix]
    private static void NavBar_Init_Prefix(StorageNavBar __instance, StorageUIScreen parentScreen)
    {
        if (parentScreen != null && parentScreen.m_StorageInventoryName == InventoryName && s_Filters != null)
        {
            __instance.m_DisplayFilters = s_Filters;
        }
    }

    private sealed class StoreFilter : IInventoryDisplayFilter
    {
        private readonly IInventoryDisplayFilter m_Template;

        public StoreFilter(IInventoryDisplayFilter template) => m_Template = template;

        public Func<Item, bool> Filter => _ => true;

        public Sprite FilterIcon => m_Template?.FilterIcon;

        public string FilterDisplayNameKey => TabName;

        public Trait FilterTrait => m_Template?.FilterTrait;
    }

    // ------------------------------------------------------------------ for the control tool

    public static object Report()
    {
        Inventory store = Store;
        return new
        {
            inventory = InventoryName,
            capacity = store != null ? (int)store.Capacity : (int?)null,
            stacks = store?.StackCount,
            items = store?.Items.GroupBy(i => IdOf(i.ItemType)).Select(g => new { type = g.Key, count = g.Count() }).ToList(),
            allowed = s_Allowed.ToList(),
            prefab = s_WoodpilePrefab != null ? s_WoodpilePrefab.name : null,
            screen = s_ScreenPrefab != null ? s_ScreenPrefab.name : null,
            music = s_Music != null ? s_Music.name : null,
            opened = s_Opened,
            given = s_Save.Given,
            lastEvent = s_Save.LastEvent,
            problem = s_Problem,
        };
    }
}
