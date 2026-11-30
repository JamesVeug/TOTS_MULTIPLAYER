using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RealtimeService;
using TotS;
using TotS.Audio;
using TotS.Garden;
using TotS.Input;
using TotS.Items;
using TotS.Streaming;
using TotS.Styling;
using UnityEngine;
using GameInventory = TotS.Inventory.Inventory;
using GameInventoryManager = TotS.Inventory.InventoryManager;

namespace Multiplayer;

/// <summary>Where a placeable item is, as the last decided decorating action left it (backlog G-18).</summary>
public sealed class DecorWhere
{
    public enum Place : byte
    {
        /// <summary>Placed in the world at <see cref="Position"/>, standing on <see cref="ParentId"/> (0: on the ground or a wall).</summary>
        World = 1,

        /// <summary>In a household inventory (<see cref="Inventory"/>).</summary>
        Stored = 2,

        /// <summary>In a player's hand (<see cref="Actor"/>): taken out of a household inventory and not placed yet.</summary>
        Hand = 3,
    }

    public Place Kind = Place.World;
    public Vector3 Position;
    public Quaternion Rotation = Quaternion.identity;
    public ulong ParentId;

    /// <summary>The item's display state (a painting on a wall or on the ground, a meal's look), or -1.</summary>
    public int Display = -1;

    public string Inventory = "";
    public int Actor;

    public void Write(BinaryWriter writer)
    {
        writer.Write(Position.x);
        writer.Write(Position.y);
        writer.Write(Position.z);
        writer.Write(Rotation.x);
        writer.Write(Rotation.y);
        writer.Write(Rotation.z);
        writer.Write(Rotation.w);
        writer.Write(ParentId);
        writer.Write(Display);
    }

    public static DecorWhere Read(BinaryReader reader)
    {
        return new DecorWhere
        {
            Kind = Place.World,
            Position = new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            Rotation = new Quaternion(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
            ParentId = reader.ReadUInt64(),
            Display = reader.ReadInt32(),
        };
    }

    public override string ToString() => Kind switch
    {
        Place.World => $"({Position.x:0.00}, {Position.y:0.00}, {Position.z:0.00}) yaw {Rotation.eulerAngles.y:0.0}°" + (ParentId != 0 ? $" on item {ParentId}" : ""),
        Place.Stored => $"in the {Inventory}",
        _ => $"in the hand of actor {Actor}",
    };
}

/// <summary>
/// What the three decorating actions share (backlog G-18, <c>docs/systems/16-world-actions.md</c>, Decorating): which items
/// they cover, the area a place belongs to, putting an item at a place or into an inventory with the game's own calls, the
/// table of items in players' hands, and the last decided place of every item.
/// <list type="bullet">
/// <item><b>Take</b> (<see cref="DecorTakeHandler"/>, global): a placeable out of a household inventory into a player's hand.
/// The host decides (the first to ask gets it); a client asks and takes nothing until the answer.</item>
/// <item><b>Place</b> (<see cref="DecorPlaceHandler"/>, the area's authority): an item from a hand, or a placed one, to a
/// place in the world. The player's own game has already put it there (the item is in its hand: no one else can act on it,
/// or it is a move, where the last decided move wins).</item>
/// <item><b>Stash</b> (<see cref="DecorStashHandler"/>, global): an item from a hand or the world back into a household
/// inventory. The host decides; the player's own game has already put it away.</item>
/// </list>
/// </summary>
public static class DecorSync
{
    /// <summary>The area name of a place in no streamed area (every game shows it; the host decides it).</summary>
    public const string UnstreamedName = "outside the streamed world";

    // Items in a player's hand: taken out of a household inventory and not placed yet (every game, from the take results)
    private static readonly Dictionary<ulong, DecorWhere> s_Hands = new Dictionary<ulong, DecorWhere>();

    // The last decided place of every item a decorating result named (every game)
    private static readonly Dictionary<ulong, DecorWhere> s_LastKnown = new Dictionary<ulong, DecorWhere>();

    private static float s_NextTick;

    /// <summary>While this mod applies a result or ends this player's own move for one: the hooks send nothing.</summary>
    public static bool Applying { get; private set; }

    /// <summary>While a granted take runs the game's own <c>DecorationUtils.UnstashAndDecorate</c>.</summary>
    public static bool Granting { get; set; }

    public static int ChainsSkipped { get; private set; }
    public static int MovesEnded { get; private set; }
    public static int ReturnedForLeavers { get; private set; }
    public static string LastAction { get; set; } = "";
    public static string LastRefusal { get; set; } = "";

    public static IReadOnlyDictionary<ulong, DecorWhere> Hands => s_Hands;

    /// <summary>Every item a decorating result named here (the keys of the last decided places).</summary>
    public static List<ulong> KnownIds => s_LastKnown.Keys.ToList();

    public static int LocalActor => WorldActionService.LocalActorNumber;

    // ------------------------------------------------------------------ which items

    public static bool Shared => WorldActionService.InSharedWorld;

    /// <summary>
    /// The items decorating shares: placeables, except seeds and plants (planting is G-17's) and anything during a shared
    /// meal (left to each game).
    /// </summary>
    public static bool Handles(Item item)
    {
        if (item?.ItemType == null || item.ItemType.HasAspect<SeedAspect>() || item.ItemType.HasAspect<GardenableAspect>())
        {
            return false;
        }

        return !InSharedMeal;
    }

    public static bool InSharedMeal =>
        Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates states) && states?.SharedMealState != null &&
        (states.SharedMealState.Enabled || states.SharedMealState.IsAwake);

    public static Item FindItem(ulong id) => ForagePickHandler.FindItem(id);

    public static string NameOf(Item item)
    {
        if (item?.ItemType == null)
        {
            return "?";
        }

        try
        {
            string name = item.ItemType.DisplayName();
            return string.IsNullOrEmpty(name) ? item.ItemType.name : name;
        }
        catch (Exception)
        {
            return item.ItemType.name;
        }
    }

    public static string NameOf(ulong id) => FindItem(id) is Item item ? $"{NameOf(item)} ({id})" : $"item {id}";

    private static GameInventoryManager Manager => GameInventoryManager.TryGetInstance(out GameInventoryManager manager) ? manager : null;

    public static GameInventory FindInventory(string id) => StorageMoveHandler.Find(Manager, id);

    public static bool IsHousehold(GameInventory inventory) => Manager is GameInventoryManager manager && StorageMoveHandler.IsHousehold(manager, inventory);

    /// <summary>The inventory of this game that holds the item, or null.</summary>
    public static GameInventory InventoryOf(Item item) =>
        item != null && Manager is GameInventoryManager manager && manager.TryGetInventory(item, out GameInventory inventory) ? inventory : null;

