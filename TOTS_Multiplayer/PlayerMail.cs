using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ProtoBuf;
using TotS;
using TotS.Items;
using TotS.Mail;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// One player's mail (backlog A-05): their letters, queued, in the mailbox and archived, each with its reward, and the date
/// their mail was last delivered. Each game's <c>MailManager</c> is its own player's mailbox: letters are queued, delivered
/// (at that game's own date change), read and claimed there with the game's own code. The game saves the mail in its
/// <c>MailManager</c> block, which in a shared world is the host's, so a client's is kept like its inventory (G-14): the
/// client sends it with its inventory message when it changed, the host keeps it in the player's record
/// (<see cref="NetworkPlayerData.Mail"/>, save block version 4), and a joiner's game puts its record's in place of the
/// host's (or an empty mailbox) after the world's read.
/// <para>
/// A letter's reward is carried whole (the game's own saved form of an unclaimed reward, its rolled items included), since
/// a client's <c>RewardsManager</c> is a copy of the host's. A claimed letter has none, as after the game's own reload.
/// </para>
/// <code>
/// [format: byte = 1][last delivery date: string][letter count: int32]
/// ([box: byte][state: int32][archivable: bool][MailParams.Save]
///  [has reward: bool][length: int32][RewardsManager.UnclaimedRewardRepresentation, protobuf])...
/// </code>
/// </summary>
public sealed class PlayerMail
{
    private const byte Format = 1;

    /// <summary>Which of <c>MailManager</c>'s lists a letter is in.</summary>
    public enum Box : byte
    {
        Queued = 0,
        Active = 1,
        Archived = 2,
    }

    public sealed class Letter
    {
        public Box In;
        public MailState State;
        public bool Archivable;
        public MailManager.MailParams Params;

        /// <summary>The letter's reward as the game saves an unclaimed one; null for none (or claimed).</summary>
        public RewardsManager.UnclaimedRewardRepresentation Reward;

        public string Id => Params.m_MailID ?? "";

        public bool AwaitingClaim => Reward?.variations != null && Reward.variations.Length > 0;
    }

    /// <summary>The date the game last delivered this player's mail (<c>MailManager.m_LastDeliveryDate</c>); null: keep the game's.</summary>
    public string LastDeliveryDate = "";

    public readonly List<Letter> Letters = new List<Letter>();

    /// <summary>
    /// How often this game's mail has changed (<c>MailManager.DoMailChanged</c>, which the game runs after every change:
    /// queued, delivered, read, claimed, archived, trashed, read from a save). The inventory message sends the mail when it moved.
    /// </summary>
    public static int Changes { get; private set; }

    public static void NoteChanged() => Changes++;

    /// <summary>The game's <c>MailManager</c> has read this world's save (it may register after the other systems' read).</summary>
    public static bool MailRead { get; set; }

    /// <summary>The game's <c>RewardsManager</c> has read this world's save.</summary>
    public static bool RewardsRead { get; set; }

    /// <summary>The world is going: the next one's systems read again.</summary>
    public static void ResetWorld()
    {
        MailRead = false;
        RewardsRead = false;
    }

    public int Count(Box box) => Letters.Count(l => l.In == box);

    public int Unread => Letters.Count(l => l.In == Box.Active && l.State == MailState.ActiveUnread);

    public int AwaitingClaimCount => Letters.Count(l => l.In == Box.Active && l.AwaitingClaim);

    // ------------------------------------------------------------------ the game

    /// <summary>This game's own mail, or null without a world.</summary>
    public static PlayerMail FromGame()
    {
        MailManager manager = MailManager.Instance;
        if (manager == null || manager.m_ActiveMail == null)
        {
            return null;
        }

        PlayerMail mail = new PlayerMail { LastDeliveryDate = manager.m_LastDeliveryDate ?? "" };
        Add(mail, manager.m_QueuedMail, Box.Queued);
        Add(mail, manager.m_ActiveMail, Box.Active);
        Add(mail, manager.m_ArchivedMail, Box.Archived);
        return mail;
    }

    private static void Add(PlayerMail mail, List<MailManager.MailItem> items, Box box)
    {
        if (items == null)
        {
            return;
        }

        foreach (MailManager.MailItem item in items)
        {
            if (item == null)
            {
                continue;
            }

            mail.Letters.Add(FromItem(item, box));
        }
    }

    /// <summary>A letter of the game's <c>MailManager</c> in this form.</summary>
    public static Letter FromItem(MailManager.MailItem item, Box box)
    {
        return new Letter
        {
            In = box,
            State = item.MailState,
            Archivable = item.Archivable,
            Params = item.MailParams,
            Reward = item.m_Reward != null && !item.m_RewardAwarded ? Represent(item.m_Reward) : null,
        };
    }

