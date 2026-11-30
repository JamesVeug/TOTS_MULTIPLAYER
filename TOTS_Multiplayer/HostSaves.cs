using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using RealtimeService;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Items;
using TotS.SaveGame;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>
/// Saving in a room (backlog G-20, <c>docs/systems/09-world-sync-and-save-data.md</c>, section 5): only the host writes.
/// <list type="bullet">
/// <item><b>A client never writes a world save.</b> <c>SaveGameManager.SaveGame</c>, where the menu's save, every autosave
/// and the harness's <c>/saves/save</c> end, is refused on a client in a room (no file is made, so the autosave rotation
/// deletes nothing either); <c>CanManualSave</c> is false there, so the Lorebook's Save option is greyed out and its warning
/// says that the host saves.</item>
/// <item><b>The host collects before it writes.</b> A save the host writes while another player is in the room (the
/// menu's, an autosave, the night's) waits in the game's own pre-write step (a <c>SaveGameContext</c> async task) until
/// every client has sent its inventory (<c>SaveCollect</c> / <c>SaveCollected</c>, G-14) and every client that owns an area
/// has sent a fresh snapshot of it (G-12), at most <see cref="CollectSeconds"/>; then the game writes as usual.</item>
/// <item><b>Items in other players' hands</b> (decorate mode, taken out of a household inventory and not placed yet, G-18)
/// are written into the inventory they came from (BUG-62): the host's world has them in no inventory and no scene.</item>
/// </list>
/// A join snapshot (<c>SaveGameManagerService.SnapshotWorld</c>) is not a save: it does its own owner refresh first and
/// leaves hand items in their hands.
/// </summary>
public static class HostSaves
{
    /// <summary>The host waits at most this long for the clients' inventories and the owners' snapshots before writing.</summary>
    public const float CollectSeconds = 5.5f;

    /// <summary>What the Lorebook's save warning says on a client in a room.</summary>
    public const string ClientMenuText = "In multiplayer only the host saves the world.";

    private const int LogSize = 30;

    private static readonly List<string> s_Log = new List<string>();
    private static int s_Request;
    private static CollectTask s_Collecting;
    private static bool s_FileSaveWriting;
    private static Dictionary<GameInventory, List<ulong>> s_HandItems;

    /// <summary>Set by <c>SaveGameManagerService.SnapshotWorld</c> while it writes a join snapshot (not a save).</summary>
    public static bool JoinSnapshotWriting { get; set; }

    // ------------------------------------------------------------------ a save asked for during a join snapshot (E-1.3, BUG-91)

    private static readonly List<(string name, SaveGameManager.SaveType type)> s_HeldForSnapshot = new List<(string, SaveGameManager.SaveType)>();

    /// <summary>Saves asked for while a join snapshot held the save manager, written after it (BUG-91).</summary>
    public static int SavesHeldForSnapshot { get; private set; }

    /// <summary>Of those, the ones that started once the snapshot was done.</summary>
    public static int HeldSavesWritten { get; private set; }

    /// <summary>
    /// Prefix on <c>SaveGameManager.SaveGame</c>, on the host: true when a join snapshot holds the save manager now. The game's
    /// <c>SaveGame</c> answers no file while any operation runs, and its callers have moved on (the night's autosave has
    /// cleared its flag, the Lorebook says it saved), so the save was skipped without a word (E-1.3). It is held instead and
    /// asked for again as soon as the snapshot is done (<see cref="SaveHeldSaves"/>), one of each type.
    /// </summary>
    public static bool HoldDuringJoinSnapshot(string displayName, SaveGameManager.SaveType saveType)
    {
        if (!JoinSnapshotWriting)
        {
            return false;
        }

        SavesHeldForSnapshot++;
        if (s_HeldForSnapshot.Any(h => h.type == saveType))
        {
            Record($"A {saveType} save ('{displayName}') asked for during a join snapshot: one is held already; that one is written after it.");
            return true;
        }

        s_HeldForSnapshot.Add((displayName, saveType));
        Record($"A {saveType} save ('{displayName}') asked for during a join snapshot (the save manager is busy with it): held, written as soon as the snapshot is done.");
        return true;
    }

