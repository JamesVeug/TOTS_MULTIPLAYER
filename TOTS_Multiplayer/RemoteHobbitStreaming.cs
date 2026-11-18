using System;
using System.Collections.Generic;
using System.Linq;
using TotS;
using TotS.Streaming;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// Whether a remote hobbit loads the world's areas around it, and the game's streaming zones it is inside (G-06).
///
/// The game streams around any collider whose <see cref="GameCollider.StreamingAgent"/> is set: a <see cref="StreamingTrigger"/>
/// counts such colliders and keeps its zone's scenes loaded while the count is above zero. The player prefab's
/// <see cref="PlayerCollider"/> has one, so a remote hobbit streams like the local one unless it is taken away.
///
/// - **On the host it is kept** (decided in G-06, <c>docs/systems/14-authority-and-areas.md</c>): the host then has
///   every area a player stands in loaded and decides for it. Measured cheap: three remote hobbits in far corners
///   added 12 tiles to the host's 4 for about 0.1-0.2 GB and no frame-rate change.
/// - **On a client it is taken away**: a client decides nothing, and the areas around other players would only cost
///   it memory and need updates.
///
/// Sits on the hobbit's PlayerCollider object, so it hears the same trigger enters and exits as the streaming
/// triggers do. Unity sends no OnTriggerExit for a collider that is destroyed or switched off, so a hobbit removed
/// inside a zone would leave that zone counted, and its scenes loaded, for good (BUG-57, seen in G-06 after three test
/// bots left). When the hobbit goes, this takes it out of every zone it is still in, as the trigger's own exit would.
/// </summary>
public class RemoteHobbitStreaming : MonoBehaviour
{
    private readonly HashSet<StreamingTrigger> m_Triggers = new HashSet<StreamingTrigger>();
    private Collider[] m_Colliders = Array.Empty<Collider>();
    private string m_HobbitName = "";

    /// <summary>The hobbit loads areas around it (its PlayerCollider kept its streaming agent).</summary>
    public bool Streams { get; private set; }

    /// <summary>Streaming triggers that counted this hobbit and have not seen it leave.</summary>
    public int ZonesInside => m_Triggers.Count(t => t != null);

    /// <summary>Zones this hobbit was taken out of when it went (its last removal).</summary>
    public int ZonesReleased { get; private set; }

    /// <summary>
    /// Decides for a remote hobbit that has not woken up yet (its PlayerCollider has entered no trigger), so taking the
    /// agent away here can never leave a trigger counting it.
    /// </summary>
    public static RemoteHobbitStreaming Setup(Player hobbit, bool localIsHost)
    {
        PlayerCollider collider = hobbit.GetComponentInChildren<PlayerCollider>(true);
        if (collider == null)
        {
            Debug.LogWarning($"Remote hobbit {hobbit.name}: no PlayerCollider found, so streaming is left as the prefab has it");
            return null;
        }

        RemoteHobbitStreaming streaming = collider.gameObject.AddComponent<RemoteHobbitStreaming>();
        streaming.m_Colliders = collider.GetComponents<Collider>();
        streaming.m_HobbitName = hobbit.name;
        streaming.Streams = localIsHost && Configs.Debug_HostStreamsForRemoteHobbits && collider.m_StreamingAgent != null;
        if (!streaming.Streams)
        {
            collider.m_StreamingAgent = null;
        }

        return streaming;
    }

    /// <summary>Names the hobbit in this component's log lines (the hobbit is renamed after its player).</summary>
    public void SetName(string hobbitName)
    {
        m_HobbitName = hobbitName;
    }

    // Same condition as StreamingTrigger.OnTriggerEnter: it counts this collider only while the agent is set
    private void OnTriggerEnter(Collider other)
    {
        if (Streams && other.TryGetComponent(out StreamingTrigger trigger))
        {
            m_Triggers.Add(trigger);
        }
    }

    private void OnTriggerExit(Collider other)
    {
        if (other.TryGetComponent(out StreamingTrigger trigger))
        {
            m_Triggers.Remove(trigger);
        }
    }

    // Runs when the hobbit is destroyed or switched off. If it is switched on again Unity sends the enters again.
    private void OnDisable()
    {
        int released = 0;
        foreach (StreamingTrigger trigger in m_Triggers)
        {
            // A trigger switched off meanwhile has already zeroed its count (StreamingTrigger.OnDisable);
            // one that is no longer touching this hobbit has lost it some other way and must not lose another agent.
            if (trigger == null || !trigger.isActiveAndEnabled || !Touches(trigger.m_Trigger))
            {
                continue;
            }

            trigger.m_TriggerCount = Math.Max(0, trigger.m_TriggerCount - 1);
            released++;
        }

        m_Triggers.Clear();
        ZonesReleased = released;
        if (released > 0)
        {
            Debug.Log($"Remote hobbit {m_HobbitName}: left {released} streaming zone(s) as it went, so their scenes can unload");
        }
    }

    private bool Touches(Collider trigger)
    {
        if (trigger == null)
        {
            return false;
        }

        foreach (Collider own in m_Colliders)
        {
            if (own == null || !own.bounds.Intersects(trigger.bounds))
            {
                continue;
            }

            // ComputePenetration needs a convex shape on one side; a concave mesh trigger is judged by its bounds
            bool concave = trigger is MeshCollider mesh && !mesh.convex;
            if (concave || Physics.ComputePenetration(own, own.transform.position, own.transform.rotation,
                    trigger, trigger.transform.position, trigger.transform.rotation, out _, out _))
            {
                return true;
            }
        }

        return false;
    }
}
