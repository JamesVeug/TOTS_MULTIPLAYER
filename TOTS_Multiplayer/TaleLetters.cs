using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Data;
using TotS.Items;
using TotS.Mail;
using TotS.Quests;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// The tales' letters in every player's letterbox (backlog A-18a, the user's decision 5, 2026-11-27). A story step that
/// sends a letter (<c>QuestBehaviourSendMail</c>: its letter, once for the household, counted by the step's
/// <c>StaticStreamingIntCounter</c>, A-01) still sends it on the game of the player whose action moved the story (A-01's
/// acting player, BUG-78), with the game's own code. That game then shares it (<see cref="WorldActionKind.TaleLetter"/>, a
/// global action told, not asked): a client tells the host; the host (for its own, or a client's) gives every other player
/// a copy:
/// <list type="bullet">
/// <item>every game in the room puts the copy into its own player's mailbox (the same letter, sent on the same day: it
/// arrives with the game's next delivery, or at once for an instant letter);</item>
/// <item>every other player's record in the host's world gets it in its mail (A-05), so a player who is away finds it at
/// their next join; an away player's queued letters are delivered at the host's date change as the game delivers its own
/// player's (<see cref="DeliverToAwayPlayers"/>);</item>
/// <item>a client's inventory message sent before its game had put the copy in does not lose it from the record: the host
/// keeps a ledger of the copies each client in the room has not shown yet and lays them over its messages
/// (<see cref="OverlayUnseen"/>), as G-16's gifts.</item>
/// </list>
/// <para>
/// <b>A letter's gift</b> (none of the game's tale letters has one in this build; the path is the same for any letter):
/// each player who opens their own copy gets its personal items (backpack, wardrobe, gardening, seed bag: the same items as
/// the sender's). Its village points (the household's, A-03) and its items for a household inventory (A-05's
/// <c>StorageMove</c> op <c>Add</c>) come once, from the sender's own letter: a copy is made with its points given (the
/// game's <c>UnclaimedReward.PointsAwarded</c>) and without the household's items. Its unlocks are the household's (A-11).
/// </para>
/// <para>
/// A letter is one sending: the same letter ID sent on the same day (<see cref="PlayerMail.SameSending"/>), so a copy is
/// never put in twice. A player new to the world (no record when the letter went) does not get the letters sent before.
/// </para>
/// <code>[format: byte = 1][number: int32][PlayerMail.WriteLetter]</code>
/// </summary>
public static class TaleLetters
{
    private const byte Format = 1;

    /// <summary>The area name a tale letter carries, for logs (its key is empty: a global action).</summary>
    public const string AreaName = "letterbox";

    public sealed class Message
    {
        /// <summary>The host's number for the sending (0 in a client's request).</summary>
        public int Number;

        public PlayerMail.Letter Letter;

        public byte[] Serialize()
        {
            using MemoryStream stream = new MemoryStream();
            using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
            {
                writer.Write(Format);
                writer.Write(Number);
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
                throw new InvalidDataException($"tale letter format {format}, this version reads {Format}");
            }

            return new Message { Number = reader.ReadInt32(), Letter = PlayerMail.ReadLetter(reader) };
        }

        public override string ToString() => $"#{Number} {Describe(Letter)}";
    }

    /// <summary>The host: a copy a client in the room may not show in its inventory messages yet.</summary>
    private sealed class LedgerEntry
    {
        public int Number;
        public string User;
        public PlayerMail.Letter Letter;
    }

    /// <summary>What the prefix of a <c>QuestBehaviourSendMail</c> call saw of the mailbox.</summary>
    public sealed class Before
    {
        public int Queued;
        public int Active;
        public string Step;
    }

    private static int s_NextNumber;
    private static ulong s_NextTarget;
    private static readonly List<LedgerEntry> s_Ledger = new List<LedgerEntry>();

    // ---- a client: copies waiting for its own mail to be in place, and those put in for this world
    private static readonly List<PlayerMail.Letter> s_Held = new List<PlayerMail.Letter>();
    private static readonly List<PlayerMail.Letter> s_PutIn = new List<PlayerMail.Letter>();

    private static readonly List<string> s_Log = new List<string>();