    /// <summary>An unclaimed reward as the game's <c>RewardsManager</c> saves it.</summary>
    internal static RewardsManager.UnclaimedRewardRepresentation Represent(RewardsManager.UnclaimedReward reward)
    {
        return new RewardsManager.UnclaimedRewardRepresentation
        {
            relationshipTargetKey = reward.RewardGiverRelationshipKey,
            rewardKey = reward.RewardKey,
            rewardCopyIndex = reward.RewardInstanceIndex,
            allowOverrideShowPrompt = reward.AllowOverrideShowPrompt,
            showPrompt = reward.ShowPrompt,
            variations = (reward.RewardVariations ?? new Dictionary<Variation, int>())
                .Select(pair => new RewardsManager.VariationProtoAmounts { count = pair.Value, variation = pair.Key.AsProto() }).ToArray(),
            pointsAwarded = reward.PointsAwarded,
            rewardMailed = reward.RewardMailed,
        };
    }

    /// <summary>
    /// Puts this mail into this game's <c>MailManager</c> in place of what it holds (a joiner's: the host's, from the save),
    /// and its letters' rewards into the <c>RewardsManager</c> in place of the save's mailed ones (the host's letters'). A
    /// reward waiting in a giver's dialogue stays (A-03). Returns a line for the log.
    /// </summary>
    public string ApplyToGame()
    {
        MailManager manager = MailManager.Instance;
        if (manager == null)
        {
            throw new InvalidOperationException("no MailManager");
        }

        List<RewardsManager.UnclaimedReward> rewards = null;
        if (Singleton<RewardsManager>.TryGetInstance(out RewardsManager rewardsManager) && rewardsManager != null)
        {
            rewards = rewardsManager.m_UnclaimedRewards ??= new List<RewardsManager.UnclaimedReward>();
        }

        int before = (manager.m_ActiveMail?.Count ?? 0) + (manager.m_QueuedMail?.Count ?? 0) + (manager.m_ArchivedMail?.Count ?? 0);
        int hostsRewards = rewards?.RemoveAll(r => r != null && r.RewardMailed) ?? 0;
        manager.m_QueuedMail ??= new List<MailManager.MailItem>();
        manager.m_ActiveMail ??= new List<MailManager.MailItem>();
        manager.m_ArchivedMail ??= new List<MailManager.MailItem>();
        manager.m_QueuedMail.Clear();
        manager.m_ActiveMail.Clear();
        manager.m_ArchivedMail.Clear();

        int withReward = 0;
        List<string> lost = new List<string>();
        foreach (Letter letter in Letters)
        {
            RewardsManager.UnclaimedReward reward = null;
            if (letter.Reward != null)
            {
                try
                {
                    reward = new RewardsManager.UnclaimedReward(letter.Reward);
                }
                catch (Exception e)
                {
                    lost.Add($"{letter.Id}'s reward {letter.Reward.rewardKey} ({e.Message})");
                }

                if (reward != null && rewards != null)
                {
                    // One reward per key, giver and copy: the game's own reload finds a letter's reward by those
                    rewards.RemoveAll(r => r != null && r.RewardKey == reward.RewardKey && r.RewardGiverRelationshipKey == reward.RewardGiverRelationshipKey &&
                                           r.RewardInstanceIndex == reward.RewardInstanceIndex);
                    rewards.Add(reward);
                    withReward++;
                }
            }

            MailManager.MailItem item = new MailManager.MailItem(letter.State, letter.Params, letter.Archivable, reward);
            (letter.In == Box.Queued ? manager.m_QueuedMail : letter.In == Box.Archived ? manager.m_ArchivedMail : manager.m_ActiveMail).Add(item);
        }

        if (LastDeliveryDate != null)
        {
            manager.m_LastDeliveryDate = LastDeliveryDate;
        }

        manager.DoMailChanged(); // the mailbox's flag and parcels, an open screen
        return $"{this}; the save's {before} letter(s) and {hostsRewards} mailed reward(s) (the host's) taken out" +
               (withReward > 0 ? $", {withReward} reward(s) put in" : "") + (lost.Count > 0 ? "; lost (no such reward in this game): " + string.Join(", ", lost) : "");
    }

    /// <summary>A player new to this world: an empty mailbox (the save's is the host's), delivered up to the save's date.</summary>
    public static PlayerMail NewToWorld() => new PlayerMail { LastDeliveryDate = null };

    // ------------------------------------------------------------------ the wire and the save

    public void Write(BinaryWriter writer)
    {
        writer.Write(Format);
        writer.Write(LastDeliveryDate ?? "");
        writer.Write(Letters.Count);
        foreach (Letter letter in Letters)
        {
            WriteLetter(writer, letter);
        }
    }

