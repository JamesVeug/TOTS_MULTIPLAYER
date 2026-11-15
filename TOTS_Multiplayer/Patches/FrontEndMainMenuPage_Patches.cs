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
        if (loading)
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
        Result result = await RealtimeManager.Instance.Connection.CreateRoom();
        if (!result.Successful)
        {
            Debug.LogError($"Couldn't create room: {result.ErrorCode}: {result.Message}");
            loading = false;
            return;
        }
        Debug.Log($"Created and Joined room: {RealtimeManager.Instance.CurrentRoom.Name}");
        
        // Run original LoadContinueButton logic so it loads the save
        frontEndMainMenuPage.OnContinue();
    }

    [HarmonyPatch(typeof(LoadGameButton), nameof(LoadGameButton.OnButtonClicked))]
    [HarmonyPrefix]
    public static bool LoadContinueButton(LoadGameButton __instance)
    {
        SFXController.Instance.PlayGlobalUISound(AudioManager.Instance.AudioLibrary.MainMenuUISfxCollection.LoadGame);
        if (loading)
        {
            return true;
        }
        
        loading = true;
        LoadButtonAsync(__instance).Forget();
        return false;
    }
    
    private static async UniTask LoadButtonAsync(LoadGameButton button)
    {
        Result result = await RealtimeManager.Instance.Connection.CreateRoom();
        if (!result.Successful)
        {
            Debug.LogError($"Couldn't create room: {result.ErrorCode}: {result.Message}");
            loading = false;
            return;
        }
        Debug.Log($"Created and Joined room: {RealtimeManager.Instance.CurrentRoom.Name}");
        
        // Run original LoadContinueButton logic so it loads the save
        SaveGameManager.Instance.LoadGame(button.m_File, reloadWorld: true);
        Singleton<TotsSystemGameStates>.Instance.LoadWorld();
    }
}