    // ---- counts for the status
    public static int SentHere { get; private set; }
    public static int ToldHost { get; private set; }
    public static int SharedAsHost { get; private set; }
    public static int CopiesHere { get; private set; }
    public static int AlreadyHere { get; private set; }
    public static int AddedToRecords { get; private set; }
    public static int Overlaid { get; private set; }
    public static int DeliveredAway { get; private set; }
    public static int HeldCount => s_Held.Count;
    public static int LedgerCount => s_Ledger.Count;
    public static string LastLetter { get; private set; } = "";

    public static IReadOnlyList<string> Log => s_Log;

    public static IEnumerable<object> LedgerReport() =>
        s_Ledger.Select(e => (object)new { number = e.Number, user = e.User, letter = e.Letter?.Id });

    private static bool ClientInRoom => WorldActionService.LocalUserId != null && !WorldActionService.LocalIsHost;

    internal static string Describe(PlayerMail.Letter letter) =>
        letter == null ? "?" : $"{letter.Id} ({letter.In}, sent day {letter.Params.m_MailSentDate} of {letter.Params.m_MailSentSeason}" +
                               (letter.Reward != null ? $", reward {letter.Reward.rewardKey}: {letter.Reward.variations?.Sum(v => v?.count ?? 0) ?? 0} item(s)" +
                                                        (letter.Reward.pointsAwarded ? ", points given" : "") : "") + ")";

    // ------------------------------------------------------------------ the game's sending

    /// <summary>The prefix of <c>QuestBehaviourSendMail.QuestActivated</c> / <c>QuestUpdated</c>: the mailbox before the call.</summary>
    public static Before BeforeSend(QuestBehaviour sender)
    {
        MailManager manager = MailManager.Instance;
        if (manager?.m_QueuedMail == null || manager.m_ActiveMail == null)
        {
            return null;
        }

        return new Before { Queued = manager.m_QueuedMail.Count, Active = manager.m_ActiveMail.Count, Step = sender?.ArticyObject?.TechnicalName ?? "?" };
    }

    /// <summary>The postfix: every letter the call queued (the game's own code ran here: this game's player acts) is shared.</summary>
    public static void AfterSend(Before before)
    {
        MailManager manager = MailManager.Instance;
        if (before == null || manager?.m_QueuedMail == null || manager.m_ActiveMail == null)
        {
            return;
        }

        List<PlayerMail.Letter> sent = new List<PlayerMail.Letter>();
        sent.AddRange(manager.m_QueuedMail.Skip(before.Queued).Where(i => i != null).Select(i => PlayerMail.FromItem(i, PlayerMail.Box.Queued)));
        sent.AddRange(manager.m_ActiveMail.Skip(before.Active).Where(i => i != null).Select(i => PlayerMail.FromItem(i, PlayerMail.Box.Active)));
        foreach (PlayerMail.Letter letter in sent)
        {
            Share(letter, $"the step {before.Step}");
        }
    }

    /// <summary>
    /// A letter this game's player was sent by the story (or a test): a client in a shared world tells the host; the host,
    /// or a game outside a room, gives the other players' records their copies (and, hosting, everyone in the room).
    /// </summary>
    public static void Share(PlayerMail.Letter letter, string source)
    {
        SentHere++;
        LastLetter = $"sent here: {Describe(letter)}";
        if (ClientInRoom)
        {
            if (!WorldActionService.InSharedWorld)
            {
                Note($"{Describe(letter)} from {source} sent here while this game is not synced with the host; not shared.");
                return;
            }

            byte[] data = new Message { Letter = letter }.Serialize();
            if (WorldActionService.Request(WorldActionKind.TaleLetter, "", AreaName, ++s_NextTarget, data, letter))
            {
                ToldHost++;
                Note($"{Describe(letter)} from {source} sent here; told the host.");
            }
            else
            {
                Note($"{Describe(letter)} from {source} sent here; could not tell the host.");
            }

            return;
        }

        int number = GiveOthers(letter, requesterUser: null, out int records);
        if (WorldActionService.InSharedWorld)
        {
            WorldActionService.Announce(WorldActionKind.TaleLetter, "", AreaName, (ulong)number, new Message { Number = number, Letter = CopyOf(letter) }.Serialize());
            Note($"#{number} {Describe(letter)} from {source} sent here; {records} record(s) given a copy; told everyone.");
        }
        else
        {
            Note($"#{number} {Describe(letter)} from {source} sent here; {records} other player record(s) given a copy (no one else in a room).");
        }
    }

