using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Audio;
using TotS.SaveGame;
using TotS.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

[HarmonyPatch]
public static class FrontEndMainMenuPagePatches
{
    [HarmonyPatch(typeof(FrontEndMainMenuPage), nameof(FrontEndMainMenuPage.Awake))]
    [HarmonyPrefix]
    public static bool AwakePrefix(FrontEndMainMenuPage __instance)
    {
        loading = false;

        if (!Configs.Multiplayer_Active)
        {
            // Multiplayer is turned off in the config: no Multiplayer button
            return true;
        }

        Button template = __instance.m_LoadButton;

        Button button = GameObject.Instantiate(template, template.transform.parent);
        button.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
        // button.interactable = Configs.Multiplayer_Active; The tween overrides this and don't need it atm
        button.onClick.RemoveAllListeners();
        button.onClick.AddListener(()=>OnMultiplayerButtonPressed());
        
        LocalizedText localizedText = button.GetComponentInChildren<LocalizedText>();
        localizedText.enabled = false;
        
        FrontEndMenuButton frontEndMenuButton = button.GetComponentInChildren<FrontEndMenuButton>();
        frontEndMenuButton.m_Page = (FrontEndPageContainer.Page)(-1); // Don't open Load save menu
        
        TMP_Text text = button.GetComponentInChildren<TMP_Text>();
        text.text = "Multiplayer";

        return true;
    }

    private static async UniTask OnMultiplayerButtonPressed()
    {
        Debug.Log("Multiplayer Button Pressed");
        Result result = await RealtimeManager.Instance.Connection.JoinRandomRoom();
        Debug.Log("Multiplayer joined room");
        if (result.Successful)
        {
            Debug.Log("Multiplayer waiting for operation");
            await UniTask.WaitWhile(() => SaveGameManager.Instance.m_CurrentOperation == null);
            Debug.Log("Multiplayer loading world");
        }
    }

    [HarmonyPatch(typeof(FrontEndMainMenuPage), nameof(FrontEndMainMenuPage.OnContinue))]
    [HarmonyPrefix]
    public static bool LoadContinueButton(FrontEndMainMenuPage __instance)
    {
        if (loading || !Configs.Multiplayer_Active)
        {
            return true;
        }

        loading = true;
        LoadContinueButtonAsync(__instance).Forget();
        return false;
    }

    private static bool loading = false;
    private static async UniTask LoadContinueButtonAsync(FrontEndMainMenuPage frontEndMainMenuPage)
    {
        await HostRoomOrContinueOffline();

        // Run original LoadContinueButton logic so it loads the save
        frontEndMainMenuPage.OnContinue();
    }

    // How long loading a save may be held up by creating a room
    private const float HostRoomWaitSeconds = 10f;

    /// <summary>
    /// Tries to create a room for the save that is about to load, so other players can join it.
    /// Loading a save must never depend on Photon: this never throws and returns after at most
    /// HostRoomWaitSeconds. If the room is not there by then the save loads anyway, and the attempt
    /// carries on in the background (the player becomes host whenever it succeeds).
    /// </summary>
    private static async UniTask HostRoomOrContinueOffline()
    {
        bool finished = false;

        async UniTaskVoid CreateRoom()
        {
            try
            {
                Result result = await RealtimeManager.Instance.Connection.CreateRoom();
                if (result.Successful)
                {
                    Debug.Log($"Created and Joined room: {RealtimeManager.Instance.CurrentRoom?.Name}");
                }
                else
                {
                    Debug.LogWarning($"Couldn't create a multiplayer room ({result.ErrorCode}: {result.Message}). Playing offline: nobody can join this session.");
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                Debug.LogWarning("Couldn't create a multiplayer room. Playing offline: nobody can join this session.");
            }
            finally
            {
                finished = true;
            }
        }

        CreateRoom().Forget();

        float deadline = Time.realtimeSinceStartup + HostRoomWaitSeconds;
        while (!finished && Time.realtimeSinceStartup < deadline)
        {
            await UniTask.Delay(100);
        }

        if (!finished)
        {
            Debug.LogWarning($"No multiplayer room after {HostRoomWaitSeconds} seconds. Loading the save now; still trying to create the room in the background.");
        }
    }

    [HarmonyPatch(typeof(LoadGameButton), nameof(LoadGameButton.OnButtonClicked))]
    [HarmonyPrefix]
    public static bool LoadContinueButton(LoadGameButton __instance)
    {
        if (loading || !Configs.Multiplayer_Active)
        {
            return true; // the original plays the sound itself
        }

        SFXController.Instance.PlayGlobalUISound(AudioManager.Instance.AudioLibrary.MainMenuUISfxCollection.LoadGame);
        loading = true;
        LoadButtonAsync(__instance).Forget();
        return false;
    }
    
    private static async UniTask LoadButtonAsync(LoadGameButton button)
    {
        await HostRoomOrContinueOffline();

        // Run original LoadContinueButton logic so it loads the save
        SaveGameManager.Instance.LoadGame(button.m_File, reloadWorld: true);
        Singleton<TotsSystemGameStates>.Instance.LoadWorld();
    }
}