    /// <summary>The join snapshot is done (the save manager free again): the saves held for it are written now, one after another.</summary>
    public static async UniTask SaveHeldSaves()
    {
        while (s_HeldForSnapshot.Count > 0)
        {
            (string name, SaveGameManager.SaveType type) = s_HeldForSnapshot[0];
            s_HeldForSnapshot.RemoveAt(0);
            float deadline = Time.realtimeSinceStartup + 120f;
            while (SaveGameManager.Instance != null && !SaveGameManager.Instance.IsIdle && Time.realtimeSinceStartup < deadline)
            {
                await UniTask.Yield();
            }

            SaveGameManager manager = SaveGameManager.Instance;
            if (manager == null || !manager.IsIdle || JoinSnapshotWriting)
            {
                Record($"The held {type} save ('{name}') could not be written: the save manager stayed busy.");
                continue;
            }

            SaveGameManager.ISaveFile file = manager.SaveGame(name, type);
            if (file != null)
            {
                HeldSavesWritten++;
            }

            Record(file != null
                ? $"The held {type} save ('{name}') is being written now that the join snapshot is done."
                : $"The held {type} save ('{name}') did not start (SaveGame answered no file).");
        }
    }

    // ------------------------------------------------------------------ test aid (E-1.3): a save asked for inside a join snapshot

    /// <summary>
    /// TEST AID (E-1.3, <c>multiplayer_test_save {duringJoinSnapshot}</c>): the save type to ask for from inside the next join
    /// snapshot, the frame its save operation holds the save manager; null: none armed.
    /// </summary>
    public static SaveGameManager.SaveType? TestSaveInJoinSnapshot { get; set; }

    /// <summary>What the armed test save did (null until it fired).</summary>
    public static string TestSaveInJoinSnapshotOutcome { get; private set; }

    /// <summary>
    /// Called by the join snapshot right after its save operation took the save manager: asks for the armed save there, through
    /// the game's own <c>SaveGameManager.SaveGame</c>, as a night's autosave or the Lorebook's save landing in that moment would.
    /// </summary>
    public static void FireTestSaveInJoinSnapshot(SaveGameManager manager)
    {
        if (TestSaveInJoinSnapshot is not SaveGameManager.SaveType type || manager == null)
        {
            return;
        }

        TestSaveInJoinSnapshot = null;
        string name = TotsSaveUtils.GetSaveName();
        SaveGameManager.ISaveFile file = manager.SaveGame(name, type);
        TestSaveInJoinSnapshotOutcome = $"{type} save '{name}' asked for inside a join snapshot (manager idle: {manager.IsIdle}): " +
                                        (file != null ? $"started ({file.DisplayName})" : "SaveGame answered no file");
        Record("Test aid: " + TestSaveInJoinSnapshotOutcome + ".");
    }

    // ---- counts for the status
    public static int Refused { get; private set; }
    public static string LastRefused { get; private set; }
    public static int SavesCollected { get; private set; }
    public static int SavesWritten { get; private set; }
    public static string LastSave { get; private set; }
    public static CollectReport LastCollect { get; private set; }
    public static int HandItemsWritten { get; private set; }
    public static List<string> LastHandItems { get; private set; } = new List<string>();
    public static IReadOnlyList<string> Log => s_Log;
    public static bool Collecting => s_Collecting != null && !s_Collecting.IsDone;

    /// <summary>What the host collected before a save.</summary>
    public sealed class CollectReport
    {
        public int Request;
        public float Seconds;
        public bool TimedOut;
        public List<string> Inventories = new List<string>();
        public List<string> NoAnswer = new List<string>();
        public List<string> Areas = new List<string>();
    }

    // ------------------------------------------------------------------ roles

    private static IRealtimeLayer Layer => RealtimeManager.Instance != null ? RealtimeManager.Instance.Layer : null;

    /// <summary>
    /// This game is in a room someone else hosts (or was, and is trying to get back after a drop, 4.4): it never writes a world
    /// save.
    /// </summary>
    public static bool ClientInRoom
    {
        get
        {
            IRealtimeLayer layer = Layer;
            if (layer != null && layer.HasJoinedRoom && !layer.LocalPlayerIsHost)
            {
                return true;
            }

            return RealtimeManager.Instance != null && RealtimeManager.Instance.Connection != null && RealtimeManager.Instance.Connection.RejoiningAsClient;
        }
    }

    /// <summary>This game hosts a room.</summary>
    public static bool HostInRoom
    {
        get
        {
            IRealtimeLayer layer = Layer;
            return layer != null && layer.HasJoinedRoom && layer.LocalPlayerIsHost;
        }
    }