    // ------------------------------------------------------------------ the host (or a game outside a room)

    /// <summary>
    /// Gives every other player's record the letter (the requester's record the letter as sent, everyone else's a copy) and
    /// notes the copies the clients in the room have not shown yet. Returns the sending's number.
    /// </summary>
    internal static int GiveOthers(PlayerMail.Letter letter, string requesterUser, out int records)
    {
        int number = ++s_NextNumber;
        records = 0;
        SharedAsHost++;
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        if (players == null)
        {
            return number;
        }

        PlayerMail.Letter copy = CopyOf(letter);
        bool inRoom = WorldActionService.LocalUserId != null;
        foreach (NetworkPlayerData record in players.AllPlayerData.ToList())
        {
            if (record == null || string.IsNullOrEmpty(record.UserID) || IsLocalRecord(record))
            {
                continue;
            }

            PlayerMail.Letter theirs = Same(record.UserID, requesterUser) ? letter : copy;
            if (AddToRecord(record, theirs))
            {
                records++;
            }

            if (inRoom && WorldActionService.PlayerByUserId(record.UserID) != null)
            {
                s_Ledger.Add(new LedgerEntry { Number = number, User = record.UserID, Letter = theirs });
            }
        }

        AddedToRecords += records;
        return number;
    }

    /// <summary>
    /// The host (or a game outside a room): one player's letter to one other (A-19, <see cref="PlayerLetters"/>). The
    /// recipient is this game's own player: into this game's mailbox. Anyone else: into their record, and for a player in
    /// the room the ledger (their game puts it in from the result, and a message of theirs that does not show it yet does
    /// not lose it). Returns where it went, for the log.
    /// </summary>
    internal static string GiveTo(PlayerMail.Letter letter, string toUser, int number)
    {
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        NetworkPlayerData record = players?.AllPlayerData.FirstOrDefault(r => r != null && Same(r.UserID, toUser));
        bool local = NetworkPlayerSaveDataManager.IsLocalUser(toUser) || (record != null && IsLocalRecord(record));
        if (local)
        {
            return "this player's own: " + PutIntoGame(letter);
        }

        string where = "";
        if (record != null)
        {
            where = AddToRecord(record, letter) ? "into their record's mail." : "already in their record's mail.";
            AddedToRecords++;
        }
        else
        {
            where = "no record of theirs yet.";
        }

        if (WorldActionService.LocalUserId != null && WorldActionService.PlayerByUserId(toUser) != null)
        {
            if (record != null)
            {
                s_Ledger.Add(new LedgerEntry { Number = number, User = toUser, Letter = letter });
            }

            where += " Their game puts it in.";
        }
        else
        {
            where += " They are away: it waits for their next join.";
        }

        return where;
    }

    /// <summary>
    /// The host: a client's inventory message has just become its record (<paramref name="mail"/>: the mail it carried, or
    /// null if unchanged). A copy the message shows is done with; one it does not is laid over the record.
    /// </summary>
    public static void OverlayUnseen(string userId, NetworkPlayerData record, PlayerMail mail)
    {
        if (record == null || s_Ledger.Count == 0)
        {
            return;
        }

        int laid = 0;
        foreach (LedgerEntry entry in s_Ledger.Where(e => Same(e.User, userId)).ToList())
        {
            if (mail != null && mail.Holds(entry.Letter.Params))
            {
                s_Ledger.Remove(entry); // its game has it: every later message shows it
            }
            else if (AddToRecord(record, entry.Letter))
            {
                laid++;
            }
        }

        if (laid > 0)
        {
            Overlaid += laid;
            Note($"{userId}'s inventory message did not show {laid} tale letter(s) yet (sent before its game put them in); laid over its record.");
        }

        Prune();
    }

    /// <summary>The host: forgets the copies of players who left (their records hold them).</summary>
    private static void Prune() => s_Ledger.RemoveAll(e => WorldActionService.PlayerByUserId(e.User) == null);

