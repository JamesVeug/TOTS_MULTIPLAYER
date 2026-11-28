using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Cysharp.Threading.Tasks;
using RealtimeService;
using UnityEngine;

namespace Multiplayer;

/// <summary>
/// A copy of one home as the host keeps it (A-18b): what a game about to show that home needs, since a game applies the
/// changes of the home it shows only (<see cref="HomeRules"/>). For the host's own home (key "") it is the host's base:
/// <see cref="Tiles"/> names the homestead's tiles the host had live, whose placed items the list holds (a tile the host had
/// not loaded comes to the game with its area copy when it loads, G-12).
/// <code>
/// [format: byte = 1][owner: string][home: HomeRecord][tile count: int32]([tile key: string])...[item records]
/// </code>
/// </summary>
public sealed class HomeCopy
{
    private const byte Format = 1;

    /// <summary>"" for the host's home, else the owner's user ID.</summary>
    public string Owner = "";

    public HomeRecord Home = new HomeRecord();

    public readonly List<string> Tiles = new List<string>();

    public readonly List<AreaState.ItemRecord> Records = new List<AreaState.ItemRecord>();

    public void AddRecords()
    {
        HashSet<ulong> ids = new HashSet<ulong>(Home.AllItemIds);
        foreach (ulong id in ids)
        {
            if (AreaState.TryMakeItemRecord(id, out AreaState.ItemRecord record))
            {
                Records.Add(record);
            }
        }
    }

    public byte[] Serialize()
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(Format);
            writer.Write(Owner ?? "");
            Home.Write(writer);
            writer.Write(Tiles.Count);
            foreach (string tile in Tiles)
            {
                writer.Write(tile);
            }

            ShopSync.WriteRecords(writer, Records);
        }

        return stream.ToArray();
    }

    public static HomeCopy Deserialize(byte[] bytes)
    {
        bytes ??= Array.Empty<byte>();
        using BinaryReader reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8);
        byte format = reader.ReadByte();
        if (format != Format)
        {
            throw new InvalidDataException($"home copy format {format}, this version reads {Format}");
        }

        HomeCopy copy = new HomeCopy { Owner = reader.ReadString(), Home = HomeRecord.Read(reader) };
        int tiles = reader.ReadInt32();
        for (int i = 0; i < tiles; i++)
        {
            copy.Tiles.Add(reader.ReadString());
        }

        ShopSync.ReadRecords(reader, bytes.Length, copy.Records);
        return copy;
    }

    public override string ToString() => $"{HomeRules.HomeName(Owner)}: {Home.Summary}, {Records.Count} item record(s)" +
                                         (Tiles.Count > 0 ? $", tiles {string.Join(", ", Tiles.Select(Path.GetFileNameWithoutExtension))}" : "");
}

/// <summary>
/// Homes as world actions (A-18b, <see cref="WorldActionKind.Home"/>, global: the host decides).
/// <list type="bullet">
/// <item><b>Shown</b>, told: a player's game now shows a home. Every game notes it (<see cref="HomeRules.SetShown"/>); the
/// host stops a client that shows another player's home from deciding the homestead's areas (<c>AreaClaimService</c>).</item>
/// <item><b>Copy</b>, asked: the host answers with its copy of a home (<see cref="HomeCopy"/>, compressed), which the asking
/// game shows. The other games ignore it.</item>
/// <item><b>Made</b>, asked: a client made itself a new home (in its ID range): the host keeps it in that player's record and
/// tells everyone that player has a home.</item>
/// <item><b>Decider</b>, announced by the host (A-18c, <see cref="HomeDeciders"/>): the game that decides a home from now.</item>
/// <item><b>Snapshot</b>, asked by a home's decider: the home as its game shows it (a <see cref="HomeCopy"/>, compressed),
/// kept by the host in the owner's record (the host's own home in the game's blocks it keeps hidden).</item>
/// <item><b>SnapshotAsk</b>, announced by the host (before a save): the home's decider sends a snapshot now.</item>
/// <item><b>Access</b>, asked by a home's owner, announced by the host (A-18d, <see cref="HomeAccess"/>): who may change the
/// home from now, kept by the host in the owner's record (the host's own in the save block) and taken by every game.</item>
/// </list>
/// A copy asked of a home a client decides is passed on to that client, whose live home answers it (<see cref="CopyOf"/>).
/// </summary>
public sealed class HomeHandler : IWorldActionHandler
{
    public enum Op : byte
    {
        Shown = 1,
        Copy = 2,
        Made = 3,
        Decider = 4,
        Snapshot = 5,
        SnapshotAsk = 6,
        Access = 7,
    }