    // ------------------------------------------------------------------ places and areas

    /// <summary>The item's placeable, when it is shown in the world here.</summary>
    public static Placeable PlaceableOf(Item item)
    {
        GameObject shown = item?.ContextGameObject;
        return shown != null && item.CurrentContext == PlaceableAspect.ContextId ? shown.GetComponent<Placeable>() : null;
    }

    /// <summary>Where a shown placeable is now: its root's position and rotation, what it stands on, its display state.</summary>
    public static DecorWhere WhereNow(Placeable placeable)
    {
        Kinetic kinetic = placeable.Kinetic;
        Transform root = kinetic != null ? kinetic.transform : placeable.transform;
        Kinetic parent = kinetic != null ? kinetic.Parent : null;
        return new DecorWhere
        {
            Kind = DecorWhere.Place.World,
            Position = root.position,
            Rotation = root.rotation,
            ParentId = ItemIdOf(parent),
            Display = placeable.DisplayState != null ? placeable.DisplayState.StateIndex : -1,
        };
    }

    internal static ulong ItemIdOf(Kinetic kinetic)
    {
        Item item = kinetic != null && kinetic.Hub != null && kinetic.Hub.ItemComponent != null ? kinetic.Hub.ItemComponent.Item : null;
        return item != null ? (ulong)item.ID : 0UL;
    }

    /// <summary>
    /// The area a place belongs to, as the game assigns it (<c>Kinetic</c>: its parent's scene, else the streamed scene at
    /// the position). Empty key: in no streamed area.
    /// </summary>
    public static void AreaAt(DecorWhere at, out string key, out string name)
    {
        key = "";
        name = UnstreamedName;
        StreamingScene scene = null;
        Item parent = at.ParentId != 0 ? FindItem(at.ParentId) : null;
        Placeable parentPlaceable = PlaceableOf(parent);
        if (parentPlaceable != null && parentPlaceable.Kinetic != null && parentPlaceable.Kinetic.StreamedItem != null)
        {
            scene = parentPlaceable.Kinetic.StreamedItem.StreamingScene;
        }

        if (scene == null && Singleton<StreamingManager>.TryGetInstance(out StreamingManager streaming) && streaming != null)
        {
            scene = streaming.GetStreamingScene(at.Position);
        }

        if (scene != null && !string.IsNullOrEmpty(scene.m_Key))
        {
            key = scene.m_Key;
            name = AreaClaimService.SceneName(scene, key);
        }
    }

    /// <summary>Whether this game shows a place: its area is loaded here (or it is in none), and what it stands on is shown.</summary>
    private static bool ShownHere(DecorWhere at, out Kinetic parent, out string why)
    {
        parent = null;
        why = null;
        if (at.ParentId != 0)
        {
            Placeable under = PlaceableOf(FindItem(at.ParentId));
            if (under == null || under.Kinetic == null)
            {
                why = $"what it stands on ({NameOf(at.ParentId)}) is not shown here";
                return false;
            }

            parent = under.Kinetic;
            return true;
        }

        AreaAt(at, out string key, out string name);
        if (key.Length == 0 || WorldActionService.IsAreaLive(key))
        {
            return true;
        }

        why = $"{name} is not loaded here";
        return false;
    }

    /// <summary>Whether a shown placeable is at a place already (1 mm, 0.1°, the same parent and display state).</summary>
    public static bool IsAt(Placeable placeable, DecorWhere at)
    {
        if (placeable == null || at == null || at.Kind != DecorWhere.Place.World)
        {
            return false;
        }

        DecorWhere now = WhereNow(placeable);
        return now.ParentId == at.ParentId && (now.Position - at.Position).sqrMagnitude < 1e-6f && Quaternion.Angle(now.Rotation, at.Rotation) < 0.1f &&
               (at.Display < 0 || now.Display == at.Display);
    }

    // ------------------------------------------------------------------ this player's own move

    /// <summary>The placeable this player is moving now (decorate mode's Moving), or null.</summary>
    public static Placeable LocalMoving()
    {
        DecorateInput input = InputManager.Instance != null ? InputManager.Instance.Decoration : null;
        return input?.CurrentSubState is DecorateInput.Moving moving ? moving.MovingPlaceable : null;
    }

    public static bool LocalHolds(Item item)
    {
        Placeable moving = LocalMoving();
        return item != null && moving != null && moving.Item == item;
    }

    /// <summary>
    /// Ends this player's move of an item another game has just put away: the game's own cancel (the item goes back where
    /// it was, as when the player presses cancel), with the hooks quiet. The caller then applies the decided place.
    /// </summary>
    private static void EndLocalMove(Item item)
    {
        DecorateInput input = InputManager.Instance != null ? InputManager.Instance.Decoration : null;
        if (input == null || !LocalHolds(item))
        {
            return;
        }

        MovesEnded++;
        Debug.Log($"[Decor] This player is moving {NameOf(item)} ({item.ID}), which another player has just put away: the move ends here.");
        bool was = Applying;
        Applying = true;
        try
        {
            input.ChangeState(DecorateInput.StateExitReason.Failure, new DecorateInput.Reset(input, input.m_DecorateActions, input.m_Touching));
        }
        finally
        {
            Applying = was;
        }
    }

    // ------------------------------------------------------------------ the game's calls

