using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using Newtonsoft.Json.Linq;
using TotS;

namespace Multiplayer;

/// <summary>Other players on the map (A-16): open or close the map screen as the game does, and what it shows of them.</summary>
internal static partial class ControlTools
{
    private static void RegisterMap(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "map",
            "Other players on the map (A-16): with open, opens the map screen as the game's map key does " +
            "(InteractionGameState.OpenMap) and waits for it to be made; with close, closes it (CloseMap). Answers whether the map is " +
            "open, this game's own marker's place, and for each other player's hobbit its marker: the name shown, where it is on the map " +
            "and where the hobbit's position puts it, its facing against the hobbit's, and its tint.",
            (Func<string, Task<string>>)MapTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"open\": {\"type\": \"boolean\", \"description\": \"Open the map screen first.\"}, " +
            "\"close\": {\"type\": \"boolean\", \"description\": \"Close the map screen (after reporting).\"}}}");
    }

    private static async Task<string> MapTool(string argsJson)
    {
        JObject args = Args(argsJson);
        TotsGameStates states = Singleton<TotsGameStates>.Exists ? Singleton<TotsGameStates>.Instance : null;
        if (Bool(args, "open"))
        {
            if (states == null || states.InteractionGameState == null)
            {
                throw new InvalidOperationException("No game states (not in the world)");
            }

            if (RemotePlayerMapMarkers.Current == null)
            {
                states.InteractionGameState.OpenMap();
                for (int frame = 0; frame < 300 && RemotePlayerMapMarkers.Current == null; frame++)
                {
                    await UniTask.Yield();
                }
            }

            // A frame more, for the markers' first placing
            await UniTask.Yield();
            await UniTask.Yield();
        }

        RemotePlayerMapMarkers markers = RemotePlayerMapMarkers.Current;
        string report = Json(new
        {
            open = markers != null,
            remoteHobbits = RemotePlayer.All.Count,
            local = markers?.LocalReport(),
            markers = markers != null ? markers.Report().ToList() : null,
        });

        if (Bool(args, "close") && states != null && states.InteractionGameState != null)
        {
            states.InteractionGameState.CloseMap();
        }

        return report;
    }
}
