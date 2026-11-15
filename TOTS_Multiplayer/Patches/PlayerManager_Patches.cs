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
        // PostReadPlayerManagerDataMethod(); <------------ Inserted
        // Return                             <------------ Inserted
        //
        // Quaternion rotation = Quaternion.Euler(0f, m_PlayerData.Rotation, 0f);
        // InitializePlayer(m_PlayerData.Position, rotation);
        // SetPlayerName(m_PlayerData.PlayerName);
        
        
        List<CodeInstruction> codes = new List<CodeInstruction>(instructions);

        int lastIndex = codes.FindLastIndex(a => a.ToString().Contains("ReadVersion"));
        codes.Insert(++lastIndex, new CodeInstruction(System.Reflection.Emit.OpCodes.Call, PostReadPlayerManagerDataMethod));
        codes.Insert(++lastIndex, new CodeInstruction(System.Reflection.Emit.OpCodes.Ret));

        Debug.Log("After changes:");
        foreach (CodeInstruction code in codes)
        {
            Debug.Log(" - " + code.ToString());
        }

        return codes;
    }

    private static readonly MethodInfo PostReadPlayerManagerDataMethod = typeof(PlayerManager_Patches).GetMethod(nameof(PlayerManagerReadData), BindingFlags.Public | BindingFlags.Static);
    public static void PlayerManagerReadData()
    {
        Debug.Log("Post read player manager data:");
    }
}