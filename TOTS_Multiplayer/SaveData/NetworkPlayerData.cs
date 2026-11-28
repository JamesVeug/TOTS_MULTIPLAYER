using System.IO;
using ProtoBuf;
using TotS;
using TotS.SaveGame;
using TotS.Units;

namespace Multiplayer;

/// <summary>
/// One player's record in this world (the host's save writes one per player): their hobbit's save data and look, and their
/// own inventories and money (G-14).
/// </summary>
public class NetworkPlayerData
{
    /// <summary>The hobbit in the world for this player. Null when the player has none (not in the room).</summary>
    public Player Player;

    public string UserID;
    public PlayerName PlayerName;
    public PlayerManager.PlayerData PlayerData;

    /// <summary>
    /// <see cref="PlayerData"/>'s position is where this player's hobbit stood: read from a save, or taken from their hobbit
    /// when it was removed (G-21). False for a record made here before the player had a hobbit, whose position is no place.
    /// Not saved: every record in a save has one.
    /// </summary>
    public bool PositionKnown;

    /// <summary>
    /// This player's own inventories and money (G-14), as the host mirrors them from the player's game. Meaningful only when
    /// <see cref="HasInventory"/>; a host's own record never has one (its inventories are the game's own).
    /// </summary>
    public PlayerInventory Inventory = new PlayerInventory();

    /// <summary>
    /// The record holds the player's inventory: the host has had it from their game, now or in a session this save remembers.
    /// False for a player new to this world (they start from the game's new-game state) and in blocks written before G-14.
    /// </summary>
    public bool HasInventory;

    /// <summary>The counter of the last inventory the host applied from this player (G-14); 0 for none since it loaded.</summary>
    public int InventoryCounter;

    /// <summary>When the host last applied this player's inventory (realtimeSinceStartup); -1 for never since it loaded.</summary>
    public float InventoryAt = -1f;

    /// <summary>How many of the inventory's item IDs the host has no item for (should be 0).</summary>
    public int InventoryMissing;

    /// <summary>
    /// The player's backpack capacity (stacks) as their game last reported it (G-16, for the host's room check of a gift);
    /// -1 when unknown. Not saved.
    /// </summary>
    public int BackpackCapacity = -1;

    /// <summary>
    /// The highest gift number (G-16, <see cref="GiftHandler"/>) the player's game had applied when it sent its last inventory.
    /// Not saved.
    /// </summary>
    public int GiftsSeen;

    /// <summary>
    /// The player's own fishing "times not caught" counters (A-07), as the host has them from their game. Meaningful only when
    /// <see cref="HasFishing"/>; a host's own record never has them (its counters are the game's own block).
    /// </summary>
    public FishingCounters Fishing = new FishingCounters();

    /// <summary>The record holds the player's fishing counters (false: new to this world, or a record written before A-07).</summary>
    public bool HasFishing;

    /// <summary>
    /// The player's own mail (A-05), as the host has it from their game. Meaningful only when <see cref="HasMail"/>; a host's
    /// own record never has it (its mail is the game's own <c>MailManager</c> block).
    /// </summary>
    public PlayerMail Mail = new PlayerMail();

    /// <summary>The record holds the player's mail (false: new to this world, or a record written before A-05).</summary>
    public bool HasMail;

    /// <summary>
    /// The player's own clubs, club missions and tutorials (A-11), the game's own blocks as the host has them from their game.
    /// Meaningful only when <see cref="HasProgress"/>; a host's own record never has them (its are the game's own blocks).
    /// </summary>
    public PlayerProgress Progress = new PlayerProgress();

    /// <summary>The record holds the player's progress (false: new to this world, or a record written before A-11).</summary>
    public bool HasProgress;

    /// <summary>
    /// The player's own home (A-18b), kept by the host; null: none yet (a joiner new to the world, or a record written before
    /// A-18b), so their game shows the host's. A host's own record never has one (its home is the game's own blocks).
    /// </summary>
    public HomeRecord Home;

