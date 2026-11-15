using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using TotS.SaveGame;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Makes the exceptions the game swallows visible.
///
/// SaveGameManager.SystemInfo calls every save system (PreRead, ReadSaveGame, ReadEmptySaveGame, WriteSaveGame, ...)
/// inside "catch (Exception) { }". Nothing escapes those methods, so a finalizer or a prefix on them never sees a
/// failure. In IL such an empty catch begins with a "pop" that discards the exception; this transpiler turns that
/// pop into a call that logs it. The rest of each method is untouched.
///
/// It rewrites the game's save code, so it is only applied when Debug / Trace Logging is on.
/// This mod's own save system logs its exceptions itself (NetworkPlayerSaveDataManager), whatever that setting is.
/// </summary>
[HarmonyPatch]
public static class SaveExceptionLogging_Patches
{
    // SystemInfo.PostRead is not in the list: SaveGameManager_Patches replaces it with a version that logs.
    private static readonly string[] SystemInfoMethods =
    {
        "PreWrite", "Write", "PostWrite", "PreRead", "MigrateData", "InternalRead", "InternalReadEmpty"
    };

    public static bool Prepare()
    {
        return Configs.Debug_TraceLogging;
    }

    public static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (string name in SystemInfoMethods)
        {
            MethodInfo method = AccessTools.Method(typeof(SaveGameManager.SystemInfo), name);
            if (method != null)
            {
                yield return method;
            }
            else
            {
                Debug.LogWarning("[SaveExceptionLogging_Patches] SaveGameManager.SystemInfo." + name + " not found. Not patching it.");
            }
        }
    }

    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> LogSwallowedExceptions(IEnumerable<CodeInstruction> instructions)
    {
        foreach (CodeInstruction code in instructions)
        {
            // The first instruction of a catch block that ignores its exception.
            // The exception is on the stack either way: pop drops it, the call consumes it.
            if (code.opcode == OpCodes.Pop && code.blocks.Any(block => block.blockType == ExceptionBlockType.BeginCatchBlock))
            {
                code.opcode = OpCodes.Call;
                code.operand = LogSwallowedExceptionMethod;
            }

            yield return code;
        }
    }

    private static readonly MethodInfo LogSwallowedExceptionMethod =
        typeof(SaveExceptionLogging_Patches).GetMethod(nameof(LogSwallowedException), BindingFlags.Public | BindingFlags.Static);

    public static void LogSwallowedException(Exception exception)
    {
        Debug.LogException(exception);
        Debug.LogError("[SaveGameManager] A save system threw the exception above. The game ignores it and carries on.");
    }
}