    /// <summary>
    /// Puts an item at a place here with the game's own calls, as its placement leaves a placeable
    /// (<c>Placeable.InternalMoveEnd</c>): shown in the placeable context, the root at the position under its parent, the stack
    /// heights, the home's styling areas, the display state. Hides it when this game does not show the place. Null when not
    /// shown (<paramref name="why"/>).
    /// </summary>
    public static Placeable Show(Item item, DecorWhere at, out string why)
    {
        why = null;
        if (item == null)
        {
            why = "no such item here";
            return null;
        }

        bool was = Applying;
        Applying = true;
        try
        {
            GameInventory holding = InventoryOf(item);
            if (holding != null)
            {
                if (!IsHousehold(holding))
                {
                    why = $"it is in this player's {holding.ID}";
                    return null;
                }

                holding.Remove(item);
            }

            if (!ShownHere(at, out Kinetic parent, out why))
            {
                Hide(item);
                return null;
            }

            Placeable placeable = PlaceableOf(item);
            if (placeable == null)
            {
                GameObject shown = item.SwitchContext(PlaceableAspect.ContextId, at.Position, at.Rotation);
                placeable = shown != null ? shown.GetComponent<Placeable>() : null;
                if (placeable == null)
                {
                    why = "the game made no placeable for it";
                    return null;
                }
            }
            else if (IsAt(placeable, at))
            {
                return placeable;
            }
            else
            {
                LeaveStack(placeable);
            }

            placeable.Kinetic.SetPosition(at.Position, at.Rotation, parent);
            JoinStack(placeable, parent);
            try
            {
                Singleton<StylingManager>.Instance.PutPlaceableIntoStylingArea(placeable);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Decor] {NameOf(item)}: the home's styling areas did not take it: {e.Message}");
            }

            if (at.Display >= 0 && placeable.DisplayState != null && placeable.DisplayState.StateIndex != at.Display)
            {
                placeable.DisplayState.SetState(at.Display);
            }

            return placeable;
        }
        finally
        {
            Applying = was;
        }
    }

    /// <summary>The stack bookkeeping of a placeable picked up (as <c>Placeable.InternalMoveStart</c> does).</summary>
    private static void LeaveStack(Placeable placeable)
    {
        DecorationStackable own = placeable.Hub.DecorationStackable;
        DecorationStackable under = placeable.GetComponentInParent<DecorationStackable>();
        if (own != null)
        {
            own.RemoveFromStack();
        }
        else if (under != null)
        {
            under.RemoveNonStackable();
        }
    }

    /// <summary>The stack bookkeeping of a placeable put down on another (as <c>Placeable.InternalMoveEnd</c> does).</summary>
    private static void JoinStack(Placeable placeable, Kinetic parent)
    {
        DecorationStackable under = parent != null && parent.Hub != null ? parent.Hub.DecorationStackable : null;
        if (under == null)
        {
            return;
        }

        DecorationStackable own = placeable.Hub.DecorationStackable;
        if (own != null)
        {
            own.SetStackHeight(under);
        }
        else
        {
            under.AddNonStackable();
        }
    }

    /// <summary>Takes an item out of the world here (as a stash does: the placeable context is left), keeping what stands on it.</summary>
    public static void Hide(Item item)
    {
        Placeable placeable = PlaceableOf(item);
        if (placeable == null)
        {
            if (item?.ContextGameObject != null && item.CurrentContext == PlaceableAspect.ContextId)
            {
                item.SwitchToNullContext();
            }

            return;
        }

        bool was = Applying;
        Applying = true;
        try
        {
            EndLocalMove(item);
            try
            {
                // As the game's own stash: this player's decorate cursor lets go of it first
                DecorateInput input = InputManager.Instance != null ? InputManager.Instance.Decoration : null;
                input?.m_Touching?.ForceEndTouching(placeable);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Decor] Letting go of {NameOf(item)} under the cursor: {e.Message}");
            }

            List<Kinetic> children = placeable.Kinetic?.GetChildren;
            if (children != null)
            {
                foreach (Kinetic child in children.ToList())
                {
                    Debug.LogWarning($"[Decor] {NameOf(item)} is put away with {NameOf(ItemIdOf(child))} still on it here: that stays where it is.");
                    child.SetParent(null);
                }
            }

            // As the game's own stash (InternalStashed): out of the placeable context, no stack bookkeeping
            item.SwitchToNullContext();
        }
        finally
        {
            Applying = was;
        }
    }

    /// <summary>
    /// Puts an item into an inventory here with the game's own calls (<c>InventoryManager.Stash</c>: into the inventory, out
    /// of the world), ending this player's move of it first.
    /// </summary>
    public static void StashHere(Item item, GameInventory inventory)
    {
        if (item == null || inventory == null)
        {
            return;
        }

        bool was = Applying;
        Applying = true;
        try
        {
            EndLocalMove(item);
            GameInventory holding = InventoryOf(item);
            if (holding == inventory)
            {
                Hide(item);
                return;
            }

            if (holding != null)
            {
                holding.Remove(item);
            }

            Hide(item);
            if (inventory.CanAdd(Variation.Current(item)))
            {
                GameInventoryManager.Stash(item, inventory);
            }
            else
            {
                Debug.LogWarning($"[Decor] The {inventory.ID} is full here; {NameOf(item)} goes in anyway (another game decided it).");
                inventory.Add(item);
                item.SwitchToNullContext();
            }
        }
        finally
        {
            Applying = was;
        }
    }

    // ------------------------------------------------------------------ tables

    public static DecorWhere LastKnown(ulong id) => s_LastKnown.TryGetValue(id, out DecorWhere where) ? where : null;

    public static void SetHand(ulong id, int actor, string inventory)
    {
        DecorWhere hand = new DecorWhere { Kind = DecorWhere.Place.Hand, Actor = actor, Inventory = inventory ?? "" };
        s_Hands[id] = hand;
        s_LastKnown[id] = hand;
    }

    public static void SetPlaced(ulong id, DecorWhere at)
    {
        s_Hands.Remove(id);
        s_LastKnown[id] = at;
    }

    public static void SetStored(ulong id, string inventory)
    {
        s_Hands.Remove(id);
        s_LastKnown[id] = new DecorWhere { Kind = DecorWhere.Place.Stored, Inventory = inventory ?? "" };
    }

    /// <summary>The player whose hand holds the item (by the take results), or 0.</summary>
    public static int HandOf(ulong id) => s_Hands.TryGetValue(id, out DecorWhere hand) ? hand.Actor : 0;

    /// <summary>
    /// After a refusal or a move put back: shows the item where the last decided action left it. False when this game knows
    /// of none.
    /// </summary>
    public static bool Revert(Item item, string why)
    {
        DecorWhere last = item != null ? LastKnown(item.ID) : null;
        if (last == null)
        {
            return false;
        }

        Debug.Log($"[Decor] {NameOf(item)} ({item.ID}) goes back to where it was decided ({last}): {why}.");
        switch (last.Kind)
        {
            case DecorWhere.Place.World:
                Show(item, last, out _);
                break;
            case DecorWhere.Place.Stored:
                StashHere(item, FindInventory(last.Inventory));
                break;
            default:
                if (last.Actor != LocalActor)
                {
                    GameInventory holding = InventoryOf(item);
                    if (holding != null && IsHousehold(holding))
                    {
                        holding.Remove(item);
                    }

                    Hide(item);
                }

                break;
        }

        return true;
    }

    // ------------------------------------------------------------------ every frame

    /// <summary>
    /// Every frame (<see cref="WorldActionService.EveryFrame"/>): outside a shared world the tables are emptied; the host puts
    /// back into its household inventory every item a player who left the room still had in hand.
    /// </summary>
    public static void Tick()
    {
        // The host first: a player who left took nothing away. Also when that leaves the host alone in the room (the world
        // is no longer shared, and the tables are emptied right after). A home's decider (A-18c) for the hands of its home.
        if ((WorldActionService.LocalIsHost || HomeDeciders.DecidesShownHome) && s_Hands.Count > 0 && (!Shared || Time.realtimeSinceStartup >= s_NextTick))
        {
            s_NextTick = Time.realtimeSinceStartup + 1f;
            ReturnLeaversItems();
        }

        if (!Shared && (s_Hands.Count > 0 || s_LastKnown.Count > 0))
        {
            s_Hands.Clear();
            s_LastKnown.Clear();
        }
    }

    /// <summary>The host: every item in the hand of a player no longer in the room goes back into the inventory it came from.</summary>
    private static void ReturnLeaversItems()
    {
        HashSet<int> inRoom = new HashSet<int>(WorldActionService.PlayersInRoom().Select(p => p.ActorID));
        foreach (KeyValuePair<ulong, DecorWhere> pair in s_Hands.Where(p => !inRoom.Contains(p.Value.Actor)).ToList())
        {
            Item item = FindItem(pair.Key);
            GameInventory inventory = FindInventory(pair.Value.Inventory) ?? Manager?.Storage;
            s_Hands.Remove(pair.Key);
            if (item == null || inventory == null)
            {
                continue;
            }

            ReturnedForLeavers++;
            LastAction = $"actor {pair.Value.Actor} left the room with {NameOf(item)} ({item.ID}) in hand: back into the {inventory.ID}";
            Debug.Log($"[Decor] Actor {pair.Value.Actor} left the room with {NameOf(item)} ({item.ID}) in hand: it goes back into the {inventory.ID}.");
            StashHere(item, inventory);
            DecorStashHandler.AnnounceOwn(item, inventory);
        }
    }

    // ------------------------------------------------------------------ the game's side (patches)

    /// <summary>
    /// Prefix half of <c>DecorationUtils.UnstashAndDecorate</c> (the storage page, duplicate, the chain after a placement):
    /// taking a placeable out of a household inventory into the hand. The host takes it with the game's code and announces it
    /// (<paramref name="announce"/>); a client asks the host and takes nothing until the answer. Returns whether the game's
    /// code should run.
    /// </summary>
    public static bool BeforeUnstash(Item item, GameInventory inventory, DecorateInput.GrabInfo grab, out bool announce)
    {
        announce = false;
        if (Granting || Applying || !Shared || item == null || inventory == null || !Handles(item) || !IsHousehold(inventory))
        {
            return true;
        }

        if (WorldActionService.IsAuthorityFor("", HomeRules.TagStore(inventory.ID)))
        {
            announce = true;
            return true;
        }

        DecorTakeHandler.RequestTake(item, inventory, grab);
        return false;
    }

    /// <summary>
    /// Postfix half of <c>DecorateInput.Moving.CanDecorateAgain</c>: after a placement from storage the game takes the next
    /// item of the kind out of the same inventory. A client would have to ask for it in the middle of the placement, so it
    /// does not chain from a household inventory: the player picks the next one from the storage page.
    /// </summary>
    public static bool AllowChain(GameInventory inventory, Item next)
    {
        if (!Shared || inventory == null || WorldActionService.IsAuthorityFor("", HomeRules.TagStore(inventory.ID)) || !IsHousehold(inventory) || !Handles(next))
        {
            return true;
        }

        ChainsSkipped++;
        return false;
    }

    /// <summary>What <c>Placeable.InternalMoveEnd</c>'s prefix saw: the move about to end.</summary>
    public sealed class MoveStart
    {
        public Item Item;
        public bool FromHand;
        public Location Start;
        public Kinetic StartParent;
    }

    public static MoveStart BeforeMoveEnd(Placeable placeable)
    {
        Item item = placeable != null ? placeable.Item : null;
        if (Applying || !Shared || !Handles(item))
        {
            return null;
        }

        return new MoveStart { Item = item, FromHand = placeable.m_JustUnstashed, Start = placeable.m_MoveStartLocation, StartParent = placeable.m_MoveStartParent };
    }

    /// <summary>
    /// Postfix half of <c>Placeable.InternalMoveEnd</c>: the game has put the item down (placed, or back where it was after a
    /// cancel) or back into its inventory (<see cref="AfterStash"/> tells that). A placement from the hand, or a move to a new
    /// place, is a <see cref="DecorPlaceHandler"/> action; a move put back where it started changes nothing.
    /// </summary>
    public static void AfterMoveEnd(Placeable placeable, MoveStart start)
    {
        Item item = start.Item;
        if (InventoryOf(item) != null || PlaceableOf(item) == null)
        {
            return;
        }

        Kinetic kinetic = placeable.Kinetic;
        bool unchanged = !start.FromHand && kinetic != null && kinetic.Parent == start.StartParent &&
                         (kinetic.transform.position - start.Start.Position).sqrMagnitude < 1e-6f &&
                         Quaternion.Angle(kinetic.transform.rotation, start.Start.Rotation) < 0.1f;
        if (unchanged)
        {
            // A move put back (cancel): where another game decided meanwhile wins
            DecorWhere last = LastKnown(item.ID);
            if (last != null && last.Kind == DecorWhere.Place.World && !IsAt(placeable, last))
            {
                Revert(item, "this player's move was put back, and another player moved it meanwhile");
            }

            return;
        }

        DecorPlaceHandler.Commit(placeable, start.FromHand);
    }

    /// <summary>
    /// Postfix half of <c>Placeable.InternalStashed</c> (the stash button) and <c>Placeable.Stash</c> (a move from storage
    /// cancelled): the game has put the item into an inventory. Into a household one it is a <see cref="DecorStashHandler"/>
    /// action.
    /// </summary>
    public static void AfterStash(Item item)
    {
        GameInventory inventory = InventoryOf(item);
        if (inventory != null && IsHousehold(inventory))
        {
            DecorStashHandler.Commit(item, inventory);
        }
    }

    // ------------------------------------------------------------------ data helpers

    public static void WriteRecord(BinaryWriter writer, ulong id)
    {
        if (AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
        {
            writer.Write(true);
            writer.Write(record.Type ?? "");
            writer.Write(record.Data.Length);
            writer.Write(record.Data);
        }
        else
        {
            writer.Write(false);
        }
    }

    public static AreaState.ItemRecord? ReadRecord(BinaryReader reader, ulong id)
    {
        if (!reader.ReadBoolean())
        {
            return null;
        }

        string type = reader.ReadString();
        int length = reader.ReadInt32();
        return new AreaState.ItemRecord(id, type, reader.ReadBytes(length));
    }

    /// <summary>Makes the item from its record when this game lacks it (or updates a copy not shown here).</summary>
    public static void ApplyRecord(AreaState.ItemRecord? record)
    {
        if (record.HasValue)
        {
            AreaState.ApplyItemRecords(new[] { record.Value });
        }
    }

    // The requester's own numbers for its place and stash requests (WorldAction.Target), apart from item IDs: one item can
    // have several requests out (placed, picked up again and placed before the first answer)
    private const ulong RequestTargetBit = 1UL << 63;
    private static ulong s_NextRequestTarget;

    public static ulong NextRequestTarget() => RequestTargetBit | ++s_NextRequestTarget;

    /// <summary>The storage screen's own sound for a transfer that cannot happen.</summary>
    public static void PlayFailedSound()
    {
        try
        {
            Clip clip = Singleton<AudioManager>.Instance?.AudioLibrary?.PantryTroughSfxCollection?.FailedToTransfer;
            if (clip != null && SFXController.Instance != null)
            {
                SFXController.Instance.PlayGlobalUISound(clip);
            }
        }
        catch (Exception e)
        {
            Debug.LogWarning("[Decor] Could not play the failed-transfer sound: " + e.Message);
        }
    }
}

