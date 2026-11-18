using HarmonyLib;
using TotS;
using UniStorm;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// UniStorm (the game's sky and weather) follows one "player" transform, which it finds by tag or name when the
/// world starts, and parents its sound and effects objects to it. A remote hobbit is the game's player prefab, with
/// the same tag and name, so UniStorm can pick it; once that hobbit is destroyed UniStorm has lost its player and
/// throws every frame (BUG-56). These keep UniStorm on the local hobbit.
/// </summary>
[HarmonyPatch]
public static class UniStormSystem_Patches
{
    // UniStorm has found its player and is about to set itself up around it
    [HarmonyPatch(typeof(UniStormSystem), "InitializeUniStorm")]
    [HarmonyPrefix]
    private static void InitializeUniStorm_Prefix(UniStormSystem __instance)
    {
        FollowLocalHobbit(__instance, null);
    }

    // The local hobbit has arrived: UniStorm may have picked a remote one while it was missing
    [HarmonyPatch(typeof(PlayerManager), nameof(PlayerManager.RegisterPlayer))]
    [HarmonyPostfix]
    private static void RegisterPlayer_Postfix()
    {
        FollowLocalHobbit(UniStormSystem.Instance, null);
    }

    /// <summary>
    /// Called just before a remote hobbit is destroyed. If UniStorm follows it, UniStorm and the objects it parented
    /// to it move to the local hobbit, so they are not destroyed with it.
    /// </summary>
    internal static void BeforeRemoteHobbitDestroyed(Transform hobbit)
    {
        FollowLocalHobbit(UniStormSystem.Instance, hobbit);
    }

    /// <param name="leaving">A remote hobbit about to go, or null to look for any remote hobbit</param>
    private static void FollowLocalHobbit(UniStormSystem uniStorm, Transform leaving)
    {
        try
        {
            if (uniStorm == null || uniStorm.PlayerTransform == null)
            {
                return;
            }

            Transform followed = uniStorm.PlayerTransform;
            RemotePlayer remote = leaving == null ? followed.GetComponentInParent<RemotePlayer>() : null;
            Transform remoteHobbit = leaving != null
                ? (followed.IsChildOf(leaving) ? leaving : null)
                : (remote != null ? remote.transform : null);
            if (remoteHobbit == null)
            {
                return;
            }

            Player local = PlayerManager.Exists ? PlayerManager.Instance.ActivePlayer : null;
            if (local == null || local.GetComponent<RemotePlayer>() != null)
            {
                Debug.LogWarning($"UniStorm follows remote hobbit '{followed.name}' and there is no local hobbit to give it to yet.");
                return;
            }

            // The same part of the local hobbit (UniStorm finds the tagged child, "Collider"), or the hobbit itself
            Transform target = local.transform;
            string path = PathBelow(followed, remoteHobbit);
            if (path.Length > 0)
            {
                target = local.transform.Find(path) ?? local.transform;
            }

            Debug.Log($"UniStorm followed '{followed.name}' of remote hobbit '{remoteHobbit.name}'. Moving it to '{target.name}' of the local hobbit.");
            uniStorm.PlayerTransform = target;
            Reparent(uniStorm.m_SoundTransform, followed, target);
            Reparent(uniStorm.m_EffectsTransform, followed, target);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
        }
    }

    // "A/B/C" from root down to child; empty when they are the same
    private static string PathBelow(Transform child, Transform root)
    {
        string path = "";
        for (Transform t = child; t != null && t != root; t = t.parent)
        {
            path = path.Length == 0 ? t.name : t.name + "/" + path;
        }
        return path;
    }

    private static void Reparent(GameObject child, Transform from, Transform to)
    {
        if (child != null && child.transform.IsChildOf(from))
        {
            child.transform.SetParent(to, false);
            child.transform.localPosition = Vector3.zero;
        }
    }
}