    private static bool OthersInRoom
    {
        get
        {
            IRealtimeLayer layer = Layer;
            return layer?.ActivePlayers != null && layer.ActivePlayers.Any(p => p != null && !p.IsLocal);
        }
    }

    public static string Role => ClientInRoom ? "client" : HostInRoom ? "host" : "offline";

    // ------------------------------------------------------------------ a client: refused

    /// <summary>
    /// Prefix on <c>SaveGameManager.SaveGame</c>: true (refuse) on a client in a room. The menu's save, autosaves (the night's,
    /// the wardrobe's "Save Changes &amp; Exit", a quest's) and the harness's <c>/saves/save</c> all end there.
    /// </summary>
    public static bool RefuseSave(string displayName, SaveGameManager.SaveType saveType)
    {
        if (!ClientInRoom)
        {
            return false;
        }

        Refused++;
        LastRefused = $"{saveType} save '{displayName}' at {Time.realtimeSinceStartup:0.0} s";
        Record($"Refused a {saveType} save ('{displayName}'): in someone else's room only the host saves. No file written.");
        return true;
    }

    /// <summary>Postfix on <c>SaveGameManager.CanManualSave</c>: false on a client in a room (the Lorebook greys out Save).</summary>
    public static bool CanManualSave(bool canSave) => canSave && !ClientInRoom;

    /// <summary>Postfix on <c>SaveGameManager.SaveGame</c>: notes the file a save went ahead with.</summary>
    public static void AfterSaveGame(SaveGameManager.ISaveFile file, SaveGameManager.SaveType saveType)
    {
        if (file != null && HostInRoom)
        {
            LastSave = $"{file.DisplayName} ({saveType})";
        }
    }

    // ------------------------------------------------------------------ the host: collect, then write

    /// <summary>
    /// <c>NetworkPlayerSaveDataManager.PreWriteSaveGame</c>: a save is about to be written. On the host of a room with
    /// another player in it, the write waits for the clients' inventories and owners' snapshots (an async task of the save).
    /// </summary>
    public static void OnPreWrite(SaveGameContext context)
    {
        s_FileSaveWriting = false;
        s_HandItems = null;
        if (JoinSnapshotWriting)
        {
            return; // a join snapshot: its owner refresh is done, and items in hands stay in hands for the joiner
        }

        if (!HostInRoom)
        {
            return; // offline or alone: the game's own save (a client's never gets here: SaveGame was refused)
        }

        s_FileSaveWriting = true;
        if (!OthersInRoom)
        {
            return;
        }

        s_Collecting = new CollectTask(++s_Request);
        context.AddAsyncTask(s_Collecting);
    }

    /// <summary><c>NetworkPlayerSaveDataManager.PostWriteSaveGame</c>: the save has been written.</summary>
    public static void OnPostWrite()
    {
        if (s_FileSaveWriting)
        {
            SavesWritten++;
            NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
            int records = players != null ? players.LastWriteRecords : 0;
            int away = players != null ? players.LastWriteAway : 0;
            Record($"Wrote save #{SavesWritten} here ({LastSave ?? "?"}): {records} player record(s)" + (away > 0 ? $" ({away} of players not here)" : "") +
                   (HandItemsWritten > 0 ? $", {HandItemsWritten} item(s) from other players' hands in their inventories" : "") + ".");
        }

        s_FileSaveWriting = false;
        s_HandItems = null;
    }

    /// <summary><see cref="PlayerInventoryService"/>, on the host: a client has sent its inventory for the save.</summary>
    public static void OnInventoryCollected(int actor, string name, int request, int counter, bool sent)
    {
        CollectTask task = s_Collecting;
        if (task == null || task.IsDone || task.Request != request)
        {
            Record($"{name}'s inventory for save #{request} came after the save had stopped waiting.");
            return;
        }

        task.Answered(actor, name, counter, sent);
    }

    /// <summary>The save's pre-write task: done when every client answered and every owner sent its snapshot, or after <see cref="CollectSeconds"/>.</summary>
    private sealed class CollectTask : SaveGameContext.AsyncTask
    {
        public readonly int Request;
        private readonly float m_Start;
        private readonly Dictionary<int, string> m_Waiting = new Dictionary<int, string>();
        private readonly CollectReport m_Report;
        private bool m_AreasDone;