/// <summary>
/// Taking a placeable out of a household inventory (storage, pantry) into a player's hand in decorate mode (backlog G-18), a
/// global action the host decides: the first player to ask gets the item. The game takes it with
/// <c>DecorationUtils.UnstashAndDecorate</c> (the storage page's pick, duplicate, the chain after a placement).
/// <list type="bullet">
/// <item>The host takes it with the game's code and announces it.</item>
/// <item>A client asks and takes nothing; the host checks the item is still in that inventory, takes it out and notes it in
/// the client's hand. The client's <see cref="Grant"/> runs the game's own <c>UnstashAndDecorate</c> (the item comes into its
/// hand, as from the storage page); when it can no longer (the player left decorate mode or holds something else) it hands
/// the item back (<see cref="DecorStashHandler"/>).</item>
/// <item>Every game takes the item out of its copy of the inventory, so its storage page no longer offers it.</item>
/// </list>
/// Data: <c>[format: byte = 1][item ID: uint64][inventory: string][holder actor: int32][record]</c>.
/// </summary>
public sealed class DecorTakeHandler : IWorldActionHandler, IWorldActionLateGrant
{
    private const byte Format = 1;

    private sealed class TakeContext
    {
        public ulong Item;
        public string Inventory;
        public DecorateInput.GrabInfo Grab;
        public string Name;
    }

