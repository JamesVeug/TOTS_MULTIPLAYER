using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TotS;
using TotS.Fishing;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Fishing in a shared world (backlog A-07, <see cref="FishingSync"/>): the fish shadows of a location are its area's
/// authority's, a shadow is one fisher's at a time. In a world that is not shared every patch lets the game run as it does.
/// </summary>
[HarmonyPatch]
public static class Fishing_Patches
{
    // ---- locations

    [HarmonyPatch(typeof(FishingLocation), "OnEnable")]
    [HarmonyPostfix]
    private static void Location_OnEnable_Postfix(FishingLocation __instance) => FishingSync.OnLocationEnabled(__instance);

    [HarmonyPatch(typeof(FishingLocation), "OnDestroy")]
    [HarmonyPostfix]
    private static void Location_OnDestroy_Postfix(FishingLocation __instance) => FishingSync.OnLocationDestroyed(__instance);

    /// <summary>Only the location's authority spawns shadows; every other game takes the authority's.</summary>
    [HarmonyPatch(typeof(FishingLocation), "SpawnNewMysteryFishable")]
    [HarmonyPrefix]
    private static bool Spawn_Prefix(FishingLocation __instance) => FishingSync.MaySpawn(__instance);

    [HarmonyPatch(typeof(FishingLocation), "SpawnNewMysteryFishable")]
    [HarmonyPostfix]
    private static void Spawn_Postfix(FishingLocation __instance) => FishingSync.OnSpawned(__instance);

    [HarmonyPatch(typeof(FishingLocation), "RetireMysteryFishable")]
    [HarmonyPrefix]
    private static void Retire_Prefix(FishingLocation __instance, MysteryFishable mysteryFishableToRetire) => FishingSync.OnRetiring(__instance, mysteryFishableToRetire);

    [HarmonyPatch(typeof(FishingLocation), "ResetDayVariables")]
    [HarmonyPostfix]
    private static void ResetDay_Postfix(FishingLocation __instance) => FishingSync.OnDayReset(__instance);

    /// <summary>
    /// The game switches a fishing location off while the local player is further than its performance distance (50 m) from it
    /// (<c>Lab42.Platforms.FishPerformanceManager</c>). In a shared world a location stays on while any hobbit in this world is
    /// that close, the remote ones included: the area's authority (the host, loading the world around every player) must run the
    /// shadows a remote player fishes for, and a game that mirrors them must show them. A remote hobbit counts from
    /// <see cref="FishingSync.RemoteMarginMetres"/> further, and a location a request switched on stays on a while (BUG-74).
    /// </summary>
    [HarmonyPatch(typeof(Lab42.Platforms.FishPerformanceManager), nameof(Lab42.Platforms.FishPerformanceManager.ManualUpdate))]
    [HarmonyPrefix]
    private static bool FishPerformance_Prefix(Lab42.Platforms.FishPerformanceManager __instance)
    {
        if (!RealtimeService.WorldActionService.InSharedWorld || !__instance.m_PerformanceEnabled || !Singleton<PlayerManager>.Instance)
        {
            return true;
        }

        Player local = Singleton<PlayerManager>.Instance.ActivePlayer;
        if (local == null)
        {
            return true;
        }

        // The first is the local hobbit; a remote one counts from further away (BUG-74: it is shown behind its owner, so the
        // owner's game must not have the location on before this one)
        List<Vector3> hobbits = FishingSync.HobbitPositions(local);
        float limit = __instance.m_PerformanceSettings.DistanceFromPlayerToDisableSq;
        float remoteLimit = Mathf.Pow(Mathf.Sqrt(limit) + FishingSync.RemoteMarginMetres, 2f);
        foreach (FishingLocation location in __instance.m_FishingLocations)
        {
            bool near = FishingSync.KeptOn(location);
            for (int i = 0; i < hobbits.Count && !near; i++)
            {
                near = (location.WorldPosition - hobbits[i]).sqrMagnitude < (i == 0 ? limit : remoteLimit);
            }

            location.SetEnabled(near);
        }

        return false;
    }

    // ---- shadows

    /// <summary>A mirrored shadow swims to the authority's points, not random ones of its own; the authority's new point is announced.</summary>
    [HarmonyPatch(typeof(MysteryFishable), "ChangeDirection")]
    [HarmonyPrefix]
    private static bool ChangeDirection_Prefix(MysteryFishable __instance) => !FishingSync.IsMirrored(__instance);

    [HarmonyPatch(typeof(MysteryFishable), "ChangeDirection")]
    [HarmonyPostfix]
    private static void ChangeDirection_Postfix(MysteryFishable __instance) => FishingSync.OnDirectionChanged(__instance);

    /// <summary>
    /// A shadow another player holds waits where it is; a mirrored one never counts its points towards retiring (the authority
    /// retires it).
    /// </summary>
    [HarmonyPatch(typeof(MysteryFishable), nameof(MysteryFishable.ScriptUpdate))]
    [HarmonyPrefix]
    private static bool ScriptUpdate_Prefix(MysteryFishable __instance)
    {
        if (!RealtimeService.WorldActionService.InSharedWorld)
        {
            return true;
        }

        if (FishingSync.HeldByOther(FishingSync.KeyOf(__instance)))
        {
            return false;
        }

        if (FishingSync.IsMirrored(__instance))
        {
            __instance.m_TargetReached = 0;
        }

        return true;
    }

    [HarmonyPatch(typeof(MysteryFishable), nameof(MysteryFishable.NoticeLure))]
    [HarmonyPostfix]
    private static void NoticeLure_Postfix(MysteryFishable __instance) => FishingSync.OnNoticed(__instance);