    public WorldActionKind Kind => WorldActionKind.Home;

    public static int CopiesServed { get; private set; }
    public static int CopiesReceived { get; private set; }
    public static int HomesKept { get; private set; }
    public static string LastCopy { get; private set; }

    private static byte[] Data(Op op, string text, byte[] body = null)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write((byte)op);
            writer.Write(text ?? "");
            byte[] payload = body ?? Array.Empty<byte>();
            writer.Write(payload.Length);
            writer.Write(payload);
        }

        return stream.ToArray();
    }

    private static Op Read(byte[] data, out string text, out byte[] body)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(data ?? Array.Empty<byte>()), Encoding.UTF8);
        Op op = (Op)reader.ReadByte();
        text = reader.ReadString();
        int length = reader.ReadInt32();
        body = length > 0 ? reader.ReadBytes(length) : Array.Empty<byte>();
        return op;
    }

    /// <summary>A number and an optional packed copy, the body of Decider, Snapshot and SnapshotAsk.</summary>
    private static byte[] NumberBody(int number, byte[] packed = null)
    {
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(number);
            if (packed != null)
            {
                writer.Write(packed);
            }
        }

        return stream.ToArray();
    }

    private static int ReadNumber(byte[] body, out byte[] rest)
    {
        rest = body != null && body.Length > 4 ? body.Skip(4).ToArray() : Array.Empty<byte>();
        return body != null && body.Length >= 4 ? BitConverter.ToInt32(body, 0) : 0;
    }

    /// <summary>The home a copy is asked of ("" the host's; A-18c: passed on to the home's decider), or null for any other home op.</summary>
    public static string CopyOf(WorldAction request)
    {
        try
        {
            return request.Kind == WorldActionKind.Home && Read(request.Data, out string text, out _) == Op.Copy ? text : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static byte[] Pack(byte[] raw)
    {
        byte[] packed = SnapshotTransfer.Compress(raw);
        using MemoryStream stream = new MemoryStream();
        using (BinaryWriter writer = new BinaryWriter(stream, Encoding.UTF8, true))
        {
            writer.Write(raw.Length);
            writer.Write(packed.Length);
            writer.Write(packed);
        }

        return stream.ToArray();
    }

    private static byte[] Unpack(byte[] body)
    {
        using BinaryReader reader = new BinaryReader(new MemoryStream(body), Encoding.UTF8);
        int raw = reader.ReadInt32();
        int packed = reader.ReadInt32();
        return SnapshotTransfer.Decompress(reader.ReadBytes(packed), raw);
    }

    // ------------------------------------------------------------------ the host

    public string Validate(WorldAction action, out string reasonCode)
    {
        reasonCode = null;
        Op op = Read(action.Data, out string text, out byte[] body);
        switch (op)
        {
            case Op.Shown:
                return null;
            case Op.Copy:
                if (HomeLayer.Busy)
                {
                    reasonCode = WorldAction.Reasons.NotReady;
                    return "the host is switching homes";
                }

                if (text.Length > 0 && HomeLayer.HomeFor(text) == null)
                {
                    reasonCode = WorldAction.Reasons.Gone;
                    return $"{HomeRules.PlayerName(text)} has no home";
                }

                return null;
            case Op.Made:
                NetworkPlayerData record = HomeLayer.RecordOf(action.RequesterActor != 0 ? WorldActionService.UserIdOf(action.RequesterActor) : null);
                if (record == null)
                {
                    reasonCode = WorldAction.Reasons.NotAllowed;
                    return "no record for that player in the host's world";
                }

                if (record.Home != null)
                {
                    reasonCode = WorldAction.Reasons.NotAllowed;
                    return "that player has a home already (one home per player)";
                }

                return null;
            case Op.Snapshot:
            {
                int ask = ReadNumber(body, out _);
                if (!WorldActionService.LocalIsHost)
                {
                    reasonCode = WorldAction.Reasons.NotAuthority;
                    return "only the host keeps the homes";
                }

                if (text.Length > 0 && HomeLayer.HomeFor(text) == null)
                {
                    reasonCode = WorldAction.Reasons.Gone;
                    return $"the host keeps no home of {HomeRules.PlayerName(text)}";
                }

                if (HomeRules.ShowsHere(text) || (text.Length == 0 && !HomeLayer.ShowsOther))
                {
                    reasonCode = WorldAction.Reasons.NotAllowed;
                    return $"the host shows {HomeRules.HomeName(text)}: its own is the latest";
                }

                if (ask != HomeDeciders.LastAsk && HomeDeciders.DeciderOf(text) != action.RequesterActor)
                {
                    reasonCode = WorldAction.Reasons.NotAuthority;
                    return $"{action.RequesterName} does not decide {HomeRules.HomeName(text)}";
                }

                return null;
            }
            case Op.Access:
            {
                string requester = action.RequesterActor != 0 ? WorldActionService.UserIdOf(action.RequesterActor) : null;
                string owner = HomeAccess.OwnerOf(text);
                if (requester == null || owner == null || !string.Equals(requester, owner, StringComparison.OrdinalIgnoreCase))
                {
                    reasonCode = WorldAction.Reasons.NotAllowed;
                    return $"only {HomeRules.PlayerName(owner)} chooses who may change {HomeRules.HomeName(text)}";
                }

                if (text.Length > 0 && HomeLayer.RecordOf(text)?.Home == null)
                {
                    reasonCode = WorldAction.Reasons.Gone;
                    return $"the host keeps no home of {HomeRules.PlayerName(text)}";
                }

                return null;
            }
            case Op.Decider:
            case Op.SnapshotAsk:
                reasonCode = WorldAction.Reasons.NotAllowed;
                return $"only the host tells {op}";
            default:
                reasonCode = WorldAction.Reasons.Unknown;
                return $"no home op {op}";
        }
    }

    public byte[] Apply(WorldAction request)
    {
        Op op = Read(request.Data, out string text, out byte[] body);
        switch (op)
        {
            case Op.Shown:
                HomeRules.SetShown(request.RequesterActor, text);
                return request.Data;
            case Op.Copy:
            {
                HomeCopy copy = HomeLayer.MakeCopy(text);
                byte[] raw = copy.Serialize();
                byte[] packed = Pack(raw);
                CopiesServed++;
                LastCopy = $"served to {request.RequesterName}: {copy} ({raw.Length:N0} bytes, {packed.Length:N0} packed)";
                Debug.Log("[Homes] Copy " + LastCopy);
                return Data(Op.Copy, text, packed);
            }
            case Op.Made:
            {
                string owner = WorldActionService.UserIdOf(request.RequesterActor);
                HomeCopy made = HomeCopy.Deserialize(Unpack(body));
                HomeLayer.KeepNewHome(owner, made);
                HomesKept++;
                HomeRules.NoteHomeMade(owner);
                Debug.Log($"[Homes] Kept {request.RequesterName}'s new home: {made}.");
                return Data(Op.Made, owner);
            }
            case Op.Snapshot:
            {
                int ask = ReadNumber(body, out byte[] packed);
                HomeCopy snapshot = HomeCopy.Deserialize(Unpack(packed));
                string who = $"{request.RequesterName}'s {(ask == HomeDeciders.LastAsk ? "last " : "")}snapshot: ";
                if (text.Length == 0)
                {
                    // The host's own home, hidden here while it shows another: its placed items are made again a frame later
                    HomeLayer.KeepBaseSnapshot(snapshot, summary => HomeDeciders.Kept(text, ask, who + summary));
                }
                else
                {
                    HomeDeciders.Kept(text, ask, who + HomeLayer.KeepSnapshot(text, snapshot));
                }

                return Data(Op.Snapshot, text, NumberBody(ask));
            }
            case Op.Access:
                HomeAccess.Apply(text, HomeAccess.FromBytes(body), "kept by the host");
                return request.Data;
            default:
                return request.Data;
        }
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        Op op = Read(result.Data, out string text, out byte[] body);
        int actor = result.IsAuthorityOwn ? result.DoneByActor : result.RequesterActor;
        switch (op)
        {
            case Op.Shown:
                if (actor != WorldActionService.LocalActorNumber)
                {
                    HomeRules.SetShown(actor, text);
                }

                break;
            case Op.Made:
                HomeRules.NoteHomeMade(text);
                MailboxPeopleTab.Refresh();
                break;
            case Op.Decider:
                HomeDeciders.OnDecider(text, ReadNumber(body, out _));
                break;
            case Op.SnapshotAsk:
                if (HomeDeciders.DecidesHere(text))
                {
                    HomeDeciders.SendSnapshot(text, ReadNumber(body, out _)).Forget();
                }

                break;
            case Op.Access:
                if (!WorldActionService.LocalIsHost)
                {
                    HomeAccess.Apply(text, HomeAccess.FromBytes(body), $"told by the host, {(result.IsAuthorityOwn ? result.DoneByName : result.RequesterName)}'s choice");
                }

                break;
        }
    }

    public void Grant(WorldAction result, object requestContext)
    {
        if (requestContext is UniTaskCompletionSource<WorldAction> waiting)
        {
            waiting.TrySetResult(result);
        }
    }

    public void OnRefused(WorldAction refusal, object requestContext)
    {
        if (requestContext is UniTaskCompletionSource<WorldAction> waiting)
        {
            waiting.TrySetException(new InvalidOperationException(refusal.Reason));
        }

        Debug.Log($"[Homes] {refusal}: refused ({refusal.ReasonCode}: {refusal.Reason}).");
    }

    // ------------------------------------------------------------------ this game's side

    private static ulong s_ShownCount;

    /// <summary>Tells the room which home this game shows (the host announces it, a client tells the host).</summary>
    public static void TellShown() => TellShown(HomeRules.ShownKey);

    /// <summary>Tells the room a home this game shows from now (a client leaving the host's home says so before it switches).</summary>
    public static void TellShown(string home)
    {
        home ??= "";
        HomeRules.SetShown(WorldActionService.LocalActorNumber, home);
        if (!WorldActionService.InSharedWorld)
        {
            return;
        }

        byte[] data = Data(Op.Shown, home);
        ulong target = (++s_ShownCount << 8) | (ulong)Op.Shown;
        if (WorldActionService.LocalIsHost)
        {
            WorldActionService.Announce(WorldActionKind.Home, "", "", target, data);
        }
        else
        {
            WorldActionService.Request(WorldActionKind.Home, "", "", target, data, null);
        }
    }

    /// <summary>A client: the host's copy of a home ("": the host's own), or an exception saying why not.</summary>
    public static async UniTask<HomeCopy> RequestCopy(string owner)
    {
        UniTaskCompletionSource<WorldAction> waiting = new UniTaskCompletionSource<WorldAction>();
        if (!WorldActionService.Request(WorldActionKind.Home, "", "", (ulong)Op.Copy, Data(Op.Copy, owner ?? ""), waiting))
        {
            throw new InvalidOperationException("A copy of a home is already on its way");
        }

        WorldAction result = await Answer(waiting, "a copy of the home");
        Read(result.Data, out _, out byte[] body);
        HomeCopy copy = HomeCopy.Deserialize(Unpack(body));
        CopiesReceived++;
        LastCopy = $"from the host: {copy}";
        Debug.Log("[Homes] Copy " + LastCopy);
        return copy;
    }

    /// <summary>A client: gives the host the new home it made (its items in this game's range), and waits for the host to keep it.</summary>
    public static async UniTask SendNewHome(HomeCopy made)
    {
        UniTaskCompletionSource<WorldAction> waiting = new UniTaskCompletionSource<WorldAction>();
        if (!WorldActionService.Request(WorldActionKind.Home, "", "", (ulong)Op.Made, Data(Op.Made, "", Pack(made.Serialize())), waiting))
        {
            throw new InvalidOperationException("A new home is already on its way to the host");
        }

        await Answer(waiting, "the new home");
    }

    private static ulong s_HostToldCount;

    /// <summary>The host: tells every game which game decides a home from now (A-18c; 0: nobody).</summary>
    public static void TellDecider(string home, int actor) =>
        WorldActionService.Announce(WorldActionKind.Home, "", "", (++s_HostToldCount << 8) | (ulong)Op.Decider, Data(Op.Decider, home, NumberBody(actor)));

    /// <summary>
    /// Who may change a home from now (A-18d): the owner's game asks the host (a client), or the host keeps it and tells
    /// everyone (its own home, or a new home's default).
    /// </summary>
    public static void TellAccess(string home, HomeAccess access)
    {
        byte[] data = Data(Op.Access, home ?? "", access.ToBytes());
        ulong target = (++s_HostToldCount << 8) | (ulong)Op.Access;
        if (WorldActionService.LocalIsHost)
        {
            HomeAccess.Apply(home, access, "the host");
            WorldActionService.Announce(WorldActionKind.Home, "", "", target, data);
        }
        else
        {
            WorldActionService.Request(WorldActionKind.Home, "", "", target, data, null);
        }
    }

    /// <summary>The host: asks a home's decider for a snapshot now (A-18c, before a save).</summary>
    public static void AskSnapshot(string home, int ask) =>
        WorldActionService.Announce(WorldActionKind.Home, "", "", (++s_HostToldCount << 8) | (ulong)Op.SnapshotAsk, Data(Op.SnapshotAsk, home, NumberBody(ask)));

    /// <summary>A home's decider: gives the host a snapshot of the home (A-18c), and waits until the host has kept it.</summary>
    public static async UniTask SendSnapshot(string home, int ask, HomeCopy copy, ulong count)
    {
        UniTaskCompletionSource<WorldAction> waiting = new UniTaskCompletionSource<WorldAction>();
        if (!WorldActionService.Request(WorldActionKind.Home, "", "", (count << 8) | (ulong)Op.Snapshot, Data(Op.Snapshot, home, NumberBody(ask, Pack(copy.Serialize()))), waiting))
        {
            throw new InvalidOperationException("not in a shared world");
        }

        await Answer(waiting, "the snapshot kept");
    }

    /// <summary>The host's answer, or an exception after 20 s (a request the room's change dropped is never answered).</summary>
    private static async UniTask<WorldAction> Answer(UniTaskCompletionSource<WorldAction> waiting, string what)
    {
        (bool answered, WorldAction result) = await UniTask.WhenAny(waiting.Task, UniTask.Delay(TimeSpan.FromSeconds(20), ignoreTimeScale: true));
        if (!answered)
        {
            waiting.TrySetCanceled();
            throw new InvalidOperationException($"The host did not answer with {what} in 20 s");
        }

        return result;
    }

    public static object Report() => new { copiesServed = CopiesServed, copiesReceived = CopiesReceived, homesKept = HomesKept, lastCopy = LastCopy };
}
