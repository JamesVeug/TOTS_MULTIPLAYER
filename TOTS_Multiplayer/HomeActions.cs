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
/// </list>
/// </summary>
public sealed class HomeHandler : IWorldActionHandler
{
    public enum Op : byte
    {
        Shown = 1,
        Copy = 2,
        Made = 3,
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
            default:
                return request.Data;
        }
    }

    // ------------------------------------------------------------------ every game

    public void ApplyResult(WorldAction result)
    {
        Op op = Read(result.Data, out string text, out _);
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