    private static bool AddToRecord(NetworkPlayerData record, PlayerMail.Letter letter)
    {
        if (!record.HasMail || record.Mail == null)
        {
            record.Mail = new PlayerMail { LastDeliveryDate = "" };
            record.HasMail = true;
        }

        if (record.Mail.Holds(letter.Params))
        {
            return false;
        }

        PlayerMail.Letter mine = PlayerMail.Clone(letter);
        if (mine.Reward != null)
        {
            // One reward per key, giver and copy index in a player's game (A-05's ApplyToGame finds a letter's reward by them)
            mine.Reward.rewardCopyIndex = record.Mail.Letters.Count(l => l.Reward != null && l.Reward.rewardKey == mine.Reward.rewardKey &&
                                                                         l.Reward.relationshipTargetKey == mine.Reward.relationshipTargetKey);
        }

        record.Mail.Letters.Add(mine);
        return true;
    }

    /// <summary>
    /// This game's own player's record: its mail is the game's own. In a room: its hobbit or its user ID. Outside one the
    /// local record has no hobbit (the game's own player is not a record's) and no user ID to match on Steam, so it is told
    /// by the Photon and Direct player ID, or as the record the host keeps nothing of the player's own in (a host's own
    /// record never has an inventory or mail, G-14, A-05).
    /// </summary>
    internal static bool IsLocalRecord(NetworkPlayerData record)
    {
        TotS.Player active = TotS.PlayerManager.Exists ? TotS.PlayerManager.Instance.ActivePlayer : null;
        if ((record.Player != null && record.Player == active) || Same(record.UserID, WorldActionService.LocalUserId))
        {
            return true;
        }

        return WorldActionService.LocalUserId == null && record.Player == null &&
               (Same(record.UserID, Configs.Multiplayer_PlayerId) || (!record.HasInventory && !record.HasMail));
    }

    /// <summary>
    /// The host's (or an offline game's) date change, after the game delivered its own player's mail: every player who is
    /// away has theirs delivered too (their queued letters into the mailbox, unread), so a letter sent before a night is
    /// waiting at their next join, as it is for the players here.
    /// </summary>
    public static void DeliverToAwayPlayers(string date)
    {
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        if (players == null || ClientInRoom || string.IsNullOrEmpty(date))
        {
            return;
        }

        foreach (NetworkPlayerData record in players.AllPlayerData)
        {
            if (record == null || record.Player != null || !record.HasMail || record.Mail == null || IsLocalRecord(record) ||
                record.Mail.LastDeliveryDate == date || WorldActionService.PlayerByUserId(record.UserID) != null)
            {
                continue;
            }

            int delivered = 0;
            foreach (PlayerMail.Letter letter in record.Mail.Letters.Where(l => l.In == PlayerMail.Box.Queued))
            {
                letter.In = PlayerMail.Box.Active;
                letter.State = MailState.ActiveUnread;
                delivered++;
            }

            record.Mail.LastDeliveryDate = date;
            if (delivered > 0)
            {
                DeliveredAway += delivered;
                Note($"{record.UserID} is away: {delivered} queued letter(s) delivered into their mailbox ({date}).");
            }
        }
    }

    /// <summary>
    /// A copy as the other players get it: the gift's personal items only, its points given. The village points and the
    /// household's items come once, from the sender's own letter.
    /// </summary>
    internal static PlayerMail.Letter CopyOf(PlayerMail.Letter letter)
    {
        PlayerMail.Letter copy = PlayerMail.Clone(letter);
        if (copy.Reward != null)
        {
            copy.Reward.pointsAwarded = true;
            copy.Reward.rewardMailed = true;
            copy.Reward.variations = (copy.Reward.variations ?? Array.Empty<RewardsManager.VariationProtoAmounts>()).Where(IsPersonal).ToArray();
            if (copy.Reward.variations.Length == 0 && !Unlocks(copy.Reward.rewardKey))
            {
                // Nothing left for this player (its points are the household's, given by the sender's letter): a letter with
                // no gift, so no reward waits unclaimable in the game's list. One that unlocks something keeps it: the
                // game's read of any copy gives the household's unlocks (A-11), whoever reads first.
                copy.Reward = null;
            }
        }

        return copy;
    }