    /// <summary>One letter as <see cref="Write"/> writes it (also a tale letter's, A-18a).</summary>
    public static void WriteLetter(BinaryWriter writer, Letter letter)
    {
        writer.Write((byte)letter.In);
        writer.Write((int)letter.State);
        writer.Write(letter.Archivable);
        letter.Params.Save(writer);
        writer.Write(letter.Reward != null);
        if (letter.Reward != null)
        {
            using MemoryStream stream = new MemoryStream();
            Serializer.Serialize(stream, letter.Reward);
            byte[] bytes = stream.ToArray();
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
    }

    /// <summary>One letter as <see cref="WriteLetter"/> wrote it.</summary>
    public static Letter ReadLetter(BinaryReader reader)
    {
        Letter letter = new Letter
        {
            In = (Box)reader.ReadByte(),
            State = (MailState)reader.ReadInt32(),
            Archivable = reader.ReadBoolean(),
            Params = MailManager.MailParams.Load(reader),
        };

        if (reader.ReadBoolean())
        {
            int length = reader.ReadInt32();
            if (length < 0 || length > 1024 * 1024)
            {
                throw new InvalidDataException($"a reward of {length} bytes");
            }

            using MemoryStream stream = new MemoryStream(reader.ReadBytes(length));
            letter.Reward = Serializer.Deserialize<RewardsManager.UnclaimedRewardRepresentation>(stream);
        }

        return letter;
    }

    /// <summary>A deep copy of a letter (its reward too).</summary>
    public static Letter Clone(Letter letter)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            WriteLetter(writer, letter);
        }

        stream.Position = 0;
        using BinaryReader reader = new BinaryReader(stream);
        return ReadLetter(reader);
    }

    /// <summary>
    /// Whether two letters are the same sending of the same letter: the same letter ID, category, custom data, and sent on
    /// the same day of the same season (a letter is made once per sending, with the sender's date, A-18a).
    /// </summary>
    public static bool SameSending(MailManager.MailParams a, MailManager.MailParams b) =>
        string.Equals(a.m_MailID ?? "", b.m_MailID ?? "", StringComparison.Ordinal) &&
        string.Equals(a.m_MailCategoryID ?? "", b.m_MailCategoryID ?? "", StringComparison.Ordinal) &&
        string.Equals(a.m_MailSentDate ?? "", b.m_MailSentDate ?? "", StringComparison.Ordinal) &&
        string.Equals(a.m_MailSentSeason ?? "", b.m_MailSentSeason ?? "", StringComparison.Ordinal) &&
        string.Equals(a.m_CustomData ?? "", b.m_CustomData ?? "", StringComparison.Ordinal);

    /// <summary>Whether this mail holds that sending of a letter, in any box.</summary>
    public bool Holds(MailManager.MailParams sending) => Letters.Any(l => SameSending(l.Params, sending));

    public static PlayerMail Read(BinaryReader reader)
    {
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"mail format {format}, this version reads {Format}");
        }

        PlayerMail mail = new PlayerMail { LastDeliveryDate = reader.ReadString() };
        int count = reader.ReadInt32();
        if (count < 0 || count > 100000)
        {
            throw new InvalidDataException($"{count} letters");
        }

        for (int i = 0; i < count; i++)
        {
            mail.Letters.Add(ReadLetter(reader));
        }

        return mail;
    }

    /// <summary>A short hash of the whole mail, to compare a player's own with the host's record of it.</summary>
    public string Fingerprint()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            Write(writer);
        }

        ulong hash = 14695981039346656037;
        foreach (byte b in stream.ToArray())
        {
            hash = (hash ^ b) * 1099511628211;
        }

        return (hash & 0xffffffffffff).ToString("x12");
    }

    /// <summary>For the control tools: counts, and every letter not archived.</summary>
    public object Describe()
    {
        return new
        {
            fingerprint = Fingerprint(),
            queued = Count(Box.Queued),
            active = Count(Box.Active),
            unread = Unread,
            awaitingClaim = AwaitingClaimCount,
            archived = Count(Box.Archived),
            lastDeliveryDate = LastDeliveryDate,
            letters = Letters.Where(l => l.In != Box.Archived).Select(l => new
            {
                id = l.Id,
                box = l.In.ToString(),
                state = l.State.ToString(),
                reward = l.Reward?.rewardKey,
                items = l.Reward?.variations?.Sum(v => v?.count ?? 0) ?? 0,
            }).ToList(),
        };
    }

    public override string ToString() =>
        $"{Count(Box.Active)} letter(s) in the mailbox ({Unread} unread, {AwaitingClaimCount} with an attachment), {Count(Box.Queued)} queued, {Count(Box.Archived)} archived";
}
