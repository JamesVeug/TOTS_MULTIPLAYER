using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TMPro;
using TotS;
using TotS.DateTime;
using TotS.Scripts.DateTime;
using UnityEngine;
using UnityEngine.UI;

namespace Multiplayer;

/// <summary>
/// One shared night (backlog G-19, <see cref="RealtimeService.ClockService"/>): what the host decided and sends to everyone
/// (<c>NightStart</c>). Every game ends its own night on <see cref="Target"/>, so all wake on the same date at the same time.
/// <code>
/// [layout: byte = 1][number: int32][year: int64][month: int32][day: int32][hour: byte][minute: byte]
/// [sequence: string][reason: string][host override count: int32]
/// </code>
/// </summary>
public sealed class NightPlan
{
    private const byte LayoutVersion = 1;

    /// <summary>The host's count of its nights in this room, for logs.</summary>
    public int Number;

    public long Year;
    public int Month;
    public int Day;
    public int Hour;
    public int Minute;

    /// <summary>
    /// How the night started on the host: <c>DayTransitionTrigger</c> (everyone in bed), <c>PassOut</c> (the host's clock
    /// reached the pass-out time), <c>Debug</c> (the debug "next day"), or another of the game's sequences. A game not in bed
    /// plays this one, or passing out for the bed's.
    /// </summary>
    public string Sequence = "";

    /// <summary>Why, for logs: "everyone is in bed", "midnight", ...</summary>
    public string Reason = "";

    /// <summary>
    /// The host's count of outright clock settings when the night started (<c>ClockState.OverrideCount</c>). Its night's
    /// date change makes it one more: a client that has changed its date itself does not repeat that one.
    /// </summary>
    public int HostOverrideCount;

    // ------------------------------------------------------------------ this game's progress through the night (not sent)

    /// <summary>This game has started its own night (the bed's continued, or passing out).</summary>
    public bool StartedHere;

    /// <summary>This game's night changed its date (<c>DayTransitionController.DoDateChange</c>).</summary>
    public bool DateChangedHere;

    /// <summary><c>Time.realtimeSinceStartup</c> when this game got the plan, and when its own night started.</summary>
    public float ReceivedAt;
    public float StartedAt = -1f;

    /// <summary>How this game's night went: "bed", "passing out", "waits until roaming".</summary>
    public string HowHere = "";

    public ShireDateTime Target => new ShireDateTime(new ShireDate(Year, Month, Day), new ShireTime(Hour, Minute));

    public static NightPlan For(int number, ShireDateTime target, string sequence, string reason, int hostOverrideCount)
    {
        return new NightPlan
        {
            Number = number,
            Year = target.Date.Year,
            Month = target.Date.Month,
            Day = target.Date.Day,
            Hour = target.Time.TimeSpan.Hours,
            Minute = target.Time.TimeSpan.Minutes,
            Sequence = sequence ?? "",
            Reason = reason ?? "",
            HostOverrideCount = hostOverrideCount,
        };
    }

    /// <summary>The bed's sequence: everyone confirmed the bed.</summary>
    public bool IsBed => Sequence == DayTransitionGameState.sDayTransitionTriggerSequenceIdentifier;

    /// <summary>The sequence a game that is not in bed plays: the host's, or passing out when the host's is the bed's.</summary>
    public string SequenceOutOfBed => IsBed || string.IsNullOrEmpty(Sequence) ? DayTransitionGameState.sPassOutSequenceIdentifier : Sequence;

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(LayoutVersion);
            writer.Write(Number);
            writer.Write(Year);
            writer.Write(Month);
            writer.Write(Day);
            writer.Write((byte)Hour);
            writer.Write((byte)Minute);
            writer.Write(Sequence ?? "");
            writer.Write(Reason ?? "");
            writer.Write(HostOverrideCount);
        }

        return stream.ToArray();
    }

    public static NightPlan Deserialize(byte[] data)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(data ?? Array.Empty<byte>()), Encoding.UTF8);
        byte layout = reader.ReadByte();
        if (layout != LayoutVersion)
        {
            throw new InvalidDataException($"night plan layout {layout}, this version reads {LayoutVersion}");
        }

        return new NightPlan
        {
            Number = reader.ReadInt32(),
            Year = reader.ReadInt64(),
            Month = reader.ReadInt32(),
            Day = reader.ReadInt32(),
            Hour = reader.ReadByte(),
            Minute = reader.ReadByte(),
            Sequence = reader.ReadString(),
            Reason = reader.ReadString(),
            HostOverrideCount = reader.ReadInt32(),
        };
    }

    public override string ToString() =>
        $"night {Number}: wake {RealtimeService.ClockService.Text(Target)} ({Sequence}, {Reason})";
}

