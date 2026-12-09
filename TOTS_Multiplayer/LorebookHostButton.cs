using System;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using RealtimeService.Scripts;
using TMPro;
using TotS;
using TotS.Lorebook;
using TotS.Quests;
using TotS.UI;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// The pause menu's "Host Multiplayer" (BACKLOG 5.8): opens the world being played to other players without going back to
/// the main menu. The one way a player hosts since the main menu's Host Game (1.12) was removed (the user, 2026-12-10): a
/// world is loaded offline with the main menu's own buttons, then hosted from here; also for one left alone by the host
/// (4.3a). Not during a new game's opening (the intro cutscenes and making the hobbit), which is the host's alone. A copy of the Lorebook options
/// page's Settings button, placed after Save Game, shown only while this game is in a world and in no room (and not joining
/// or reconnecting). Pressing it closes the pause menu and creates the room named in the config (<c>Photon</c> / <c>Room
/// Name</c>, the main menu's Multiplayer menu edits it), as <c>multiplayer_host</c> does: the game's item counter moves
/// into the host's range above every ID of it in this world (<see cref="ItemIdRanges.OnHosting"/>), and every service starts
/// as the host's. The player is told the room's name, or why it could not be created (<see cref="SessionNotice.Tell"/>).
/// </summary>
public sealed class LorebookHostButton : MonoBehaviour
{
    public const string Label = "Host Multiplayer";

    private LorebookOptions m_Options;
    private Button m_Button;
    private Button m_Above;      // the button before this one (Save Game)
    private Button m_Below;      // the button after it (Main Menu)
    private Navigation m_AboveNavigation;
    private Navigation m_BelowNavigation;
    private static bool s_Hosting;

    /// <summary>Times the button was pressed, and the outcome of the last press, for <c>multiplayer_status</c>.</summary>
    public static int Pressed { get; private set; }
    public static string LastOutcome { get; private set; }

    /// <summary>The open pause menu's button, if the page has one.</summary>
    public static LorebookHostButton Current { get; private set; }

    /// <summary>Whether the button is shown now.</summary>
    public bool Shown => gameObject.activeSelf;

    /// <summary>Whether this game can host now: multiplayer on, in a world, in no room, not joining, hosting or reconnecting.</summary>
    public static bool CanHost(out string why)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        if (!Configs.Multiplayer_Active) { why = "multiplayer is off in the settings"; return false; }
        if (NetworkPlayerSaveDataManager.HostingBlocked is string blocked) { why = blocked; return false; } // BUG-97
        if (manager == null || manager.Connection == null) { why = "no network"; return false; }
        if (manager.HasJoinedRoom) { why = $"already in room '{manager.CurrentRoom?.Name}'"; return false; }
        if (s_Hosting) { why = "a room is being created"; return false; }
        if (manager.Connection.IsRecovering) { why = "reconnecting"; return false; }
        if (FrontEndMainMenuPagePatches.IsJoining) { why = "joining a room"; return false; }
        if (!Singleton<TotsSystemGameStates>.Exists || Singleton<TotsSystemGameStates>.Instance.Current != TotsSystemGameStates.RunningState.InWorld)
        {
            why = "not in a world";
            return false;
        }

        if (InOpening()) { why = "the game's opening is not over"; return false; }

