using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using TotS;
using TotS.DateTime;
using TotS.Inventory;
using TotS.Items;
using TotS.SaveGame;
using TotS.UI;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UnofficialPatch.Patches;

/// <summary>
/// U-04: a Fire Pit to put down in the garden, burning Windfall Wood. The game has no fire a player can place; its
/// <c>Campfire_Spit_Noakes</c> (a ring of stones with a spit, a decoration with no name, in no shop or reward) is made
/// the Fire Pit: named, and Use adds a piece of Windfall Wood from the backpack, each burning <see cref="MinutesPerWood"/>
/// game minutes, up to <see cref="MaxMinutes"/>. While it burns it has flames (the home fireplace's, copied when the
/// home is loaded) and a warm flickering light (the game's <c>LightFlicker</c>), which lights the garden at night.
/// <list type="bullet">
/// <item>The burn time counts down with the game's clock, so time passing in a night burns it too; a fire pit put away
/// keeps what is left and burns again when put down. Each fire pit's burn time is kept by item ID in this mod's save
/// block (<see cref="FirePitSave"/>); the game alone skips the block, and the fire pit is the cold decoration it was.</item>
/// <item>Its placeable prefab is a copy with an <see cref="Interactable"/> and a <see cref="FirePit"/> added, as U-02's
/// wood pile; the words shown are passed as the game's text keys, which it shows as they are.</item>
/// <item>The first time a world loads with this mod and has no fire pit, one is put in the household Storage.</item>
/// </list>
/// </summary>
[HarmonyPatch]
public static class FirePit_Patches
{
    internal const string FirePitTypeId = "Campfire_Spit_Noakes";
    internal const string WoodTypeId = "Wood_Windfall";
    internal const float MinutesPerWood = 120f;
    internal const float MaxMinutes = 24f * 60f;
    private const string DisplayName = "Fire Pit";
    private const string Description = "A ring of stones for a fire. Use it with Windfall Wood in your backpack to light it: each piece burns for 2 hours, and the fire lights the garden at night.";

    private static readonly FirePitSave s_Save = new();
    private static readonly Dictionary<ItemID, Fire> s_Fires = new();

    /// <summary>Set once every save system has read (the clock has its time): only then is time counted.</summary>
    private static bool s_Ready;

    private static GameObject s_PrefabRoot;
    private static GameObject s_Prefab;
    private static MeshRenderer s_FlameTemplate;
    private static string s_Problem;
    internal static int WoodAdded;

    /// <summary>The fire's look: its light (a point light, flickering ±35% about its intensity) and the flames' size.</summary>
    internal sealed class FireLook
    {
        public float LightIntensity = 4.5f;
        public float LightRange = 9f;
        public float LightHeight = 0.6f;
        public float FlameScale = 0.42f;
    }

    internal static readonly FireLook Look = new();

    private sealed class Fire
    {
        public float MinutesLeft;

        /// <summary>The game time (minutes since the calendar's first day) it was last counted at; negative: not yet.</summary>
        public double LastCounted = -1;
    }

    // ------------------------------------------------------------------ its name

    [HarmonyPatch(typeof(PreviewAspect), nameof(PreviewAspect.DisplayNameKey), MethodType.Getter)]
    [HarmonyPostfix]
    private static void DisplayNameKey_Postfix(PreviewAspect __instance, ref string __result)
    {
        if (__instance.ItemType != null && __instance.ItemType.name == FirePitTypeId)
        {
            __result = DisplayName;
        }
    }

    [HarmonyPatch(typeof(PreviewAspect), nameof(PreviewAspect.DescriptionKey), MethodType.Getter)]
    [HarmonyPostfix]
    private static void DescriptionKey_Postfix(PreviewAspect __instance, ref string __result)
    {
        if (__instance.ItemType != null && __instance.ItemType.name == FirePitTypeId)
        {
            __result = Description;
        }
    }

    // ------------------------------------------------------------------ the burn time

    /// <summary>Game minutes left to burn for a fire pit item (0: cold).</summary>
    internal static float MinutesLeft(Item item)
    {
        if (item == null || !s_Fires.TryGetValue(item.ID, out Fire fire))
        {
            return 0f;
        }

        Count(item.ID, fire, Now());
        return Mathf.Max(0f, fire.MinutesLeft);
    }

