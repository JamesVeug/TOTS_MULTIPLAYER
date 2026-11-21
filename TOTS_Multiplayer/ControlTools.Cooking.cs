using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Cooking;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Multiplayer;

/// <summary>Cooking (A-06): the status's <c>worldActions.cooking</c>, and a test aid that uses the kitchen or confirms a meal at a set moment.</summary>
internal static partial class ControlTools
{
    private sealed class TestCook
    {
        public string Op;
        public long FiresAtMs;
        public long FiredAtMs;
        public string Outcome = "scheduled";
    }

    private static readonly List<TestCook> s_TestCooks = new List<TestCook>();

    private static void RegisterCooking(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_cook",
            "TEST AID (A-06): a cooking step at a set wall-clock moment, so two games can do it at once. op start: the kitchen's own Use " +
            "(CookingController's QuickInteractEnd, what Use on the counter runs) on the nearest loaded kitchen; this game's hobbit warps " +
            "to the counter as the game does. op confirm: the open ingredient screen's confirmation (ConfirmEndIngredientSelect) with " +
            "every slot filled. In a shared world the host decides the kitchen (one cook at a time) and the pantry's ingredients: on the " +
            "host it happens and is announced; a client asks the host and goes ahead only when granted (multiplayer_status " +
            "worldActions.cooking shows the outcome). Answers at once.",
            (Func<string, string>)TestCookTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"op\": {\"type\": \"string\", \"enum\": [\"start\", \"confirm\"], \"description\": \"start (the kitchen's Use) or confirm (the ingredient screen's confirmation).\"}, " +
            "\"at\": {\"type\": \"number\", \"description\": \"When: Unix time in milliseconds (UTC). Default: now (or after delay).\"}, " +
            "\"delay\": {\"type\": \"number\", \"description\": \"Seconds from now (when at is not given).\"}}, \"required\": [\"op\"]}");
    }

    /// <summary>Cooking (A-06), for multiplayer_status worldActions.</summary>
    private static object CookingReport()
    {
        float now = Time.realtimeSinceStartup;
        CookingManager cooking = CookingManager.Exists ? CookingManager.Instance : null;
        return new
        {
            // Who cooks at which kitchen (the host's table; every other game's follows it)
            kitchens = CookingSync.Kitchens.Select(k => new { kitchen = k.Value.KitchenName, key = k.Key, cook = k.Value.Name, actor = k.Value.Actor, seconds = R(now - k.Value.Since) }).ToList(),
            loadedKitchens = Object.FindObjectsOfType<CookingController>().Where(c => c != null && c.isActiveAndEnabled).Select(c => CookingSync.KitchenKey(c, out _)).ToList(),
            cookingHere = cooking != null && cooking.m_CookingGameState != null && cooking.m_CookingGameState.Enabled,
            recipe = cooking?.ActiveRecipe != null ? cooking.ActiveRecipe.name : null,
            commitPending = CookingHandler.CommitPending,
            seasoningPending = CookingHandler.SeasoningPending,
            // The open ingredient screen's slots: the items held out of their inventories
            slots = CookingSync.SlotItems().Select(s => new { item = CookingSync.NameOf(s.item), id = (ulong)s.item.ID, from = s.from?.ID }).ToList(),
            requested = CookingHandler.Requested,
            granted = CookingHandler.GrantedHere,
            grantedLate = CookingHandler.GrantedLate,
            refused = CookingHandler.RefusedHere,
            refusedOwn = CookingHandler.RefusedOwn,
            announcedAsHost = CookingHandler.AnnouncedHere,
            decidedForOthers = CookingHandler.DecidedForOthers,
            appliedFromOthers = CookingHandler.AppliedFromOthers,
            itemsTakenFromHousehold = CookingHandler.ItemsTaken,
            mealsStoredInHousehold = CookingHandler.MealsStored,
            slotItemsNotPutBack = CookingSync.NotPutBack,
            takenElsewhere = CookingSync.TakenElsewhereCount,
            lastAction = CookingHandler.LastAction,
            lastRefusal = CookingHandler.LastRefusal,
            tests = s_TestCooks.Select(t => new { op = t.Op, firesAtMs = t.FiresAtMs, firedAtMs = t.FiredAtMs, outcome = t.Outcome }).ToList(),
        };
    }

    private static string TestCookTool(string argsJson)
    {
        JObject args = Args(argsJson);
        string op = (Str(args, "op") ?? "").ToLowerInvariant();
        if (op != "start" && op != "confirm")
        {
            throw new ArgumentException("op is start or confirm");
        }

        if (!CookingManager.Exists)
        {
            throw new InvalidOperationException("no world loaded");
        }

        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        long firesAt = args["at"] != null ? (long)args["at"] : nowMs + (long)((args["delay"] != null ? (double)args["delay"] : 0.0) * 1000.0);
        TestCook test = new TestCook { Op = op, FiresAtMs = firesAt };
        s_TestCooks.Add(test);
        if (s_TestCooks.Count > 10)
        {
            s_TestCooks.RemoveAt(0);
        }

        RunTestCook(test).Forget();
        return Json(new { scheduled = op, firesAtMs = firesAt, inMs = firesAt - nowMs });
    }

    private static async UniTaskVoid RunTestCook(TestCook test)
    {
        await UniTask.WaitUntil(() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() >= test.FiresAtMs);
        test.FiredAtMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        try
        {
            CookingManager cooking = CookingManager.Instance;
            if (test.Op == "start")
            {
                Vector3 at = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player) ? player.transform.position : Vector3.zero;
                CookingController kitchen = Object.FindObjectsOfType<CookingController>().Where(c => c != null && c.isActiveAndEnabled)
                    .OrderBy(c => Vector3.Distance(CookingSync_Approach(c), at)).FirstOrDefault();
                if (kitchen == null)
                {
                    test.Outcome = "no kitchen loaded";
                    return;
                }

                string key = CookingSync.KitchenKey(kitchen, out string name);
                ((Interactable.IVerbQuickInteract)kitchen).QuickInteractEnd(kitchen.m_Interactable, Holdable.QuickUsingEndReason.Used, null);
                test.Outcome = cooking.m_CookingGameState.Enabled
                    ? $"cooking here at {name}"
                    : WorldActionService.HasPending(WorldActionKind.Cooking, CookingSync.TargetOf(key, CookAction.Op.Start))
                        ? $"asked the host for {name} (see worldActions.cooking)"
                        : $"refused here: {CookingHandler.LastRefusal}";
                return;
            }

            IngredientSelectUIScreen screen = CookingSync.OpenIngredientScreen;
            if (screen == null || !screen.AllIngredientsChosen())
            {
                test.Outcome = screen == null ? "the ingredient screen is not open" : "not every ingredient slot is filled";
                return;
            }

            int refusedBefore = CookingHandler.RefusedHere;
            screen.ConfirmEndIngredientSelect();
            test.Outcome = CookingHandler.CommitPending
                ? "asked the host for the pantry's ingredients (see worldActions.cooking)"
                : CookingHandler.RefusedHere > refusedBefore
                    ? $"refused here: {CookingHandler.LastRefusal}"
                    : "confirmed here";
        }
        catch (Exception e)
        {
            test.Outcome = "failed: " + e.Message;
        }
    }

    /// <summary>Where a kitchen is: its first station's position (the controller's own transform sits at the world origin).</summary>
    private static Vector3 CookingSync_Approach(CookingController controller)
    {
        Renderer renderer = controller.GetComponentsInChildren<Renderer>(true).FirstOrDefault();
        return renderer != null ? renderer.bounds.center : controller.transform.position;
    }
}