        why = null;
        return true;
    }

    // A new game's opening: the quest IntroCutscene (FFr_1544FD17), complete once the second cutscene after making the hobbit
    // ends (about four minutes in). A joiner would land in the middle of the host's cutscenes, so the world is hosted after it.
    private const ulong IntroQuestId = 0x01000004000043A8UL;

    /// <summary>A new game's opening is still playing (its quest there and not complete).</summary>
    public static bool InOpening()
    {
        IQuest intro = Singleton<QuestManager>.TryGetInstance(out QuestManager quests) && quests != null ? quests.GetQuest(IntroQuestId) : null;
        return intro != null && !intro.IsComplete;
    }

    /// <summary>Adds the button to the options page once, and shows or hides it for now.</summary>
    public static void Ensure(LorebookOptions options)
    {
        if (options == null || options.m_SectionButtons == null || options.m_SectionButtons.Length < 4)
        {
            return;
        }

        LorebookHostButton button = options.GetComponentInChildren<LorebookHostButton>(true);
        if (button == null)
        {
            button = Create(options);
        }

        if (button != null)
        {
            button.Refresh();
            // While the page is open the room can change under it (the host leaves, a recovery ends): looked at twice a second
            Watcher watcher = options.GetComponent<Watcher>() ?? options.gameObject.AddComponent<Watcher>();
            watcher.Button = button;
        }
    }

    /// <summary>On the options page (active while it is open): refreshes the button, on unscaled time (an offline pause stops time).</summary>
    private sealed class Watcher : MonoBehaviour
    {
        public LorebookHostButton Button;
        private float m_Next;

        private void Update()
        {
            if (Button == null || Time.unscaledTime < m_Next)
            {
                return;
            }

            m_Next = Time.unscaledTime + 0.5f;
            bool wasShown = Button.Shown;
            Button.Refresh();
            if (Button.Shown != wasShown)
            {
                Debug.Log($"[LorebookHostButton] {(Button.Shown ? "Shown" : "Hidden")} while the page is open");
            }
        }
    }

    private static LorebookHostButton Create(LorebookOptions options)
    {
        // The page's buttons by OptionType: Resume, Settings, Save, MainMenu, Quit, Help (LorebookOptions.ChangeSelection)
        Button template = options.m_SectionButtons[(int)OptionType.Settings];
        Button above = options.m_SectionButtons[(int)OptionType.Save];
        Button below = options.m_SectionButtons[(int)OptionType.MainMenu];
        if (template == null || above == null || template.transform.parent != above.transform.parent)
        {
            Debug.LogWarning("[LorebookHostButton] The options page's buttons are not where expected: no Host Multiplayer button.");
            return null;
        }

        GameObject copy = Instantiate(template.gameObject, template.transform.parent, false);
        copy.name = "MultiplayerHostButton";
        copy.transform.SetSiblingIndex(above.transform.GetSiblingIndex() + 1);

        // Its intro played at Instantiate, timed from its place then, the last (IntroTween's delay counts the sibling index):
        // play it again from here, or the first open brings it in with Exit, after Exit to Menu
        foreach (TotS.UI.IntroTween intro in copy.GetComponentsInChildren<TotS.UI.IntroTween>(true))
        {
            if (intro.isActiveAndEnabled && intro.m_Intro.PlayOnEnable)
            {
                intro.PlayIntroTween();
            }
        }

        // The copy's own option script would open the settings: its events then call nothing (a destroyed target is skipped)
        foreach (LorebookOptionsButton script in copy.GetComponentsInChildren<LorebookOptionsButton>(true))
        {
            if (script.m_DisabledOverlay != null)
            {
                script.m_DisabledOverlay.SetActive(false);
            }

            DestroyImmediate(script);
        }

        foreach (LocalizedText localized in copy.GetComponentsInChildren<LocalizedText>(true))
        {
            localized.enabled = false;
        }

        foreach (TMP_Text text in copy.GetComponentsInChildren<TMP_Text>(true))
        {
            text.text = Label;
        }

        LorebookHostButton host = copy.AddComponent<LorebookHostButton>();
        host.m_Options = options;
        host.m_Button = copy.GetComponent<Button>();
        host.m_Above = above;
        host.m_Below = below;
        host.m_AboveNavigation = above.navigation;
        host.m_BelowNavigation = below != null ? below.navigation : default;
        if (host.m_Button != null)
        {
            host.m_Button.onClick.AddListener(host.OnPressed);
        }

        Debug.Log("[LorebookHostButton] Added Host Multiplayer to the pause menu's options");
        return host;
    }

    private void OnEnable() => Current = this;

    private void OnDisable()
    {
        if (Current == this)
        {
            Current = null;
        }
    }

    /// <summary>Shown only when this game can host; the gamepad's up and down go through it while it is.</summary>
    public void Refresh()
    {
        bool show = CanHost(out _);
        gameObject.SetActive(show);
        if (m_Button == null || m_Above == null)
        {
            return;
        }

        // Explicit navigation (the page's own buttons may have it): Save Game <-> this <-> Main Menu while shown
        if (show && m_AboveNavigation.mode == Navigation.Mode.Explicit)
        {
            Navigation mine = m_AboveNavigation;
            mine.selectOnUp = m_Above;
            mine.selectOnDown = m_Below;
            m_Button.navigation = mine;

            Navigation above = m_AboveNavigation;
            above.selectOnDown = m_Button;
            m_Above.navigation = above;
            if (m_Below != null)
            {
                Navigation below = m_BelowNavigation;
                below.selectOnUp = m_Button;
                m_Below.navigation = below;
            }
        }
        else
        {
            m_Above.navigation = m_AboveNavigation;
            if (m_Below != null)
            {
                m_Below.navigation = m_BelowNavigation;
            }
        }
    }

    private void OnPressed()
    {
        if (!CanHost(out string why))
        {
            Debug.Log($"[LorebookHostButton] Pressed, but cannot host: {why}");
            Refresh();
            return;
        }

        Pressed++;
        // Back to the world, as Resume does; the message waits until the player is free there
        if (Singleton<TotsGameStates>.Exists)
        {
            Singleton<TotsGameStates>.Instance.PauseGameState.Enabled = false;
        }

        HostHere("the pause menu's Host Multiplayer").Forget();
    }

    /// <summary>Creates the configured room from inside this world and tells the player how it went.</summary>
    /// <param name="headline">The message's first line on success (default: "You are hosting this world.").</param>
    public static async UniTask<Result> HostHere(string why, string headline = null)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        string room = Configs.Photon_RoomName;
        if (NetworkPlayerSaveDataManager.HostingBlocked is string blocked)
        {
            // BUG-97: a world whose players' block was kept unread is played offline
            Debug.LogWarning($"[LorebookHostButton] Not hosting ({why}): {blocked}");
            LastOutcome = "refused: " + blocked;
            SessionNotice.Tell(SessionNotice.Kind.RecordsKept, NetworkPlayerSaveDataManager.KeptBlockText, $"hosting refused ({why}): {blocked}");
            return Result.Failure(-1, blocked);
        }

        s_Hosting = true;
        Result result;
        try
        {
            Debug.Log($"[LorebookHostButton] Hosting room '{room}' from inside the world ({why})");
            await RegionSwitch.ApplyConfigured(why); // a region chosen while in a room (5.9 part 3)
            result = await manager.Connection.CreateRoom(room, allowRetrying: false);
        }
        catch (Exception e)
        {
            Debug.LogError($"[LorebookHostButton] Creating room '{room}' threw: {e}");
            result = Result.Failure(-1, e.Message);
        }
        finally
        {
            s_Hosting = false;
        }

        LastOutcome = result.Successful ? $"hosting '{manager.CurrentRoom?.Name ?? room}'" : $"failed: {result.ErrorCode} {result.Message}";
        TellOutcome(result, why, headline);
        return result;
    }

    /// <summary>
    /// Tells the player, once free in the world, how hosting went: the room's name to give the others, or why it could not be
    /// made (and that Host Multiplayer tries again).
    /// </summary>
    public static void TellOutcome(Result result, string why, string headline = null)
    {
        RealtimeManager manager = RealtimeManager.Instance;
        string room = Configs.Photon_RoomName;
        if (NetworkPlayerSaveDataManager.HostingBlocked is string blocked)
        {
            // BUG-97: the save's players' block was kept unread (HostHere checks it first; this is for a room that came anyway):
            // out of the room again, and the player told why rather than that they are hosting
            Debug.LogWarning($"[LorebookHostButton] Hosting '{room}' ({why}) {(result.Successful ? "undone" : "failed anyway")}: {blocked}");
            NetworkPlayerSaveDataManager.CloseRoomIfHosting(why);
            SessionNotice.Tell(SessionNotice.Kind.RecordsKept, NetworkPlayerSaveDataManager.KeptBlockText, $"hosting '{room}' refused ({why}): {blocked}");
            return;
        }

        if (result.Successful)
        {
            string name = manager?.CurrentRoom?.Name ?? room;
            Debug.Log($"[LorebookHostButton] Hosting room '{name}' ({why})");
            SessionNotice.Tell(SessionNotice.Kind.Hosting,
                $"{headline ?? "You are hosting this world."}\nOther players can join it with " +
                (Plugin.ActiveTransport == Configs.TransportType.Direct ? $"your address \"{name}\"" : $"the room name \"{name}\"") +
                (RoomPassword.IsSet ? " and your room password." : ".") +
                (Configs.Photon_PublicRoom ? "\nIt is listed in the Multiplayer menu's list of open rooms." : ""), $"hosting '{name}' ({why})");
        }
        else
        {
            Debug.LogWarning($"[LorebookHostButton] Could not host room '{room}' ({why}): {result.ErrorCode}: {result.Message}");
            SessionNotice.Tell(SessionNotice.Kind.HostFailed,
                $"Could not open this world to other players:\n{Reason(result)}\nYou are playing offline. Host Multiplayer in the pause menu's Game Options tries again.",
                $"hosting '{room}' failed ({why})");
        }
    }

    // The failure in words (Photon's codes for the common ones)
    private static string Reason(Result result)
    {
        switch (result.ErrorCode)
        {
            case 32766:
                return $"a room named \"{Configs.Photon_RoomName}\" is open already. Change the room name in the Mods settings (Room Name) and try again.";
            case 32762:
            case 32757:
                return "the network service is full. Try again later.";
            default:
                RealtimeManager manager = RealtimeManager.Instance;
                if (manager != null && manager.Layer != null && !manager.Layer.IsConnected)
                {
                    return "not connected to the network.";
                }

                return string.IsNullOrEmpty(result.Message) ? $"error {result.ErrorCode}." : result.Message;
        }
    }
}

/// <summary>The pause menu's options page gets the Host Multiplayer button (5.8, <see cref="LorebookHostButton"/>).</summary>
[HarmonyPatch]
public static class LorebookOptions_Patches
{
    [HarmonyPatch(typeof(LorebookOptions), nameof(LorebookOptions.OnEnable))]
    [HarmonyPostfix]
    private static void OnEnable_Postfix(LorebookOptions __instance)
    {
        try
        {
            LorebookHostButton.Ensure(__instance);
        }
        catch (Exception e)
        {
            Debug.LogError($"[LorebookHostButton] Could not add Host Multiplayer: {e}");
        }
    }
}