    /// <summary>Adds a piece of wood's burn time (up to the cap); false when it is full.</summary>
    internal static bool AddWood(Item item)
    {
        double now = Now();
        if (!s_Fires.TryGetValue(item.ID, out Fire fire))
        {
            fire = new Fire { LastCounted = now };
            s_Fires[item.ID] = fire;
        }

        Count(item.ID, fire, now);
        if (fire.MinutesLeft >= MaxMinutes - 1f)
        {
            return false;
        }

        fire.MinutesLeft = Mathf.Min(MaxMinutes, Mathf.Max(0f, fire.MinutesLeft) + MinutesPerWood);
        WoodAdded++;
        return true;
    }

    /// <summary>For the control tool: sets a fire pit's burn time.</summary>
    internal static void SetMinutes(Item item, float minutes)
    {
        s_Fires[item.ID] = new Fire { MinutesLeft = Mathf.Clamp(minutes, 0f, MaxMinutes), LastCounted = Now() };
    }

    /// <summary>Burns the time passed since it was last counted, while it stands placed (not put away).</summary>
    private static void Count(ItemID id, Fire fire, double now)
    {
        // Not before a save's read is done: the clock may not have its time yet
        if (now < 0 || !s_Ready)
        {
            return;
        }

        if (fire.LastCounted >= 0 && now > fire.LastCounted && IsPlaced(id))
        {
            fire.MinutesLeft -= (float)(now - fire.LastCounted);
        }

        // An earlier time (a clock set back) only moves the mark
        fire.LastCounted = now;
        if (fire.MinutesLeft < 0f)
        {
            fire.MinutesLeft = 0f;
        }
    }

    /// <summary>Counts every fire pit's time, placed or not, so a burning one goes out while its area is not loaded too.</summary>
    internal static void CountAll()
    {
        double now = Now();
        if (now < 0 || s_Fires.Count == 0)
        {
            return;
        }

        foreach (KeyValuePair<ItemID, Fire> pair in s_Fires)
        {
            Count(pair.Key, pair.Value, now);
        }
    }

    private static bool IsPlaced(ItemID id) =>
        Singleton<ItemManager>.TryGetInstance(out ItemManager items) && items != null && items.m_ItemInstances.TryGetValue(id, out var item) && item != null &&
        item.CurrentContext == PlaceableAspect.ContextId;

    /// <summary>Minutes since the calendar's first day, or -1 without a clock.</summary>
    private static double Now()
    {
        if (!Singleton<DateTimeManager>.Exists)
        {
            return -1;
        }

        ShireDateTime now = Singleton<DateTimeManager>.Instance.CurrentDateTime;
        return now.Date.GetTotalDays() * 1440.0 + now.Time.TimeSpan.TotalMinutes;
    }

    internal static string Duration(float minutes)
    {
        int total = Mathf.CeilToInt(minutes);
        return $"{total / 60} h {total % 60} m";
    }

    // ------------------------------------------------------------------ the save block

    [HarmonyPatch(typeof(InventoryManager), "OnEnable")]
    [HarmonyPostfix]
    private static void InventoryManager_OnEnable_Postfix() => SaveGameManager.Instance?.AddSystem(s_Save);

    [HarmonyPatch(typeof(InventoryManager), "OnDisable")]
    [HarmonyPostfix]
    private static void InventoryManager_OnDisable_Postfix() => SaveGameManager.Instance?.RemoveSystem(s_Save);

    /// <summary>Whether a fire pit was given, and each fire pit's burn time by item ID.</summary>
    private sealed class FirePitSave : ISaveGameSystem
    {
        public bool Given;
        public string LastEvent;

        public int GetSystemVersion => 1;

        public string GetSystemKey => "UnofficialPatch.FirePit";

        public void PreWriteSaveGame(SaveGameContext context)
        {
        }