    private struct TakeData
    {
        public ulong Item;
        public string Inventory;
        public int Holder;
        public AreaState.ItemRecord? Record;
    }

    public WorldActionKind Kind => WorldActionKind.DecorTake;

    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    /// <summary>Answers that came after this game had given up on them, acted on late (BUG-89).</summary>
    public static int GrantedLate { get; private set; }
    public static int GivenBack { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }

    // ------------------------------------------------------------------ the requester

    public static void RequestTake(Item item, GameInventory inventory, DecorateInput.GrabInfo grab)
    {
        if (WorldActionService.HasPending(WorldActionKind.DecorTake, item.ID))
        {
            return;
        }

        TakeContext context = new TakeContext { Item = item.ID, Inventory = inventory.ID, Grab = grab, Name = DecorSync.NameOf(item) };
        if (WorldActionService.Request(WorldActionKind.DecorTake, "", StorageMoveHandler.AreaName, item.ID, Write(item.ID, inventory.ID, 0, withRecord: false), context,
                HomeRules.TagStore(inventory.ID)))
        {
            Requested++;
            DecorSync.LastAction = $"asked the host to take {context.Name} ({item.ID}) out of the {inventory.ID}";
            Debug.Log($"[Decor] Asked the host to take {context.Name} ({item.ID}) out of the {inventory.ID}; it comes into the hand with the answer.");
        }
    }

    /// <summary>The host's own player took an item out (postfix of UnstashAndDecorate): tell everyone.</summary>
    public static void AnnounceOwn(Item item, GameInventory inventory)
    {
        AnnouncedHere++;
        DecorSync.SetHand(item.ID, DecorSync.LocalActor, inventory.ID);
        DecorSync.LastAction = $"took {DecorSync.NameOf(item)} ({item.ID}) out of the {inventory.ID} (this game decides the household)";
        WorldActionService.Announce(WorldActionKind.DecorTake, "", StorageMoveHandler.AreaName, item.ID, Write(item.ID, inventory.ID, DecorSync.LocalActor, withRecord: true),
            home: HomeRules.TagStore(inventory.ID));
    }

    // ------------------------------------------------------------------ the host

    public string Validate(WorldAction action, out string reasonCode)
    {
        TakeData data = Read(action.Data);
        GameInventory inventory = DecorSync.FindInventory(data.Inventory);
        Item item = DecorSync.FindItem(data.Item);
        if (inventory == null || !DecorSync.IsHousehold(inventory))
        {
            reasonCode = WorldAction.Reasons.Unknown;
            return $"no household inventory {data.Inventory} here";
        }

        if (item == null || !inventory.Items.Contains(item))
        {
            int hand = DecorSync.HandOf(data.Item);
            reasonCode = WorldAction.Reasons.Gone;
            return $"{DecorSync.NameOf(data.Item)} is no longer in the {inventory.ID}" + (hand != 0 ? $" (actor {hand} took it first)" : " (someone took it first)");
        }

        reasonCode = null;
        return null;
    }

