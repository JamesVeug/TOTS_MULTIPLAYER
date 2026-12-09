using System;
using Steamworks;
using TMPro;
using TotS.Input;
using TotS.PublishingPlatforms.Steam;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Multiplayer;

/// <summary>
/// Steam's on-screen keyboard for this mod's text (the multiplayer menu's fields, the chat), for a player with no keyboard: a
/// Steam Deck, or a gamepad in Steam's Big Picture mode. The game's own rule for its name screen (<c>TextSelectorWidget</c>):
/// wanted when the game's input is in gamepad mode or the game runs on a Steam Deck, and shown through the Steam the game
/// started (<c>SteamUtils.ShowGamepadTextInput</c>, the full-screen keyboard; the text comes back when it is dismissed). Steam
/// shows it only on a Steam Deck or in Big Picture mode; elsewhere the call answers false and the text is typed on the
/// keyboard as before. One at a time; Facepunch raises the dismissal on the main thread (the game's own handler touches its UI).
/// </summary>
internal static class SteamTextInput
{
    // A button that closed Steam's keyboard may still be down as the game gets its input back
    private const float SettleSeconds = 0.3f;

    private static Action<string> s_Done;
    private static string s_For;
    private static float s_ClosedAt = -100f;
    private static bool? s_OnSteamDeck;

    private static int s_Shown;
    private static int s_Submitted;
    private static int s_Cancelled;
    private static int s_NotShown;
    private static string s_LastOutcome = "";

    /// <summary>Steam's keyboard is up, waiting for the player.</summary>
    public static bool Active { get; private set; }

    /// <summary>Steam's keyboard closed a moment ago: the button that closed it must not act on this mod's UI as well.</summary>
    public static bool JustClosed => !Active && Time.unscaledTime - s_ClosedAt < SettleSeconds;