        public void WriteSaveGame(SaveGameContext context, BinaryWriter writer)
        {
            CountAll();
            bool itemsKnown = Singleton<ItemManager>.TryGetInstance(out ItemManager items) && items != null;
            List<KeyValuePair<ItemID, Fire>> kept = s_Fires
                .Where(p => p.Value.MinutesLeft > 0f && (!itemsKnown || items.m_ItemInstances.ContainsKey(p.Key)))
                .ToList();
            writer.Write(Given);
            writer.Write(kept.Count);
            foreach (KeyValuePair<ItemID, Fire> pair in kept)
            {
                pair.Key.Write(writer);
                writer.Write(pair.Value.MinutesLeft);
                writer.Write(pair.Value.LastCounted);
            }

            LastEvent = $"wrote {kept.Count} burning fire pit(s)";
        }

        public void PostWriteSaveGame(SaveGameContext context)
        {
        }

        public void PreReadSaveGame(SaveGameContext context) => s_Ready = false;

        public void ReadEmptySaveGame(SaveGameContext context)
        {
            s_Ready = false;
            s_Fires.Clear();
            Given = false;
            LastEvent = "no block: no fire pit burning";
        }

        public void ReadSaveGame(SaveGameContext context, BinaryReader reader, int version)
        {
            s_Ready = false;
            s_Fires.Clear();
            Given = reader.ReadBoolean();
            int count = reader.ReadInt32();
            for (int i = 0; i < count; i++)
            {
                ItemID id = ItemID.Read(reader);
                s_Fires[id] = new Fire { MinutesLeft = reader.ReadSingle(), LastCounted = reader.ReadDouble() };
            }

            LastEvent = $"read {count} burning fire pit(s)";
            if (count > 0)
            {
                Plugin.Log.LogInfo($"[FirePit] {LastEvent}.");
            }
        }

        public void PostReadSaveGame(SaveGameContext context)
        {
            // Every system has read now, the clock too: each fire's mark is the time it was saved at
            s_Ready = true;
            GiveFirePit();
        }
    }

    /// <summary>A world with no fire pit anywhere gets one in the household Storage, once.</summary>
    private static void GiveFirePit()
    {
        if (s_Save.Given || !Singleton<ItemManager>.TryGetInstance(out ItemManager items) || items == null ||
            !Singleton<InventoryManager>.TryGetInstance(out InventoryManager inventories) || inventories == null)
        {
            return;
        }

        ItemType type = items.m_ItemTypes.Values.FirstOrDefault(t => t != null && t.name == FirePitTypeId);
        if (type == null)
        {
            s_Problem = "the fire pit's item type was not found";
            return;
        }

        s_Save.Given = true;
        if (items.m_ItemInstances.Values.Any(owned => owned != null && owned.ItemType == type))
        {
            s_Save.LastEvent = "this world has a fire pit already";
            return;
        }

        bool added = inventories.Storage.Add(items.CreateItem(type));
        s_Save.LastEvent = added ? "a fire pit put in the Storage" : "the Storage had no room for a fire pit";
        Plugin.Log.LogInfo($"[FirePit] {s_Save.LastEvent}.");
    }

    // ------------------------------------------------------------------ the prefab

    [HarmonyPatch(typeof(ItemManager), nameof(ItemManager.RegisterItemTypes))]
    [HarmonyPostfix]
    private static void RegisterItemTypes_Postfix(ItemManager __instance)
    {
        List<ItemType> types = __instance.m_ItemTypes.Values.Where(t => t != null).ToList();
        ItemType type = types.FirstOrDefault(t => t.name == FirePitTypeId);
        if (type == null)
        {
            s_Problem = $"no item type {FirePitTypeId}";
            return;
        }

        int index = type.m_Aspects.FindIndex(a => a is PlaceableAspect);
        PlaceableAspect placeable = index >= 0 ? (PlaceableAspect)type.m_Aspects[index] : null;
        if (placeable == null || placeable.m_Prefab == null)
        {
            s_Problem = "the fire pit is not placeable";
            return;
        }

        if (s_Prefab != null && placeable.m_Prefab == s_Prefab)
        {
            return;
        }

        if (s_Prefab == null)
        {
            if (s_PrefabRoot == null)
            {
                s_PrefabRoot = new GameObject("UnofficialPatch_FirePitPrefabs");
                s_PrefabRoot.SetActive(false);
                Object.DontDestroyOnLoad(s_PrefabRoot);
            }

            GameObject copy = Object.Instantiate(placeable.m_Prefab, s_PrefabRoot.transform);
            copy.name = placeable.m_Prefab.name;
            InteractableHub hub = copy.GetComponent<InteractableHub>();
            if (hub == null)
            {
                Object.Destroy(copy);
                s_Problem = "the fire pit's prefab has no InteractableHub";
                return;
            }

            Interactable interactable = copy.GetComponent<Interactable>() ?? copy.AddComponent<Interactable>();
            if (hub.m_Interactable == null)
            {
                hub.m_Interactable = interactable;
            }

            copy.AddComponent<FirePit>();
            s_Prefab = copy;
        }

        if (types.Any(t => t != type && t.m_Aspects.Contains(placeable)))
        {
            placeable = Object.Instantiate(placeable);
            type.m_Aspects[index] = placeable;
        }

        placeable.m_Prefab = s_Prefab;
        Plugin.Log.LogInfo("[FirePit] The unused campfire is a Fire Pit that burns Windfall Wood.");
    }

