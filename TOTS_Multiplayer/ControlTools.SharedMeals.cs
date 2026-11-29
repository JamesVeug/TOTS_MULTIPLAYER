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