        public CollectTask(int request)
        {
            Request = request;
            m_Start = Time.realtimeSinceStartup;
            m_Report = new CollectReport { Request = request };
            IRealtimeLayer layer = Layer;
            foreach (int actor in PlayerInventoryService.AskForSave(request))
            {
                m_Waiting[actor] = NameOf(layer?.GetPlayerByActorID(actor), actor);
            }

            Record($"Save #{request}: the host is about to write; asked {m_Waiting.Count} player(s) for their inventories" +
                   (AreaStateService.Local != null ? " and the owners of client-owned areas for fresh snapshots." : "."));
            RefreshAreas().Forget();
        }

        private async UniTaskVoid RefreshAreas()
        {
            try
            {
                // A-18c: every home a client decides, as its decider shows it now, at the same time
                UniTask<List<string>> homes = HomeDeciders.RefreshDecidedHomes();
                AreaStateService areas = AreaStateService.Local;
                if (areas != null)
                {
                    m_Report.Areas = await areas.RefreshOwnedAreas("the host is saving", $"Before the host's save #{Request}");
                }

                m_Report.Areas.AddRange(await homes);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                m_Report.Areas.Add("failed: " + e.Message);
            }
            finally
            {
                m_AreasDone = true;
            }
        }

        public void Answered(int actor, string name, int counter, bool sent)
        {
            if (m_Waiting.Remove(actor))
            {
                m_Report.Inventories.Add(sent ? $"{name}: #{counter}" : $"{name}: none (no world there yet)");
            }
        }

        public override void Update()
        {
            if (IsDone)
            {
                return;
            }

            // A player who left will not answer
            IRealtimeLayer layer = Layer;
            foreach (int gone in m_Waiting.Keys.Where(a => layer?.GetPlayerByActorID(a) == null).ToList())
            {
                m_Report.NoAnswer.Add(m_Waiting[gone] + " (left the room)");
                m_Waiting.Remove(gone);
            }

            float took = Time.realtimeSinceStartup - m_Start;
            bool timedOut = took > CollectSeconds;
            if ((m_Waiting.Count > 0 || !m_AreasDone) && !timedOut)
            {
                return;
            }

            m_Report.NoAnswer.AddRange(m_Waiting.Values.Select(n => n + " (no answer)"));
            if (!m_AreasDone)
            {
                m_Report.Areas.Add("the owners' snapshots did not all come in time");
            }

            m_Report.Seconds = took;
            m_Report.TimedOut = timedOut;
            LastCollect = m_Report;
            SavesCollected++;
            Record($"Save #{Request}: collected in {took:0.00} s" + (timedOut ? " (stopped waiting)" : "") + ": inventories " +
                   (m_Report.Inventories.Count > 0 ? string.Join(", ", m_Report.Inventories) : "none") +
                   (m_Report.NoAnswer.Count > 0 ? "; no answer from " + string.Join(", ", m_Report.NoAnswer) : "") +
                   (m_Report.Areas.Count > 0 ? "; areas: " + string.Join("; ", m_Report.Areas) : "; no client-owned areas") + ". Writing now.");
            SetDone();
        }
    }

    // ------------------------------------------------------------------ items in other players' hands (BUG-62)

    /// <summary>
    /// Prefix on <c>Inventory.WriteSaveGame</c>: while the host writes a save, a household inventory that an item in another
    /// player's hand came from is written with that item in it (the inventory's own layout: version 1, the count, the IDs).
    /// Returns true when it wrote the inventory (the game's own write is skipped).
    /// </summary>
    public static bool WriteInventory(GameInventory inventory, BinaryWriter writer)
    {
        if (!s_FileSaveWriting || inventory == null)
        {
            return false;
        }

        // Nothing may throw once this writes: the game would empty the whole InventoryManager block
        List<ItemID> ids;
        List<ulong> extra;
        try
        {
            s_HandItems ??= HandItemsByInventory();
            if (!s_HandItems.TryGetValue(inventory, out extra) || extra.Count == 0)
            {
                return false;
            }

            ids = inventory.Items.Where(i => i != null).Select(i => i.ID).ToList();
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            Record($"Could not add the items in other players' hands to the {inventory.ID}: {e.Message}. Written as it is.");
            s_HandItems = new Dictionary<GameInventory, List<ulong>>();
            return false;
        }

        writer.Write(1);
        writer.Write(ids.Count + extra.Count);
        foreach (ItemID id in ids)
        {
            id.Write(writer);
        }

        foreach (ulong id in extra)
        {
            ItemID.Create(id).Write(writer);
        }

        return true;
    }

