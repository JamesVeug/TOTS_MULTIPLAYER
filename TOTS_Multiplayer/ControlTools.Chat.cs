using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TotS;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace Multiplayer;

/// <summary>The chat (5.4): keys pressed and text typed into the game's keyboard, as a player would, to drive the chat field.</summary>
internal static partial class ControlTools
{
    private static void RegisterChat(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "test_chat_keys",
            "TEST AID (5.4): press keys and type text on the game's keyboard (Input System state and text events queued for the " +
            "keyboard device, as a real keyboard makes them; nothing is sent to the desktop), one step after another, then answer the " +
            "chat window's state and how far this game's hobbit moved meanwhile. Steps: 'press:<Key>' (down for 2 frames, then up; " +
            "Key is an Input System key name: Enter, Escape, Backspace, T...), 'type:<text>' (each character a text event), " +
            "'hold:<Key>:<seconds>' (down that long, then up: hold W while the chat field is open to check the hobbit stays put), " +
            "'wait:<seconds>'. Example: ['press:Enter', 'type:hello', 'hold:W:1', 'press:Enter'].",
            (Func<string, Task<string>>)TestChatKeys,
            "{\"type\": \"object\", \"properties\": {" +
            "\"steps\": {\"type\": \"array\", \"items\": {\"type\": \"string\"}, \"description\": \"The steps, in order.\"}}, " +
            "\"required\": [\"steps\"]}");
    }

    private static async Task<string> TestChatKeys(string argsJson)
    {
        JObject args = Args(argsJson);
        List<string> steps = (args["steps"] as JArray)?.Select(t => t.ToString()).ToList() ?? throw new ArgumentException("'steps' is required");
        Keyboard keyboard = Keyboard.current ?? throw new InvalidOperationException("this game has no keyboard device");

        // Check every step before pressing anything
        foreach (string step in steps)
        {
            string[] parts = step.Split(new[] { ':' }, 2);
            switch (parts[0])
            {
                case "press":
                case "hold":
                    string keyName = parts.Length > 1 ? parts[1].Split(':')[0] : "";
                    if (!Enum.TryParse(keyName, true, out Key _))
                    {
                        throw new ArgumentException($"'{step}': '{keyName}' is not an Input System key name");
                    }

                    break;
                case "type":
                case "wait":
                    break;
                default:
                    throw new ArgumentException($"'{step}': a step is press:, type:, hold: or wait:");
            }
        }

        Vector3? start = HobbitPosition();
        float maxMoved = 0f;
        List<object> done = new List<object>();
        foreach (string step in steps)
        {
            string[] parts = step.Split(new[] { ':' }, 2);
            string rest = parts.Length > 1 ? parts[1] : "";
            switch (parts[0])
            {
                case "press":
                {
                    Enum.TryParse(rest, true, out Key key);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                    await Frames(2);
                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    await Frames(2);
                    break;
                }
                case "type":
                    foreach (char c in rest)
                    {
                        InputSystem.QueueTextEvent(keyboard, c);
                    }

                    await Frames(2);
                    break;
                case "hold":
                {
                    string[] holdParts = rest.Split(':');
                    Enum.TryParse(holdParts[0], true, out Key key);
                    float seconds = holdParts.Length > 1 && float.TryParse(holdParts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float s) ? Mathf.Clamp(s, 0f, 10f) : 1f;
                    Vector3? before = HobbitPosition();
                    float until = Time.realtimeSinceStartup + seconds;
                    while (Time.realtimeSinceStartup < until)
                    {
                        // Again every frame: a real held key keeps its state, a queued one has nothing else to hold it
                        InputSystem.QueueStateEvent(keyboard, new KeyboardState(key));
                        await UniTask.Yield();
                        if (start.HasValue && HobbitPosition() is Vector3 now)
                        {
                            maxMoved = Mathf.Max(maxMoved, Vector3.Distance(start.Value, now));
                        }
                    }

                    InputSystem.QueueStateEvent(keyboard, new KeyboardState());
                    await Frames(2);
                    Vector3? after = HobbitPosition();
                    done.Add(new { step, movedMetres = before.HasValue && after.HasValue ? Math.Round(Vector3.Distance(before.Value, after.Value), 3) : -1 });
                    continue;
                }
                case "wait":
                    float wait = float.TryParse(rest, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float w) ? Mathf.Clamp(w, 0f, 20f) : 0.5f;
                    await UniTask.Delay(TimeSpan.FromSeconds(wait), ignoreTimeScale: true);
                    break;
            }

            done.Add(new { step, chatOpen = ChatWindow.IsOpen, gameInputBlocked = ChatWindow.BlocksGameInput });
        }

        Vector3? end = HobbitPosition();
        return Json(new
        {
            steps = done,
            hobbitMovedMetres = start.HasValue && end.HasValue ? Math.Round(Vector3.Distance(start.Value, end.Value), 3) : -1,
            hobbitMaxMovedMetres = Math.Round(maxMoved, 3),
            window = Safe(ChatWindow.Report),
            bubbles = Safe(ChatBubbles.Report),
        });
    }

    private static async UniTask Frames(int count)
    {
        for (int i = 0; i < count; i++)
        {
            await UniTask.Yield();
        }
    }

    private static Vector3? HobbitPosition()
    {
        return TotS.PlayerManager.TryGetActivePlayer(out TotS.Player player) && player != null ? player.transform.position : null;
    }
}
