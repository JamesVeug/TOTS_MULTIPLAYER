using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using RealtimeService;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Cutscenes;
using TotS.Timeline;
using UnityEngine;
using UnityEngine.Timeline;
using WW;

namespace Multiplayer;

/// <summary>Cutscenes (A-09): what this game plays and hides for it, what the game's own changes to the world it skipped, and what every other player watches.</summary>
internal static partial class ControlTools
{
    private static void RegisterCutscenes(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "cutscenes",
            "Cutscenes in a shared world (A-09): what this game plays now (a cutscene manager scene, a quest cutscene, the credits; the " +
            "night is multiplayer_status night), whether it hides the villagers and the other players' hobbits for it (a manager scene " +
            "only, this game only), how often it skipped the game's suppression of the villagers and a scene's time markers and reset " +
            "(no cutscene sets the shared clock), every villager's visibility and suppression here, every remote hobbit's hidden " +
            "renderers and name tag, what every other player watches (their tag), and the last events. definitions: the cutscene " +
            "manager's scenes with their locations, time and sun markers and clock reset.",
            (Func<string, string>)CutscenesTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"definitions\": {\"type\": \"boolean\", \"description\": \"Also list the cutscene manager's scenes (CutsceneManager.m_CutsceneDefinitions) with their markers.\"}}}",
            readOnly: true);
    }

    private static string CutscenesTool(string argsJson)
    {
        JObject args = Args(argsJson);
        float now = Time.realtimeSinceStartup;
        CutsceneSync.Watching local = CutsceneSync.Local;

        List<object> villagers = new List<object>();
        foreach (NpcSync.Villager villager in NpcSync.Villagers.Values)
        {
            NPCHub hub = NpcSync.HubOf(villager);
            BaseCharacterRenderers renderers = hub != null && hub.Art != null ? hub.Art.Renderers : null;
            int suppressValue = 0;
            try
            {
                suppressValue = villager.Lookup?.Data?.m_ScenarioEvaluator?.m_SupressNPCScenario?.GetValue() ?? 0;
            }
            catch (Exception)
            {
                // only for reading
            }

            villagers.Add(new
            {
                id = villager.Id,
                name = NpcSync.NameOf(villager),
                @out = hub != null,
                visible = renderers != null ? renderers.IsVisible : (bool?)null,
                hiddenForCutscene = renderers != null && renderers.m_VisibilityRequests.Any(r => r.Context == CutsceneSync.VisibilityContext),
                requests = renderers?.m_VisibilityRequests.Select(r => $"{r.Context} {(r.Visible ? "show" : "hide")} {r.Priority}").ToList(),
                suppressed = suppressValue > 0,
                frozen = villager.Frozen,
                animatorCulling = hub != null && hub.Art != null && hub.Art.Animator != null ? hub.Art.Animator.cullingMode.ToString() : null,
                position = hub != null ? Vector(hub.transform.position) : null,
            });
        }

        List<object> hobbits = new List<object>();
        foreach (RemotePlayer remote in RemotePlayer.All)
        {
            Renderer[] all = remote.GetComponentsInChildren<Renderer>(true);
            hobbits.Add(new
            {
                name = remote.PlayerName,
                userID = remote.UserID,
                position = Vector(remote.transform.position),
                renderers = all.Length,
                renderingOff = all.Count(r => r != null && r.forceRenderingOff),
                tag = remote.NameTag == null ? null : new { text = remote.NameTag.Text, visible = remote.NameTag.Visible, hiddenBecause = remote.NameTag.HiddenBecause },
                watching = CutsceneSync.PlayerOf(remote.UserID)?.Watching.ToString(),
            });
        }

        CutsceneService service = CutsceneService.Local;
        return Json(new
        {
            shared = WorldActionService.InSharedWorld,
            host = WorldActionService.LocalIsHost,
            local = new
            {
                kind = local.Kind.ToString(),
                name = local.IsWatching ? local.Name : null,
                text = local.ToString(),
                seconds = local.IsWatching ? R(now - CutsceneSync.LocalSince) : (float?)null,
                inNight = CutsceneSync.InNight,
                holdsPlayer = CutsceneSync.LocalHoldsPlayer,
            },
            hiding = CutsceneSync.Hiding,
            hiddenVillagers = CutsceneSync.HiddenVillagers,
            hiddenHobbitRenderers = CutsceneSync.HiddenHobbitRenderers,
            started = CutsceneSync.Started,
            scenesHidden = CutsceneSync.ScenesHidden,
            suppressionsSkipped = CutsceneSync.SuppressionsSkipped,
            timeMarkersSkipped = CutsceneSync.TimeMarkersSkipped,
            timeResetsSkipped = CutsceneSync.TimeResetsSkipped,
            lastTimeSkipped = CutsceneSync.LastTimeSkipped,
            players = CutsceneSync.Players.Select(p => new
            {
                p.PlayerName,
                p.UserID,
                kind = p.Watching.Kind.ToString(),
                cutscene = p.Watching.Name,
                seconds = R(now - p.Since),
            }).ToList(),
            packets = service == null ? null : new { service.Sent, service.Received, service.Unreadable },
            villagers,
            remoteHobbits = hobbits,
            history = CutsceneSync.History.Select(h => $"{h.Utc} {h.Text}").ToList(),
            definitions = Bool(args, "definitions") ? CutsceneDefinitions() : null,
        });
    }

    /// <summary>The cutscene manager's scenes: their locations and what their timelines do to the clock and the sun.</summary>
    private static object CutsceneDefinitions()
    {
        if (!Singleton<CutsceneManager>.TryGetInstance(out CutsceneManager manager) || manager == null || manager.m_CutsceneDefinitions == null)
        {
            return null;
        }

        return manager.m_CutsceneDefinitions.Select(d =>
        {
            CutsceneController controller = d.CutsceneControllerPrefab != null ? d.CutsceneControllerPrefab.GetComponent<CutsceneController>() : null;
            CutsceneResetDateTimeOverrides reset = d.CutsceneControllerPrefab != null ? d.CutsceneControllerPrefab.GetComponent<CutsceneResetDateTimeOverrides>() : null;
            List<string> timeMarkers = new List<string>();
            int sunMarkers = 0;
            double? duration = null;
            try
            {
                // The controller's own timeline, then each segment's (the long intro keeps its markers in its segments)
                List<(string where, UnityEngine.Playables.PlayableDirector director)> directors = new List<(string, UnityEngine.Playables.PlayableDirector)>();
                if (controller != null && controller.m_Director != null)
                {
                    directors.Add(("", controller.m_Director));
                }

                foreach (CutsceneSegmentController segment in controller != null && controller.m_Segements != null ? controller.m_Segements : Array.Empty<CutsceneSegmentController>())
                {
                    if (segment != null && segment.m_Director != null)
                    {
                        directors.Add((segment.name + " ", segment.m_Director));
                    }
                }

                foreach ((string where, UnityEngine.Playables.PlayableDirector director) in directors)
                {
                    TimelineAsset timeline = director.playableAsset as TimelineAsset;
                    if (timeline == null)
                    {
                        continue;
                    }

                    if (where.Length == 0)
                    {
                        duration = Math.Round(timeline.duration, 2);
                    }

                    IEnumerable<TrackAsset> tracks = timeline.GetOutputTracks();
                    if (timeline.markerTrack != null)
                    {
                        tracks = tracks.Concat(new[] { (TrackAsset)timeline.markerTrack });
                    }

                    foreach (TrackAsset track in tracks)
                    {
                        foreach (IMarker marker in track.GetMarkers())
                        {
                            if (marker is DateTimeOverrideMarker time)
                            {
                                string at;
                                try
                                {
                                    at = ClockService.Text(time.OverrideDateTime);
                                }
                                catch (Exception)
                                {
                                    at = "?";
                                }

                                timeMarkers.Add($"{where}{Math.Round(marker.time, 2)} s: {at}");
                            }
                            else if (marker is UniStormOverrideMarker)
                            {
                                sunMarkers++;
                            }
                        }
                    }
                }
            }
            catch (Exception e)
            {
                timeMarkers.Add("could not read the timeline: " + e.Message);
            }

            return new
            {
                name = d.CutsceneName,
                spawnPoint = d.CutsceneSpawnPoint != null ? Vector(d.CutsceneSpawnPoint.position) : null,
                locations = d.StreamingTriggerCutsceneNames,
                locationsRegistered = d.StreamingTriggerCutsceneNames?.Count(n => manager.m_StreamingTriggerCutsceneLookup.ContainsKey(n)),
                controller = d.CutsceneControllerPrefab != null ? d.CutsceneControllerPrefab.name : null,
                loadsPlayerArt = controller != null && controller.m_LoadPlayerArt,
                duration,
                timeMarkers,
                sunMarkers,
                clockReset = reset == null ? null : reset.m_ResetToPreviousDateTimeValue ? "to the time it started at" : "to " + ClockService.Text(reset.m_DateTimeResetValue),
            };
        }).ToList();
    }
}
