using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RealtimeService;
using TotS;
using TotS.Mail;
using TotS.SharedMeals;
using UnityEngine;
using WW;

namespace Multiplayer;

/// <summary>
/// Inviting other players to a shared meal (backlog A-20, <c>docs/systems/16-world-actions.md</c>, Shared meals, Inviting
/// players). The household still has one queued meal (A-08); its planner chooses players as well as villagers at the letter
/// desk (<see cref="MealGuestsPage"/>, on the planner's confirmation page), and the players invited ride in the invitation
/// (<see cref="MealAction.Invited"/>), so every game knows them, and the host keeps them in its save (the mod's block, version 9).
/// <list type="bullet">
/// <item><b>The invitation</b> is a player letter (A-19's) from the planner to each invited player, written by the host (or by a
/// game outside a room) as it plans the meal: queued, so it arrives the next morning, the meal's day, as the villagers' letters
/// do; an away player finds it at their next join. Its variable <see cref="MealVariable"/> names the meal.</item>
/// <item><b>The answer:</b> while the letter is open on the letter screen, a panel of this mod's asks "Will you come?"
/// (<see cref="MealAnswerPage"/>); the answer is told to the host (<see cref="MealAction.Op.Answer"/>), kept with the invitation
/// and shown to the planner with a toast.</item>
/// <item><b>On the day</b> an invited player's game shows a reminder (a toast) as the meal's day begins there.</item>
/// <item><b>At the table</b> the invited players inside the venue's circle are seated first (the free chairs after the guests'),
/// then any other player there, as A-08 seats them; those beside the table each get a spot of their own.</item>
/// </list>
/// </summary>
public static class MealInvites
{
    public enum Reply : byte
    {
        None = 0,
        Coming = 1,
        NotComing = 2,
    }

    /// <summary>The invitation letter's variable that names its meal (the meal's UUID).</summary>
    public const string MealVariable = "mp_meal";

    // The invitations of the meal with this UUID
    private static string s_Uuid = "";
    private static string s_Planner = "";
    private static string s_PlannerName = "";
    private static readonly List<MealAction.Invitee> s_Invited = new List<MealAction.Invitee>();

    // The planner's choice at the letter desk (user IDs); null: not chosen yet (the players here now)
    private static HashSet<string> s_Chosen;

    // Meals this game reminded its player of
    private static readonly HashSet<string> s_Reminded = new HashSet<string>(StringComparer.Ordinal);

    private static readonly List<string> s_Log = new List<string>();

    // ---- counts for the status
    public static int LettersWritten { get; private set; }
    public static int AnswersGiven { get; private set; }
    public static int AnswersTaken { get; private set; }
    public static int Reminders { get; private set; }
    public static int PlannerToasts { get; private set; }

    /// <summary>The players chosen at the desk while the desk's own confirmation runs (its queue reads them), else null.</summary>
    public static List<MealAction.Invitee> Planning { get; private set; }

    public static string Uuid => s_Uuid;
    public static string Planner => s_Planner;
    public static IReadOnlyList<MealAction.Invitee> Invited => s_Invited;
    public static IReadOnlyList<string> Log => s_Log;

    public static string Words(Reply reply) => reply switch
    {
        Reply.Coming => "will come",
        Reply.NotComing => "cannot come",
        _ => "has not answered",
    };

    private static string Short(string uuid) => uuid != null && uuid.Length > 8 ? uuid.Substring(0, 8) : uuid ?? "";

    private static string QueuedUuid => SharedMealSync.UuidOf(SharedMealSync.Manager);

    // ------------------------------------------------------------------ the planner's choice

    /// <summary>The players the planner can invite: every other player of the world (A-19's recipients).</summary>
    public static List<(string userId, string name)> Candidates() => PlayerLetters.Recipients();

    /// <summary>Whether the desk offers inviting players: in a room, or in a world with other players' records, with someone to invite.</summary>
    public static bool Offered => MailboxPeopleTab.Enabled && Candidates().Count > 0;

    /// <summary>The players chosen now: by default every player here now.</summary>
    public static List<(string userId, string name)> Chosen()
    {
        List<(string userId, string name)> candidates = Candidates();
        return s_Chosen == null
            ? candidates.Where(c => PlayerLetters.IsHere(c.userId)).ToList()
            : candidates.Where(c => s_Chosen.Contains(c.userId)).ToList();
    }

