using System;
using System.Collections.Generic;
using System.Linq;
using TotS;
using TotS.Input;
using TotS.Items;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Animates a remote hobbit from its owner's animation state (backlog G-07, <see cref="HobbitAnimationState"/>).
///
/// The hobbit's own <see cref="CharacterAnimator"/> keeps running, as on the owner's game; this feeds it what it reads
/// there. Its speed and move mode come from the hobbit's <see cref="PlayerMovement"/>, which is switched off on a remote
/// hobbit (<c>RemotePlayer</c>) and so would say "standing" for ever: its fields are set here every frame from what
/// <see cref="RemoteHobbitMotion"/> shows. The hold, use and generic animations are handed to the animator as the
/// game's own code would, and so is the emote (A-15: <c>PlayEmoteItem</c>, as the emote wheel plays it; its sounds come
/// from the emote's animation events, which the hobbit's animator fires as on the owner's game). The tool in hand is a copy of the tool's model with nothing but its renderers
/// (<see cref="RemoteHeldTool"/>), placed in the hobbit's hand each frame as the game places a held tool.
///
/// <see cref="RemoteHobbitMotion"/> calls <see cref="Show"/> from its <c>LateUpdate</c>, after it placed the hobbit, with
/// the state of the moment it shows. The animator reads it in the next frame's update.
/// </summary>
public sealed class RemoteHobbitAnimation : MonoBehaviour
{
    private Player m_Player;
    private PlayerMovement m_Movement;
    private CharacterAnimator m_Animator;
    private CharacterArt m_Art;

    private bool m_HasApplied;
    private HobbitAnimationState m_Applied; // what the animator was given last
    private CharacterAnimator.GenericAnimationHandle m_Generic;
    private byte m_GenericNumber;
    private CharacterAnimator.EmoteAnimationHandle m_Emote;
    private byte m_EmoteNumber;
    private int m_ToolBlendParameter;
    private RemoteHeldTool m_Tool;
    private uint m_ToolType;
    private readonly Dictionary<long, int> m_TriggerCounts = new Dictionary<long, int>();
    private bool m_ParametersSeen;

    /// <summary>Animator parameters set from the owner's (A-06: cooking, A-07: fishing), and triggers fired.</summary>
    public int ParametersApplied { get; private set; }
    public int TriggersFired { get; private set; }

    /// <summary>Cross-fades played from the owner's (A-07: the fishing controller's), and the last one's state hash.</summary>
    public int CrossFadesPlayed { get; private set; }
    public int LastCrossFade { get; private set; }

    /// <summary>Values set on the tool's (the rod's) own animator from the owner's (A-07).</summary>
    public int ToolParametersApplied { get; private set; }

    /// <summary>The owner's cross-fades to a state this animator does not have (not played: Unity would only warn).</summary>
    public int CrossFadesSkipped { get; private set; }