    [HarmonyPatch(typeof(MysteryFishable), nameof(MysteryFishable.ResetMysteryFishable))]
    [HarmonyPostfix]
    private static void Reset_Postfix(MysteryFishable __instance) => FishingSync.OnReset(__instance);

    // ---- the rod

    [HarmonyPatch(typeof(FishingController), nameof(FishingController.StartFishableApproach))]
    [HarmonyPrefix]
    private static bool StartFishableApproach_Prefix(FishingController __instance) => FishingSync.MayApproach(__instance);

    [HarmonyPatch(typeof(FishingController), nameof(FishingController.OnCaughtBookKeeping))]
    [HarmonyPostfix]
    private static void OnCaughtBookKeeping_Postfix(FishingController.CaughtFishData caughtFishData) => FishingSync.OnCaught(caughtFishData?.FishingLocation);
}

/// <summary>
/// The fisher's poses for the other players (A-07, G-07's animation block): <see cref="FishingController"/> sets triggers,
/// bools and floats and cross-fades between its "Fishing Action" states directly on the hobbit's <see cref="Animator"/> and on
/// the rod's, by name, which A-06's recording through <c>CharacterAnimator</c> never sees. A transpiler on the controller's
/// animation methods sends those calls through <see cref="FishingAnimation"/>, which makes them and records them
/// (<see cref="AnimatorParameterLog.RecordFishing"/>).
/// </summary>
[HarmonyPatch]
public static class FishingAnimation_Patches
{
    private static readonly HashSet<string> s_Methods = new HashSet<string>
    {
        "UpdateAnimation", "StartIdlePullSpectrum", "StartFixedPullSpectrum", "StartFishing", "CastingLine", "RodAnimatorCancelling", "FishOnLine",
        "EndFishing", "AdjustCastStrength", "AdjustLineTensionToFishingRod", "StartBreakLineAnim", "StartUnbalancedBreakAnim", "StartCaughtFishAnim",
        "StartStashFishAnim", "StartStashNewFishAnim", "StartReleaseNewFishAnim", "StartCancellingAnim", "StartItemCaughtAnimation",
        "StartItemStashAnimation",
    };

    private static IEnumerable<MethodBase> TargetMethods() => AccessTools.GetDeclaredMethods(typeof(FishingController)).Where(m => s_Methods.Contains(m.Name));

    private static readonly Dictionary<MethodInfo, MethodInfo> s_Replace = new Dictionary<MethodInfo, MethodInfo>
    {
        { AccessTools.Method(typeof(Animator), nameof(Animator.SetTrigger), new[] { typeof(string) }), AccessTools.Method(typeof(FishingAnimation), nameof(FishingAnimation.SetTrigger)) },
        { AccessTools.Method(typeof(Animator), nameof(Animator.SetBool), new[] { typeof(string), typeof(bool) }), AccessTools.Method(typeof(FishingAnimation), nameof(FishingAnimation.SetBool)) },
        { AccessTools.Method(typeof(Animator), nameof(Animator.SetFloat), new[] { typeof(string), typeof(float) }), AccessTools.Method(typeof(FishingAnimation), nameof(FishingAnimation.SetFloat)) },
        {
            AccessTools.Method(typeof(Animator), nameof(Animator.CrossFadeInFixedTime), new[] { typeof(string), typeof(float) }),
            AccessTools.Method(typeof(FishingAnimation), nameof(FishingAnimation.CrossFadeInFixedTime))
        },
    };

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
    {
        int replaced = 0;
        foreach (CodeInstruction instruction in instructions)
        {
            if ((instruction.opcode == OpCodes.Callvirt || instruction.opcode == OpCodes.Call) && instruction.operand is MethodInfo called &&
                s_Replace.TryGetValue(called, out MethodInfo helper))
            {
                instruction.opcode = OpCodes.Call;
                instruction.operand = helper;
                replaced++;
            }

            yield return instruction;
        }

        FishingAnimation.CallsReplaced += replaced;
    }
}

/// <summary>The animator calls of <see cref="FishingController"/>'s animation methods, made and recorded (A-07).</summary>
public static class FishingAnimation
{
    /// <summary>Animator calls the transpiler routed here (for the status: 0 means the patch found nothing to route).</summary>
    public static int CallsReplaced;

    public static int Recorded { get; private set; }

    public static void SetTrigger(Animator animator, string name)
    {
        animator.SetTrigger(name);
        Record(animator, AnimatorParameterLog.Kind.Trigger, name, 0);
    }

    public static void SetBool(Animator animator, string name, bool value)
    {
        animator.SetBool(name, value);
        Record(animator, AnimatorParameterLog.Kind.Bool, name, value ? 1 : 0);
    }

    public static void SetFloat(Animator animator, string name, float value)
    {
        animator.SetFloat(name, value);
        Record(animator, AnimatorParameterLog.Kind.Float, name, Mathf.RoundToInt(value * 1000f));
    }

    public static void CrossFadeInFixedTime(Animator animator, string stateName, float fixedTransitionDuration)
    {
        animator.CrossFadeInFixedTime(stateName, fixedTransitionDuration);
        Record(animator, AnimatorParameterLog.Kind.CrossFade, stateName, Mathf.Clamp(Mathf.RoundToInt(fixedTransitionDuration * 100f), 0, 255));
    }

    private static void Record(Animator animator, AnimatorParameterLog.Kind kind, string name, int value)
    {
        if (animator == null || !Singleton<FishingController>.TryGetInstance(out FishingController controller) || controller == null)
        {
            return;
        }

        bool rod = animator == controller.m_FishingRodController;
        if (!rod && animator != controller.m_FishingAnimator)
        {
            return;
        }

        Recorded++;
        AnimatorParameterLog.RecordFishing(kind, Animator.StringToHash(name), value, rod);
    }
}
