using System;
using System.Collections.Generic;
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

/// <summary>
/// Mostly tracing: the prefixes that only log do nothing unless Debug / Trace Logging is on in the config.
/// The two at the bottom (the ReadStreamData finalizer and the PostRead prefix) always run.
/// </summary>
[HarmonyPatch]
public static class SaveGameManager_Patches
{
    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.LoadStartedInternal))]
    [HarmonyPrefix]
    public static bool SaveGameManager_LoadStartedInternal_Prefix(SaveGameManager __instance)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager] LoadStartedInternal");
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.LoadEndedInternal))]
    [HarmonyPrefix]
    public static bool SaveGameManager_LoadEndedInternal_Prefix(SaveGameManager __instance)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager] LoadEndedInternal");
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.LoadOperation), nameof(SaveGameManager.LoadOperation.Update))]
    [HarmonyPrefix]
    public static bool SaveGameManagerLoadOperation_Update_Prefix(SaveGameManager.LoadOperation __instance)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager.LoadOperation] Update. State: " + __instance.m_State + " IsDone: " + __instance.IsDone);
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.LoadOperation), nameof(SaveGameManager.LoadOperation.Read), new Type[]{})]
    [HarmonyPrefix]
    public static bool SaveGameManagerLoadOperation_Read_Prefix(SaveGameManager.LoadOperation __instance)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager.LoadOperation] Read");
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.LoadOperation), nameof(SaveGameManager.LoadOperation.Read), new Type[]{typeof(BinaryReader)})]
    [HarmonyPrefix]
    public static bool SaveGameManagerLoadOperation_ReadData_Prefix(SaveGameManager.LoadOperation __instance)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager.LoadOperation] ReadData");
     
        StringBuilder  sb = new StringBuilder();
        sb.Append("Systems");
        foreach (SaveGameManager.SystemInfo info in __instance.m_Owner.m_Systems)
        {
            sb.AppendLine(info.Key.ToString());
        }
        Debug.Log(sb.ToString());
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager), nameof(SaveGameManager.GetSystemInfo))]
    [HarmonyPrefix]
    public static bool SaveGameManager_GetSystemInfo_Prefix(SaveGameManager __instance, string key)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager] GetSystemInfo " + key);
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.LoadOperation), nameof(SaveGameManager.LoadOperation.ReadEmpty))]
    [HarmonyPrefix]
    public static bool SaveGameManagerLoadOperation_ReadEmpty_Prefix(SaveGameManager.LoadOperation __instance)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager.LoadOperation] ReadEmpty");
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.LoadOperation), nameof(SaveGameManager.LoadOperation.PostRead))]
    [HarmonyPrefix]
    public static bool SaveGameManagerLoadOperation_PostRead_Prefix(SaveGameManager.LoadOperation __instance)
    {
        if (!Configs.Debug_TraceLogging) return true;

        Debug.Log("[SaveGameManager.LoadOperation] PostRead");
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.SystemInfo), nameof(SaveGameManager.SystemInfo.SetSystem))]
    [HarmonyPrefix]
    public static bool SaveGameManagerSystemInfo_SetSystem_Prefix(SaveGameManager.SystemInfo __instance, ISaveGameSystem system)
    {
        if (!Configs.Debug_TraceLogging) return true;

        MemoryStream stream = __instance.m_StreamData;
        long size = stream == null ? 0 : stream.Length;
        Debug.Log("[SaveGameManager.SystemInfo] SetSystem " + system.GetType().Name + " Stream size: " + size);
        return true;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.SystemInfo), nameof(SaveGameManager.SystemInfo.ReadStreamData))]
    [HarmonyFinalizer]
    public static Exception SaveGameManagerSystemInfo_ReadStreamData_Finalizer(Exception __exception)
    {
        if (__exception != null)
        {
            Debug.LogException(__exception);
        }

        return __exception;
    }
    
    [HarmonyPatch(typeof(SaveGameManager.SystemInfo), nameof(SaveGameManager.SystemInfo.PostRead))]
    [HarmonyPrefix]
    public static bool SaveGameManagerSystemInfo_PostRead_Prefix(SaveGameManager.SystemInfo __instance, SaveGameContext context)
    {
        // This replaces the original, which makes the same call inside an empty catch.
        // The only difference is that an exception is logged here instead of vanishing.
        if (__instance.m_System != null)
        {
            try
            {
                __instance.m_System.PostReadSaveGame(context);
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Debug.LogError("[SaveGameManager.SystemInfo] Exception when PostReading: " + __instance.Key);
            }
        }

        // Skip the original: letting it run would call PostReadSaveGame a second time
        return false;
    }
}