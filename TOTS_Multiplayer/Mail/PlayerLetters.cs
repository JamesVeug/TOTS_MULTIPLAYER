using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Data;
using TotS.DateTime;
using TotS.Items;
using TotS.Mail;
using UnityEngine;
using WW;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;
using GamePlayerManager = TotS.PlayerManager;

namespace Multiplayer;

/// <summary>
/// Letters players write to each other (backlog A-19, <c>docs/systems/16-world-actions.md</c>, Player letters). A player
/// writes at the letter desk (<see cref="LetterWritingPage"/>): to another player of the world, their own words, and items
/// from their backpack if they like. The letter is one of the game's own letters (a <c>MailManager.MailItem</c>): queued in
/// the recipient's mailbox, delivered with the game's next delivery there (their next morning), read on the game's letter
/// screen and its items claimed with the game's claim. So it is kept as A-05 keeps any letter: in the host's own mailbox
/// (the game's <c>MailManager</c> block), or in a client's record on the host (<see cref="PlayerMail"/>), and a player who is
/// away finds it at their next join (the host delivers an away player's queued letters at its date change, A-18a).
/// <para>
/// <b>Its words</b> are the letter's replacement variables (the game saves them with the letter): the contents key is the
/// token <c>[mp_letter]</c>, a key no table has, which the game's text shows as it is and resolves with the variable; the
/// sender's name is <c>mp_sender</c>, shown by this mod's patch on the letter screen (the game shows a villager's name
/// there). The text is shown as typed: TextMesh Pro's markup is off for it (<c>&lt;noparse&gt;</c>, as the chat) and an
/// Articy token's bracket is escaped. With the mod removed the letter still reads, the sender's name only in its title.
/// </para>
/// <para>
/// <b>Its items</b> are the letter's reward (the game's <c>UnclaimedReward</c>, its items as the game's variations: type,
/// quality, flavour): the sender's game takes them out of its backpack and destroys them as it sends (its inventory message
/// tells the host, G-14); the recipient's claim makes them again in the recipient's ID range, into the inventories the game
/// puts them in. So an item moves once. The reward borrows one of the game's reward entries that gives nothing of its own
/// (<see cref="RewardKey"/>), with its points counted as given; its giver key is the letter's own, so no villager's
/// dialogue offers it and a claim sets off no quest (<see cref="IsLetterReward"/>).
/// </para>
/// <para>
/// <b>The round</b> (<see cref="WorldActionKind.PlayerLetter"/>, global, told not asked): a client sends the letter to the
/// host; the host (for its own, or a client's) puts it into the recipient's mailbox: its own game's, or the recipient's
/// record and, in the room, the recipient's game (the result names the recipient; every other game ignores it). TaleLetters'
/// ledger covers a client's inventory message that does not show the letter yet. The host refuses a letter only to a player
/// it does not know; the sender then gets its items back.
/// </para>
/// <code>[format: byte = 1][number: int32][to: string][from: string][PlayerMail.WriteLetter]</code>
/// </summary>
public static class PlayerLetters
{
    private const byte Format = 1;

    /// <summary>The game's letter ID of every player letter (no <c>MailDatabase</c> entry has it).</summary>
    public const string MailId = "MP_PlayerLetter";

    /// <summary>The sender ID of every player letter (no villager has it: the game's default letter style).</summary>
    public const string SenderId = "MP_Player";

    /// <summary>The start of a player letter's custom data: <c>MPLetter;1;guid;from;to</c>.</summary>
    private const string CustomPrefix = "MPLetter;";

    /// <summary>The variables a player letter's words are kept in.</summary>
    public const string TextVariable = "mp_letter";

    public const string SenderVariable = "mp_sender";

    /// <summary>The giver key of a letter's reward starts with this; the rest is the letter's ID.</summary>
    public const string RewardGiverPrefix = "MP_Letter_";

    /// <summary>The longest letter, in characters.</summary>
    public const int MaxLength = 800;

    /// <summary>The most kinds of item one letter carries (the letter screen's attachment row).</summary>
    public const int MaxKinds = 6;

    /// <summary>The area name a player letter carries, for logs (its key is empty: a global action).</summary>
    public const string AreaName = "letter desk";

