using HarmonyLib;
using Lab42.Lab42Events;
using Lab42.Platforms;
using TotS;
using TotS.Character;
using UnityEngine;

namespace Multiplayer;

[HarmonyPatch]
public static class Player_Patches
{
    [HarmonyPatch(typeof(Player), nameof(Player.Awake))]
    [HarmonyPrefix]
    public static bool PlayerAwake_Prefix(Player __instance)
    {
        if (__instance.GetComponent<RemotePlayer>())
        {
            Debug.Log("PlayerPrefix blocked");
            return false;
        }
        
        Debug.Log("PlayerPrefix continuing");
        return true;
    }
    
    /// <summary>
    /// <c>Player.Activate</c> passes the hobbit's use-animation events (the moment a swing or a pour lands) on to the
    /// <c>InputManager</c>, which drives the local player's interaction with them. A remote hobbit plays its owner's
    /// use animations (G-07): its events must not reach this game's input, or they would end or advance what the local
    /// player is doing.
    /// </summary>
    [HarmonyPatch(typeof(Player), nameof(Player.Activate))]
    [HarmonyPostfix]
    public static void Activate_Postfix(Player __instance)
    {
        if (!__instance.GetComponent<RemotePlayer>())
        {
            return;
        }

        CharacterArt art = __instance.Art;
        if (art != null)
        {
            art.QuickUseAnimationEvent -= __instance.OnQuickUseAnimationEvent;
            art.UseAnimationEvent -= __instance.OnUseAnimationEvent;
        }
    }

    [HarmonyPatch(typeof(NPCPerformanceManager), nameof(NPCPerformanceManager.OnCharacterActivationEvent))]
    [HarmonyPrefix]
    public static bool NPCPerformanceManager_OnCharacterActivationEvent_Prefix(CharacterBase character, GameEvents.ActivationEvents.CharacterBaseEvent ev)
    {
        if (character is Player p && p.TryGetComponent(out RemotePlayer _))
        {
            return false;
        }

        return true;
    }
}