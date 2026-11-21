using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using RealtimeService;
using TotS;
using TotS.Character.NPCCharacter;
using TotS.Character.NPCCharacter.Scheduling;
using TotS.Scenarios;
using TotS.UI;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A shop counter's service bell in a shared world (BUG-72). Ringing it (<c>ServiceBell</c>'s Use while its shopkeeper is not at
/// the counter) adds a runtime calendar event to the villager's schedule; its activities bring the villager to the counter, and
/// the counter's <c>ServiceBellShopKeeperSequence</c> fades the screen out (at the ring itself), waits until the villager keeps
/// the shop, fades in and starts the villager's dialogue. On a game that does not drive the villager (A-02) that event never
/// runs, so before this the screen stayed black. Now a ring is a talk (<see cref="NpcTalkHandler"/>, one talker per villager):
/// <list type="bullet">
/// <item>A villager another player talks to, or a guest at another player's meal, is refused at once: its bell's prompt is
/// greyed (<see cref="IsAvailable"/>) and a press plays the failed sound; nothing fades.</item>
/// <item>The host's ring runs and holds the villager from that moment; a client asks the host and rings only when granted.</item>
/// <item>The ringing game drives the villager from the ring (<see cref="Holds"/>) to the end of the dialogue the bell starts, so
/// the bell's activities and the dialogue run there and every other game shows them.</item>
/// <item>If no dialogue has started <see cref="NoDialogueSeconds"/> after the ring, the ring is given up: the bell is reset, the
/// screen comes back, and the villager goes back to the host.</item>
/// </list>
/// </summary>
public static class NpcBells
{
    /// <summary>A ring whose dialogue has not started this long after it is given up (the game's own takes a few seconds).</summary>
    public const float NoDialogueSeconds = 20f;

    /// <summary>A client's ring waiting for the host's answer.</summary>
    public sealed class RingContext
    {
        public ServiceBell Bell;
        public Interactable Sender;
        public Interactable.QuickInteractingArgs Args;
        public string Npc;
    }

    public sealed class Hold
    {
        public ServiceBell Bell;
        public string NpcName;
        public float Since;
        public bool DialogueStarted;
        public bool NoShopkeeper;
    }

    // Villager ID → this game's ring of its bell: this game drives the villager until the dialogue the bell starts is over
    private static readonly Dictionary<string, Hold> s_Holds = new Dictionary<string, Hold>();

    // Villagers whose ring was given up here: the bell's sequence may still try to start the dialogue later
    private static readonly HashSet<string> s_GivenUp = new HashSet<string>();

    // The game's own ring runs for a granted request (its prefix lets it through)
    [ThreadStatic] private static bool s_Granting;

    public static IReadOnlyDictionary<string, Hold> Holds => s_Holds;

    /// <summary>
    /// TEST AID (multiplayer_test_bell fault): the next ring of this villager's bell on this game never gets its shopkeeper (the
    /// game's registration at the counter is skipped while the ring holds it), so the bell's sequence never fades in or starts its
    /// dialogue: what the watchdog is for.
    /// </summary>
    public static string TestNoShopkeeper;

    public static int Rung { get; private set; }
    public static int RefusedOwn { get; private set; }
    public static int Requested { get; private set; }
    public static int Granted { get; private set; }
    public static int Refused { get; private set; }
    public static int GivenUp { get; private set; }
    public static int DialoguesSkipped { get; private set; }
    public static string LastEvent { get; private set; } = "";

    private static int LocalActor => WorldActionService.LocalActorNumber;

    private static string LocalName => WorldActionService.PlayersInRoom().FirstOrDefault(p => p.ActorID == LocalActor)?.Name ?? "this player";

    public static bool IsHeld(string id) => id != null && s_Holds.ContainsKey(id);

    // ------------------------------------------------------------------ the game's side

