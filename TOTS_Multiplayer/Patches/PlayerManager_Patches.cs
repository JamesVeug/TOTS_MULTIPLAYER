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

    /// <summary>
    /// The look this game wears in someone else's world (G-08), read from its own save when it last loaded one; null
    /// until then. <see cref="JoinerLookError"/> says why the save could not give one.
    /// </summary>
    public static PlayerLook JoinerLook { get; private set; }

    /// <summary>Why the last join could not take the look from a save (null: it could).</summary>
    public static string JoinerLookError { get; private set; }

    // The game's player record (one object per read of the save) whose look has been swapped for the joiner's
    private static PlayerManager.PlayerData s_SwappedRecord;

    /// <summary>
    /// BUG-44. When a world loads, the game dresses its hobbit from the save's "Player" block
    /// (<c>PlayerManager.UpdatePlayerFromSave</c>). A player who joined someone else's world is loading the host's save,
    /// whose Player block is the host's hobbit. The look and the hobbit's name in the record read from that block are
    /// swapped, before the game applies them, for those of one of this player's own saves.
    /// <para>
    /// The game only dresses a hobbit that exists. Which comes first depends on when the world's managers register with the
    /// save manager: a manager that registers after the save was read replays its read at once, so on a join the
    /// PlayerManager's post-read can run before this mod's save system has made the hobbit. This prefix covers the order in
    /// which it runs after; <see cref="WearJoinerLook"/>, called when the mod makes the local hobbit, covers the other.
    /// </para>
    /// </summary>
    [HarmonyPatch(typeof(PlayerManager), "UpdatePlayerFromSave")]
    [HarmonyPrefix]
    public static void PlayerManager_UpdatePlayerFromSave_Prefix(PlayerManager __instance)
    {
        WearJoinerLook(__instance, "the game dresses its hobbit", dressNow: false);
    }

    /// <summary>
    /// On a join, swaps the look in the game's player record for this player's own (read once per load from the save the
    /// <c>Multiplayer / Appearance Save</c> config entry names, or the one Continue would load; with no save to read the
    /// game's default hobbit, never the host's), and with <paramref name="dressNow"/> dresses the local hobbit in it.
    /// Does nothing when this game is not joining someone else's world. The look then goes to the others through
    /// <c>PlayerLookService</c>.
    /// </summary>
    public static void WearJoinerLook(PlayerManager manager, string when, bool dressNow)
    {
        try
        {
            if (manager == null || !IsJoinerLoadingHostWorld())
            {
                return; // this player's own save: its own look
            }

            Player hobbit = manager.m_ActivePlayer;
            PlayerManager.PlayerData record = manager.m_PlayerData;
            Debug.Log($"[PlayerManager_Patches] Joined a world, {when}: hobbit {(hobbit != null ? "made" : "not made yet")}, " +
                      $"save record {(record == null ? "none" : record == s_SwappedRecord ? "already has this player's look" : "has the host's look")}.");
            if (record == null)
            {
                return;
            }

            if (record != s_SwappedRecord)
            {
                string saveName = Configs.Multiplayer_AppearanceSave;
                PlayerLook look = PlayerLook.ReadFromSave(saveName, out string error);
                JoinerLookError = error;
                if (look == null)
                {
                    look = hobbit != null ? PlayerLook.Default(hobbit) : null;
                    Debug.LogWarning($"[PlayerManager_Patches] No look from save '{saveName}' ({error}). " +
                                     (look != null ? "Wearing the default hobbit instead of the host's." : "Trying again when the hobbit is made."));
                    if (look == null)
                    {
                        return;
                    }
                }

                JoinerLook = look;
                look.CopyTo(record);
                s_SwappedRecord = record;
                if (look.HobbitName != null)
                {
                    manager.SetPlayerName(record.PlayerName);
                }

                Debug.Log($"[PlayerManager_Patches] This player's hobbit wears its own look, not the host's: {look}");
            }

            if (dressNow && hobbit != null && JoinerLook != null)
            {
                JoinerLook.ApplyTo(hobbit);

                // The wardrobe's slots, if the game filled them, hold the look the hobbit had before (BUG-60)
                CharacterCustomisationManager_Patches.ForgetWardrobeSlots("this player's own look put on the hobbit");

                // Making the hobbit named it from this player's record in the host's save (their name in the room)
                if (JoinerLook.HobbitName != null)
                {
                    manager.SetPlayerName(new PlayerName(JoinerLook.HobbitName));
                }
            }
        }
        catch (System.Exception e)
        {
            // Left to the game: the hobbit then looks like the host's (BUG-44) but the load goes on
            Debug.LogException(e);
        }
    }

    /// <summary>In a room, and not its host: the world being loaded is the host's.</summary>
    private static bool IsJoinerLoadingHostWorld()
    {
        RealtimeService.Scripts.RealtimeManager manager = RealtimeService.Scripts.RealtimeManager.Instance;
        return manager != null && manager.HasJoinedRoom && manager.Layer != null && !manager.Layer.LocalPlayerIsHost;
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