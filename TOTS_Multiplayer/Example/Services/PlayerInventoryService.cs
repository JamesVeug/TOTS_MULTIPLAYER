using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Multiplayer;
using RealtimeService.Events;
using RealtimeService.Scenes;
using RealtimeService.Scripts;
using RealtimeService.Service;
using TotS;
using TotS.Customisation;
using TotS.Inventory;
using TotS.Items;
using UnityEngine;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace RealtimeService
{
    /// <summary>
    /// Each player's own inventories and money (backlog G-14, <see cref="PlayerInventory"/>): the backpack, wardrobe,
    /// gardening and seed bag, and the coins. Each player acts on their own with the game's own code, in their own game; the
    /// host mirrors every client's, with the items' <c>ItemManager</c> records, in that player's record
    /// (<see cref="NetworkPlayerData.Inventory"/>), the copy its save writes.
    /// <para>
    /// A client sends its state (<see cref="PlayerInventoryNetworkEvent"/>, to the host only) shortly after each change:
    /// the whole state by item ID, the records of the items the host does not have yet or that changed, and the items it
    /// destroyed since (sold, eaten, used up), which the host destroys too. The first after a join carries every record.
    /// </para>
    /// <para>
    /// A joiner's inventory does not come through this service: the host's world save, which the join snapshot carries,
    /// holds the joiner's record, and <see cref="NetworkPlayerSaveDataManager"/> puts it into the joiner's game after the
    /// read (the items are in the save's ItemManager block). A player with no inventory in this world gets the game's own
    /// new-game state for these inventories here, once its world has loaded (<see cref="GiveStartingInventory"/>).
    /// </para>
    /// </summary>
    public class PlayerInventoryService : ANetworkService
    {
        /// <summary>How often a client looks for a change.</summary>
        private const float PollSeconds = 0.25f;

        /// <summary>A change is sent once nothing more has changed for this long...</summary>
        private const float QuietSeconds = 0.3f;

        /// <summary>...or this long after the first change, whichever comes first.</summary>
        private const float MaxWaitSeconds = 1f;

        /// <summary>How often a client also compares the items' records (a change to an item that stays in place).</summary>
        private const float RecordCheckSeconds = 15f;

        private const int LogSize = 40;

        private static PlayerInventoryService s_Local;

        // ---- client
        private PlayerInventory m_LastSent;
        private readonly Dictionary<ulong, ulong> m_SentRecordHash = new Dictionary<ulong, ulong>();
        private readonly HashSet<ulong> m_SentIds = new HashSet<ulong>();
        private readonly List<ulong> m_DestroyedPending = new List<ulong>();
        private bool m_StartedThisJoin;
        private bool m_NeedFull = true;
        private float m_NextPoll;
        private float m_NextRecordCheck;
        private float m_FirstChangeAt = -1f;
        private float m_LastChangeAt = -1f;
        private int m_Counter;
        private int m_SentGiftsSeen;

        // The fishing counters (A-07) as last sent: their signature (0 for none sent since the join)
        private ulong m_SentFishing;

        // The mail (A-05) as last sent: PlayerMail.Changes then (-1 for none sent since the join)
        private int m_SentMailChanges = -1;

        // The clubs, missions and tutorials (A-11) as last sent: their fingerprint (null for none since the join), the
        // game's change count when last compared, and when they are next compared whatever the game reported
        private string m_SentProgress;
        private int m_ProgressChangesSeen = -1;
        private float m_NextProgressCheck;

        private readonly List<AreaClaimService.Decision> m_Log = new List<AreaClaimService.Decision>();

        public override ServiceTypes ServiceType => ServiceTypes.PlayerInventoryService;

        /// <summary>The game's own service (not a test bot's). Null until it exists.</summary>
        public static PlayerInventoryService Local => s_Local;

        /// <summary>Whether this service mirrors this game's inventory. A test bot's does not: it has no world.</summary>
        protected virtual bool IsGame => true;

        // ---- counts for the status
        public int Sent { get; private set; }
        public int SentFull { get; private set; }
        public int LastSentBytes { get; private set; }
        public int LastSentRecords { get; private set; }
        public float LastSentAt { get; private set; } = -1f;
        public int Received { get; private set; }
        public int ReceivedOld { get; private set; }
        public int DestroyedHere { get; private set; }

        /// <summary>A client: how often the host asked for this player's inventory before a save (G-20).</summary>
        public int SaveCollectsAnswered { get; private set; }

        /// <summary>What this game gave itself as a player new to the world, or null.</summary>
        public string StartingInventory { get; private set; }

        public PlayerInventory LastSent => m_LastSent;
        public int Counter => m_Counter;
        public IReadOnlyList<AreaClaimService.Decision> EventLog => m_Log;

        private bool InRoom => m_RealtimeLayer != null && m_RealtimeLayer.HasJoinedRoom;
        private bool IsHost => InRoom && m_RealtimeLayer.LocalPlayerIsHost;

        protected override void Awake()
        {
            base.Awake();
            if (IsGame)
            {
                s_Local = this;
            }
        }

        private void OnDestroy()
        {
            if (s_Local == this)
            {
                s_Local = null;
            }
        }

        protected override void StartListeningForPackets()
        {
            // Sent by this service itself, to the host only
            OnPreSendPacket<PlayerInventoryNetworkEvent>(_ => false);
            OnReceivedPacket<PlayerInventoryNetworkEvent>(OnInventory);

            // The host's save (G-20): sent by this service itself
            OnPreSendPacket<SaveCollectNetworkEvent>(_ => false);
            OnReceivedPacket<SaveCollectNetworkEvent>(OnSaveCollect);
            OnPreSendPacket<SaveCollectedNetworkEvent>(_ => false);
            OnReceivedPacket<SaveCollectedNetworkEvent>(OnSaveCollected);
        }

        // ------------------------------------------------------------------ the host's save (G-20)

        /// <summary>
        /// The host, before writing a save: asks every other player in the room for their inventory now
        /// (<see cref="SaveCollectNetworkEvent"/>). Each answers with <see cref="SaveCollectedNetworkEvent"/> right after sending
        /// it, which <see cref="Multiplayer.HostSaves"/> waits for. Returns the actors asked.
        /// </summary>
        public static List<int> AskForSave(int request)
        {
            PlayerInventoryService service = s_Local;
            List<int> asked = new List<int>();
            if (service == null || !service.IsHost || service.m_RealtimeLayer.ActivePlayers == null)
            {
                return asked;
            }

            foreach (IPlayer player in service.m_RealtimeLayer.ActivePlayers)
            {
                if (player != null && !player.IsLocal)
                {
                    asked.Add(player.ActorID);
                }
            }

            if (asked.Count > 0)
            {
                service.m_RealtimeLayer.SendCustomPacket(PacketCodes.SaveCollect, new SaveCollectNetworkEvent(null, request).Serialize(), asked.ToArray());
                service.Record($"The host is about to save (#{request}): asked {asked.Count} player(s) for their inventories.");
            }

            return asked;
        }

        /// <summary>A client: the host is about to save. Sends this player's inventory now, then the answer behind it.</summary>
        private void OnSaveCollect(SaveCollectNetworkEvent message)
        {
            IPlayer sender = message.Packet?.Sender;
            IPlayer host = m_RealtimeLayer?.GetHostPlayer();
            if (sender == null || host == null || host.IsLocal || sender.ActorID != host.ActorID)
            {
                return;
            }

            // A test bot (no world) and a client without its world loaded yet answer at once, with nothing sent
            bool sent = false;
            if (IsGame && IsSynced && m_StartedThisJoin && GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) && inventories != null)
            {
                m_FirstChangeAt = m_LastChangeAt = -1f;
                Send(inventories);
                sent = true;
            }

            m_RealtimeLayer.SendCustomPacket(PacketCodes.SaveCollected, new SaveCollectedNetworkEvent(null, message.Request, m_Counter, sent).Serialize(), host.ActorID);
            if (IsGame)
            {
                SaveCollectsAnswered++;
                Record($"The host is about to save (#{message.Request}): " + (sent ? $"sent this player's inventory (#{m_Counter})." : "nothing to send (no world here yet)."));
            }
        }

        /// <summary>The host: a client has sent its inventory for the save (applied already: it came first on the same channel).</summary>
        private void OnSaveCollected(SaveCollectedNetworkEvent message)
        {
            IPlayer sender = message.Packet?.Sender;
            if (!IsGame || !IsHost || sender == null || sender.IsLocal)
            {
                return;
            }

            Multiplayer.HostSaves.OnInventoryCollected(sender.ActorID, NameOf(sender), message.Request, message.InventoryCounter, message.Sent);
        }

        // ------------------------------------------------------------------ the join

        /// <summary>Nothing: a joiner's own inventory is in its record in the host's world save, which the snapshot carries.</summary>
        public override void GetSyncPacketData(BinaryWriter writer)
        {
            writer.Write((byte)1);
        }

        public override bool SyncUsingPacketDataFromHost(BinaryReader reader)
        {
            reader.ReadByte();
            ResetClient();
            return true;
        }

        public override void OnRoomStatusChanged(IRoom room, RoomChangeType roomChangeType)
        {
            base.OnRoomStatusChanged(room, roomChangeType);
            if (IsGame)
            {
                if (roomChangeType == RoomChangeType.Left)
                {
                    GiftHandler.OnLeftRoom(); // items held for a gift go back
                }
                else
                {
                    GiftHandler.OnJoined();
                }

                ShopBuyHandler.OnRoomChanged(); // coins held for purchases asked for in the last room are free again
                TaleLetters.OnRoomChanged(); // A-18a: the host's ledger of copies is the last room's
                Multiplayer.CookingHandler.OnRoomChanged(); // a meal waiting for the last room's host waits no more
                Multiplayer.SharedMealHandler.OnRoomChanged(); // a shared meal's start waiting for the last room's host too
            }

            ResetClient();
        }

        private void ResetClient()
        {
            m_LastSent = null;
            m_SentRecordHash.Clear();
            m_SentIds.Clear();
            m_DestroyedPending.Clear();
            m_StartedThisJoin = false;
            m_NeedFull = true;
            m_FirstChangeAt = -1f;
            m_LastChangeAt = -1f;
            m_Counter = 0;
            m_SentGiftsSeen = 0;
            m_SentFishing = 0;
            m_SentMailChanges = -1;
            m_SentProgress = null;
            m_ProgressChangesSeen = -1;
            m_NextProgressCheck = 0f;
        }

        // ------------------------------------------------------------------ client: send own

        private void LateUpdate()
        {
            if (!IsGame || !InRoom || IsHost || !IsSynced)
            {
                return;
            }

            if (!GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) || inventories == null ||
                NetworkPlayerSaveDataManager.Instance == null || !TotS.PlayerManager.TryGetActivePlayer(out _))
            {
                return; // no world (yet)
            }

            float now = Time.realtimeSinceStartup;
            if (!m_StartedThisJoin)
            {
                m_StartedThisJoin = true;
                StartAfterJoin(inventories);
                m_FirstChangeAt = m_LastChangeAt = now - MaxWaitSeconds; // send at once
            }

            if (now >= m_NextPoll)
            {
                m_NextPoll = now + PollSeconds;
                bool changed = m_DestroyedPending.Count > 0 || m_SentGiftsSeen != GiftHandler.GiftsSeen || !CurrentState(inventories).SameAs(m_LastSent) ||
                               (FishingCounters.FromGame()?.Signature() ?? 0) != m_SentFishing || MailChanged || ProgressChanged(now);
                if (!changed && now >= m_NextRecordCheck)
                {
                    m_NextRecordCheck = now + RecordCheckSeconds;
                    changed = AnyRecordChanged(m_LastSent);
                }

                if (changed)
                {
                    if (m_FirstChangeAt < 0f)
                    {
                        m_FirstChangeAt = now;
                    }

                    m_LastChangeAt = now;
                }
            }

            if (m_FirstChangeAt >= 0f && (now - m_LastChangeAt >= QuietSeconds || now - m_FirstChangeAt >= MaxWaitSeconds))
            {
                m_FirstChangeAt = m_LastChangeAt = -1f;
                Send(inventories);
            }
        }

        /// <summary>
        /// This game's mail is its own player's (A-05): put in place of the host's after the world's read. Until then the
        /// game's <c>MailManager</c> holds the host's letters, never to be sent as this player's.
        /// </summary>
        private static bool OwnMailReady => NetworkPlayerSaveDataManager.Instance != null && NetworkPlayerSaveDataManager.Instance.OwnMailApplied;

        /// <summary>The mail changed since it was last sent (A-05).</summary>
        private bool MailChanged => OwnMailReady && PlayerMail.Changes != m_SentMailChanges;

        /// <summary>How often this game's progress is compared with what was sent when the game reported no change (A-11).</summary>
        private const float ProgressCheckSeconds = 5f;

        /// <summary>
        /// The clubs, missions or tutorials (A-11) differ from what was last sent: compared when the game reported a change
        /// (<see cref="Multiplayer.PlayerProgress.Changes"/>) and every few seconds. Only once this game's own are in place of
        /// the host's (until then its systems hold the host's, never to be sent as this player's).
        /// </summary>
        private bool ProgressChanged(float now)
        {
            if (!Multiplayer.PlayerProgress.AllApplied || (Multiplayer.PlayerProgress.Changes == m_ProgressChangesSeen && now < m_NextProgressCheck))
            {
                return false;
            }

            m_ProgressChangesSeen = Multiplayer.PlayerProgress.Changes;
            m_NextProgressCheck = now + ProgressCheckSeconds;
            string current = Multiplayer.PlayerProgress.FromGame(toSend: true)?.Fingerprint();
            return current != null && current != m_SentProgress;
        }

        /// <summary>
        /// The first frame after a join with the world loaded: this game's inventory is its record's (put in after the save
        /// read), or, for a player new to this world, the game's new-game state is given now.
        /// </summary>
        private void StartAfterJoin(GameInventoryManager inventories)
        {
            NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
            if (!players.OwnInventoryApplied)
            {
                // The save read's post-read step should have done it
                LogWarning("This player's inventory was not set from the host's record during the world's read. Setting it now.");
                players.ApplyOwnInventory("after the join");
            }

            if (players.OwnInventoryIsNew)
            {
                GiveStartingInventory(inventories);

                // 1.12: no intro for a joiner, but the wardrobe to make their hobbit for this world
                Multiplayer.JoinerWardrobe.Arm("joined a world new to this player");
            }

            // A-18b: the tools of the world's unlocks and the story's recipes this player lacks
            Multiplayer.OwnToolsAndRecipes.CatchUp(inventories);
        }

        /// <summary>
        /// A player new to this world starts with the game's own new-game state for their inventories: the items a new game
        /// puts into the backpack, wardrobe, gardening, seed bag, tools and recipes (the forced initial inventories and the initial-inventory
        /// database, as <c>InventoryManager.AddNewGameInitialItems</c> gives them), the starting wardrobe
        /// (<c>CharacterCustomisationManager.SetStartingWardrobe</c>), and a new game's coins. The items are made here, so
        /// their IDs are in this player's range (G-09).
        /// </summary>
        private void GiveStartingInventory(GameInventoryManager inventories)
        {
            try
            {
                inventories.m_PlayerCurrency = InventoryManager_Patches.NewGameCurrency;
                foreach (InitialInventory forced in inventories.m_ForcedInventories)
                {
                    if (forced == null)
                    {
                        continue;
                    }

                    if (PlayerInventory.IsPersonal(TargetOf(forced)))
                    {
                        forced.AddInitialItems(); // its coins too
                    }
                    else if (forced.m_Currency > 0)
                    {
                        inventories.AddCurrency(forced.m_Currency);
                    }
                }

                if (inventories.m_InitialInventoryDatabase != null)
                {
                    foreach (TotS.Data.InitialInventoryDatabase.InitialInventoryDatabaseEntry entry in inventories.m_InitialInventoryDatabase.Entries)
                    {
                        if (entry?.ItemType == null || !PlayerInventory.IsPersonal(entry.Inventory))
                        {
                            continue;
                        }

                        Variation variation = entry.ItemType.HasAspect<QualityAspect>() ? new Variation(entry.ItemType, entry.Quality) : Variation.Default(entry.ItemType);
                        inventories.GetInventory(entry.Inventory).AddRange(variation.CreateItems(entry.Count));
                    }
                }

                if (Singleton<CharacterCustomisationManager>.TryGetInstance(out CharacterCustomisationManager customisation) && customisation != null)
                {
                    customisation.SetStartingWardrobe();
                }

                StartingInventory = PlayerInventory.FromGame(inventories).ToString();
                Record($"New to this world: given the game's new-game inventories ({StartingInventory}).");
            }
            catch (Exception e)
            {
                LogError("Could not give this player the new-game inventories: " + e);
            }
        }

        /// <summary>A forced initial inventory's target as the game's inventory ID (its enum says "BackPack").</summary>
        private static string TargetOf(InitialInventory forced)
        {
            string target = forced.m_Target.ToString();
            return string.Equals(target, "BackPack", StringComparison.OrdinalIgnoreCase) ? GameInventoryManager.kBackpackInventoryID : target;
        }

        private bool AnyRecordChanged(PlayerInventory state)
        {
            if (state == null)
            {
                return true;
            }

            foreach (ulong id in state.AllIds)
            {
                if (!AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record) ||
                    !m_SentRecordHash.TryGetValue(id, out ulong hash) || hash != HashOf(record.Data))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// This game's own inventories as it sends them: the game's, plus the items held out of the backpack for a gift the
        /// host has not answered yet (G-16): they are still this player's.
        /// </summary>
        private static PlayerInventory CurrentState(GameInventoryManager inventories) =>
            Multiplayer.SharedMealSync.WithTable(Multiplayer.CookingSync.WithSlots(GiftHandler.WithEscrow(PlayerInventory.FromGame(inventories))));

        /// <summary>
        /// A client sends its inventory now, whatever the poll would wait for (G-16: before a gift request, so the host checks
        /// it against an up-to-date mirror; the same reliable channel delivers it first). Nothing on the host or outside a room.
        /// </summary>
        public static void SendNow()
        {
            PlayerInventoryService service = s_Local;
            if (service == null || !service.InRoom || service.IsHost || !service.IsSynced || !service.m_StartedThisJoin ||
                !GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) || inventories == null)
            {
                return;
            }

            service.m_FirstChangeAt = service.m_LastChangeAt = -1f;
            service.Send(inventories);
        }

        private void Send(GameInventoryManager inventories)
        {
            IPlayer host = m_RealtimeLayer.GetHostPlayer();
            if (host == null || host.IsLocal)
            {
                return;
            }

            try
            {
                PlayerInventory state = CurrentState(inventories);
                TotS.Inventory.Inventory backpack = inventories.Backpack;
                PlayerInventory.Update update = new PlayerInventory.Update
                {
                    Full = m_NeedFull,
                    State = state,
                    GiftsSeen = GiftHandler.GiftsSeen,
                    BackpackCapacity = backpack.Capacity.IsInfinite ? int.MaxValue : (int)backpack.Capacity,
                };
                FishingCounters fishing = FishingCounters.FromGame();
                ulong fishingSignature = fishing?.Signature() ?? 0;
                if (fishing != null && (m_NeedFull || fishingSignature != m_SentFishing))
                {
                    update.Fishing = fishing; // A-07: only when they changed
                }

                int mailChanges = PlayerMail.Changes;
                if (OwnMailReady && (m_NeedFull || mailChanges != m_SentMailChanges))
                {
                    update.Mail = PlayerMail.FromGame(); // A-05: only when it changed
                }

                Multiplayer.PlayerProgress progress = Multiplayer.PlayerProgress.AllApplied ? Multiplayer.PlayerProgress.FromGame(toSend: true) : null;
                string progressPrint = progress?.Fingerprint();
                if (progress != null && (m_NeedFull || progressPrint != m_SentProgress))
                {
                    update.Progress = progress; // A-11: only when they changed
                }

                HashSet<ulong> ids = new HashSet<ulong>(state.AllIds);
                Dictionary<ulong, ulong> hashes = new Dictionary<ulong, ulong>();
                foreach (ulong id in ids)
                {
                    if (!AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
                    {
                        continue; // cannot happen: the game's inventories hold its items
                    }

                    ulong hash = HashOf(record.Data);
                    hashes[id] = hash;
                    if (m_NeedFull || !m_SentRecordHash.TryGetValue(id, out ulong sent) || sent != hash)
                    {
                        update.Items.Add(record);
                    }
                }

                update.Destroyed.AddRange(m_DestroyedPending.Where(id => !ids.Contains(id)).Distinct());

                byte[] raw = update.Serialize();
                byte[] packed = SnapshotTransfer.Compress(raw);
                bool compressed = packed.Length < raw.Length;
                byte[] body = compressed ? packed : raw;
                if (body.Length > PlayerInventoryNetworkEvent.MaxBytes)
                {
                    LogError($"This player's inventory is {body.Length:N0} bytes, more than the {PlayerInventoryNetworkEvent.MaxBytes:N0} a message may carry. Not sent.");
                    return;
                }

                int counter = ++m_Counter;
                m_RealtimeLayer.SendCustomPacket(PacketCodes.PlayerInventory,
                    new PlayerInventoryNetworkEvent(null, counter, raw.Length, compressed, body).Serialize(), host.ActorID);

                Sent++;
                if (m_NeedFull)
                {
                    SentFull++;
                }

                LastSentBytes = body.Length;
                LastSentRecords = update.Items.Count;
                LastSentAt = Time.realtimeSinceStartup;
                Record($"Sent #{counter}{(m_NeedFull ? " (full)" : "")}: {state}; {update.Items.Count} item record(s), {update.Destroyed.Count} destroyed" +
                       (update.GiftsSeen > 0 ? $", gifts seen {update.GiftsSeen}" : "") + (update.Fishing != null ? $", fishing counters: {update.Fishing}" : "") +
                       (update.Mail != null ? $", mail: {update.Mail}" : "") + (update.Progress != null ? $", progress: {update.Progress}" : "") + "; " +
                       $"{body.Length:N0} bytes{(compressed ? $" ({raw.Length:N0} raw)" : "")}.");

                m_LastSent = state;
                m_SentIds.Clear();
                m_SentIds.UnionWith(ids);
                m_SentRecordHash.Clear();
                foreach (KeyValuePair<ulong, ulong> pair in hashes)
                {
                    m_SentRecordHash[pair.Key] = pair.Value;
                }

                m_DestroyedPending.Clear();
                m_NeedFull = false;
                m_SentGiftsSeen = update.GiftsSeen;
                m_SentFishing = fishingSignature;
                if (update.Mail != null)
                {
                    m_SentMailChanges = mailChanges;
                }

                if (update.Progress != null)
                {
                    m_SentProgress = progressPrint;
                }
            }
            catch (Exception e)
            {
                LogError("Could not send this player's inventory: " + e);
            }
        }

        /// <summary>
        /// The game destroyed an item (<c>ItemManager.DestroyItem</c>): if it was in this client's inventory as last sent
        /// (sold, eaten, used up), the host is told with the next state, so it destroys its copy too.
        /// </summary>
        public static void OnItemDestroyed(ulong id)
        {
            PlayerInventoryService service = s_Local;
            if (service != null && service.m_SentIds.Contains(id))
            {
                service.m_DestroyedPending.Add(id);
            }
        }

        // ------------------------------------------------------------------ host: mirror the others

        private void OnInventory(PlayerInventoryNetworkEvent message)
        {
            IPlayer sender = message.Packet?.Sender;
            if (!IsGame || !IsHost || sender == null || sender.IsLocal || string.IsNullOrEmpty(sender.UserID))
            {
                return;
            }

            NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
            if (players == null || !GameInventoryManager.TryGetInstance(out GameInventoryManager inventories) || inventories == null)
            {
                LogWarning($"An inventory from {NameOf(sender)} arrived with no world loaded here. Dropped.");
                return;
            }

            PlayerInventory.Update update;
            try
            {
                update = PlayerInventory.Update.Deserialize(message.Raw());
            }
            catch (Exception e)
            {
                LogError($"Could not read the inventory {NameOf(sender)} sent (#{message.Counter}, {message.Body?.Length ?? 0} bytes): {e.Message}");
                return;
            }

            NetworkPlayerData data = players.GetOrCreateRecord(sender.UserID);
            if (!update.Full && message.Counter <= data.InventoryCounter)
            {
                ReceivedOld++;
                Record($"{NameOf(sender)}'s inventory #{message.Counter} is older than #{data.InventoryCounter}, already applied. Dropped.");
                return;
            }

            Received++;
            AreaState.ApplyResult records = AreaState.ApplyItemRecords(update.Items);

            // Gifts the host decided that this message does not show yet (G-16): laid over it, so the record has them right
            int overlaid = GiftHandler.OverlayUnseenGifts(sender.UserID, update);
            if (overlaid > 0)
            {
                Record($"{NameOf(sender)}'s inventory #{message.Counter} was sent before it applied gift(s) the host decided (it had seen #{update.GiftsSeen}); " +
                       $"{overlaid} item(s) put right in its record.");
            }

            (int destroyed, int kept) = DestroyHere(update, data, players, inventories);

            // An item the household holds here was moved there for this player (G-15) after it sent this: the household wins
            int inHousehold = StorageMoveHandler.LeaveOutHouseholdItems(update.State, inventories);
            if (inHousehold > 0)
            {
                Record($"{NameOf(sender)}'s inventory #{message.Counter} lists {inHousehold} item(s) the household holds here (moved there since it was sent); left out of its record.");
            }

            data.Inventory = update.State;
            data.HasInventory = true;
            if (update.Fishing != null)
            {
                data.Fishing = update.Fishing; // A-07: the player's own fishing counters
                data.HasFishing = true;
            }

            if (update.Mail != null)
            {
                data.Mail = update.Mail; // A-05: the player's own mail
                data.HasMail = true;
            }

            // A-18a: a tale letter's copy the host gave this player that its game had not put in when it sent this
            TaleLetters.OverlayUnseen(sender.UserID, data, update.Mail);

            if (update.Progress != null)
            {
                // A-11: the player's own clubs, missions and tutorials; BUG-84: a block the message lacks stays the record's
                data.Progress = data.HasProgress ? Multiplayer.PlayerProgress.MergedInto(data.Progress, update.Progress) : update.Progress;
                data.HasProgress = true;
            }

            data.InventoryCounter = message.Counter;
            data.InventoryAt = Time.realtimeSinceStartup;
            data.GiftsSeen = update.GiftsSeen;
            if (update.BackpackCapacity >= 0)
            {
                data.BackpackCapacity = update.BackpackCapacity;
            }

            GiftHandler.PruneLedger();
            ItemManager items = Singleton<ItemManager>.Instance;
            data.InventoryMissing = update.State.AllIds.Count(id => items.GetItem(ItemID.Create(id)) == null);

            Record($"{NameOf(sender)}'s inventory #{message.Counter}{(update.Full ? " (full)" : "")}: {update.State}; records: {records}" +
                   (update.Destroyed.Count > 0 ? $"; {destroyed} destroyed here" + (kept > 0 ? $", {kept} kept (held elsewhere here)" : "") : "") +
                   (data.InventoryMissing > 0 ? $"; {data.InventoryMissing} item(s) unknown here" : "") +
                   (update.Mail != null ? $"; mail: {update.Mail}" : "") + (update.Progress != null ? $"; progress: {update.Progress}" : "") + ".");
        }

        /// <summary>
        /// Destroys this game's copy of each item the player destroyed, unless something here still holds it: one of this
        /// game's inventories, another player's record, or a loaded scene.
        /// </summary>
        private (int destroyed, int kept) DestroyHere(PlayerInventory.Update update, NetworkPlayerData data, NetworkPlayerSaveDataManager players,
            GameInventoryManager inventories)
        {
            if (update.Destroyed.Count == 0)
            {
                return (0, 0);
            }

            HashSet<ulong> stillHeld = new HashSet<ulong>(update.State.AllIds);
            foreach (NetworkPlayerData other in players.AllPlayerData)
            {
                if (other != null && other != data && other.HasInventory)
                {
                    stillHeld.UnionWith(other.Inventory.AllIds);
                }
            }

            ItemManager items = Singleton<ItemManager>.Instance;
            int destroyed = 0;
            int kept = 0;
            foreach (ulong id in update.Destroyed)
            {
                Item item = items.GetItem(ItemID.Create(id));
                if (item == null)
                {
                    continue;
                }

                if (stillHeld.Contains(id) || inventories.TryGetInventory(item, out _) || item.ContextGameObject != null)
                {
                    kept++;
                    continue;
                }

                items.DestroyItem(item);
                destroyed++;
            }

            DestroyedHere += destroyed;
            return (destroyed, kept);
        }

        // ------------------------------------------------------------------ helpers

        /// <summary>64-bit FNV-1a: enough to tell whether an item's record changed since it was sent.</summary>
        private static ulong HashOf(byte[] data)
        {
            ulong hash = 14695981039346656037UL;
            foreach (byte b in data)
            {
                hash ^= b;
                hash *= 1099511628211UL;
            }

            return hash;
        }

        private static string NameOf(IPlayer player) => string.IsNullOrEmpty(player?.Name) ? "actor " + player?.ActorID : player.Name;

        private void Record(string text)
        {
            m_Log.Add(new AreaClaimService.Decision(Time.realtimeSinceStartup, text));
            if (m_Log.Count > LogSize)
            {
                m_Log.RemoveRange(0, m_Log.Count - LogSize);
            }

            Log(text);
        }
    }
}