    private static bool Unlocks(string rewardKey) =>
        Singleton<RewardsManager>.TryGetInstance(out RewardsManager rewards) && rewards?.GetReward(rewardKey)?.UnlockIDs is string[] ids && ids.Length > 0;

    private static bool IsPersonal(RewardsManager.VariationProtoAmounts amounts)
    {
        if (amounts?.variation == null)
        {
            return false;
        }

        try
        {
            ItemType type = new Variation(amounts.variation).ItemType;
            return type != null && PlayerInventory.IsPersonal(RewardsDatabase.RewardsLevel.GetTargetInventory(type));
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[TaleLetters] A reward item's inventory could not be told ({e.Message}); left out of the copies.");
            return false;
        }
    }

    // ------------------------------------------------------------------ every game: a copy into this player's mailbox

    /// <summary>A client: another player's tale letter for this player (held until this game's own mail is in place).</summary>
    internal static void Receive(Message message, string from)
    {
        NetworkPlayerSaveDataManager players = NetworkPlayerSaveDataManager.Instance;
        if (ClientInRoom && (players == null || !players.OwnMailApplied))
        {
            s_Held.Add(message.Letter);
            Note($"{message} from {from}: held until this player's own mail is in place.");
            return;
        }

        Note($"{message} from {from}: " + PutIntoGame(message.Letter));
    }

    /// <summary>The host: a copy of a client's letter for its own player.</summary>
    internal static string PutIntoHostGame(PlayerMail.Letter copy) => PutIntoGame(copy);

    private static string PutIntoGame(PlayerMail.Letter letter)
    {
        MailManager manager = MailManager.Instance;
        if (manager == null)
        {
            return "no mailbox here (no world); lost on this game.";
        }

        manager.m_QueuedMail ??= new List<MailManager.MailItem>();
        manager.m_ActiveMail ??= new List<MailManager.MailItem>();
        manager.m_ArchivedMail ??= new List<MailManager.MailItem>();
        if (manager.m_QueuedMail.Concat(manager.m_ActiveMail).Concat(manager.m_ArchivedMail)
            .Any(i => i != null && PlayerMail.SameSending(i.MailParams, letter.Params)))
        {
            AlreadyHere++;
            return "already in this mailbox.";
        }

        RewardsManager.UnclaimedReward reward = null;
        if (letter.Reward != null && Singleton<RewardsManager>.TryGetInstance(out RewardsManager rewards) && rewards != null)
        {
            RewardsManager.UnclaimedRewardRepresentation representation = PlayerMail.Clone(letter).Reward;
            rewards.m_UnclaimedRewards ??= new List<RewardsManager.UnclaimedReward>();
            representation.rewardCopyIndex = rewards.m_UnclaimedRewards.Count(r => r != null && r.RewardKey == representation.rewardKey &&
                                                                                   r.RewardGiverRelationshipKey == representation.relationshipTargetKey);
            try
            {
                reward = new RewardsManager.UnclaimedReward(representation);
                rewards.m_UnclaimedRewards.Add(reward);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[TaleLetters] {letter.Id}'s reward {representation.rewardKey} could not be made here ({e.Message}); the letter comes without it.");
            }
        }

        MailManager.MailItem item = new MailManager.MailItem(letter.State, letter.Params, letter.Archivable, reward);
        (letter.In == PlayerMail.Box.Queued ? manager.m_QueuedMail : manager.m_ActiveMail).Add(item);
        s_PutIn.Add(letter);
        CopiesHere++;
        LastLetter = $"copy put in: {Describe(letter)}";
        manager.DoMailChanged(); // the mailbox's flag, an open screen; the inventory message sends the mail
        return letter.In == PlayerMail.Box.Queued ? "put into this mailbox's queue (arrives with the next delivery)." : "put into this mailbox.";
    }

    /// <summary>
    /// A client has put its own mail in place of the host's (A-05): the copies held meanwhile go in, and those put in
    /// earlier for this world go in again if that put the mail back (a game system read once more).
    /// </summary>
    public static void OnOwnMailApplied()
    {
        List<PlayerMail.Letter> letters = s_PutIn.Concat(s_Held).ToList();
        s_Held.Clear();
        s_PutIn.Clear();
        foreach (PlayerMail.Letter letter in letters)
        {
            Note($"{Describe(letter)}, now this player's mail is in place: {PutIntoGame(letter)}");
        }
    }