    public static bool IsChosen(string userId) => Chosen().Any(c => string.Equals(c.userId, userId, StringComparison.OrdinalIgnoreCase));

    public static void Toggle(string userId)
    {
        s_Chosen ??= new HashSet<string>(Chosen().Select(c => c.userId), StringComparer.OrdinalIgnoreCase);
        if (!s_Chosen.Remove(userId))
        {
            s_Chosen.Add(userId);
        }
    }

    public static void Choose(IEnumerable<string> userIds) => s_Chosen = new HashSet<string>(userIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

    /// <summary>The desk button's words.</summary>
    public static string Label()
    {
        List<(string userId, string name)> chosen = Chosen();
        return chosen.Count switch
        {
            0 => "Invite players too",
            1 or 2 => "Players invited: " + string.Join(", ", chosen.Select(c => c.name)),
            _ => $"{chosen.Count} players invited",
        };
    }

    /// <summary>Prefix of the desk's <c>ConfirmSharedMeal</c>: the queue it runs takes the players chosen.</summary>
    public static void BeginDeskConfirm()
    {
        Planning = Offered
            ? Chosen().Select(c => new MealAction.Invitee { UserId = c.userId, Name = PlayerLetters.NameOf(c.userId) }).ToList() // the name as typed, not the page's
            : new List<MealAction.Invitee>();
    }

    public static void EndDeskConfirm() => Planning = null;

    /// <summary>A meal this game plans now (the desk's): the planner and the players chosen go into its invitation.</summary>
    public static void Fill(MealAction invite)
    {
        invite.PlannerId = PlayerLetters.LocalUserId() ?? "";
        invite.Invited.Clear();
        if (Planning != null)
        {
            invite.Invited.AddRange(Planning.Where(p => !string.Equals(p.UserId, invite.PlannerId, StringComparison.OrdinalIgnoreCase)));
        }
    }

    // ------------------------------------------------------------------ the meal's invitations, on every game

    /// <summary>A meal was queued (an invitation applied here): its players invited replace any older meal's.</summary>
    public static void Set(MealAction invite)
    {
        if (invite == null || string.IsNullOrEmpty(invite.Uuid))
        {
            return;
        }

        if (invite.Uuid == s_Uuid && invite.Invited.Count == 0 && s_Invited.Count > 0)
        {
            return; // the same meal told again without its players (a repeat): keep what is known
        }

        s_Uuid = invite.Uuid;
        s_Planner = invite.PlannerId ?? "";
        s_PlannerName = string.IsNullOrEmpty(s_Planner) ? invite.RunnerName ?? "" : PlayerLetters.NameOf(s_Planner);
        s_Invited.Clear();
        s_Invited.AddRange(invite.Invited.Select(i => new MealAction.Invitee { UserId = i.UserId, Name = i.Name, Answer = i.Answer }));
        if (s_Invited.Count > 0)
        {
            Note($"Meal {Short(s_Uuid)}: {s_PlannerName} invited {string.Join(", ", s_Invited.Select(i => i.Name))}.");
        }
    }

    /// <summary>The invitation of the queued meal for a player, or null.</summary>
    public static MealAction.Invitee InvitationOf(string userId)
    {
        string queued = QueuedUuid;
        return string.IsNullOrEmpty(userId) || string.IsNullOrEmpty(queued) || queued != s_Uuid
            ? null
            : s_Invited.FirstOrDefault(i => string.Equals(i.UserId, userId, StringComparison.OrdinalIgnoreCase));
    }

    public static bool IsInvited(string userId) => InvitationOf(userId) != null;

    /// <summary>A player's place in the queue for the table's chairs: the invited first, in the order they were invited.</summary>
    public static int SeatOrder(string userId)
    {
        string queued = QueuedUuid;
        if (string.IsNullOrEmpty(queued) || queued != s_Uuid)
        {
            return int.MaxValue;
        }

        int index = s_Invited.FindIndex(i => string.Equals(i.UserId, userId, StringComparison.OrdinalIgnoreCase));
        return index < 0 ? int.MaxValue : index;
    }

    /// <summary>A new world: its invitations come from its save or the join snapshot.</summary>
    public static void ResetWorld()
    {
        s_Uuid = "";
        s_Planner = "";
        s_PlannerName = "";
        s_Invited.Clear();
        s_Reminded.Clear();
        MealAnswerPage.CloseOpen("a new world");
    }

    // ------------------------------------------------------------------ the letters (the host, or a game outside a room)

    /// <summary>
    /// The host (or a game outside a room) planned a meal with players invited: each gets a letter from the planner, queued in
    /// their mailbox (their next morning), in their record if they are away, and told to their game if they are here.
    /// </summary>
    public static void SendLetters(MealAction invite)
    {
        if (invite == null || invite.Invited.Count == 0)
        {
            return;
        }

        string planner = string.IsNullOrEmpty(invite.PlannerId) ? PlayerLetters.LocalUserId() : invite.PlannerId;
        string plannerName = PlayerLetters.NameOf(planner);
        if (NetworkPlayerSaveDataManager.IsLocalUser(planner))
        {
            plannerName = PlayerLetters.LocalName();
        }

        foreach (MealAction.Invitee invitee in invite.Invited)
        {
            if (string.IsNullOrEmpty(invitee.UserId) || string.Equals(invitee.UserId, planner, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            try
            {
                PlayerMail.Letter letter = PlayerLetters.Make(planner, plannerName, invitee.UserId, Text(invite, invitee, plannerName), null,
                    "An invitation from " + PlayerLetters.Shown(plannerName), invite.Uuid);
                int number = PlayerLetters.Deliver(letter, planner, invitee.UserId, out string where);
                if (WorldActionService.InSharedWorld && WorldActionService.PlayerByUserId(invitee.UserId) != null && !NetworkPlayerSaveDataManager.IsLocalUser(invitee.UserId))
                {
                    WorldActionService.Announce(WorldActionKind.PlayerLetter, "", PlayerLetters.AreaName, (ulong)number,
                        new PlayerLetters.Message { Number = number, From = planner, To = invitee.UserId, Letter = letter }.Serialize());
                    where += " Told the room.";
                }

                LettersWritten++;
                Note($"The invitation #{number} to {invitee.Name} (meal {Short(invite.Uuid)}): {where}");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[MealInvites] Could not write the invitation to {invitee.Name}: {e}");
            }
        }
    }

    /// <summary>The invitation's words.</summary>
    private static string Text(MealAction invite, MealAction.Invitee invitee, string plannerName)
    {
        string venue = SharedMealSync.VenueName(invite.Venue);
        string date = DateText(invite.Date);
        List<string> guests = invite.Guests.Select(ShownName).Where(n => !string.IsNullOrEmpty(n)).ToList();
        List<string> players = invite.Invited.Where(i => !string.Equals(i.UserId, invitee.UserId, StringComparison.OrdinalIgnoreCase)).Select(i => i.Name).ToList();
        string others = Join(guests.Concat(players).ToList());
        string home = invite.Home != null ? $" ({HomeFor(invite.Home, invitee.UserId)})" : "";
        return $"Dear {invitee.Name},\n\nPlease come to a shared meal at {venue}{home} on {date}." +
               (others.Length > 0 ? $" {others} will be there too." : "") +
               "\n\nBe by the table when the meal begins, and there will be a place kept for you.";
    }

    /// <summary>A villager's name as the game shows it (localised), else its editor name.</summary>
    private static string ShownName(string id)
    {
        try
        {
            string name = SharedMealSync.GuestConfig(id)?.DisplayNameLocalized;
            if (!string.IsNullOrEmpty(name))
            {
                return name;
            }
        }
        catch (Exception)
        {
            // not localised here: the editor name will do
        }

        return SharedMealSync.GuestName(id);
    }

    /// <summary>A meal's home as its letter names it for the one reading it: "your home", or "Name's home".</summary>
    private static string HomeFor(string home, string reader)
    {
        // "" is the base home: the game writing the letter (the host, or a game outside a room) owns it
        string owner = string.IsNullOrEmpty(home) ? PlayerLetters.LocalUserId() : home;
        if (string.Equals(owner, reader, StringComparison.OrdinalIgnoreCase))
        {
            return "your home";
        }

        string name = NetworkPlayerSaveDataManager.IsLocalUser(owner) ? PlayerLetters.LocalName() : PlayerLetters.NameOf(owner);
        return $"{name}'s home";
    }

    private static string Join(List<string> names) => names.Count switch
    {
        0 => "",
        1 => names[0],
        _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1],
    };

    /// <summary>A date as the game writes it, without the year or the day's leading zero: "5th Summer".</summary>
    public static string DateText(TotS.DateTime.ShireDate date)
    {
        string text = date.ToStringLong();
        int space = text.LastIndexOf(' ');
        text = space > 0 ? text.Substring(0, space) : text;
        return text.Length > 1 && text[0] == '0' ? text.Substring(1) : text;
    }

    /// <summary>Whether a letter is a meal's invitation, and which meal.</summary>
    public static string MealOf(MailManager.MailParams param) =>
        PlayerLetters.IsPlayerLetter(param) && param.m_ReplacementVariables != null &&
        param.m_ReplacementVariables.TryGetValue(MealVariable, out ArticyExtensions.VariableValue meal)
            ? meal.Unresolved
            : null;

    // ------------------------------------------------------------------ the answer

    /// <summary>This game's player answers the invitation of the queued meal. Returns why not, or null.</summary>
    public static string Answer(Reply reply, string source)
    {
        string local = PlayerLetters.LocalUserId();
        MealAction.Invitee invitation = InvitationOf(local);
        if (invitation == null)
        {
            return "You are not invited to the meal planned now.";
        }

        MealAction answer = new MealAction
        {
            Kind = MealAction.Op.Answer,
            Uuid = s_Uuid,
            Venue = SharedMealSync.Manager?.QueuedSharedMealLocationConfig?.LocationNameKey ?? "",
            PlannerId = s_Planner,
            Runner = WorldActionService.LocalActorNumber,
            RunnerName = PlayerLetters.LocalName(),
        };

        answer.Invited.Add(new MealAction.Invitee { UserId = local, Name = PlayerLetters.LocalName(), Answer = reply });
        AnswersGiven++;
        Note($"This player {Words(reply)} ({source}).");
        ApplyAnswer(answer);
        if (WorldActionService.InSharedWorld)
        {
            SharedMealHandler.Tell(answer); // the host announces it, a client tells the host
        }

        return null;
    }

    /// <summary>An answer, on every game: kept with the invitation; the planner's game shows it.</summary>
    public static void ApplyAnswer(MealAction answer)
    {
        if (answer == null || answer.Uuid != s_Uuid)
        {
            return;
        }

        foreach (MealAction.Invitee given in answer.Invited)
        {
            MealAction.Invitee invitation = s_Invited.FirstOrDefault(i => string.Equals(i.UserId, given.UserId, StringComparison.OrdinalIgnoreCase));
            if (invitation == null || invitation.Answer == given.Answer)
            {
                continue;
            }

            invitation.Answer = given.Answer;
            AnswersTaken++;
            Note($"{invitation.Name} {Words(given.Answer)} (meal {Short(s_Uuid)}).");
            string local = PlayerLetters.LocalUserId();
            if (!string.IsNullOrEmpty(s_Planner) && string.Equals(local, s_Planner, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(local, given.UserId, StringComparison.OrdinalIgnoreCase))
            {
                string venue = SharedMealSync.VenueName(answer.Venue.Length > 0 ? answer.Venue : SharedMealSync.Manager?.QueuedSharedMealLocationConfig?.LocationNameKey);
                if (NightToast.Show("Shared meal", given.Answer == Reply.Coming
                        ? $"{invitation.Name} will come to your shared meal at {venue}."
                        : $"{invitation.Name} cannot come to your shared meal at {venue}."))
                {
                    PlannerToasts++;
                }
            }
        }
    }

    // ------------------------------------------------------------------ the day

    private static float s_NextDayCheck;

    /// <summary>
    /// Every frame (from <see cref="SharedMealSync.Tick"/>): on the meal's day an invited player not reminded yet (one who
    /// joined that day, or whose game read the invitations after the day began) is reminded once free in the world.
    /// </summary>
    public static void Tick()
    {
        float now = Time.realtimeSinceStartup;
        if (now < s_NextDayCheck || s_Invited.Count == 0)
        {
            return;
        }

        s_NextDayCheck = now + 2f;
        SharedMealManager manager = SharedMealSync.Manager;
        if (manager == null || !manager.SharedMealQueued || manager.Controller != null || !SharedMealSync.IsToday(manager.QueuedSharedMealDate) ||
            !SessionNotice.PlayerIsFree())
        {
            return;
        }

        OnMealDay(manager);
    }

    /// <summary>Postfix of the game's start of the meal's day here: an invited player is reminded.</summary>
    public static void OnMealDay(SharedMealManager manager)
    {
        string uuid = SharedMealSync.UuidOf(manager);
        string local = PlayerLetters.LocalUserId();
        if (string.IsNullOrEmpty(uuid) || s_Reminded.Contains(uuid) || !IsInvited(local) ||
            string.Equals(local, s_Planner, StringComparison.OrdinalIgnoreCase) || manager.QueuedSharedMealLocationConfig == null)
        {
            return;
        }

        s_Reminded.Add(uuid);
        string venue = SharedMealSync.VenueName(manager.QueuedSharedMealLocationConfig.LocationNameKey);
        string who = string.IsNullOrEmpty(s_PlannerName) ? "A neighbour" : s_PlannerName;
        if (NightToast.Show(venue, $"{who} invited you to a shared meal here today. Be by the table when it begins."))
        {
            Reminders++;
            Note($"Reminded this player of the meal at {venue} today.");
        }
    }

    // ------------------------------------------------------------------ the save (the mod's block, version 9)

    public static void Write(BinaryWriter writer)
    {
        string queued = QueuedUuid;
        bool has = !string.IsNullOrEmpty(queued) && queued == s_Uuid && s_Invited.Count > 0;
        writer.Write(has);
        if (!has)
        {
            return;
        }

        writer.Write(s_Uuid);
        writer.Write(s_Planner ?? "");
        writer.Write(s_PlannerName ?? "");
        writer.Write(s_Invited.Count);
        foreach (MealAction.Invitee invitee in s_Invited)
        {
            writer.Write(invitee.UserId ?? "");
            writer.Write(invitee.Name ?? "");
            writer.Write((byte)invitee.Answer);
        }
    }

    public static void Read(BinaryReader reader)
    {
        if (!reader.ReadBoolean())
        {
            return;
        }

        s_Uuid = reader.ReadString();
        s_Planner = reader.ReadString();
        s_PlannerName = reader.ReadString();
        s_Invited.Clear();
        int count = reader.ReadInt32();
        for (int i = 0; i < count; i++)
        {
            s_Invited.Add(new MealAction.Invitee { UserId = reader.ReadString(), Name = reader.ReadString(), Answer = (Reply)reader.ReadByte() });
        }

        Note($"Read meal {Short(s_Uuid)}'s invitations: {string.Join(", ", s_Invited.Select(i => $"{i.Name} {Words(i.Answer)}"))}.");
    }

    // ------------------------------------------------------------------ logs and the control tools

    public static void Note(string line)
    {
        s_Log.Add($"{DateTime.Now:HH:mm:ss.fff} {line}");
        if (s_Log.Count > 30)
        {
            s_Log.RemoveAt(0);
        }

        Debug.Log("[MealInvites] " + line);
    }

    public static object Report()
    {
        string local = PlayerLetters.LocalUserId();
        return new
        {
            meal = s_Uuid.Length > 0 ? s_Uuid : null,
            ofQueuedMeal = s_Uuid.Length > 0 && s_Uuid == QueuedUuid,
            planner = s_PlannerName,
            plannerId = s_Planner,
            invited = s_Invited.Select(i => new { i.UserId, i.Name, answer = i.Answer.ToString(), seatOrder = SeatOrder(i.UserId) }).ToList(),
            thisPlayerInvited = IsInvited(local),
            offered = Offered,
            chosen = Chosen().Select(c => c.name).ToList(),
            label = Label(),
            planning = Planning?.Select(p => p.Name).ToList(),
            page = MealGuestsPage.Report(),
            answerPage = MealAnswerPage.Report(),
            counts = new { lettersWritten = LettersWritten, answersGiven = AnswersGiven, answersTaken = AnswersTaken, reminders = Reminders, plannerToasts = PlannerToasts },
            reminded = s_Reminded.ToList(),
            log = s_Log.ToList(),
        };
    }
}