    private const string Category = "Response";

    public sealed class Message
    {
        /// <summary>The host's number for the sending (0 in a client's request).</summary>
        public int Number;

        public string To = "";
        public string From = "";
        public PlayerMail.Letter Letter;

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Format);
                writer.Write(Number);
                writer.Write(To ?? "");
                writer.Write(From ?? "");
                PlayerMail.WriteLetter(writer, Letter);
            }

            return stream.ToArray();
        }

        public static Message Deserialize(byte[] data)
        {
            using BinaryReader reader = new BinaryReader(new MemoryStream(data));
            byte format = reader.ReadByte();
            if (format != Format)
            {
                throw new InvalidDataException($"player letter format {format}, this version reads {Format}");
            }

            return new Message { Number = reader.ReadInt32(), To = reader.ReadString(), From = reader.ReadString(), Letter = PlayerMail.ReadLetter(reader) };
        }

        public override string ToString() => $"#{Number} {Describe(Letter)} from {From} to {To}";
    }

    /// <summary>What a letter's sender asked for: its items, kept to give back if the host refuses it.</summary>
    private sealed class SendContext
    {
        public PlayerMail.Letter Letter;
        public string ToName;
    }

    private static int s_NextNumber;
    private static ulong s_NextTarget;
    private static string s_RewardKey;
    private static readonly List<string> s_Log = new List<string>();

    // ---- counts for the status
    public static int Written { get; private set; }
    public static int ToldHost { get; private set; }
    public static int DeliveredAsHost { get; private set; }
    public static int Received { get; private set; }
    public static int Refused { get; private set; }
    public static int ItemsSent { get; private set; }
    public static int ItemsGivenBack { get; private set; }
    public static int Claimed { get; private set; }
    public static string LastLetter { get; private set; } = "";

    public static IReadOnlyList<string> Log => s_Log;

    private static bool ClientInRoom => WorldActionService.LocalUserId != null && !WorldActionService.LocalIsHost;

    // ------------------------------------------------------------------ who can write, and to whom

    /// <summary>The players this world knows (its records, and the room's), but this player: by user ID, with their names.</summary>
    public static List<(string userId, string name)> Recipients()
    {
        Dictionary<string, string> players = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        NetworkPlayerSaveDataManager manager = NetworkPlayerSaveDataManager.Instance;
        foreach (NetworkPlayerData record in manager?.AllPlayerData ?? new List<NetworkPlayerData>())
        {
            if (record?.UserID != null && !TaleLetters.IsLocalRecord(record) && !ServerHost.IsServerUser(record.UserID)) // 6.9: not the server
            {
                players[record.UserID] = NameOf(record.UserID);
            }
        }

        foreach (RealtimeService.Scripts.IPlayer player in WorldActionService.PlayersInRoom())
        {
            if (player?.UserID != null && !player.IsLocal && !players.ContainsKey(player.UserID) && !ServerHost.IsServerUser(player.UserID))
            {
                players[player.UserID] = NameOf(player.UserID);
            }
        }

        string local = LocalUserId();
        if (local != null)
        {
            players.Remove(local);
        }

        // Two records with one name (a player who came back under another ID): told apart by the start of their IDs
        List<(string userId, string name)> list = players.OrderBy(p => p.Value, StringComparer.OrdinalIgnoreCase).Select(p => (p.Key, p.Value)).ToList();
        HashSet<string> repeated = new HashSet<string>(list.GroupBy(p => p.name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key),
            StringComparer.OrdinalIgnoreCase);
        return list.Select(p => repeated.Contains(p.name) ? (p.userId, $"{p.name} ({p.userId.Substring(0, Math.Min(4, p.userId.Length))})") : p).ToList();
    }

    /// <summary>
    /// A player's name as typed (not wrapped for TextMesh Pro): a player here, their hobbit's name from the look they sent
    /// (a record's name can be an old one: the host's own record is not its hobbit's); a player away, their record's.
    /// </summary>
    public static string NameOf(string userId)
    {
        RemotePlayer remote = RemotePlayer.Find(userId);
        if (remote != null && remote.Look?.HobbitName != null)
        {
            string name = PlayerLook.DisplayName(remote.Look.HobbitName, sanitise: false);
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }

        return HomeRules.PlayerName(userId);
    }

    /// <summary>Whether a player is in the room now.</summary>
    public static bool IsHere(string userId) => WorldActionService.PlayerByUserId(userId) != null;

    /// <summary>Why this player cannot write a letter now, or null.</summary>
    public static string WhyNot()
    {
        if (MailManager.Instance == null || !GamePlayerManager.Exists)
        {
            return "There is no world to write from.";
        }

        if (ClientInRoom && !WorldActionService.InSharedWorld)
        {
            return "This game is still loading the host's world.";
        }

        if (Recipients().Count == 0)
        {
            return "No one else plays in this world yet.";
        }

        if (RewardKey == null)
        {
            return "Letters cannot carry items in this build of the game.";
        }

        return null;
    }

    /// <summary>Whether the letter desk offers Write a letter: in a room, or in a world that keeps other players' records.</summary>
    public static bool Offered => MailboxPeopleTab.Enabled;

    /// <summary>This game's own player's user ID: in a room the room's, outside one its record's (or the configured player ID).</summary>
    public static string LocalUserId()
    {
        string local = WorldActionService.LocalUserId;
        if (local != null)
        {
            return local;
        }

        NetworkPlayerData record = NetworkPlayerSaveDataManager.Instance?.AllPlayerData.FirstOrDefault(r => r?.UserID != null && TaleLetters.IsLocalRecord(r));
        return record?.UserID ?? Configs.Multiplayer_PlayerId;
    }

    /// <summary>This game's own hobbit's name (the name a letter is signed with).</summary>
    public static string LocalName()
    {
        try
        {
            if (Singleton<GamePlayerManager>.TryGetInstance(out GamePlayerManager players) && players != null)
            {
                string own = PlayerLook.DisplayName(players.PlayerName, sanitise: false);
                if (!string.IsNullOrEmpty(own))
                {
                    return own;
                }
            }
        }
        catch (Exception)
        {
            // The game's player is being replaced: the room's name will do
        }

        string room = WorldActionService.PlayersInRoom().FirstOrDefault(p => p.IsLocal)?.Name;
        return string.IsNullOrEmpty(room) ? "A neighbour" : room;
    }

    // ------------------------------------------------------------------ the letter

    /// <summary>A kind of item the backpack holds, as a letter carries it (the game's variation) with how many there are.</summary>
    public sealed class Stack
    {
        public Variation Variation;
        public int Count;
        public string Name;
    }

    /// <summary>The backpack's items a letter can carry, by kind (type, quality, flavour), in the backpack's order.</summary>
    public static List<Stack> BackpackStacks()
    {
        List<Stack> stacks = new List<Stack>();
        if (!GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager?.Backpack == null)
        {
            return stacks;
        }

        foreach (Item item in manager.Backpack.FindAll(i => i != null))
        {
            if (item.ItemType == null || item.ItemType.GetAspect<StorageAspect>() == null)
            {
                continue;
            }

            Variation variation = new Variation(item);
            Stack stack = stacks.FirstOrDefault(s => s.Variation.IsSame(variation));
            if (stack == null)
            {
                stacks.Add(new Stack { Variation = variation, Count = 1, Name = GiftHandler.NameOf(item) });
            }
            else
            {
                stack.Count++;
            }
        }

        return stacks;
    }

    /// <summary>
    /// Writes and sends a letter from this player: <paramref name="attach"/> are the backpack's items it carries (kinds and
    /// counts). Returns null when it went, else why not (nothing is taken then).
    /// </summary>
    public static string Send(string toUser, string text, IList<(Variation variation, int count)> attach, string source)
    {
        string why = WhyNot();
        if (why != null)
        {
            return why;
        }

        text = Clean(text);
        attach = (attach ?? new List<(Variation, int)>()).Where(a => a.count > 0).ToList();
        if (text.Length == 0 && attach.Count == 0)
        {
            return "Write something first.";
        }

        (string userId, string name) to = Recipients().FirstOrDefault(r => string.Equals(r.userId, toUser, StringComparison.OrdinalIgnoreCase));
        if (to.userId == null)
        {
            return "That player is not in this world.";
        }

        if (attach.Count > MaxKinds)
        {
            return $"A letter carries at most {MaxKinds} kinds of item.";
        }

        // The items: taken out of the backpack as they go (the letter carries them as the game's variations)
        List<Item> taken = new List<Item>();
        if (attach.Count > 0)
        {
            if (!GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager?.Backpack == null)
            {
                return "The backpack is not ready.";
            }

            foreach ((Variation variation, int count) in attach)
            {
                List<Item> items = manager.Backpack.FindAll(i => i != null && new Variation(i).IsSame(variation), count);
                if (items.Count < count)
                {
                    return $"The backpack has only {items.Count} of those.";
                }

                taken.AddRange(items);
            }
        }

        string from = LocalUserId();
        string fromName = LocalName();
        PlayerMail.Letter letter = Make(from, fromName, to.userId, text, attach);
        if (ClientInRoom)
        {
            Message request = new Message { From = from, To = to.userId, Letter = letter };
            if (!WorldActionService.Request(WorldActionKind.PlayerLetter, "", AreaName, ++s_NextTarget, request.Serialize(),
                    new SendContext { Letter = letter, ToName = to.name }))
            {
                return "The letter could not be sent: the host cannot be reached.";
            }

            ToldHost++;
        }

        Take(taken);
        Written++;
        LastLetter = $"written here: {Describe(letter)} to {to.name}";
        if (!ClientInRoom)
        {
            int number = Deliver(letter, from, to.userId, out string where);
            if (WorldActionService.InSharedWorld && WorldActionService.PlayerByUserId(to.userId) != null && !NetworkPlayerSaveDataManager.IsLocalUser(to.userId))
            {
                WorldActionService.Announce(WorldActionKind.PlayerLetter, "", AreaName, (ulong)number,
                    new Message { Number = number, From = from, To = to.userId, Letter = letter }.Serialize());
                where += " Told the room.";
            }

            Note($"#{number} written here ({source}) to {to.name}: {Describe(letter)}; {where}");
        }
        else
        {
            Note($"Written here ({source}) to {to.name}: {Describe(letter)}; told the host.");
        }

        return null;
    }

    /// <summary>A player letter in the game's own form: queued, with its words, signature and items.</summary>
    internal static PlayerMail.Letter Make(string from, string fromName, string to, string text, IList<(Variation variation, int count)> attach,
        string title = null, string meal = null)
    {
        string id = Guid.NewGuid().ToString("N");
        Dictionary<string, ArticyExtensions.VariableValue> variables = new Dictionary<string, ArticyExtensions.VariableValue>
        {
            [TextVariable] = new ArticyExtensions.VariableValue(Shown(text), ArticyExtensions.ResolveMode.Direct),
            [SenderVariable] = new ArticyExtensions.VariableValue(Shown(fromName), ArticyExtensions.ResolveMode.Direct),
        };

        if (meal != null)
        {
            variables[MealInvites.MealVariable] = new ArticyExtensions.VariableValue(meal, ArticyExtensions.ResolveMode.Direct); // A-20: a meal's invitation
        }

        DateTimeManager clock = Singleton<DateTimeManager>.Instance;
        MailManager.MailParams param = new MailManager.MailParams(Category, title ?? "A letter from " + Shown(fromName), SenderId, "[" + TextVariable + "]", "",
            clock.CurrentDateTime.Date.Day.ToString(), clock.CurrentSeason.ToString(), MailId,
            CustomPrefix + "1;" + id + ";" + (from ?? "") + ";" + (to ?? ""), variables);

        RewardsManager.UnclaimedRewardRepresentation reward = null;
        if (attach != null && attach.Count > 0)
        {
            reward = new RewardsManager.UnclaimedRewardRepresentation
            {
                rewardKey = RewardKey,
                relationshipTargetKey = RewardGiverPrefix + id,
                rewardCopyIndex = 0,
                allowOverrideShowPrompt = true,
                showPrompt = true,
                pointsAwarded = true,
                rewardMailed = true,
                variations = attach.Select(a => new RewardsManager.VariationProtoAmounts { count = a.count, variation = a.variation.AsProto() }).ToArray(),
            };
        }

        return new PlayerMail.Letter { In = PlayerMail.Box.Queued, State = MailState.Queued, Archivable = true, Params = param, Reward = reward };
    }

    /// <summary>A letter's text as typed, trimmed and cut to the longest letter.</summary>
    public static string Clean(string text)
    {
        text = (text ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
        StringBuilder clean = new StringBuilder(text.Length);
        foreach (char c in text)
        {
            if (c == '\n' || c == '\t' || !char.IsControl(c))
            {
                clean.Append(c == '\t' ? ' ' : c);
            }
        }

        string result = clean.ToString().Trim();
        return result.Length > MaxLength ? result.Substring(0, MaxLength) : result;
    }

    /// <summary>
    /// Text as the game's letter screen shows it unchanged: TextMesh Pro's markup off (as the chat) and every Articy token
    /// bracket escaped (the game resolves <c>[...]</c> in a letter's text, also in a variable's value).
    /// </summary>
    internal static string Shown(string text) => ChatWindow.Escape((text ?? "").Replace("\\[", "[").Replace("[", "\\["));

    private static void Take(List<Item> items)
    {
        if (items.Count == 0 || !GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager?.Backpack == null)
        {
            return;
        }

        manager.Backpack.Remove(items);
        Singleton<ItemManager>.Instance.DestroyItems(items);
        ItemsSent += items.Count;
    }

    /// <summary>The host refused a letter of this player's: its items come back into the backpack (made again from the letter).</summary>
    private static int GiveBack(PlayerMail.Letter letter)
    {
        if (letter?.Reward?.variations == null || !GameInventoryManager.TryGetInstance(out GameInventoryManager manager) || manager?.Backpack == null)
        {
            return 0;
        }

        int given = 0;
        foreach (RewardsManager.VariationProtoAmounts amounts in letter.Reward.variations)
        {
            if (amounts?.variation == null || amounts.count <= 0)
            {
                continue;
            }

            List<Item> items = new Variation(amounts.variation).CreateItems(amounts.count);
            manager.Backpack.AddRange(items, showGainedItemPrompt: false);
            given += items.Count;
        }

        ItemsGivenBack += given;
        return given;
    }

    // ------------------------------------------------------------------ the host (or a game outside a room)

    /// <summary>
    /// Puts a letter into its recipient's mailbox: this game's own (the host's player), or the recipient's record (and the
    /// ledger, for a client in the room: its own game puts it in from the result). Returns the sending's number.
    /// </summary>
    internal static int Deliver(PlayerMail.Letter letter, string from, string to, out string where)
    {
        int number = ++s_NextNumber;
        DeliveredAsHost++;
        where = TaleLetters.GiveTo(letter, to, number);
        return number;
    }

    /// <summary>The host: why a letter cannot be delivered (no such player), or null.</summary>
    internal static string Refusal(Message message, string requester)
    {
        if (message?.Letter == null || string.IsNullOrEmpty(message.To))
        {
            return "a letter with no recipient";
        }

        if (string.Equals(message.To, requester, StringComparison.OrdinalIgnoreCase))
        {
            return "a letter to the sender";
        }

        bool known = WorldActionService.PlayerByUserId(message.To) != null || NetworkPlayerSaveDataManager.IsLocalUser(message.To) ||
                     HomeLayer.RecordOf(message.To) != null;
        return known ? null : $"{message.To} is not a player of this world";
    }

    // ------------------------------------------------------------------ every game

    /// <summary>A client: a letter for this game's player, from the host's result (held until its own mail is in place).</summary>
    internal static void Receive(Message message, string by)
    {
        if (!NetworkPlayerSaveDataManager.IsLocalUser(message.To))
        {
            return; // another player's letter
        }

        Received++;
        LastLetter = $"received: {message}";
        TaleLetters.Receive(new TaleLetters.Message { Number = message.Number, Letter = message.Letter }, by + " (a player's letter)");
    }

    // ------------------------------------------------------------------ the letter screen

    /// <summary>Whether a letter is a player's (A-19).</summary>
    public static bool IsPlayerLetter(MailManager.MailParams param) =>
        param.m_MailID == MailId && (param.m_CustomData ?? "").StartsWith(CustomPrefix, StringComparison.Ordinal);

    public static bool IsPlayerLetter(IMail mail) => mail != null && IsPlayerLetter(mail.MailParams);

    /// <summary>A player letter's signature as the letter screen shows it (escaped), or null.</summary>
    public static ArticyExtensions.VariableValue SenderOf(MailManager.MailParams param) =>
        param.m_ReplacementVariables != null && param.m_ReplacementVariables.TryGetValue(SenderVariable, out ArticyExtensions.VariableValue value) ? value : null;

    /// <summary>Whether an unclaimed reward is a player letter's (its giver key is the letter's own).</summary>
    public static bool IsLetterReward(RewardsManager.UnclaimedReward reward) =>
        reward?.RewardGiverRelationshipKey != null && reward.RewardGiverRelationshipKey.StartsWith(RewardGiverPrefix, StringComparison.Ordinal);

    /// <summary>A claim of a player letter's items on this game (the game's claim made them).</summary>
    public static void NoteClaimed(RewardsManager.UnclaimedReward reward)
    {
        Claimed++;
        Note($"A letter's items claimed here ({reward.RewardVariations?.Sum(v => v.Value) ?? 0} item(s), {reward.RewardGiverRelationshipKey}).");
    }

    // ------------------------------------------------------------------ the reward entry a letter borrows

    /// <summary>
    /// The game's reward entry a letter's items borrow: one that gives nothing of its own (no points, coins, club XP or
    /// unlocks, no choice of item) and is not a villager's friendship reward (a quest may complete when one of those is
    /// claimed). The same on every game of one build. Null if the database has none.
    /// </summary>
    public static string RewardKey
    {
        get
        {
            if (s_RewardKey != null)
            {
                return s_RewardKey;
            }

            if (!Singleton<RewardsManager>.TryGetInstance(out RewardsManager rewards) || rewards?.m_Database?.Entries == null)
            {
                return null;
            }

            RewardsDatabase.RewardsLevel entry = rewards.m_Database.Entries
                .Where(e => e != null && !string.IsNullOrEmpty(e.RewardID) && !e.ChoiceOfItem && (e.UnlockIDs == null || e.UnlockIDs.Length == 0) &&
                            e.RelationshipPoints == 0 && e.VillagePoints == 0 && e.Coins == 0 && !e.GivesClubReward &&
                            e.RewardID.IndexOf("Relationship", StringComparison.OrdinalIgnoreCase) < 0)
                .OrderBy(e => e.RewardID, StringComparer.Ordinal).FirstOrDefault();
            s_RewardKey = entry?.RewardID;
            Debug.Log($"[PlayerLetters] A letter's items borrow the reward entry {s_RewardKey ?? "(none found)"}.");
            return s_RewardKey;
        }
    }

    // ------------------------------------------------------------------ logs and the control tools

    internal static string Describe(PlayerMail.Letter letter)
    {
        if (letter == null)
        {
            return "?";
        }

        string custom = letter.Params.m_CustomData ?? "";
        string[] parts = custom.Split(';');
        string id = parts.Length > 2 ? parts[2].Substring(0, Math.Min(8, parts[2].Length)) : "?";
        int length = letter.Params.m_ReplacementVariables != null && letter.Params.m_ReplacementVariables.TryGetValue(TextVariable, out ArticyExtensions.VariableValue text)
            ? text.Unresolved.Length : 0;
        int items = letter.Reward?.variations?.Sum(v => v?.count ?? 0) ?? 0;
        return $"letter {id} ({letter.In}, {length} chars{(items > 0 ? $", {items} item(s)" : "")}, sent day {letter.Params.m_MailSentDate} of {letter.Params.m_MailSentSeason})";
    }

    /// <summary>For the control tools: every player letter in this game's mailbox, with its words as typed.</summary>
    public static List<object> InMailbox()
    {
        MailManager manager = MailManager.Instance;
        if (manager == null)
        {
            return new List<object>();
        }

        IEnumerable<(string box, MailManager.MailItem item)> all =
            (manager.m_QueuedMail ?? new List<MailManager.MailItem>()).Select(i => ("Queued", i))
            .Concat((manager.m_ActiveMail ?? new List<MailManager.MailItem>()).Select(i => ("Active", i)))
            .Concat((manager.m_ArchivedMail ?? new List<MailManager.MailItem>()).Select(i => ("Archived", i)));
        return all.Where(p => p.item != null && IsPlayerLetter(p.item.MailParams)).Select(p =>
        {
            MailManager.MailParams param = p.item.MailParams;
            string[] parts = (param.m_CustomData ?? "").Split(';');
            return (object)new
            {
                box = p.box,
                state = p.item.MailState.ToString(),
                id = parts.Length > 2 ? parts[2] : null,
                from = parts.Length > 3 ? parts[3] : null,
                to = parts.Length > 4 ? parts[4] : null,
                title = param.m_MailTitleID,
                sender = SenderOf(param)?.Unresolved,
                text = param.m_ReplacementVariables != null && param.m_ReplacementVariables.TryGetValue(TextVariable, out ArticyExtensions.VariableValue t) ? t.Unresolved : null,
                sent = $"{param.m_MailSentDate} {param.m_MailSentSeason}",
                awaitingClaim = p.item.AwaitingClaim,
                items = p.item.GetClaimableItems()?.Select(v => new { item = v.Key.ItemType?.name, quality = v.Key.Quality, count = v.Value }).ToList(),
            };
        }).ToList();
    }

    internal static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[PlayerLetters] " + line);
    }

    internal static void NoteRefused(WorldAction refusal, object context)
    {
        Refused++;
        SendContext sent = context as SendContext;
        if (refusal.ReasonCode == WorldAction.Reasons.NoAnswer)
        {
            // The host may have it: its items are not given back (they would be twice)
            Note($"No answer from the host about the letter to {sent?.ToName}: it may not have arrived; its items are not given back.");
            NightToast.Show("Letter", $"No word came back about your letter to {sent?.ToName}. It may not have arrived.");
            return;
        }

        int given = GiveBack(sent?.Letter);
        Note($"The host did not take the letter to {sent?.ToName}: {refusal.ReasonCode} ({refusal.Reason}); {given} item(s) back in the backpack.");
        NightToast.Show("Letter", $"Your letter to {sent?.ToName} could not be sent." + (given > 0 ? " Its items are back in your backpack." : ""));
    }
}