    /// <summary>
    /// Prefix of <c>ServiceBell.IsNPCAvailableForServiceBellScenario</c> (the bell's prompt and press): the game reads the
    /// villager's current scenario, which a puppet does not have (it threw <c>NullReferenceException</c> on a client). For a
    /// puppet, or a villager with no scenario yet, the bell is available unless another player talks to the villager or holds it
    /// at their meal; the host checks its own villager when it decides. Returns whether the game's own check should run.
    /// </summary>
    public static bool IsAvailable(ServiceBell bell, ref bool result)
    {
        NPCHub hub = bell != null && bell.m_NPCConfig != null && Singleton<NPCManager>.Exists ? Singleton<NPCManager>.Instance.GetNPC(bell.m_NPCConfig) : null;
        if (hub == null)
        {
            return true;
        }

        NpcSync.Villager villager = NpcSync.Shared && NpcSync.TryGetVillager(bell.m_NPCConfig.ID, out NpcSync.Villager v) ? v : null;
        IScenario current = hub.ScenarioReceiver != null ? hub.ScenarioReceiver.CurrentScenario : null;
        if (current != null && (villager == null || !villager.Frozen))
        {
            return true;
        }

        result = villager == null || (!NpcSync.TalkedToByOther(villager.Id, out _) && !NpcSync.AtOthersMeal(villager.Id, out _));
        return false;
    }

    /// <summary>
    /// Prefix of the bell's Use (<c>ServiceBell</c>'s <c>QuickInteractEnd</c>, Used) in a shared world: refused at once for a
    /// villager another player talks to or holds at a meal; the host's ring runs and holds the villager; a client asks the host.
    /// Returns whether the game's own ring should run.
    /// </summary>
    public static bool BeforeRing(ServiceBell bell, Interactable sender, Interactable.QuickInteractingArgs args)
    {
        if (s_Granting || bell == null || bell.m_NPCConfig == null || !NpcSync.Shared)
        {
            return true;
        }

        if (!NpcSync.TryGetVillager(bell.m_NPCConfig.ID, out NpcSync.Villager villager))
        {
            return true;
        }

        string npcName = NameOf(villager, bell);
        if (NpcSync.TalkedToByOther(villager.Id, out NpcSync.Talker talker))
        {
            Refuse($"{npcName}: {talker.Name} is talking to them");
            return false;
        }

        if (NpcSync.AtOthersMeal(villager.Id, out NpcSync.Talker holder))
        {
            Refuse($"{npcName}: a guest at {holder.Name}'s shared meal");
            return false;
        }

        NpcTalkAction start = new NpcTalkAction
        {
            Kind = NpcTalkAction.Op.Start, Via = NpcTalkAction.Route.Bell, Npc = villager.Id, NpcName = npcName, Actor = LocalActor, ActorName = LocalName,
        };
        if (WorldActionService.LocalIsHost)
        {
            // The host's ring holds the villager from the ring: a client's talk or ring arriving meanwhile is refused
            Rung++;
            NpcSync.SetTalker(villager.Id, npcName, LocalActor, LocalName);
            HoldFor(villager, bell, npcName);
            NpcTalkHandler.AnnounceStart(start);
            Note($"This player rang {npcName}'s bell.");
            return true;
        }

        RingContext context = new RingContext { Bell = bell, Sender = sender, Args = args, Npc = villager.Id };
        if (WorldActionService.Request(WorldActionKind.NpcTalk, "", NpcTalkHandler.AreaName, NpcSync.TargetOf(villager.Id, NpcTalkAction.Op.Start), start.Serialize(), context))
        {
            Requested++;
            Note($"Asked the host to ring {npcName}'s bell.");
        }

        return false;
    }

    /// <summary>The host granted this game's ring: this game drives the villager from now and the game's own ring runs.</summary>
    public static void RunGranted(RingContext context, NpcTalkAction talk)
    {
        Granted++;
        if (context.Bell == null || !NpcSync.TryGetVillager(talk.Npc, out NpcSync.Villager villager))
        {
            NpcTalkHandler.EndTalk(talk.Npc, null);
            return;
        }

        Rung++;
        HoldFor(villager, context.Bell, talk.NpcName);
        Note($"The host granted the ring: {talk.NpcName} comes to the counter on this game.");
        s_Granting = true;
        try
        {
            ((Interactable.IVerbQuickInteract)context.Bell).QuickInteractEnd(context.Sender, Holdable.QuickUsingEndReason.Used, context.Args);
        }
        catch (Exception e)
        {
            Debug.LogError($"[NPCs] {talk}: the game's ring failed: {e}");
        }
        finally
        {
            s_Granting = false;
        }
    }