    public byte[] Apply(WorldAction request)
    {
        TakeData data = Read(request.Data);
        GameInventory inventory = DecorSync.FindInventory(data.Inventory);
        Item item = DecorSync.FindItem(data.Item);
        inventory.Remove(item);
        DecorSync.SetHand(item.ID, request.RequesterActor, inventory.ID);
        DecidedForOthers++;
        DecorSync.LastAction = $"took {DecorSync.NameOf(item)} ({item.ID}) out of the {inventory.ID} for {request.RequesterName}";
        Debug.Log($"[Decor] {DecorSync.LastAction}.");
        return Write(item.ID, inventory.ID, request.RequesterActor, withRecord: true);
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        TakeData data = Read(result.Data);
        DecorSync.ApplyRecord(data.Record);
        DecorSync.SetHand(data.Item, data.Holder, data.Inventory);
        if (data.Holder == DecorSync.LocalActor)
        {
            return; // this game's own take: the game's code took it (the host's own, or the client's Grant)
        }

        Item item = DecorSync.FindItem(data.Item);
        GameInventory holding = DecorSync.InventoryOf(item);
        if (holding != null && DecorSync.IsHousehold(holding))
        {
            holding.Remove(item);
            AppliedFromOthers++;
            DecorSync.LastAction = $"{result.DoneByName} gave {DecorSync.NameOf(item)} ({item.ID}) from the {holding.ID} to {(result.IsAuthorityOwn ? result.DoneByName : result.RequesterName)}'s hand";
            Debug.Log($"[Decor] Applied here: {DecorSync.NameOf(item)} ({item.ID}) left the {holding.ID} for {(result.IsAuthorityOwn ? result.DoneByName : result.RequesterName)}'s hand.");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        TakeData data = Read(result.Data);
        TakeContext context = requestContext as TakeContext;
        Item item = DecorSync.FindItem(data.Item);
        GameInventory inventory = DecorSync.FindInventory(data.Inventory);
        string why = CanTakeNow();
        bool inHand = false;
        if (why == null && item != null && inventory != null)
        {
            DecorSync.Granting = true;
            try
            {
                inHand = DecorationUtils.UnstashAndDecorate(item, inventory, out _, context?.Grab);
            }
            catch (Exception e)
            {
                why = "the game's unstash failed: " + e.Message;
            }
            finally
            {
                DecorSync.Granting = false;
            }

            why ??= inHand ? null : "the game did not take it into the hand (decorating is not available here)";
        }

        if (inHand)
        {
            GrantedHere++;
            DecorSync.LastAction = $"took {DecorSync.NameOf(item)} ({item.ID}) out of the {inventory.ID} into the hand (decided by {result.DoneByName})";
            Debug.Log($"[Decor] {DecorSync.LastAction}.");
            return;
        }

        // The host has it in this player's hand: give it back
        GivenBack++;
        why ??= item == null ? "no such item here" : "no such inventory here";
        Debug.Log($"[Decor] The host gave {DecorSync.NameOf(data.Item)} to this player's hand, but {why}: handing it back to the {data.Inventory}.");
        if (item != null && inventory != null)
        {
            if (DecorSync.InventoryOf(item) == null)
            {
                DecorSync.StashHere(item, inventory);
            }

            DecorStashHandler.Commit(item, inventory);
        }
    }

    /// <summary>Null when the game can take an item into the hand now: decorate mode, nothing in hand already.</summary>
    private static string CanTakeNow()
    {
        if (!Singleton<TotsGameStates>.TryGetInstance(out TotsGameStates states) || states?.DecorateGameState == null || !states.DecorateGameState.IsAwake)
        {
            return "this player is no longer in decorate mode";
        }

        DecorateInput input = InputManager.Instance != null ? InputManager.Instance.Decoration : null;
        if (input?.CurrentSubState == null)
        {
            return "decorate mode has no state";
        }

        return input.CurrentSubState is DecorateInput.Moving ? "this player holds something else now" : null;
    }

    /// <summary>
    /// BUG-89 (E-6.2): the host gave the item to this player's hand after this game had given up on the answer. As
    /// <see cref="Grant"/>: into the hand if the player can still hold it, else handed back to its store, so it is not left
    /// in nobody's hand on the host and in its store here.
    /// </summary>
    public void GrantLate(WorldAction result, object requestContext)
    {
        GrantedLate++;
        Debug.LogWarning($"[Decor] {result}: the host's answer came after this game had given up on it; taking it now or handing it back.");
        Grant(result, requestContext);
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        TakeContext context = requestContext as TakeContext;
        RefusedHere++;
        DecorSync.LastRefusal = $"take {context?.Name ?? "item"} ({refusal.Target}): {refusal.ReasonCode} ({refusal.Reason}" +
                                (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        Debug.Log($"[Decor] This player's take was refused: {DecorSync.LastRefusal}.");
        DecorSync.PlayFailedSound();
    }

    // ------------------------------------------------------------------ data

    private static byte[] Write(ulong item, string inventory, int holder, bool withRecord)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(item);
            writer.Write(inventory ?? "");
            writer.Write(holder);
            if (withRecord)
            {
                DecorSync.WriteRecord(writer, item);
            }
            else
            {
                writer.Write(false);
            }
        }

        return stream.ToArray();
    }

    private static TakeData Read(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"decor take format {format}, this version reads {Format}");
        }

        TakeData data = new TakeData { Item = reader.ReadUInt64(), Inventory = reader.ReadString(), Holder = reader.ReadInt32() };
        data.Record = DecorSync.ReadRecord(reader, data.Item);
        return data;
    }
}

/// <summary>
/// Putting a placeable at a place in the world (backlog G-18): a placement from the hand, or a move of a placed item, decided
/// by the authority of the area the place is in. The player's own game has already put it there with the game's code (its
/// Moving state ends in <c>Placeable.InternalMoveEnd</c>): an item from the hand is that player's alone (the host gave it), and
/// two players moving one placed item at once both get their move, the last decided one last.
/// <list type="bullet">
/// <item>The area's authority announces its own player's placements; any other game asks.</item>
/// <item>The authority checks the item is not in another player's hand nor back in a household inventory, and puts it there
/// with the game's calls (<see cref="DecorSync.Show"/>).</item>
/// <item>Every game that shows the place puts it there (position, rotation, what it stands on, stack heights, styling areas,
/// display state); a game that does not show it takes it out of its world (its area's copy brings it, G-12). A game whose
/// own player is moving that item leaves it in the hand and notes the place.</item>
/// <item>A refusal puts the item back where the last decided action left it (or back into storage).</item>
/// </list>
/// Data: <c>[format: byte = 1][item ID: uint64][from hand: bool][position: 3 floats][rotation: 4 floats][parent item ID: uint64][display state: int32][record]</c>.
/// </summary>
public sealed class DecorPlaceHandler : IWorldActionHandler
{
    private const byte Format = 1;

    private sealed class PlaceContext
    {
        public ulong Item;
        public bool FromHand;
        public string Name;
        public DecorWhere At;
    }

    private struct PlaceData
    {
        public ulong Item;
        public bool FromHand;
        public DecorWhere At;
        public AreaState.ItemRecord? Record;
    }

    public WorldActionKind Kind => WorldActionKind.DecorPlace;

    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int ShownFromOthers { get; private set; }
    public static int KeptInHand { get; private set; }

    // ------------------------------------------------------------------ the player's game

    /// <summary>This player's game has put the item down (from the hand, or moved): tells the area's authority.</summary>
    public static void Commit(Placeable placeable, bool fromHand)
    {
        Item item = placeable.Item;
        DecorWhere at = DecorSync.WhereNow(placeable);
        DecorSync.AreaAt(at, out string key, out string name);
        byte[] data = Write(item.ID, fromHand, at);
        string what = $"{DecorSync.NameOf(item)} ({item.ID}) {(fromHand ? "placed" : "moved")} at {at} in {name}";
        string home = HomeRules.TagAt(placeable.transform.position);
        if (WorldActionService.IsAuthorityFor(key, home))
        {
            AnnouncedHere++;
            DecorSync.SetPlaced(item.ID, at);
            DecorSync.LastAction = what + " (this game decides the area)";
            WorldActionService.Announce(WorldActionKind.DecorPlace, key, name, item.ID, data, home: home);
            return;
        }

        PlaceContext context = new PlaceContext { Item = item.ID, FromHand = fromHand, Name = DecorSync.NameOf(item), At = at };
        if (WorldActionService.Request(WorldActionKind.DecorPlace, key, name, DecorSync.NextRequestTarget(), data, context, home))
        {
            Requested++;
            DecorSync.LastAction = what + " (asked the area's authority)";
            Debug.Log($"[Decor] {what}: asked the area's authority.");
        }
    }

