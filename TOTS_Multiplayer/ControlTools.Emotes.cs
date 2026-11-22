using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using TotS;

namespace Multiplayer;

/// <summary>
/// Emotes (A-15): what this game's hobbit and every remote hobbit play, the emotes there are, and an emote played as the
/// emote wheel plays one.
/// </summary>
internal static partial class ControlTools
{
    private static void RegisterEmotes(Action<IDictionary<string, object>> addTool)
    {
        Add(addTool, "emotes",
            "Emotes (A-15): the emote this game's hobbit plays and the one it sends, each remote hobbit's (the owner's sent, what its " +
            "animator plays, how many it started, the last) and the emote wheel's loadout; with list, every emote there is (names and hashes). Read only.",
            (Func<string, string>)EmotesTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"list\": {\"type\": \"boolean\", \"description\": \"Also every emote there is, and those this hobbit's animator can play.\"}}}",
            readOnly: true);

        Add(addTool, "test_emote",
            "TEST AID (A-15): play an emote on this game's hobbit as the emote wheel does (EmoteWheelUI.StartEmote: the animator's " +
            "PlayEmoteItem with canMove, the hand manager's stash of the tool, the emote counted), or stop the one playing as the wheel's " +
            "stop does. The others see it on this player's remote hobbit (multiplayer_emotes there).",
            (Func<string, string>)TestEmoteTool,
            "{\"type\": \"object\", \"properties\": {" +
            "\"emote\": {\"type\": \"string\", \"description\": \"An emote's name (part of it, e.g. Wave), or a slot of the wheel's loadout (0-7).\"}, " +
            "\"stop\": {\"type\": \"boolean\", \"description\": \"Stop the emote playing instead.\"}}}");
    }

    private static string EmotesTool(string argsJson)
    {
        bool list = argsJson != null && Bool(Args(argsJson), "list");
        TotS.Player local = TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) ? hobbit : null;
        CharacterAnimator animator = local != null ? local.Animator : null;
        RealtimeService.HobbitMovementService service = RealtimeService.HobbitMovementService.Local;

        List<object> remotes = new List<object>();
        foreach (RemotePlayer remote in RemotePlayer.All)
        {
            RemoteHobbitAnimation animation = remote != null ? remote.GetComponent<RemoteHobbitAnimation>() : null;
            if (animation == null)
            {
                continue;
            }

            HobbitAnimationState state = animation.State;
            remotes.Add(new
            {
                hobbit = remote.name,
                sent = state.HasEmote ? new { number = state.EmoteNumber, emote = EmoteName(state.Emote, animator), canMove = state.EmoteCanMove } : null,
                playing = animation.EmotePlaying,
                started = animation.EmotesStarted,
                last = animation.LastEmote,
            });
        }

        EmoteItemType[] loadout = Singleton<EmoteManager>.Exists ? Singleton<EmoteManager>.Instance.EmoteLoadout : null;
        EmoteItemType[] all = Singleton<EmoteManager>.Exists ? Singleton<EmoteManager>.Instance.AllEmotes : null;
        HobbitAnimationState sentState = service != null ? service.SentAnimation : default;
        return Json(new
        {
            local = new
            {
                playing = animator != null && animator.m_Emote != null && animator.m_ActiveEmote != null ? animator.m_ActiveEmote.name : null,
                canMove = animator != null && animator.m_Emote != null ? animator.m_Emote.CanMove : (bool?)null,
                sent = sentState.HasEmote ? new { number = sentState.EmoteNumber, emote = EmoteName(sentState.Emote, animator) } : null,
            },
            remotes,
            loadout = loadout?.Select(e => e != null ? e.name : null).ToList(),
            all = !list ? null : all?.Where(e => e != null).Select(e => new { name = e.name, hash = HobbitAnimationState.EmoteHash(e).ToString("x8"), state = e.StateName }).ToList(),
            animatorEmotes = list && animator != null && animator.m_Emotes != null ? animator.m_Emotes.Where(e => e != null).Select(e => e.name).ToList() : null,
        });
    }

    private static string EmoteName(uint hash, CharacterAnimator animator)
    {
        EmoteItemType emote = HobbitAnimationState.FindEmote(hash, animator);
        return emote != null ? emote.name : hash.ToString("x8");
    }

    private static string TestEmoteTool(string argsJson)
    {
        JObject args = Args(argsJson);
        if (!TotS.PlayerManager.TryGetActivePlayer(out TotS.Player hobbit) || hobbit.Animator == null)
        {
            throw new InvalidOperationException("No hobbit in the world");
        }

        if (Bool(args, "stop"))
        {
            // The wheel's stop (EmoteWheelUI: the hand manager's cancel, then the animator's)
            if (Singleton<PlayerHandManager>.Exists)
            {
                Singleton<PlayerHandManager>.Instance.CancelPlayerEmote(false);
            }

            hobbit.Animator.PlayEmoteItem(null, true);
            return EmotesTool(null);
        }

        string wanted = Str(args, "emote");
        if (string.IsNullOrEmpty(wanted))
        {
            throw new ArgumentException("emote or stop is required");
        }

        if (!Singleton<EmoteManager>.Exists)
        {
            throw new InvalidOperationException("No EmoteManager");
        }

        EmoteManager manager = Singleton<EmoteManager>.Instance;
        EmoteItemType emote = null;
        if (int.TryParse(wanted, out int slot))
        {
            if (slot < 0 || slot >= manager.EmoteLoadout.Length || manager.EmoteLoadout[slot] == null)
            {
                throw new ArgumentException($"The wheel's slot {slot} is empty or out of range");
            }

            emote = manager.EmoteLoadout[slot];
        }
        else
        {
            emote = manager.AllEmotes.FirstOrDefault(e => e != null && e.name.Equals(wanted, StringComparison.OrdinalIgnoreCase)) ??
                    manager.AllEmotes.FirstOrDefault(e => e != null && e.name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0);
            if (emote == null)
            {
                throw new ArgumentException($"No emote named like {wanted}: {string.Join(", ", manager.AllEmotes.Where(e => e != null).Select(e => e.name))}");
            }
        }

        // EmoteWheelUI.StartEmote(EmoteItemType), without the screen
        CharacterAnimator.EmoteAnimationHandle handle = hobbit.Animator.PlayEmoteItem(emote, true);
        if (handle != null && Singleton<PlayerHandManager>.Exists)
        {
            Singleton<PlayerHandManager>.Instance.AnimationBeginning(handle);
        }

        if (Singleton<TotS.Data.LookUpManager>.Instance.TryGetLookUpTableOfType<MiscReferenceDataLookup>(out MiscReferenceDataLookup table))
        {
            table.EmotePlayed(emote);
        }

        return EmotesTool(null);
    }
}