    /// <summary>The Steam the game started is running (it starts it itself on every transport).</summary>
    public static bool SteamReady
    {
        get
        {
            try
            {
                return Singleton<SteamManager>.Exists && Singleton<SteamManager>.Instance.Initialised && SteamClient.IsValid;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>The game runs on a Steam Deck (asked of Steam once it is running).</summary>
    public static bool OnSteamDeck
    {
        get
        {
            if (s_OnSteamDeck == null && SteamReady)
            {
                s_OnSteamDeck = Singleton<SteamManager>.Instance.IsRunningOnSteamDeck();
            }

            return s_OnSteamDeck == true;
        }
    }

    /// <summary>Text should be asked for on Steam's keyboard now: the game's rule (gamepad mode, or a Steam Deck).</summary>
    public static bool Wanted =>
        SteamReady && (OnSteamDeck || (InputManager.Instance != null && InputManager.Instance.ControlMode == ControlMode.GamePad));

    /// <summary>
    /// Shows Steam's keyboard for one line of text. <paramref name="done"/> gets the text when the player submits it, null when
    /// they cancel. False when Steam does not show it (not on a Steam Deck or in Big Picture mode, or one is up already): the
    /// caller lets the keyboard type instead.
    /// </summary>
    public static bool Show(string description, string existing, int maxChars, bool password, Action<string> done, bool multiLine = false)
    {
        if (Active || !SteamReady)
        {
            return false;
        }

        bool shown;
        try
        {
            shown = SteamUtils.ShowGamepadTextInput(password ? GamepadTextInputMode.Password : GamepadTextInputMode.Normal,
                multiLine ? GamepadTextInputLineMode.MultipleLines : GamepadTextInputLineMode.SingleLine, description ?? "", Math.Max(1, maxChars), existing ?? "");
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[SteamKeyboard] Could not ask Steam for its keyboard: {e.Message}");
            shown = false;
        }

        if (!shown)
        {
            s_NotShown++;
            s_LastOutcome = $"not shown for {description} (Steam shows it only on a Steam Deck or in Big Picture mode)";
            Debug.Log($"[SteamKeyboard] Steam did not show its keyboard for {description}: the keyboard types instead");
            return false;
        }

        Active = true;
        s_Done = done;
        s_For = description;
        s_Shown++;
        SteamUtils.OnGamepadTextInputDismissed += Dismissed;
        Debug.Log($"[SteamKeyboard] Shown for {description}");
        return true;
    }

    private static void Dismissed(bool submitted)
    {
        SteamUtils.OnGamepadTextInputDismissed -= Dismissed;
        if (!Active)
        {
            return;
        }

        Active = false;
        s_ClosedAt = Time.unscaledTime;
        Action<string> done = s_Done;
        s_Done = null;

        string text = null;
        if (submitted)
        {
            try
            {
                text = SteamUtils.GetEnteredGamepadText() ?? "";
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SteamKeyboard] Could not read the text typed on Steam's keyboard: {e.Message}");
            }
        }

        if (text != null)
        {
            s_Submitted++;
            s_LastOutcome = $"submitted for {s_For} ({text.Length} characters)";
        }
        else
        {
            s_Cancelled++;
            s_LastOutcome = $"cancelled for {s_For}";
        }

        Debug.Log($"[SteamKeyboard] {char.ToUpperInvariant(s_LastOutcome[0])}{s_LastOutcome.Substring(1)}");
        try
        {
            done?.Invoke(text);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
        }
    }

    /// <summary>Steam's keyboard as this game sees it, for the control tools' menu and chat.</summary>
    public static object Report()
    {
        return new
        {
            steamReady = SteamReady,
            onSteamDeck = OnSteamDeck,
            controlMode = InputManager.Instance != null ? InputManager.Instance.ControlMode.ToString() : null,
            wanted = Wanted,
            active = Active,
            activeFor = Active ? s_For : null,
            shown = s_Shown,
            submitted = s_Submitted,
            cancelled = s_Cancelled,
            notShown = s_NotShown,
            lastOutcome = s_LastOutcome,
        };
    }
}

/// <summary>
/// One of this mod's text fields typed on Steam's keyboard when <see cref="SteamTextInput.Wanted"/>: moving onto the field only
/// selects it (the game's gamepad navigation passes over it), and Submit (a gamepad's A) or a tap opens Steam's keyboard with
/// the field's text; what is submitted there becomes the field's text. Where Steam shows no keyboard the field takes the
/// keyboard's typing as before. On the field's own object, after its <c>TMP_InputField</c> (both get the event).
/// </summary>
internal sealed class SteamKeyboardField : MonoBehaviour, ISubmitHandler, IPointerClickHandler
{
    private TMP_InputField m_Field;
    private string m_Description;
    private bool m_Password;
    private bool m_MultiLine;

    public static void Attach(TMP_InputField field, string description, bool password = false, bool multiLine = false)
    {
        SteamKeyboardField keyboard = field.gameObject.AddComponent<SteamKeyboardField>();
        keyboard.m_Field = field;
        keyboard.m_Description = description;
        keyboard.m_Password = password;
        keyboard.m_MultiLine = multiLine;
    }

    private void Update()
    {
        bool activateOnSelect = !SteamTextInput.Wanted;
        if (m_Field != null && m_Field.shouldActivateOnSelect != activateOnSelect)
        {
            m_Field.shouldActivateOnSelect = activateOnSelect;
        }
    }

    public void OnSubmit(BaseEventData eventData) => Open();

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            Open();
        }
    }

    private void Open()
    {
        TMP_InputField field = m_Field;
        if (field == null || !field.IsActive() || !field.IsInteractable() || SteamTextInput.Active || SteamTextInput.JustClosed || !SteamTextInput.Wanted)
        {
            return;
        }

        int limit = field.characterLimit > 0 ? field.characterLimit : 64;
        bool multiLine = m_MultiLine;
        if (!SteamTextInput.Show(m_Description, field.text, limit, m_Password, text => Done(field, text, multiLine), multiLine))
        {
            // No Steam keyboard here (a gamepad outside Big Picture mode): the field takes the keyboard's typing
            field.ActivateInputField();
        }
    }

    private static void Done(TMP_InputField field, string text, bool multiLine)
    {
        if (field == null)
        {
            return; // the menu closed meanwhile
        }

        if (text != null)
        {
            field.text = multiLine ? text.Replace("\r", "") : text.Replace("\r", "").Replace("\n", "");
        }

        field.DeactivateInputField();
        if (EventSystem.current != null && field.gameObject.activeInHierarchy)
        {
            EventSystem.current.SetSelectedGameObject(field.gameObject);
        }
    }
}
