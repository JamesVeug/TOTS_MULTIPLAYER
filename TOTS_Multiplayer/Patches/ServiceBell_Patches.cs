using System.Linq;
using System.Reflection;
using HarmonyLib;
using TotS;
using TotS.BuySell;
using TotS.Character.NPCCharacter;
using TotS.Character.NPCCharacter.Scheduling;

namespace Multiplayer;

/// <summary>
/// A shop counter's service bell in a shared world (BUG-72, <see cref="NpcBells"/>): its availability reads a puppet's missing
/// scenario no more; a ring is a talk the host decides; the bell's late dialogue after a ring given up is skipped.
/// </summary>
[HarmonyPatch]
public static class ServiceBell_Patches
{
    /// <summary>The bell's prompt and press check the villager is free: a puppet has no scenario of its own here.</summary>
    [HarmonyPatch(typeof(ServiceBell), nameof(ServiceBell.IsNPCAvailableForServiceBellScenario))]
    [HarmonyPrefix]
    public static bool BeforeIsAvailable(ServiceBell __instance, ref bool __result)
    {
        return NpcBells.IsAvailable(__instance, ref __result);
    }

    /// <summary>TEST AID only (multiplayer_test_bell fault): a faulted ring's villager never becomes the shopkeeper here.</summary>
    [HarmonyPatch(typeof(BuySellController), nameof(BuySellController.RegisterShopkeep))]
    [HarmonyPrefix]
    public static bool BeforeRegisterShopkeep(NPCHub npc)
    {
        return NpcBells.AllowShopkeeper(npc);
    }

    /// <summary>Only the bell's sequence calls it: not for a villager whose ring was given up here.</summary>
    [HarmonyPatch(typeof(NPCDialogue), nameof(NPCDialogue.ForceStartRootDialogue))]
    [HarmonyPrefix]
    public static bool BeforeForceStartRootDialogue(NPCDialogue __instance)
    {
        return NpcBells.BeforeForceStartRootDialogue(__instance);
    }
}

/// <summary>The bell's Use (<c>ServiceBell</c>'s explicit <c>Interactable.IVerbQuickInteract.QuickInteractEnd</c>, Used): a talk the host decides (BUG-72).</summary>
[HarmonyPatch]
public static class ServiceBellRing_Patch
{
    public static MethodBase TargetMethod() =>
        AccessTools.GetDeclaredMethods(typeof(ServiceBell)).First(m => m.Name.EndsWith("QuickInteractEnd"));

    [HarmonyPrefix]
    public static bool Prefix(ServiceBell __instance, Interactable __0, Holdable.QuickUsingEndReason __1, Interactable.QuickInteractingArgs __2)
    {
        return __1 != Holdable.QuickUsingEndReason.Used || NpcBells.BeforeRing(__instance, __0, __2);
    }
}