    /// <summary>
    /// Who may change the player's home (A-18d, <see cref="Multiplayer.HomeAccess"/>), their choice at the letterbox; null:
    /// not set (no home yet, or a record written before A-18d: the host's default applies once the host reads it).
    /// </summary>
    public HomeAccess HomeAccess;

    /// <summary>
    /// [PlayerManager version: int32][the game's PlayerManager block][inventory: PlayerInventory.Write][has inventory: bool]
    /// [has fishing counters: bool][FishingCounters.Write][has mail: bool][PlayerMail.Write][has progress: bool]
    /// [PlayerProgress.Write][has home: bool][HomeRecord.Write][has home access: bool][HomeAccess.Write] (block version 7;
    /// version 6 had no home access, version 5 no home, version 4 no progress, version 3 no mail, version 2 no fishing counters,
    /// version 1 no inventory flag and never held a real inventory).
    /// </summary>
    public void WriteSaveGame(SaveGameContext context, BinaryWriter writer)
    {
        if (Player == null)
        {
            WriteAbsentPlayer(writer);
            WriteInventory(writer);
            return;
        }

        // Write Hobbit data with the game's own PlayerManager writer, which serializes "the active player".
        // This hobbit stands in as the active player for the duration of the call. The game's real
        // active player and name are put back whatever happens: leaving them swapped breaks the game.
        PlayerManager playerManager = PlayerManager.Instance;
        Player activePlayer = playerManager.m_ActivePlayer;
        PlayerName activePlayerName = playerManager.m_PlayerName;

        // Another player's hobbit: the look written is the one they sent, not the avatar's (BUG-71)
        System.IDisposable recordLook = Player != activePlayer && Player.GetComponent<RemotePlayer>() != null
            ? DynamicCharacterArt_Patches.ReadRecordLook(Player.PlayerHub.DynamicCharacterArt, PlayerData)
            : null;
        try
        {
            playerManager.m_ActivePlayer = Player;
            // This game's own hobbit keeps the game's own name, which a rename changes (A-17); another's, its record's
            playerManager.m_PlayerName = Player == activePlayer ? activePlayerName : PlayerName ?? activePlayerName;

            ISaveGameSystem playerManagerSaveSystem = playerManager;
            writer.Write(playerManagerSaveSystem.GetSystemVersion);
            playerManagerSaveSystem.WriteSaveGame(context, writer);
        }
        finally
        {
            playerManager.m_ActivePlayer = activePlayer;
            playerManager.m_PlayerName = activePlayerName;
            recordLook?.Dispose();
        }

        WriteInventory(writer);
    }

    private void WriteInventory(BinaryWriter writer)
    {
        // Same layout as version 1 (currency, then the inventories by ID), plus the flag
        (HasInventory ? Inventory : new PlayerInventory()).Write(writer);
        writer.Write(HasInventory);
        writer.Write(HasFishing);
        if (HasFishing)
        {
            Fishing.Write(writer);
        }

        writer.Write(HasMail);
        if (HasMail)
        {
            Mail.Write(writer);
        }

        writer.Write(HasProgress);
        if (HasProgress)
        {
            Progress.Write(writer);
        }

        writer.Write(Home != null);
        Home?.Write(writer);
        writer.Write(HomeAccess != null);
        HomeAccess?.Write(writer);
    }

    /// <summary>
    /// A player with no hobbit in this world (not in the room; BUG-55, G-21): their record is written from what it holds, in
    /// the layout the game's <c>PlayerManager</c> writer gives a hobbit (its version 2 block, the game's own protobuf contract),
    /// so it reads back like any other. A record whose position nobody knows gets the world's spawn point.
    /// </summary>
    private void WriteAbsentPlayer(BinaryWriter writer)
    {
        PlayerManager.PlayerData data = PlayerData ?? new PlayerManager.PlayerData();
        UnityEngine.Vector3 position = data.Position;
        float rotation = data.Rotation;
        if (!PositionKnown && PlayerManager.Exists)
        {
            Location spawn = PlayerManager.Instance.GetPlayerSpawnLocation();
            position = spawn.Position;
            rotation = spawn.Rotation.eulerAngles.y;
        }

        PlayerManager.PersistentDataV2 block = new PlayerManager.PersistentDataV2
        {
            Position = position,
            Rotation = rotation,
            DNAJSON = data.DNAJSON,
            WardrobeJSON = data.WardrobeJSON,
            ColorJSON = data.ColorJSON,
            Unlocks = "", // as the game writes it
            PlayerName = PlayerName ?? data.PlayerName ?? new PlayerName(),
            Personality = data.Personality,
            EquippedToolIndex = data.EquippedToolIndex,
            ToolStashed = data.ToolStashed,
        };

        writer.Write(AbsentPlayerBlockVersion);
        writer.Flush();
        Serializer.SerializeWithLengthPrefix(writer.BaseStream, block, PrefixStyle.Fixed32);
    }

