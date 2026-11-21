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
        // BUG-71: the game dresses only a hobbit that exists. Noted so that the hobbit this mod makes later gets it.
        s_RecordNotApplied = __instance.m_ActivePlayer == null ? __instance.m_PlayerData : null;
        WearJoinerLook(__instance, "the game dresses its hobbit", dressNow: false);

        // BUG-71: the game's three loads build the hobbit three times, the first two in UMA's default wardrobe, finishing
        // in no set order. Its builds are held off until the post-read ends (the finalizer below), then built once.
        s_HeldAvatar = null;
        UMA.CharacterSystem.DynamicCharacterAvatar avatar = __instance.m_ActivePlayer != null && __instance.m_PlayerData != null
            ? __instance.m_ActivePlayer.PlayerHub.DynamicCharacterAvatar
            : null;
        if (avatar != null && avatar.BuildCharacterEnabled)
        {
            avatar.BuildCharacterEnabled = false;
            s_HeldAvatar = avatar;
        }
    }

    /// <summary>
    /// A-17: the hobbit was renamed (the wardrobe's name screen; also at each load, which the look service ignores while
    /// nobody has this player's look or the name is the one they have). The name over it on the other games follows.
    /// </summary>
    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.SetPlayerName))]
    [HarmonyPostfix]
    public static void PlayerManager_SetPlayerName_Postfix(PlayerName playerName)
    {
        RealtimeService.PlayerLookService.OnLocalNameChanged(playerName);
    }

    // The hobbit's avatar whose builds the post-read holds off (BUG-71)
    private static UMA.CharacterSystem.DynamicCharacterAvatar s_HeldAvatar;

    /// <summary>BUG-71: the game's post-read has dressed the hobbit; its avatar builds once, from all of it.</summary>
    [HarmonyPatch(typeof(PlayerManager), "UpdatePlayerFromSave")]
    [HarmonyFinalizer]
    public static void PlayerManager_UpdatePlayerFromSave_Finalizer(PlayerManager __instance)
    {
        UMA.CharacterSystem.DynamicCharacterAvatar avatar = s_HeldAvatar;
        s_HeldAvatar = null;
        if (avatar != null)
        {
            avatar.BuildCharacterEnabled = true; // UMA's setter builds it
            PlayerLook.SettleBuild(__instance.m_ActivePlayer, "dressed from the save's record");
        }
    }

    // The game's player record whose look the game's post-read could not put on a hobbit, because there was none yet
    private static PlayerManager.PlayerData s_RecordNotApplied;

    /// <summary>
    /// BUG-71. The game's managers are world-scoped and register with the save manager after a load from the main menu has
    /// read the save, so each replays its read and post-read at once as it registers: <c>PlayerManager</c>'s post-read
    /// (<c>UpdatePlayerFromSave</c>: the look, the wardrobe's slots, the player's unlock strings) then runs before this mod's
    /// save system has made the hobbit (the transpiler above stops the game making it), finds none and does nothing. The
    /// host's hobbit (and a solo player's) then kept the prefab's own look (white hair, plain clothes, no face or body
    /// recipes), its saves wrote that look over the player's own, and its wardrobe changed that look. Called once this mod
    /// has made the hobbit: runs the game's post-read again if it missed it. True if it ran.
    /// </summary>
    public static bool ApplyRecordIfMissed(PlayerManager manager, string when)
    {
        if (manager == null || s_RecordNotApplied == null || manager.m_ActivePlayer == null || manager.m_PlayerData != s_RecordNotApplied)
        {
            return false;
        }

        s_RecordNotApplied = null;
        Debug.Log($"[PlayerManager_Patches] The game's post-read ran before there was a hobbit to dress; {when}, so it runs again now (BUG-71).");
        manager.UpdatePlayerFromSave();
        return true;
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

            // BUG-71: a player coming back to this world wears the look its record here holds (the one it last had here,
            // G-21); the host's records are read after the game's own Player block, so this is asked again once they are
            PlayerLook recordLook = PlayerLook.FromPlayerData(NetworkPlayerSaveDataManager.Instance?.OwnRecordPlayerData(), "this world's record of this player");
            bool takeRecord = recordLook != null && (JoinerLook == null || record != s_SwappedRecord || !JoinerLook.SameRecipes(recordLook) ||
                                                     recordLook.HobbitName != null && !recordLook.HobbitName.Equals(JoinerLook.HobbitName));
            if (record != s_SwappedRecord || takeRecord)
            {
                PlayerLook look = recordLook;
                if (look == null)
                {
                    // New to this world: this player's own look, from one of its own saves (G-08)
                    string saveName = Configs.Multiplayer_AppearanceSave;
                    look = PlayerLook.ReadFromSave(saveName, out string error);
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
                }
                else if (look.HobbitName == null && JoinerLook?.HobbitName != null)
                {
                    look.HobbitName = new PlayerName(JoinerLook.HobbitName);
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

            if (hobbit != null && JoinerLook != null)
            {
                if (dressNow)
                {
                    JoinerLook.ApplyTo(hobbit);

                    // The wardrobe's slots, if the game filled them, hold the look the hobbit had before (BUG-60)
                    CharacterCustomisationManager_Patches.ForgetWardrobeSlots("this player's own look put on the hobbit");
                }

                // Making the hobbit named it from this player's record in the host's save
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