    // ------------------------------------------------------------------ the authority

    public string Validate(WorldAction action, out string reasonCode)
    {
        PlaceData data = Read(action.Data);
        DecorSync.ApplyRecord(data.Record);
        Item item = DecorSync.FindItem(data.Item);
        if (item == null)
        {
            reasonCode = WorldAction.Reasons.Gone;
            return $"no item {data.Item} here";
        }

        int hand = DecorSync.HandOf(data.Item);
        if (hand != 0 && hand != action.RequesterActor)
        {
            reasonCode = WorldAction.Reasons.NotOwned;
            return $"{DecorSync.NameOf(item)} is in actor {hand}'s hand";
        }

        GameInventory holding = DecorSync.InventoryOf(item);
        if (holding != null)
        {
            reasonCode = DecorSync.IsHousehold(holding) ? WorldAction.Reasons.Gone : WorldAction.Reasons.NotOwned;
            return $"{DecorSync.NameOf(item)} is in the {holding.ID} here (put away meanwhile)";
        }

        reasonCode = null;
        return null;
    }

    public byte[] Apply(WorldAction request)
    {
        PlaceData data = Read(request.Data);
        Item item = DecorSync.FindItem(data.Item);
        DecorSync.SetPlaced(data.Item, data.At);
        string why = null;
        if (DecorSync.LocalHolds(item))
        {
            KeptInHand++;
            why = "this game's player is moving it: left in the hand";
        }
        else
        {
            DecorSync.Show(item, data.At, out why);
        }

        DecidedForOthers++;
        DecorSync.LastAction = $"{DecorSync.NameOf(item)} ({item.ID}) {(data.FromHand ? "placed" : "moved")} at {data.At} for {request.RequesterName}";
        Debug.Log($"[Decor] {DecorSync.LastAction} ({request.AreaName}){(why != null ? "; " + why : "")}.");
        return Write(data.Item, data.FromHand, data.At);
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        PlaceData data = Read(result.Data);
        DecorSync.ApplyRecord(data.Record);
        DecorSync.SetPlaced(data.Item, data.At);
        Item item = DecorSync.FindItem(data.Item);
        if (item == null)
        {
            return;
        }

        if (DecorSync.IsAt(DecorSync.PlaceableOf(item), data.At))
        {
            // This game put it there: the player's own placement (its game's move may still be ending as its result comes
            // back), or the authority's Apply
            return;
        }

        if (DecorSync.LocalHolds(item))
        {
            KeptInHand++;
            Debug.Log($"[Decor] {DecorSync.NameOf(item)} ({item.ID}) was {(data.FromHand ? "placed" : "moved")} at {data.At} by another player while this player moves it: left in the hand.");
            return;
        }

        Placeable shown = DecorSync.Show(item, data.At, out string why);
        bool fromOther = result.DoneByActor != DecorSync.LocalActor && result.RequesterActor != DecorSync.LocalActor;
        if (fromOther)
        {
            ShownFromOthers++;
            string who = result.IsAuthorityOwn ? result.DoneByName : result.RequesterName;
            DecorSync.LastAction = $"{who} {(data.FromHand ? "placed" : "moved")} {DecorSync.NameOf(item)} ({item.ID}) at {data.At}" + (shown == null ? $": not shown here ({why})" : "");
            Debug.Log($"[Decor] Applied here: {DecorSync.LastAction}.");
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        GrantedHere++;
        PlaceContext context = requestContext as PlaceContext;
        DecorSync.LastAction = $"{context?.Name ?? "item"} ({context?.Item}) {(context?.FromHand == true ? "placed" : "moved")}: decided by {result.DoneByName}";
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        PlaceContext context = requestContext as PlaceContext;
        RefusedHere++;
        DecorSync.LastRefusal = $"place {context?.Name ?? "item"} ({context?.Item}): {refusal.ReasonCode} ({refusal.Reason}" +
                                (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        Debug.Log($"[Decor] This player's placement was refused: {DecorSync.LastRefusal}.");
        DecorSync.PlayFailedSound();
        Item item = context != null ? DecorSync.FindItem(context.Item) : null;
        if (item == null || DecorSync.LocalHolds(item))
        {
            return;
        }

        if (DecorSync.Revert(item, "its placement was refused"))
        {
            return;
        }

        if (context.FromHand && DecorSync.HandOf(item.ID) == DecorSync.LocalActor)
        {
            // Still this player's (the host gave it) but nobody could place it: back into the storage
            GameInventory storage = DecorSync.FindInventory(TotS.Inventory.InventoryManager.kStorageInventoryID);
            if (storage != null)
            {
                DecorSync.StashHere(item, storage);
                DecorStashHandler.Commit(item, storage);
            }
        }
    }

    // ------------------------------------------------------------------ data

    private static byte[] Write(ulong item, bool fromHand, DecorWhere at)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(item);
            writer.Write(fromHand);
            at.Write(writer);
            DecorSync.WriteRecord(writer, item);
        }

        return stream.ToArray();
    }

    private static PlaceData Read(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"decor place format {format}, this version reads {Format}");
        }

        PlaceData data = new PlaceData { Item = reader.ReadUInt64(), FromHand = reader.ReadBoolean(), At = DecorWhere.Read(reader) };
        data.Record = DecorSync.ReadRecord(reader, data.Item);
        return data;
    }
}

/// <summary>
/// Putting a placeable away into a household inventory (backlog G-18): the stash button on a placed item or the one in hand,
/// or a move from storage cancelled. A global action the host decides (the household's inventories are the host's, G-15).
/// The player's own game has already put it away with the game's code (<c>InventoryManager.Stash</c>): a placed item has no
/// one's hand on it, and one in the hand is that player's.
/// <list type="bullet">
/// <item>The host announces its own player's; a client asks. The host checks the item is not in another player's hand nor
/// in an inventory already, ends its own player's move of it if there is one, and puts it away with the game's calls.</item>
/// <item>Every game takes it out of its world (the area's own copy follows at its next snapshot) and puts it into its copy
/// of the inventory. This is the world half where a client owns the area: its game applies the result like any other.</item>
/// <item>A refusal puts it back where the last decided action left it.</item>
/// </list>
/// Data: <c>[format: byte = 1][item ID: uint64][inventory: string][record]</c>.
/// </summary>
public sealed class DecorStashHandler : IWorldActionHandler
{
    private const byte Format = 1;