    /// <summary>The host refused this game's ring: nothing has happened here (no fade, the bell as it was).</summary>
    public static void OnRefused(NpcTalkAction talk, string why)
    {
        Refused++;
        Note($"This player's ring for {talk?.NpcName ?? "a villager"} was refused: {why}.");
        CookingSync.PlayFailedSound();
    }

    private static void Refuse(string why)
    {
        RefusedOwn++;
        Note($"{why}; this player's ring is refused.");
        CookingSync.PlayFailedSound();
    }

    private static void HoldFor(NpcSync.Villager villager, ServiceBell bell, string npcName)
    {
        s_GivenUp.Remove(villager.Id);
        bool fault = TestNoShopkeeper != null && TestNoShopkeeper == villager.Id;
        TestNoShopkeeper = fault ? null : TestNoShopkeeper;
        s_Holds[villager.Id] = new Hold { Bell = bell, NpcName = npcName, Since = Time.realtimeSinceStartup, NoShopkeeper = fault };
        NpcSync.TakeForBell(villager);
    }

    /// <summary>Prefix of <c>BuySellController.RegisterShopkeep</c>: false while a test-faulted ring holds the villager here.</summary>
    public static bool AllowShopkeeper(NPCHub hub)
    {
        if (s_Holds.Count == 0 || hub == null)
        {
            return true;
        }

        NpcSync.Villager villager = NpcSync.VillagerOf(hub);
        if (villager != null && s_Holds.TryGetValue(villager.Id, out Hold hold) && hold.NoShopkeeper)
        {
            Note($"TEST: {hold.NpcName} does not take the counter (multiplayer_test_bell fault).");
            return false;
        }

        return true;
    }

    /// <summary>A dialogue of this game took the villager: the ring's dialogue has started.</summary>
    public static void OnDialogueStarted(string id)
    {
        if (s_Holds.TryGetValue(id, out Hold hold) && !hold.DialogueStarted)
        {
            hold.DialogueStarted = true;
            Note($"{hold.NpcName}: the bell's dialogue started {Time.realtimeSinceStartup - hold.Since:0.0} s after the ring.");
        }
    }

    /// <summary>The dialogue of this game with the villager is over: so is the ring.</summary>
    public static bool OnDialogueEnded(string id) => s_Holds.Remove(id);

    /// <summary>
    /// Prefix of <c>NPCDialogue.ForceStartRootDialogue</c> (only the bell's sequence calls it): skipped for a villager whose ring was
    /// given up here, so a sequence that ends late does not start a dialogue without the talk.
    /// </summary>
    public static bool BeforeForceStartRootDialogue(NPCDialogue dialogue)
    {
        if (!NpcSync.Shared || dialogue == null)
        {
            return true;
        }

        NpcSync.Villager villager = NpcSync.VillagerOf(dialogue.m_Hub);
        if (villager == null || IsHeld(villager.Id) || !s_GivenUp.Remove(villager.Id))
        {
            return true;
        }

        DialoguesSkipped++;
        Note($"{villager.Id}: the bell's dialogue came after its ring was given up here; skipped.");
        return false;
    }

    /// <summary>Every frame in a shared world: a ring whose dialogue has not started in time is given up.</summary>
    public static void Tick(float now)
    {
        if (s_Holds.Count == 0)
        {
            return;
        }

        foreach (KeyValuePair<string, Hold> pair in s_Holds.Where(p => !p.Value.DialogueStarted && now - p.Value.Since > NoDialogueSeconds).ToList())
        {
            GiveUp(pair.Key, pair.Value, $"no dialogue {NoDialogueSeconds:0} s after the ring");
        }
    }

