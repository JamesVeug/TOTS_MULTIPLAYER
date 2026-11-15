using System;
using System.IO;
using System.Text;
using HarmonyLib;
using Lab42.Lab42Events;
using Lab42.Platforms;
using TotS;
using TotS.Character;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

[HarmonyPatch]
public static class GameManager_Patches
{
    [HarmonyPatch(typeof(GameManager), nameof(GameManager.InstantiateManagers))]
    [HarmonyPrefix]
    public static bool GameManager_InstantiateManagers_Prefix(GameManager __instance)
    {
        Debug.Log("[GameManager] InstantiateManagers");
        return true;
    }
}