    /// <summary>The game's fire flames (a mesh with its fire shader, the home fireplace's), when one is loaded.</summary>
    internal static MeshRenderer FlameTemplate()
    {
        if (s_FlameTemplate != null && s_FlameTemplate.sharedMaterial != null)
        {
            return s_FlameTemplate;
        }

        s_FlameTemplate = Resources.FindObjectsOfTypeAll<MeshRenderer>()
            .Where(r => r != null && r.gameObject.scene.IsValid() && r.GetComponentInParent<FirePit>() == null &&
                        r.sharedMaterial != null && r.sharedMaterial.shader != null && r.sharedMaterial.shader.name == "TotS/Fire1" &&
                        r.GetComponent<MeshFilter>() != null && r.GetComponent<MeshFilter>().sharedMesh != null)
            .OrderBy(r => r.name == "FirePlaceFlames" ? 0 : 1)
            .FirstOrDefault();
        return s_FlameTemplate;
    }

    // ------------------------------------------------------------------ for the control tool

    public static object Report()
    {
        CountAll();
        var placed = Object.FindObjectsOfType<FirePit>().Select(p => p.Describe()).ToList();
        return new
        {
            prefab = s_Prefab != null ? s_Prefab.name : null,
            flameTemplate = FlameTemplate() != null ? FlameTemplate().name + " (" + FlameTemplate().sharedMaterial.name + ")" : null,
            look = Look,
            minutesPerWood = MinutesPerWood,
            maxMinutes = MaxMinutes,
            woodAdded = WoodAdded,
            fires = s_Fires.Select(p => new { id = p.Key.ToString(), minutesLeft = Math.Round(p.Value.MinutesLeft, 1), placed = IsPlaced(p.Key) }).ToList(),
            loaded = placed,
            given = s_Save.Given,
            lastEvent = s_Save.LastEvent,
            problem = s_Problem,
        };
    }
}

/// <summary>
/// Counts every fire pit's burn time every couple of seconds, so one put away stops burning when it is put away and
/// one in an area not loaded goes on burning. On the plugin's object.
/// </summary>
internal sealed class FirePitClock : MonoBehaviour
{
    private float m_Next;

    internal static void Create(GameObject host) => host.AddComponent<FirePitClock>();

    private void Update()
    {
        if (Time.unscaledTime >= m_Next)
        {
            m_Next = Time.unscaledTime + 2f;
            FirePit_Patches.CountAll();
        }
    }
}

/// <summary>
/// The Fire Pit's use (adds a piece of Windfall Wood from the backpack) and its fire (flames and a light while it
/// burns). Added to the fire pit's placeable prefab by <see cref="FirePit_Patches"/>.
/// </summary>
internal sealed class FirePit : MonoBehaviour, Interactable.IVerbTouch, Interactable.IVerbQuickInteract
{
    private Interactable m_Interactable;
    private Placeable m_Placeable;
    private ToolTipManager.TipGroup m_Tips;
    private ToolTipManager.Tip m_Tip;
    private GameObject m_Fire;
    private GameObject m_Flames;
    private Light m_Light;
    private LightFlicker m_Flicker;
    private bool m_Touched;
    private float m_NextCheck;
    private float m_MinutesLeft;