/// <summary>
/// The bed's "sleep until morning?" page while its player waits for the others (G-19): the question says so, and the
/// Sleep button is switched off; the page's own cancel still gets the player up. Put back as it was when the wait ends.
/// </summary>
public static class NightWaitPage
{
    private sealed class Changed
    {
        public TMP_Text Text;
        public string Original;
        public LocalizedText Localized;
        public bool LocalizedWasEnabled;
    }

    private static readonly List<Changed> s_Texts = new List<Changed>();
    private static readonly List<Button> s_Buttons = new List<Button>();
    private static string s_Shown;

    public static string Shown => s_Shown;

    public static DayTransitionConfirmationPageUI ActivePage() =>
        UnityEngine.Object.FindObjectsOfType<DayTransitionConfirmationPageUI>().FirstOrDefault(p => p != null && p.isActiveAndEnabled);

    /// <summary>Shows <paramref name="message"/> on the active confirmation page (again when it changes).</summary>
    public static void Show(string message)
    {
        try
        {
            if (s_Shown == message && s_Texts.All(t => t.Text != null))
            {
                return;
            }

            DayTransitionConfirmationPageUI page = ActivePage();
            if (page == null)
            {
                return;
            }

            if (s_Texts.Count == 0)
            {
                // The question: the page's texts outside its buttons; the first one is set, the others emptied
                List<TMP_Text> texts = page.GetComponentsInChildren<TMP_Text>()
                    .Where(t => t.isActiveAndEnabled && t.GetComponentInParent<Button>() == null && !string.IsNullOrWhiteSpace(t.text))
                    .ToList();
                foreach (TMP_Text text in texts)
                {
                    LocalizedText localized = text.GetComponent<LocalizedText>();
                    s_Texts.Add(new Changed
                    {
                        Text = text,
                        Original = text.text,
                        Localized = localized,
                        LocalizedWasEnabled = localized != null && localized.enabled,
                    });
                    if (localized != null)
                    {
                        localized.enabled = false; // or it puts its own words back
                    }
                }

                // The Sleep button (its onClick runs ConfirmDayTransition): pressing it again would do nothing
                foreach (Button button in page.GetComponentsInChildren<Button>())
                {
                    for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
                    {
                        if (button.onClick.GetPersistentMethodName(i) == nameof(DayTransitionConfirmationPageUI.ConfirmDayTransition) && button.interactable)
                        {
                            button.interactable = false;
                            s_Buttons.Add(button);
                            break;
                        }
                    }
                }
            }

            for (int i = 0; i < s_Texts.Count; i++)
            {
                if (s_Texts[i].Text != null)
                {
                    s_Texts[i].Text.text = i == 0 ? message : "";
                }
            }

            s_Shown = message;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Night] Could not show the wait on the bed's page: " + e.Message);
        }
    }

    /// <summary>Puts the page back as it was.</summary>
    public static void Restore()
    {
        foreach (Changed changed in s_Texts)
        {
            try
            {
                if (changed.Text != null)
                {
                    changed.Text.text = changed.Original;
                }

                if (changed.Localized != null)
                {
                    changed.Localized.enabled = changed.LocalizedWasEnabled;
                }
            }
            catch (Exception)
            {
                // the page is gone
            }
        }

        foreach (Button button in s_Buttons)
        {
            if (button != null)
            {
                button.interactable = true;
            }
        }

        s_Texts.Clear();
        s_Buttons.Clear();
        s_Shown = null;
    }
}
