using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Items;
using TotS.SharedMeals;
using TotS.Streaming;
using UnityEngine;

namespace Multiplayer;

/// <summary>Shared meals (A-08): <c>shared_meal</c> (this game's view of the household's meal) and the status's <c>worldActions.sharedMeal</c>.</summary>
internal static partial class ControlTools
{
    private static void RegisterSharedMeals(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "shared_meal",
            "The household's shared meal on this game (A-08): the queued meal (venue, date, guests, its UUID, whether the RSVP letters " +
            "went), the venue's bell here, who runs the meal (the host's decision; their game drives the guests), this game's own meal " +
            "(phase, its table's dishes with IDs and places, the friendship it gave), the copies of the runner's dishes this game shows, " +
            "whether this player sits at another player's table, every villager's cravings with a fingerprint to compare games, the " +
            "round's counts and log. cravings: true lists each villager's cravings.",
            (Func<string, string>)SharedMealTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"cravings\": {\"type\": \"boolean\", \"description\": \"List every villager's cravings (the fingerprint is always there).\"}}}",
            readOnly: true);

        Add(addTool, "test_meal_invite",
            "TEST AID (A-20): inviting players to the shared meal. action 'choose': the players the letter desk's planner invites " +
            "(players: names or user IDs; an empty list invites no one). 'plan': plan a meal for tomorrow as the desk's Send does, " +
            "with the players chosen (venue: a venue key or name, default the first unlocked; guests: villager IDs, default the first " +
            "the venue seats who will come). 'confirm': the open planner (the letter desk's Plan a Shared Meal) goes to its confirmation page " +
            "with the venue and guests (as plan picks them), as picking them on its pages does. 'open': the players page over the open confirmation page; 'row': press its row (row); " +
            "'done': close it. 'answer': answer the invitation of the meal planned now (coming: true or false), as the letter " +
            "screen's panel does; 'press': press the open panel's button (coming). Answers the invitations report.",
            (Func<string, string>)TestMealInviteTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"action\": {\"type\": \"string\", \"enum\": [\"choose\", \"plan\", \"confirm\", \"open\", \"row\", \"done\", \"answer\", \"press\"]}, " +
            "\"players\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}}, \"venue\": {\"type\": \"string\"}, " +
            "\"guests\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}}, \"row\": {\"type\": \"integer\"}, \"coming\": {\"type\": \"boolean\"}}, " +
            "\"required\": [\"action\"]}");
    }

    private static string TestMealInviteTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string action = Str(args, "action") ?? throw new ArgumentException("action is required");
        object result;
        switch (action)
        {
            case "choose":
            {
                List<(string userId, string name)> candidates = MealInvites.Candidates();
                List<string> chosen = new List<string>();
                foreach (JToken token in args["players"] as JArray ?? new JArray())
                {
                    string want = token.Value<string>() ?? "";
                    (string userId, string name) match = candidates.FirstOrDefault(c => string.Equals(c.userId, want, StringComparison.OrdinalIgnoreCase) ||
                                                                                       (c.name ?? "").IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (match.userId == null)
                    {
                        throw new ArgumentException($"no player '{want}' to invite");
                    }

                    chosen.Add(match.userId);
                }

                MealInvites.Choose(chosen);
                result = new { chosen = MealInvites.Chosen().Select(c => c.name).ToList() };
                break;
            }

            case "plan":
            case "confirm":
            {
                SharedMealManager manager = SharedMealSync.Manager ?? throw new InvalidOperationException("no world loaded");
                List<SharedMealLocationConfig> venues = manager.GetAvailableSharedMealConfigs() ?? new List<SharedMealLocationConfig>();
                string want = Str(args, "venue");
                SharedMealLocationConfig venue = want == null
                    ? venues.FirstOrDefault()
                    : venues.FirstOrDefault(v => v != null && (v.LocationNameKey == want || SharedMealSync.VenueName(v.LocationNameKey).IndexOf(want, StringComparison.OrdinalIgnoreCase) >= 0));
                if (venue == null)
                {
                    throw new ArgumentException("no unlocked venue " + (want ?? ""));
                }

                List<NPCConfig> guests = new List<NPCConfig>();
                foreach (JToken token in args["guests"] as JArray ?? new JArray())
                {
                    guests.Add(SharedMealSync.GuestConfig(token.Value<string>()) ?? throw new ArgumentException("no villager " + token));
                }

                if (guests.Count == 0)
                {
                    guests = Singleton<NPCManager>.Instance.GetIDsOfAllNPCs().Where(n => n != null && !n.IsUnavailable && n.HasMetPlayer &&
                                                                                      Singleton<NPCManager>.Instance.HasCraving(n) &&
                                                                                      Singleton<NPCManager>.Instance.MoodResponse(n).WillAttendSharedMeals)
                        .Take(venue.LocationCapacity).ToList();
                }

                if (action == "confirm")
                {
                    TotS.Mail.LetterDeskSharedMealInviteUI planner = UnityEngine.Object.FindObjectsOfType<TotS.Mail.LetterDeskSharedMealInviteUI>().FirstOrDefault(c => c != null && c.isActiveAndEnabled)
                                                                     ?? throw new InvalidOperationException("the letter desk's planner is not open");
                    planner.StartSelectingAttendees(venue);
                    planner.StartConfirmation(guests);
                    result = new { venue = SharedMealSync.VenueName(venue.LocationNameKey), guests = guests.Select(g => g.ID).ToList(), confirmation = true };
                    break;
                }

                MealInvites.BeginDeskConfirm();
                try
                {
                    manager.QueueSharedMealForTomorrow(guests.ToArray(), venue);
                }
                finally
                {
                    MealInvites.EndDeskConfirm();
                }

                result = new { venue = SharedMealSync.VenueName(venue.LocationNameKey), guests = guests.Select(g => g.ID).ToList(), queued = manager.SharedMealQueued };
                break;
            }

            case "open":
            {
                TotS.Mail.LetterDeskConfirmSharedMealUI confirm = UnityEngine.Object.FindObjectsOfType<TotS.Mail.LetterDeskConfirmSharedMealUI>().FirstOrDefault(c => c != null && c.isActiveAndEnabled)
                                                                  ?? throw new InvalidOperationException("the planner's confirmation page is not open");
                UnityEngine.UI.Button button = MealGuestsPage.ButtonOf(confirm);
                result = new { button = button != null, buttonShown = button != null && button.gameObject.activeInHierarchy, opened = MealGuestsPage.Open(confirm) != null };
                break;
            }

            case "row":
                MealGuestsPage.PressRow(Int(args, "row") ?? throw new ArgumentException("row is required"));
                result = new { pressed = "row" };
                break;

            case "done":
                result = new { closed = MealGuestsPage.OnBack() };
                break;

            case "answer":
                result = new { why = MealInvites.Answer(Bool(args, "coming") ? MealInvites.Reply.Coming : MealInvites.Reply.NotComing, "test_meal_invite") };
                break;

            case "press":
                MealAnswerPage.Press(Bool(args, "coming"));
                result = new { pressed = Bool(args, "coming") ? "I'll come" : "I can't come" };
                break;

            default:
                throw new ArgumentException($"no action '{action}'");
        }

        return Json(new { result, invites = MealInvites.Report() });
    }

    private static string SharedMealTool(string argsJson)
    {
        JObject args = Args(argsJson);
        SharedMealManager manager = SharedMealSync.Manager ?? throw new InvalidOperationException("no world loaded (no SharedMealManager)");
        float now = Time.realtimeSinceStartup;
        SharedMealLocationConfig queued = manager.QueuedSharedMealLocationConfig;
        SharedMealLocation venue = queued != null ? SharedMealSync.LocationOf(queued.LocationNameKey) : null;
        SharedMealController controller = manager.Controller;
        SharedMealSync.Running running = SharedMealSync.Current;
        string fingerprint = SharedMealSync.CravingsFingerprint(out List<object> cravings);
        return Json(new
        {
            shared = SharedMealSync.Shared,
            host = WorldActionService.LocalIsHost,
            queued = manager.SharedMealQueued
                ? new
                {
                    venue = SharedMealSync.VenueName(queued?.LocationNameKey),
                    venueKey = queued?.LocationNameKey,
                    date = manager.QueuedSharedMealDate.ToString(),
                    today = SharedMealSync.IsToday(manager.QueuedSharedMealDate),
                    guests = (manager.QueuedSharedMealAttendees ?? Array.Empty<NPCConfig>()).Where(a => a != null).Select(a => new { id = a.ID, name = SharedMealSync.GuestName(a.ID) }).ToList(),
                    uuid = SharedMealSync.UuidOf(manager),
                    rsvpLettersSent = manager.m_RSVPMailSentThisMeal,
                }
                : null,
            // The venue's scene object here: loaded, its bell ringing (active), its chairs (the guests' first, the runner's last)
            venue = venue != null
                ? new
                {
                    loaded = true,
                    bellActive = venue.m_LocationActive,
                    activated = venue.m_SharedMealActivated,
                    position = Vec(venue.transform.position),
                    circleRadius = R(venue.ExitRadius),
                    chairs = venue.ChairNPCPairs?.Length ?? 0,
                    capacity = queued.LocationCapacity,
                }
                : null,
            runner = running != null
                ? new
                {
                    name = running.Name,
                    actor = running.Actor,
                    here = running.Actor == WorldActionService.LocalActorNumber,
                    uuid = running.Uuid,
                    venue = SharedMealSync.VenueName(running.Venue),
                    guests = running.Guests.Select(SharedMealSync.GuestName).ToList(),
                    dishes = running.Dishes,
                    eating = running.Eating,
                    seated = running.Seated.Select(s => new { s.Name, s.Actor, s.Chair }).ToList(),
                    seconds = R(now - running.Since),
                }
                : null,
            // This game's own meal (the game's SharedMealController), when its player runs one
            mealHere = controller != null
                ? new
                {
                    phase = MealPhase(),
                    participants = controller.Participants?.Select(p => new
                    {
                        guest = SharedMealSync.GuestName(p.ID),
                        id = p.ID,
                        ate = p.EatenMealItem != null ? ShopSync.NameOf(p.EatenMealItem) : null,
                        satisfaction = p.EntireMealOpinion != null ? p.EntireMealOpinion.Satisfaction.ToString() : null,
                        xp = p.EntireMealOpinion != null ? (int?)p.EntireMealOpinion.TotalXPEarned : null,
                    }).ToList(),
                    table = controller.m_MealsOnTable?.Where(p => p.Key != null && p.Value != null).Select(p => new
                    {
                        id = (ulong)p.Value.ID,
                        dish = ShopSync.NameOf(p.Value),
                        position = Vec(p.Key.transform.position),
                        from = SharedMealSync.Origins.TryGetValue(p.Value.ID, out string from) ? from : null,
                    }).ToList(),
                    enoughOnTable = controller.EnoughMealsOnTable(),
                }
                : null,
            xpGiven = SharedMealSync.XpGiven.Select(x => new { guest = SharedMealSync.GuestName(x.Key), id = x.Key, xp = x.Value }).ToList(),
            // Copies of the runner's dishes shown here (pictures: no collider, no scene, never saved)
            copies = SharedMealSync.Copies.Select(c => new
            {
                dishId = c.Key,
                copyId = c.Value != null ? (ulong?)(ulong)c.Value.ID : null,
                dish = c.Value != null ? ShopSync.NameOf(c.Value) : null,
                position = c.Value?.ContextGameObject != null ? Vec(c.Value.ContextGameObject.transform.position) : null,
                inScene = c.Value?.ContextGameObject != null && c.Value.ContextGameObject.GetComponent<DynamicStreamedItem>()?.StreamingScene != null,
            }).ToList(),
            seatedAt = string.IsNullOrEmpty(SharedMealSync.SeatedAt) ? null : new { uuid = SharedMealSync.SeatedAt, chair = SharedMealSync.SeatedChair },
            cravingsFingerprint = fingerprint,
            cravings = Bool(args, "cravings") ? cravings : null,
            round = SharedMealRoundReport(),
            // A-18e: the home a meal at the home takes place in, the venues seen at the home, the guests hidden here
            mealHome = SharedMealHome.Report(),
            invites = MealInvites.Report(),
            log = SharedMealSync.Log.ToList(),
        });
    }

    private static string MealPhase()
    {
        if (!Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates states) || states?.SharedMealState == null)
        {
            return null;
        }

        SharedMealGameState state = states.SharedMealState;
        if (!state.Enabled && !state.IsAwake)
        {
            return "guests coming";
        }

        string active = state.m_ActiveSubState?.DebugName ?? "";
        return active.Contains("Cutscene") ? "cutscene" : active.Contains("Results") ? "results" : active.Contains("Decoration") ? "settingTable" : active;
    }

    /// <summary>Shared meals (A-08), for multiplayer_status worldActions.</summary>
    private static object SharedMealRoundReport() => new
    {
        runner = SharedMealSync.Current?.Name,
        requested = SharedMealHandler.Requested,
        told = SharedMealHandler.Told,
        granted = SharedMealHandler.GrantedHere,
        grantedLate = SharedMealHandler.GrantedLate,
        refused = SharedMealHandler.RefusedHere,
        refusedOwn = SharedMealHandler.RefusedOwn,
        announcedAsHost = SharedMealHandler.AnnouncedHere,
        decidedForOthers = SharedMealHandler.DecidedForOthers,
        appliedFromOthers = SharedMealHandler.AppliedFromOthers,
        tablesSent = SharedMealSync.TablesSent,
        tablesShown = SharedMealSync.TablesShown,
        copiesMade = SharedMealSync.CopiesMade,
        copiesDestroyed = SharedMealSync.CopiesDestroyed,
        copiesKeptOutOfSaves = SharedMealSync.CopiesKeptOutOfSaves,
        householdDishesEaten = SharedMealSync.HouseholdDishesEaten,
        seatedHere = SharedMealSync.Seated,
        endedAtTable = SharedMealSync.EndedAtTable,
        cravingsTaken = SharedMealSync.CravingsTaken,
        lastAction = SharedMealHandler.LastAction,
        lastRefusal = SharedMealHandler.LastRefusal,
    };
}
