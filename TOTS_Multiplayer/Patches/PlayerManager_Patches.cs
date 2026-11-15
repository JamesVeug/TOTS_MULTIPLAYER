using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Lab42.Lab42Events;
using Lab42.Platforms;
using TOTS_ModdingTools;
using TotS;
using TotS.Character;
using UnityEngine;

namespace Multiplayer;

[HarmonyPatch]
public static class PlayerManager_Patches
{
    [HarmonyPatch(typeof(PlayerManager), "TotS.SaveGame.ISaveGameSystem.ReadSaveGame")]
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> PlayerManager_ReadSaveGame_Transpiler(IEnumerable<CodeInstruction> instructions)
    {
        // WAS
        
        // switch (version)
        // {
        //     case 1:
        //         ReadVersionV1(reader);
        //         break;
        //     case 2:
        //         ReadVersionV2(reader);
        //         break;
        // }
        // Quaternion rotation = Quaternion.Euler(0f, m_PlayerData.Rotation, 0f);
        // InitializePlayer(m_PlayerData.Position, rotation);
        // SetPlayerName(m_PlayerData.PlayerName);
        
        // NOW

        // switch (version)
        // {
        //     case 1:
        //         ReadVersionV1(reader);
        //         break;
        //     case 2:
        //         ReadVersionV2(reader);
        //         break;
        // }
        //
        // PostReadPlayerManagerDataMethod(); <------------ Inserted (for every version, see below)
        // Return                             <------------ Inserted
        //
        // Quaternion rotation = Quaternion.Euler(0f, m_PlayerData.Rotation, 0f);
        // InitializePlayer(m_PlayerData.Position, rotation);
        // SetPlayerName(m_PlayerData.PlayerName);
        
        
        // In the game's IL the switch is three branches that all meet at the instruction after
        // "call ReadVersionV2": case 1 and the default case jump there (br.s), case 2 falls into it.
        //
        //     IL_0008: br.s IL_001a                 (default)
        //     IL_000c: call ReadVersionV1
        //     IL_0011: br.s IL_001a
        //     IL_0015: call ReadVersionV2
        //     IL_001a: ldc.r4 0.0                   <- everything arrives here; the rest creates the player
        //
        // The early return has to become the new meeting point, so the labels of that instruction are moved
        // onto the inserted call. Inserting without moving them only catches case 2: the jumps land past the ret.
        List<CodeInstruction> codes = new List<CodeInstruction>(instructions);

        int lastReadIndex = codes.FindLastIndex(a => a.ToString().Contains("ReadVersion"));
        int meetingPoint = lastReadIndex + 1;
        if (lastReadIndex < 0 || meetingPoint >= codes.Count)
        {
            // The game's method no longer looks like this. Leave it alone: the game then creates its own
            // player as usual, which NetworkPlayerSaveDataManager copes with.
            Debug.LogError("[PlayerManager_Patches] Could not find the ReadVersion calls in PlayerManager.ReadSaveGame. Not patching it.");
            return codes;
        }

        CodeInstruction call = new CodeInstruction(System.Reflection.Emit.OpCodes.Call, PostReadPlayerManagerDataMethod);
        call.labels.AddRange(codes[meetingPoint].labels);
        codes[meetingPoint].labels.Clear();

        codes.Insert(meetingPoint, call);
        codes.Insert(meetingPoint + 1, new CodeInstruction(System.Reflection.Emit.OpCodes.Ret));

        if (Configs.Debug_TraceLogging)
        {
            Debug.Log("PlayerManager.ReadSaveGame after changes:");
            foreach (CodeInstruction code in codes)
            {
                Debug.Log(" - " + code.ToString());
            }
        }

        return codes;
    }

    private static readonly MethodInfo PostReadPlayerManagerDataMethod = typeof(PlayerManager_Patches).GetMethod(nameof(PlayerManagerReadData), BindingFlags.Public | BindingFlags.Static);
    public static void PlayerManagerReadData()
    {
        if (Configs.Debug_TraceLogging)
        {
            Debug.Log("Post read player manager data:");
        }
    }
}