    private static Dictionary<GameInventory, List<ulong>> HandItemsByInventory()
    {
        Dictionary<GameInventory, List<ulong>> byInventory = new Dictionary<GameInventory, List<ulong>>();
        HandItemsWritten = 0;
        LastHandItems = new List<string>();
        if (!GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager == null)
        {
            return byInventory;
        }

        int local = WorldActionService.LocalActorNumber;
        foreach (KeyValuePair<ulong, DecorWhere> pair in DecorSync.Hands)
        {
            if (pair.Value.Actor == local)
            {
                continue; // this game's own player's hand is the game's own business
            }

            Item item = DecorSync.FindItem(pair.Key);
            if (item == null)
            {
                Record($"An item in actor {pair.Value.Actor}'s hand ({pair.Key}) is not in this game's ItemManager: not written.");
                continue;
            }

            GameInventory holding = DecorSync.InventoryOf(item);
            if (holding != null)
            {
                continue; // somewhere already
            }

            GameInventory inventory = DecorSync.FindInventory(pair.Value.Inventory) ?? manager.Storage;
            if (inventory == null)
            {
                continue;
            }

            if (!byInventory.TryGetValue(inventory, out List<ulong> list))
            {
                byInventory[inventory] = list = new List<ulong>();
            }

            list.Add(pair.Key);
            HandItemsWritten++;
            LastHandItems.Add($"{DecorSync.NameOf(item)} ({pair.Key}) in actor {pair.Value.Actor}'s hand: written into the {inventory.ID}");
        }

        if (HandItemsWritten > 0)
        {
            Record($"BUG-62: {HandItemsWritten} item(s) in other players' hands written into the inventories they came from: " +
                   string.Join("; ", LastHandItems) + ".");
        }

        return byInventory;
    }

    // ------------------------------------------------------------------ the Lorebook's Save option

    private static TMP_Text s_WarningText;
    private static string s_WarningOriginal;
    private static LocalizedText s_WarningLocalized;
    private static bool s_WarningLocalizedWasEnabled;

    /// <summary>
    /// Postfix on <c>LorebookOptionsButton.OnEnable</c> for the Save option: on a client in a room the option is greyed out
    /// (<see cref="CanManualSave"/>) and its warning, shown when it is picked, says that the host saves. Put back otherwise.
    /// </summary>
    public static void SetSaveWarning(Component warning)
    {
        try
        {
            if (warning == null)
            {
                return;
            }

            if (ClientInRoom)
            {
                TMP_Text text = warning.GetComponentsInChildren<TMP_Text>(true).FirstOrDefault(t => t != null);
                if (text == null)
                {
                    return;
                }

                if (s_WarningText != text)
                {
                    s_WarningText = text;
                    s_WarningOriginal = text.text;
                    s_WarningLocalized = text.GetComponent<LocalizedText>();
                    s_WarningLocalizedWasEnabled = s_WarningLocalized != null && s_WarningLocalized.enabled;
                }

                if (s_WarningLocalized != null)
                {
                    s_WarningLocalized.enabled = false; // or it puts its own words back
                }

                text.text = ClientMenuText;
            }
            else if (s_WarningText != null)
            {
                s_WarningText.text = s_WarningOriginal;
                if (s_WarningLocalized != null)
                {
                    s_WarningLocalized.enabled = s_WarningLocalizedWasEnabled;
                }

                s_WarningText = null;
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[HostSaves] Could not change the Lorebook's save warning: " + e.Message);
        }
    }

    /// <summary>The Lorebook's save warning as it reads now (for the status), or null.</summary>
    public static string SaveWarningText => s_WarningText != null ? s_WarningText.text : null;

    // ------------------------------------------------------------------ log

    private static string NameOf(IPlayer player, int actor) => string.IsNullOrEmpty(player?.Name) ? "actor " + actor : player.Name;

    private static void Record(string text)
    {
        Debug.Log("[HostSaves] " + text);
        s_Log.Add($"{Time.realtimeSinceStartup:0.0} s: {text}");
        if (s_Log.Count > LogSize)
        {
            s_Log.RemoveAt(0);
        }
    }
}