    private static bool HasState(Animator animator, int stateHash)
    {
        for (int layer = 0; layer < animator.layerCount; layer++)
        {
            if (animator.HasState(layer, stateHash))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The owner's state shown last.</summary>
    public HobbitAnimationState State { get; private set; }

    /// <summary>The speed given to the animator last (metres a second).</summary>
    public float Speed { get; private set; }

    /// <summary>The tool shown in the hobbit's hand (its item type's name), or null.</summary>
    public string ToolShown => m_Tool != null ? m_Tool.Name : null;

    /// <summary>Generic animations started on this hobbit.</summary>
    public int GenericsStarted { get; private set; }

    /// <summary>Emotes started on this hobbit (A-15), and the last one's item type name.</summary>
    public int EmotesStarted { get; private set; }
    public string LastEmote { get; private set; }

    /// <summary>The emote this hobbit's animator plays now (its item type's name), or null.</summary>
    public string EmotePlaying => m_Animator != null && m_Animator.m_ActiveEmote != null && m_Animator.m_Emote != null ? m_Animator.m_ActiveEmote.name : null;

    // Every remote hobbit's animator ever made (instance IDs), for telling whose a stray one was (BUG-54)
    private static readonly HashSet<int> s_RemoteAnimators = new HashSet<int>();

    /// <summary>Whether the animator with this instance ID belonged to a remote hobbit.</summary>
    public static bool IsRemoteAnimator(int instanceId) => s_RemoteAnimators.Contains(instanceId);

    public void Setup(Player player)
    {
        m_Player = player;
        m_Movement = player.PlayerHub != null ? player.PlayerHub.PlayerMovement : player.GetComponent<PlayerMovement>();
        m_Animator = player.PlayerHub != null ? player.PlayerHub.Animator : player.GetComponentInChildren<CharacterAnimator>(true);
        m_Art = player.PlayerHub != null ? player.PlayerHub.Art : player.GetComponentInChildren<CharacterArt>(true);
        if (m_Movement != null)
        {
            m_Movement.m_SurfaceNormal = Vector3.up;
        }

        if (m_Animator != null)
        {
            s_RemoteAnimators.Add(m_Animator.GetInstanceID());
        }
    }

    /// <summary>
    /// What the hobbit does at the moment shown: its owner's animation state and the velocity it moves with there.
    /// </summary>
    public void Show(HobbitAnimationState state, Vector3 velocity)
    {
        if (m_Player == null)
        {
            return;
        }

        // The art sits at the hobbit's root, as PlayerMovement keeps it on the owner's game (UpdateArtPos, MoveAgent).
        // Player.Activate moves it by the prefab's art adjustment, which only PlayerMovement undoes.
        if (m_Art != null)
        {
            m_Art.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        Move(state, velocity);
        if (m_Animator != null && m_Animator.m_activated)
        {
            // Until the animator is up (its Start), nothing is handed to it; the first time after, everything is
            Animate(state);
            m_Applied = state;
            m_HasApplied = true;
        }

        ShowTool(state);
        State = state;
    }

    // What CharacterAnimator.UpdateSpeed reads from the hobbit's (switched off) PlayerMovement
    private void Move(HobbitAnimationState state, Vector3 velocity)
    {
        if (m_Movement == null)
        {
            return;
        }

        Speed = velocity.magnitude;
        m_Movement.m_AgentMovementVelocity = velocity;
        m_Movement.m_ArtMovementVelocity = velocity;
        m_Movement.m_DesiredVelocity = new Vector3(state.DesiredVelocity.x, 0f, state.DesiredVelocity.y);
        m_Movement.m_MoveMode = state.MoveMode;

        // The ground's slope under the hobbit, as PlayerMovement.DirectMove finds it (the animator leans on slopes)
        Vector3 normal = Vector3.up;
        if (Physics.Raycast(new Ray(transform.position + Vector3.up * 0.1f, Vector3.down), out RaycastHit hit, 1f, m_Movement.m_WalkableMask, QueryTriggerInteraction.Ignore))
        {
            normal = hit.normal;
        }

        m_Movement.m_SurfaceNormal = normal;
    }

    private void Animate(HobbitAnimationState state)
    {
        if (!m_HasApplied || state.HoldAnim != m_Applied.HoldAnim)
        {
            if (state.HoldAnim != 0)
            {
                m_Animator.Hold(null, state.HoldAnim, InputManager.HoldHand.Right);
            }
            else
            {
                m_Animator.Drop();
            }
        }

        if (!m_HasApplied || state.UseAnim != m_Applied.UseAnim)
        {
            if (state.UseAnim != 0)
            {
                m_Animator.Use(state.UseAnim);
            }
            else
            {
                m_Animator.EndUse();
            }
        }

        // A tool's blend between its hold and use poses: the tool sets it on the owner's game, nothing does here
        if (state.ToolBlendParameter != 0)
        {
            m_Animator.SetFloat(state.ToolBlendParameter, state.ToolBlend);
            m_ToolBlendParameter = state.ToolBlendParameter;
        }
        else if (m_ToolBlendParameter != 0)
        {
            m_Animator.SetFloat(m_ToolBlendParameter, 0f);
            m_ToolBlendParameter = 0;
        }

        // The owner's cooking parameters first: the generic animation's state machine reads them as it starts (A-06)
        if (!m_HasApplied || !AnimatorParameterLog.Same(state.Parameters, m_Applied.Parameters))
        {
            ApplyParameters(state);
        }

        if (state.GenericNumber != m_GenericNumber)
        {
            StopGeneric();
            m_GenericNumber = state.GenericNumber;
            if (state.HasGeneric && state.GenericStartState != 0)
            {
                m_Generic = m_Animator.PlayGenericAnimation("Remote hobbit", state.GenericLogicalState, state.GenericStartState, state.GenericLayer,
                    state.GenericBlend, (Vector3[])null, null, state.GenericCanMove);
                GenericsStarted++;
            }
        }

        if (state.EmoteNumber != m_EmoteNumber)
        {
            StopEmote();
            m_EmoteNumber = state.EmoteNumber;
            if (state.HasEmote)
            {
                EmoteItemType emote = HobbitAnimationState.FindEmote(state.Emote, m_Animator);
                if (emote != null)
                {
                    m_Emote = m_Animator.PlayEmoteItem(emote, state.EmoteCanMove);
                    EmotesStarted++;
                    LastEmote = emote.name;
                    Debug.Log($"Remote hobbit {name}: emote {emote.name} (#{state.EmoteNumber})"); // a player's choice: rare
                }
            }
        }
    }

    // The owner's emote ended (or another started): end ours if the animator still plays it (it may have ended by itself, or as
    // the hobbit moved off)
    private void StopEmote()
    {
        if (m_Emote != null && m_Animator != null && m_Animator.m_Emote == m_Emote)
        {
            m_Animator.PlayEmoteItem(null, true); // the game's own stop (ResetEmote), as the emote wheel's
        }

        m_Emote = null;
    }

    /// <summary>
    /// The animator values the owner's cooking (A-06) or fishing (A-07) set (<see cref="AnimatorParameterLog"/>): integers, bools
    /// and floats as they are there, each trigger the owner set since the last block (its count went up), and the owner's last
    /// cross-fade when it is a new one; on the hobbit's animator, or the shown tool's (the rod's) for a rod entry.
    /// </summary>
    private void ApplyParameters(HobbitAnimationState state)
    {
        if (!state.HasParameters)
        {
            m_TriggerCounts.Clear();
            m_ParametersSeen = false;
            return;
        }

        Animator art = m_Art != null ? m_Art.Animator : null;
        Animator tool = m_Tool != null ? m_Tool.Animator : null;
        foreach (AnimatorParameterLog.Entry entry in state.Parameters)
        {
            bool rod = AnimatorParameterLog.IsRod(entry.Kind);
            if (rod && tool == null)
            {
                continue;
            }

            long countKey = ((long)(byte)entry.Kind << 32) | (uint)entry.Hash;
            switch (AnimatorParameterLog.BaseKind(entry.Kind))
            {
                case AnimatorParameterLog.Kind.Int:
                    if (rod) { tool.SetInteger(entry.Hash, entry.Value); ToolParametersApplied++; }
                    else { m_Animator.SetInteger(entry.Hash, entry.Value); ParametersApplied++; }
                    break;

                case AnimatorParameterLog.Kind.Bool:
                    if (rod) { tool.SetBool(entry.Hash, entry.Value != 0); ToolParametersApplied++; }
                    else { m_Animator.SetBool(entry.Hash, entry.Value != 0); ParametersApplied++; }
                    break;

                case AnimatorParameterLog.Kind.Float:
                    if (rod) { tool.SetFloat(entry.Hash, entry.Value / 1000f); ToolParametersApplied++; }
                    else { m_Animator.SetFloat(entry.Hash, entry.Value / 1000f); ParametersApplied++; }
                    break;

                case AnimatorParameterLog.Kind.Trigger:
                {
                    bool known = m_TriggerCounts.TryGetValue(countKey, out int seen);
                    if (known ? entry.Value > seen : m_ParametersSeen)
                    {
                        if (rod) { tool.SetTrigger(entry.Hash); ToolParametersApplied++; }
                        else { m_Animator.SetTrigger(entry.Hash); }
                        TriggersFired++;
                    }

                    m_TriggerCounts[countKey] = entry.Value;
                    break;
                }

                case AnimatorParameterLog.Kind.CrossFade:
                {
                    int count = entry.Value >> 8;
                    bool known = m_TriggerCounts.TryGetValue(countKey, out int seen);
                    Animator target = rod ? tool : art;
                    if (target != null && (known ? count != seen : m_ParametersSeen))
                    {
                        if (HasState(target, entry.Hash))
                        {
                            target.CrossFadeInFixedTime(entry.Hash, (entry.Value & 0xFF) / 100f);
                            CrossFadesPlayed++;
                            LastCrossFade = entry.Hash;
                        }
                        else
                        {
                            CrossFadesSkipped++; // a state the game names but its animator lacks ("Fishing Action.FishingIdle"): it warns on the owner's game too
                        }
                    }

                    m_TriggerCounts[countKey] = count;
                    break;
                }
            }
        }

        m_ParametersSeen = true;
    }

    private void StopGeneric()
    {
        if (m_Generic != null)
        {
            m_Generic.Cancel(); // a handle that already ended is not in the animator any more: harmless
            m_Generic = null;
        }
    }

    private void ShowTool(HobbitAnimationState state)
    {
        if (state.Tool != m_ToolType)
        {
            m_ToolType = state.Tool;
            if (m_Tool != null)
            {
                m_Tool.Destroy();
                m_Tool = null;
            }

            ItemType toolType = HobbitAnimationState.FindToolType(state.Tool);
            if (toolType != null)
            {
                m_Tool = RemoteHeldTool.Create(toolType, transform);
            }
        }

        if (m_Tool != null)
        {
            m_Tool.Place(m_Art);
            m_Tool.SetPouring(state.Pouring);
        }
    }

    private void OnDestroy()
    {
        StopGeneric();
        StopEmote();
        if (m_Tool != null)
        {
            m_Tool.Destroy();
            m_Tool = null;
        }
    }
}

/// <summary>
/// The model of a tool in a remote hobbit's hand (G-07): the tool's prefab (<see cref="ToolAspect"/>) with only what
/// draws it left (renderers, particles), so it is no item, has no colliders and runs none of the game's scripts.
/// Placed each frame so the tool's handle is where the hobbit's hand holds it, as <c>Tool.HoldUpdated</c> places a
/// held tool (<c>Kinetic.SetPosition</c> with the handle).
/// </summary>
public sealed class RemoteHeldTool
{
    private GameObject m_Root;
    private Vector3 m_HandlePosition = Vector3.zero; // the handle in the tool's own space
    private Quaternion m_HandleRotation = Quaternion.identity;
    private InputManager.HoldHand m_Hand = InputManager.HoldHand.Right;
    private ParticleSystem m_Pouring;
    private bool m_IsPouring;

    public string Name { get; private set; }

    /// <summary>
    /// The tool's own animator (the rod's: its bend, cast and line pull, A-07), kept by the stripping, its events off (the scripts
    /// that would receive them are gone). Null for a tool without one.
    /// </summary>
    public Animator Animator { get; private set; }

    public static RemoteHeldTool Create(ItemType toolType, Transform owner)
    {
        ToolAspect aspect = toolType.GetAspect<ToolAspect>();
        GameObject prefab = aspect != null ? aspect.m_ToolPrefab : null;
        if (prefab == null)
        {
            return null;
        }

        // Built under an inactive parent, so none of the tool's scripts wake up before they are taken out
        GameObject parent = new GameObject("RemoteHeldTool (building)");
        parent.SetActive(false);
        RemoteHeldTool held = new RemoteHeldTool { Name = toolType.name };
        try
        {
            GameObject tool = UnityEngine.Object.Instantiate(prefab, parent.transform);
            tool.name = "Remote " + toolType.name;
            Transform root = tool.transform;

            Tool script = tool.GetComponentInChildren<Tool>(true);
            Transform handle = script != null && script.m_HoldHandle != null ? script.m_HoldHandle : root;
            held.m_HandleRotation = Quaternion.Inverse(root.rotation) * handle.rotation;
            held.m_HandlePosition = Quaternion.Inverse(root.rotation) * (handle.position - root.position);

            Holdable holdable = tool.GetComponentInChildren<Holdable>(true);
            if (holdable != null)
            {
                held.m_Hand = holdable.m_HoldHand;
            }

            string pouringPath = script is ToolWateringCan can && can.m_Pouring != null ? PathFrom(root, can.m_Pouring.transform) : null;

            StripToRenderers(tool);
            held.Animator = tool.GetComponentInChildren<Animator>(true);
            foreach (Animator animator in tool.GetComponentsInChildren<Animator>(true))
            {
                animator.fireEvents = false;
            }

            held.m_Root = tool;
            root.SetParent(owner, false);
            if (pouringPath != null)
            {
                Transform pouring = pouringPath.Length == 0 ? root : root.Find(pouringPath);
                held.m_Pouring = pouring != null ? pouring.GetComponent<ParticleSystem>() : null;
            }

            foreach (ParticleSystem particles in tool.GetComponentsInChildren<ParticleSystem>(true))
            {
                particles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            }

            Debug.Log($"Remote hobbit {owner.name}: shows the {toolType.name} in its {held.m_Hand} hand ({tool.GetComponentsInChildren<Renderer>(true).Length} renderers)");
            return held;
        }
        catch (Exception e)
        {
            Debug.LogWarning($"Remote hobbit {owner.name}: could not show the {toolType.name}: {e}");
            if (held.m_Root != null)
            {
                UnityEngine.Object.Destroy(held.m_Root);
            }

            return null;
        }
        finally
        {
            UnityEngine.Object.Destroy(parent);
        }
    }

    /// <summary>Puts the tool's handle where the hobbit's hand is (the art's prop location for the tool's hand).</summary>
    public void Place(CharacterArt art)
    {
        if (m_Root == null || art == null)
        {
            return;
        }

        Location hand = m_Hand switch
        {
            InputManager.HoldHand.Left => art.LeftHandPropLocation,
            InputManager.HoldHand.Right => art.RightHandPropLocation,
            _ => art.HoldPropLocation,
        };

        Quaternion rotation = hand.Rotation * Quaternion.Inverse(m_HandleRotation);
        m_Root.transform.SetPositionAndRotation(hand.Position - rotation * m_HandlePosition, rotation);
    }

    public void SetPouring(bool pouring)
    {
        if (m_Pouring == null || pouring == m_IsPouring)
        {
            return;
        }

        m_IsPouring = pouring;
        if (pouring)
        {
            m_Pouring.Play(true);
        }
        else
        {
            m_Pouring.Stop(true, ParticleSystemStopBehavior.StopEmitting);
        }
    }

    public void Destroy()
    {
        if (m_Root != null)
        {
            UnityEngine.Object.Destroy(m_Root);
            m_Root = null;
        }
    }

    // Takes out every component but the ones that draw: scripts, colliders, bodies, joints, sounds, obstacles, and the
    // tool's UI (the watering can carries a canvas for its tips). A
    // component another one requires ([RequireComponent], e.g. a Tool needs its Holdable) goes after it.
    private static void StripToRenderers(GameObject tool)
    {
        List<Component> remove = tool.GetComponentsInChildren<Component>(true).Where(ToRemove).ToList();
        for (int pass = 0; pass < 8 && remove.Count > 0; pass++)
        {
            List<Component> left = new List<Component>();
            foreach (Component component in remove)
            {
                if (component == null)
                {
                    continue;
                }

                if (IsRequiredByAnother(component, remove))
                {
                    left.Add(component);
                }
                else
                {
                    UnityEngine.Object.DestroyImmediate(component);
                }
            }

            remove = left;
        }

        // Anything still left (a requirement cycle): switch it off
        foreach (Component component in remove.Where(c => c != null))
        {
            if (component is Behaviour behaviour) { behaviour.enabled = false; }
            else if (component is Collider collider) { collider.enabled = false; }
        }
    }

    private static bool ToRemove(Component component)
    {
        return component is MonoBehaviour || component is Collider || component is Rigidbody || component is Joint || component is AudioSource ||
               component is UnityEngine.AI.NavMeshObstacle || component is Canvas || component is CanvasGroup || component is CanvasRenderer;
    }

    private static bool IsRequiredByAnother(Component component, List<Component> remaining)
    {
        Type type = component.GetType();
        foreach (Component other in remaining)
        {
            if (other == null || other == component || other.gameObject != component.gameObject)
            {
                continue;
            }

            foreach (RequireComponent require in other.GetType().GetCustomAttributes(typeof(RequireComponent), true).Cast<RequireComponent>())
            {
                if (Requires(require.m_Type0, type) || Requires(require.m_Type1, type) || Requires(require.m_Type2, type))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static bool Requires(Type required, Type type) => required != null && required.IsAssignableFrom(type);

    private static string PathFrom(Transform root, Transform t)
    {
        List<string> names = new List<string>();
        for (Transform x = t; x != null && x != root; x = x.parent)
        {
            names.Add(x.name);
        }

        names.Reverse();
        return string.Join("/", names);
    }
}