    /// <summary>The world is going: copies for it are its own.</summary>
    public static void ResetWorld()
    {
        s_Held.Clear();
        s_PutIn.Clear();
    }

    /// <summary>This game joined or left a room: the host's ledger is the last room's.</summary>
    public static void OnRoomChanged()
    {
        s_Ledger.Clear();
        s_Held.Clear();
    }

    private static bool Same(string a, string b) => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    internal static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[TaleLetters] " + line);
    }

    // ------------------------------------------------------------------ for the control tools

    /// <summary>The story's letter steps in the loaded scenes: quest, state, letter, whether sent, the letter's reward.</summary>
    public static List<object> StoryLetters()
    {
        MailManager manager = MailManager.Instance;
        QuestCostsManager costs = Singleton<QuestCostsManager>.TryGetInstance(out QuestCostsManager c) ? c : null;
        return UnityEngine.Object.FindObjectsOfType<QuestBehaviourSendMail>(true).Where(b => b != null)
            .Select(b => (behaviour: b, mail: costs?.GetQuestCostMailID(b.m_QuestBehaviourSendMailID) ?? "")).OrderBy(p => p.mail, StringComparer.Ordinal).Select(p =>
        {
            QuestBehaviourSendMail b = p.behaviour;
            string mailId = p.mail;
            MailDatabase.MailDatabaseEntry entry = string.IsNullOrEmpty(mailId) ? null : manager?.m_MailDatabase?.GetEntry(mailId);
            return (object)new
            {
                quest = b.Quest?.ArticyObject?.TechnicalName,
                state = b.Quest?.Quest?.State.ToString(),
                cost = b.m_QuestBehaviourSendMailID,
                mail = mailId,
                title = entry?.Title_ID,
                instant = entry?.Is_Instant_Mail,
                reward = entry?.Reward_ID,
                sent = b.m_SentCounter != null && b.m_SentCounter.DataLoaded ? b.m_SentCounter.GetCount() : (int?)null,
                activities = b.m_Activities?.Count ?? 0,
                scene = b.gameObject.scene.name,
            };
        }).ToList();
    }
}

/// <summary>The tale letter world action (A-18a): the host gives a client's letter to everyone else; every game puts its copy in.</summary>
public sealed class TaleLetterHandler : IWorldActionHandler
{
    public WorldActionKind Kind => WorldActionKind.TaleLetter;

    public static int Answered { get; private set; }
    public static int RefusedHere { get; private set; }

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        return null; // never refused: the sender's game has sent it
    }

    public byte[] Apply(WorldAction request)
    {
        TaleLetters.Message message = TaleLetters.Message.Deserialize(request.Data);
        string requester = WorldActionService.UserIdOf(request.RequesterActor);
        int number = TaleLetters.GiveOthers(message.Letter, requester, out int records);
        TaleLetters.Message copy = new TaleLetters.Message { Number = number, Letter = TaleLetters.CopyOf(message.Letter) };
        TaleLetters.Note($"#{number} {request.RequesterName}'s {TaleLetters.Describe(message.Letter)}: {records} record(s) given it; this player's copy " +
                         TaleLetters.PutIntoHostGame(copy.Letter) + " Told everyone.");
        return copy.Serialize();
    }

    public void ApplyResult(WorldAction result)
    {
        int local = WorldActionService.LocalActorNumber;
        if (result.DoneByActor == local || result.RequesterActor == local)
        {
            return; // the host did its part in Apply (or sent it); the sender has the letter itself
        }

        TaleLetters.Receive(TaleLetters.Message.Deserialize(result.Data), result.IsAuthorityOwn ? result.DoneByName : result.RequesterName);
    }

    public void Grant(WorldAction result, object requestContext)
    {
        Answered++;
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        RefusedHere++;
        TaleLetters.Note($"The host did not take this player's {TaleLetters.Describe(requestContext as PlayerMail.Letter)}: {refusal.ReasonCode} ({refusal.Reason}). " +
                         "The other players do not get it.");
    }
}