    private static void GiveUp(string id, Hold hold, string why)
    {
        s_Holds.Remove(id);
        s_GivenUp.Add(id);
        GivenUp++;
        try
        {
            hold.Bell?.CompleteInteraction();
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[NPCs] {id}: resetting its bell threw: {e.Message}");
        }

        ShowScreen();
        Note($"{hold.NpcName}: the ring is given up ({why}); the bell is reset and the screen shown.");
        NpcSync.GiveBack(id, "its ring here was given up");
    }

    /// <summary>
    /// Whether the game's <c>ScreenFader</c> may be touched: its type initializer reads the game's UI, so a first touch before that
    /// exists (the main menu, a status read at start-up) breaks the fader, and every fade, for the rest of the session.
    /// </summary>
    public static bool FaderReady =>
        Singleton<SystemManager>.Exists && Singleton<SystemManager>.Instance.GameUI != null && Singleton<SystemManager>.Instance.GameUI.FadeOverlay != null;

    /// <summary>The screen as the game's fader has it, for the control tools (null before the game's UI exists).</summary>
    public static string ScreenState()
    {
        if (!FaderReady)
        {
            return null;
        }

        try
        {
            return FaderState();
        }
        catch (Exception e)
        {
            return "unknown: " + e.Message;
        }
    }

    // The fader is touched only in methods of their own, compiled when first called (after FaderReady): the JIT may initialise
    // a class whose static field an inlined getter reads while it compiles the caller
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string FaderState() => ScreenFader.IsFadedOut ? "faded out (black)" : ScreenFader.IsActive ? "fading" : "shown";

    /// <summary>The bell's fade is undone (a ring given up, or this game leaving the room in the middle of one).</summary>
    private static void ShowScreen()
    {
        if (!FaderReady)
        {
            return;
        }

        try
        {
            FadeIn();
        }
        catch (Exception e)
        {
            Debug.LogWarning("[NPCs] Could not show the screen again: " + e.Message);
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void FadeIn()
    {
        if (ScreenFader.IsActive)
        {
            ScreenFader.ShowScreen();
        }
        else if (ScreenFader.IsFadedOut)
        {
            ScreenFader.StartFadeIn(0.5f);
        }
    }

    /// <summary>
    /// This game left shared play: every villager is its own again, so a ring under way goes on with the game's own code (its
    /// villager is no longer a puppet); only the holds are forgotten.
    /// </summary>
    public static void Clear()
    {
        s_Holds.Clear();
        s_GivenUp.Clear();
    }

    /// <summary>The bells being touched show their prompt greyed while another player talks to their villager.</summary>
    public static void RefreshTips()
    {
        try
        {
            foreach (ServiceBell bell in UnityEngine.Object.FindObjectsOfType<ServiceBell>())
            {
                if (bell.m_InteractionTips != null && bell.m_InteractionTips.Active && bell.m_InteractionTip != null)
                {
                    bell.m_InteractionTip.Enabled = bell.CanInteractWithServiceBell();
                }
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[NPCs] Could not refresh a bell's prompt: " + e.Message);
        }
    }

    /// <summary>The host deciding a client's ring: the host's own villager must be free for the bell (calendar or nothing), as the game checks.</summary>
    public static string BusyOnHost(string id)
    {
        if (!NpcSync.TryGetVillager(id, out NpcSync.Villager villager) || villager.Frozen)
        {
            return null;
        }

        NPCHub hub = NpcSync.HubOf(villager);
        IScenario current = hub != null && hub.ScenarioReceiver != null ? hub.ScenarioReceiver.CurrentScenario : null;
        return current != null && current.GetValue() > 1 ? $"{NpcSync.NameOf(villager)} is busy ({current})" : null;
    }

    private static string NameOf(NpcSync.Villager villager, ServiceBell bell)
    {
        NPCHub hub = NpcSync.HubOf(villager);
        if (hub != null)
        {
            return NpcSync.NameOf(villager);
        }

        return bell.m_NPCConfig != null ? bell.m_NPCConfig.name : villager.Id;
    }

    private static void Note(string text)
    {
        LastEvent = text;
        NpcSync.Note(text);
    }
}