    private sealed class StashContext
    {
        public ulong Item;
        public string Inventory;
        public string Name;
    }

    private struct StashData
    {
        public ulong Item;
        public string Inventory;
        public AreaState.ItemRecord? Record;
    }

    public WorldActionKind Kind => WorldActionKind.DecorStash;

    public static int Requested { get; private set; }
    public static int GrantedHere { get; private set; }
    public static int RefusedHere { get; private set; }
    public static int AnnouncedHere { get; private set; }
    public static int DecidedForOthers { get; private set; }
    public static int AppliedFromOthers { get; private set; }

    // ------------------------------------------------------------------ the player's game

    /// <summary>This player's game has put the item into a household inventory: tells the host (or, on the host, everyone).</summary>
    public static void Commit(Item item, GameInventory inventory)
    {
        if (WorldActionService.IsAuthorityFor("", HomeRules.TagStore(inventory.ID)))
        {
            AnnounceOwn(item, inventory);
            return;
        }

        StashContext context = new StashContext { Item = item.ID, Inventory = inventory.ID, Name = DecorSync.NameOf(item) };
        if (WorldActionService.Request(WorldActionKind.DecorStash, "", StorageMoveHandler.AreaName, DecorSync.NextRequestTarget(), Write(item.ID, inventory.ID), context,
                HomeRules.TagStore(inventory.ID)))
        {
            Requested++;
            DecorSync.LastAction = $"put {context.Name} ({item.ID}) away into the {inventory.ID} (asked the host)";
            Debug.Log($"[Decor] Put {context.Name} ({item.ID}) away into the {inventory.ID}; asked the host.");
        }
    }

    public static void AnnounceOwn(Item item, GameInventory inventory)
    {
        AnnouncedHere++;
        DecorSync.SetStored(item.ID, inventory.ID);
        DecorSync.LastAction = $"put {DecorSync.NameOf(item)} ({item.ID}) away into the {inventory.ID} (this game decides the household)";
        WorldActionService.Announce(WorldActionKind.DecorStash, "", StorageMoveHandler.AreaName, item.ID, Write(item.ID, inventory.ID), home: HomeRules.TagStore(inventory.ID));
    }

    // ------------------------------------------------------------------ the host

    public string Validate(WorldAction action, out string reasonCode)
    {
        StashData data = Read(action.Data);
        DecorSync.ApplyRecord(data.Record);
        Item item = DecorSync.FindItem(data.Item);
        GameInventory inventory = DecorSync.FindInventory(data.Inventory);
        if (item == null || inventory == null || !DecorSync.IsHousehold(inventory))
        {
            reasonCode = item == null ? WorldAction.Reasons.Gone : WorldAction.Reasons.Unknown;
            return item == null ? $"no item {data.Item} here" : $"no household inventory {data.Inventory} here";
        }

        int hand = DecorSync.HandOf(data.Item);
        if (hand != 0 && hand != action.RequesterActor)
        {
            reasonCode = WorldAction.Reasons.NotOwned;
            return $"{DecorSync.NameOf(item)} is in actor {hand}'s hand";
        }

        GameInventory holding = DecorSync.InventoryOf(item);
        if (holding != null)
        {
            reasonCode = DecorSync.IsHousehold(holding) ? WorldAction.Reasons.Gone : WorldAction.Reasons.NotOwned;
            return $"{DecorSync.NameOf(item)} is in the {holding.ID} already";
        }

        reasonCode = null;
        return null;
    }

    public byte[] Apply(WorldAction request)
    {
        StashData data = Read(request.Data);
        Item item = DecorSync.FindItem(data.Item);
        GameInventory inventory = DecorSync.FindInventory(data.Inventory);
        DecorSync.StashHere(item, inventory);
        DecorSync.SetStored(item.ID, inventory.ID);
        DecidedForOthers++;
        DecorSync.LastAction = $"put {DecorSync.NameOf(item)} ({item.ID}) away into the {inventory.ID} for {request.RequesterName}";
        Debug.Log($"[Decor] {DecorSync.LastAction}.");
        return Write(item.ID, inventory.ID);
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        StashData data = Read(result.Data);
        DecorSync.ApplyRecord(data.Record);
        DecorSync.SetStored(data.Item, data.Inventory);
        Item item = DecorSync.FindItem(data.Item);
        GameInventory inventory = DecorSync.FindInventory(data.Inventory);
        if (item == null || inventory == null)
        {
            return;
        }

        if (inventory.Items.Contains(item) && DecorSync.PlaceableOf(item) == null)
        {
            return; // put away here already (this game's own, or the host's Apply)
        }

        DecorSync.StashHere(item, inventory);
        AppliedFromOthers++;
        string who = result.IsAuthorityOwn ? result.DoneByName : result.RequesterName;
        DecorSync.LastAction = $"{who} put {DecorSync.NameOf(item)} ({item.ID}) away into the {inventory.ID}";
        Debug.Log($"[Decor] Applied here: {DecorSync.LastAction}.");
    }

    public void Grant(WorldAction result, object requestContext)
    {
        GrantedHere++;
        StashContext context = requestContext as StashContext;
        DecorSync.LastAction = $"{context?.Name ?? "item"} ({context?.Item}) put away into the {context?.Inventory}: decided by {result.DoneByName}";
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        StashContext context = requestContext as StashContext;
        RefusedHere++;
        DecorSync.LastRefusal = $"stash {context?.Name ?? "item"} ({context?.Item}): {refusal.ReasonCode} ({refusal.Reason}" +
                                (string.IsNullOrEmpty(refusal.DoneByName) ? ")" : $", refused by {refusal.DoneByName})");
        Debug.Log($"[Decor] This player's stash was refused: {DecorSync.LastRefusal}.");
        Item item = context != null ? DecorSync.FindItem(context.Item) : null;
        if (item != null && refusal.ReasonCode != WorldAction.Reasons.Gone)
        {
            DecorSync.Revert(item, "its stash was refused");
        }
    }

    // ------------------------------------------------------------------ data

    private static byte[] Write(ulong item, string inventory)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(item);
            writer.Write(inventory ?? "");
            DecorSync.WriteRecord(writer, item);
        }

        return stream.ToArray();
    }

    private static StashData Read(byte[] bytes)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes ?? Array.Empty<byte>()), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"decor stash format {format}, this version reads {Format}");
        }

        StashData data = new StashData { Item = reader.ReadUInt64(), Inventory = reader.ReadString() };
        data.Record = DecorSync.ReadRecord(reader, data.Item);
        return data;
    }
}