    private void Awake()
    {
        m_Interactable = GetComponent<Interactable>();
        m_Placeable = GetComponent<Placeable>();
        if (m_Interactable != null)
        {
            m_Interactable.SetTouchVerb(this);
            m_Interactable.SetQuickInteractVerb(this);
        }

        m_Tips = new ToolTipManager.TipGroup(ToolTipManager.Instance.DefaultGameTipSite);
        m_Tip = m_Tips.AddTip(ToolTipGlyph.Interaction_Use, "Add Windfall Wood", ToolTipManager.Tip.DisplayFlags.ForceHideProgress);
        m_Tips.Active = false;
    }

    private void OnEnable()
    {
        if (m_Interactable != null)
        {
            m_Interactable.SetTouchVerb(this);
            m_Interactable.SetQuickInteractVerb(this);
        }
    }

    private void OnDisable()
    {
        if (m_Interactable != null)
        {
            m_Interactable.ClearTouchVerb(this);
            m_Interactable.ClearQuickInteractVerb(this);
        }

        if (m_Tips != null)
        {
            m_Tips.Active = false;
        }
    }

    private Item Item => m_Placeable != null ? m_Placeable.Item : null;

    private static Inventory Backpack => Singleton<InventoryManager>.TryGetInstance(out InventoryManager inventories) && inventories != null ? inventories.Backpack : null;

    private static bool HasWood(out Item wood)
    {
        wood = null;
        Inventory backpack = Backpack;
        return backpack != null && backpack.FindFirst(i => i != null && i.ItemType != null && i.ItemType.name == FirePit_Patches.WoodTypeId, out wood);
    }

    private void Update()
    {
        if (Time.unscaledTime < m_NextCheck)
        {
            return;
        }

        m_NextCheck = Time.unscaledTime + 0.5f;
        m_MinutesLeft = FirePit_Patches.MinutesLeft(Item);
        SetBurning(m_MinutesLeft > 0f);
        if (m_Touched)
        {
            UpdateTip();
        }
    }

    private void UpdateTip()
    {
        bool wood = HasWood(out _);
        bool full = m_MinutesLeft >= FirePit_Patches.MaxMinutes - 1f;
        string left = FirePit_Patches.Duration(m_MinutesLeft);
        m_Tip.TipKey = m_MinutesLeft <= 0f
            ? wood ? "Light with Windfall Wood" : "Needs Windfall Wood to burn"
            : full ? $"Burning: {left} (full)"
            : wood ? $"Add Windfall Wood (burning: {left})" : $"Burning: {left}";
        m_Tip.Enabled = wood && !full;
    }

    // ------------------------------------------------------------------ the fire

    private void SetBurning(bool burning)
    {
        if (!burning)
        {
            if (m_Fire != null)
            {
                m_Fire.SetActive(false);
            }

            return;
        }

        if (m_Fire == null)
        {
            m_Fire = new GameObject("UnofficialPatch_Fire");
            m_Fire.transform.SetParent(transform, false);
            GameObject light = new("Light");
            light.transform.SetParent(m_Fire.transform, false);
            m_Light = light.AddComponent<Light>();
            m_Light.type = LightType.Point;
            m_Light.color = new Color(1f, 0.57f, 0.22f);
            m_Light.shadows = LightShadows.None;
            m_Flicker = light.AddComponent<LightFlicker>();
            m_Flicker.light = m_Light;
            m_Flicker.smoothing = 15;
        }

        // Its look (FirePit_Patches.Look, tunable by the control tool)
        FirePit_Patches.FireLook look = FirePit_Patches.Look;
        m_Light.transform.localPosition = new Vector3(0f, look.LightHeight, 0f);
        m_Light.range = look.LightRange;
        m_Flicker.minIntensity = look.LightIntensity * 0.65f;
        m_Flicker.maxIntensity = look.LightIntensity * 1.35f;
        if (m_Flames != null)
        {
            m_Flames.transform.localScale = Vector3.one * look.FlameScale;
        }

        // The flames come from the game's fireplace, loaded with the home: made (or made again) when one is there
        if (m_Flames == null || m_Flames.GetComponentsInChildren<MeshRenderer>().Any(r => r.sharedMaterial == null))
        {
            if (m_Flames != null)
            {
                Destroy(m_Flames);
                m_Flames = null;
            }

            MeshRenderer template = FirePit_Patches.FlameTemplate();
            if (template != null)
            {
                m_Flames = new GameObject("Flames");
                m_Flames.transform.SetParent(m_Fire.transform, false);
                m_Flames.transform.localPosition = new Vector3(0f, 0.04f, 0f);
                m_Flames.transform.localScale = Vector3.one * FirePit_Patches.Look.FlameScale;
                for (int i = 0; i < 2; i++)
                {
                    // Two of the fireplace's flame cards, crossed, so it looks a fire from every side
                    GameObject card = new("Flame" + i);
                    card.transform.SetParent(m_Flames.transform, false);
                    card.transform.localRotation = Quaternion.Euler(0f, i * 90f, 0f);
                    card.AddComponent<MeshFilter>().sharedMesh = template.GetComponent<MeshFilter>().sharedMesh;
                    MeshRenderer renderer = card.AddComponent<MeshRenderer>();
                    renderer.sharedMaterials = template.sharedMaterials;
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }
            }
        }

        if (!m_Fire.activeSelf)
        {
            m_Fire.SetActive(true);
        }
    }

