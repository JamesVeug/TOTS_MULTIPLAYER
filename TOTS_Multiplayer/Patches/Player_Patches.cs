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