/// <summary>The player letter world action (A-19): the host puts a client's letter into its recipient's mailbox.</summary>
public sealed class PlayerLetterHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.PlayerLetter;

    public static int Answered { get; private set; }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        PlayerLetters.Message message;
        try
        {
            message = PlayerLetters.Message.Deserialize(action.Data);
        }
        catch (Exception e)
        {
            reasonCode = WorldAction.Reasons.Unknown;
            return "an unreadable letter: " + e.Message;
        }

        string refusal = PlayerLetters.Refusal(message, WorldActionService.UserIdOf(action.RequesterActor));
        if (refusal != null)
        {
            reasonCode = WorldAction.Reasons.Unknown;
        }

        return refusal;
    }

    public byte[] Apply(WorldAction request)
    {
        PlayerLetters.Message message = PlayerLetters.Message.Deserialize(request.Data);
        int number = PlayerLetters.Deliver(message.Letter, message.From, message.To, out string where);
        message.Number = number;
        PlayerLetters.Note($"#{number} {request.RequesterName}'s {PlayerLetters.Describe(message.Letter)} to {message.To}: {where}");
        return message.Serialize();
    }

    public void ApplyResult(WorldAction result)
    {
        int local = WorldActionService.LocalActorNumber;
        if (result.DoneByActor == local || result.RequesterActor == local)
        {
            return; // the host delivered it in Apply (or wrote it); the sender keeps no copy
        }

        PlayerLetters.Receive(PlayerLetters.Message.Deserialize(result.Data), result.IsAuthorityOwn ? result.DoneByName : result.RequesterName);
    }

    public void Grant(WorldAction result, object requestContext)
    {
        Answered++;
    }

    public void OnRefused(WorldAction refusal, object requestContext) => PlayerLetters.NoteRefused(refusal, requestContext);
}