    // ------------------------------------------------------------------ its use

    void Interactable.IVerbTouch.TouchPreTouch(Interactable sender, Interactable.PreTouchArgs args)
    {
    }

    void Interactable.IVerbTouch.TouchStart(Interactable sender, Interactable.TouchingArgs args)
    {
        m_Touched = true;
        m_MinutesLeft = FirePit_Patches.MinutesLeft(Item);
        UpdateTip();
        m_Tips.Active = true;
    }

    void Interactable.IVerbTouch.TouchUpdate(Interactable sender, Interactable.TouchingArgs args)
    {
    }

    void Interactable.IVerbTouch.TouchEnd(Interactable sender, Interactable.TouchingArgs args)
    {
        m_Touched = false;
        m_Tips.Active = false;
    }

    Holdable.QuickUsingResult Interactable.IVerbQuickInteract.QuickInteractStart(Interactable sender, Interactable.QuickInteractingArgs args) =>
        Item != null && HasWood(out _) && FirePit_Patches.MinutesLeft(Item) < FirePit_Patches.MaxMinutes - 1f ? Holdable.QuickUsingResult.Continue : Holdable.QuickUsingResult.Cancel;

    Holdable.QuickUsingResult Interactable.IVerbQuickInteract.QuickInteractUpdate(Interactable sender, Interactable.QuickInteractingArgs args) => Holdable.QuickUsingResult.Continue;

    Holdable.QuickUsingResult Interactable.IVerbQuickInteract.QuickInteractEvent(Interactable sender, Interactable.QuickInteractingArgs args) => Holdable.QuickUsingResult.Continue;

    void Interactable.IVerbQuickInteract.QuickInteractEnd(Interactable sender, Holdable.QuickUsingEndReason reason, Interactable.QuickInteractingArgs args)
    {
        if (reason != Holdable.QuickUsingEndReason.Used || Item == null || !HasWood(out Item wood))
        {
            return;
        }

        if (FirePit_Patches.AddWood(Item))
        {
            Backpack.Remove(wood, destroyItem: true);
            m_MinutesLeft = FirePit_Patches.MinutesLeft(Item);
            SetBurning(true);
            UpdateTip();
            Plugin.Log.LogInfo($"[FirePit] Windfall Wood added: burning {FirePit_Patches.Duration(m_MinutesLeft)}.");
        }
    }

    internal object Describe()
    {
        Vector3 p = transform.position;
        return new
        {
            id = Item?.ID.ToString(),
            position = new { x = Math.Round(p.x, 2), y = Math.Round(p.y, 2), z = Math.Round(p.z, 2) },
            minutesLeft = Math.Round(FirePit_Patches.MinutesLeft(Item), 1),
            fire = m_Fire != null && m_Fire.activeInHierarchy,
            flames = m_Flames != null,
            light = m_Light != null ? new { m_Light.enabled, m_Light.intensity, m_Light.range } : null,
            tip = m_Tip?.TipKey,
            tipEnabled = m_Tip?.Enabled,
            touched = m_Touched,
        };
    }
}