    /// <summary>The game's <c>PlayerManager</c> block version that <see cref="WriteAbsentPlayer"/> writes (its <c>PersistentDataV2</c>).</summary>
    private const int AbsentPlayerBlockVersion = 2;

    /// <summary>
    /// The player's hobbit is about to go (they left the room, G-21): its place goes into the record, so a save written while
    /// they are away, and their next join, put them back where they were. Their look is kept current by <c>OnPlayerLook</c>.
    /// </summary>
    public void RememberHobbit(Player hobbit)
    {
        if (hobbit == null)
        {
            return;
        }

        PlayerData ??= new PlayerManager.PlayerData { PlayerName = PlayerName ?? new PlayerName() };
        PlayerData.Position = hobbit.transform.position;
        PlayerData.Rotation = hobbit.transform.eulerAngles.y;
        PositionKnown = true;
    }

    public void ReadSaveGame(SaveGameContext context, BinaryReader reader, int version)
    {
        // Read Hobbit data with the game's own PlayerManager reader.
        // It leaves the result in PlayerManager.m_PlayerData (a new object each time), which belongs to the
        // game's own player, so that field is put back afterwards whatever happens.
        PlayerManager.PlayerData gamePlayerData = PlayerManager.Instance.m_PlayerData;
        try
        {
            // The game's version readers, not its ReadSaveGame: that one also makes and names the game's player from
            // the record, which only PlayerManager_Patches' transpiler stops, and a record is read without it too (a
            // save file read with the multiplayer off, multiplayer_save_contents; BUG-45)
            int playerVersion = reader.ReadInt32();
            switch (playerVersion)
            {
                case 1:
                    PlayerManager.Instance.ReadVersionV1(reader);
                    break;
                case 2:
                    PlayerManager.Instance.ReadVersionV2(reader);
                    break;
                default:
                    throw new System.IO.InvalidDataException($"a player record of PlayerManager version {playerVersion}, which this mod cannot read");
            }

            // Keep what was read before the field is restored
            PlayerData = PlayerManager.Instance.m_PlayerData;
            PlayerName = PlayerData != null ? PlayerData.PlayerName : null;
            PositionKnown = PlayerData != null;
        }
        finally
        {
            PlayerManager.Instance.m_PlayerData = gamePlayerData;
        }

        // Item IDs only: the items are looked up when the inventory is put into a game, after every save system has read
        Inventory = PlayerInventory.Read(reader);
        HasInventory = version >= 2 && reader.ReadBoolean();
        if (!HasInventory)
        {
            Inventory = new PlayerInventory();
        }

        HasFishing = version >= 3 && reader.ReadBoolean();
        Fishing = HasFishing ? FishingCounters.Read(reader) : new FishingCounters();

        HasMail = version >= 4 && reader.ReadBoolean();
        Mail = HasMail ? PlayerMail.Read(reader) : new PlayerMail();

        HasProgress = version >= 5 && reader.ReadBoolean();
        Progress = HasProgress ? PlayerProgress.Read(reader) : new PlayerProgress();

        Home = version >= 6 && reader.ReadBoolean() ? HomeRecord.Read(reader) : null;
        HomeAccess = version >= 7 && reader.ReadBoolean() ? HomeAccess.Read(reader) : null;
    }
}
