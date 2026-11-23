using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Multiplayer;

/// <summary>
/// BACKLOG 5.9 part 2 (5.2): a room's password. The host's <c>Photon</c> / <c>Room Password</c> entry (empty: none) is the
/// password of the room it hosts; a joiner's same entry is the one it offers. The joiner never sends the password itself:
/// its snapshot request carries a proof, the SHA-256 of the room's name and the password, and the host compares it with its
/// own in the join handshake, before 4.9's build check (so a player without the password learns nothing about the host's
/// game) and refuses a missing or wrong one (<c>JoinRefused</c> with its kind). The check is the host's, so a joiner's menu
/// cannot skip it.
/// <para>What it does not do (decided by Claude, review): Photon has no server-side check without a server plugin, so a
/// refused game is asked to leave and leaves (as 4.9's refusal); a modified game that stayed would still be sent what the
/// room broadcasts, but never the world. The password is kept in plain text in the settings file.</para>
/// </summary>
public static class RoomPassword
{
    // Written after the build identity in a snapshot request; an older mod writes nothing there
    private const byte Format = 1;

    private const string Salt = "TOTS.Multiplayer room password";

    public enum Outcome
    {
        /// <summary>The room has no password: anyone with its name may join.</summary>
        Open,
        /// <summary>The joiner's proof matches the room's password.</summary>
        Matches,
        /// <summary>The room has a password and the joiner offered none.</summary>
        Missing,
        /// <summary>The joiner's password is not the room's.</summary>
        Wrong,
    }

    /// <summary>This game's password (the config entry, trimmed); empty for none.</summary>
    public static string Current => Configs.Photon_RoomPassword;

    public static bool IsSet => Current.Length > 0;

    /// <summary>Joins this game refused as host for a missing or a wrong password.</summary>
    public static int RefusedMissing { get; private set; }
    public static int RefusedWrong { get; private set; }

    /// <summary>The proof of a password for a room: empty for no password.</summary>
    public static byte[] Proof(string roomName, string password)
    {
        if (string.IsNullOrEmpty(password))
        {
            return Array.Empty<byte>();
        }

        using SHA256 sha = SHA256.Create();
        return sha.ComputeHash(Encoding.UTF8.GetBytes(Salt + "\n" + (roomName ?? "") + "\n" + password));
    }

    /// <summary>Writes this game's proof for the room it joins (after the build identity in the snapshot request).</summary>
    public static void WriteProof(BinaryWriter writer, string roomName)
    {
        byte[] proof = Proof(roomName, Current);
        writer.Write(Format);
        writer.Write(proof.Length);
        writer.Write(proof);
    }

    /// <summary>Reads a joiner's proof; empty when it sent none (no password, or an older mod).</summary>
    public static byte[] ReadProof(BinaryReader reader)
    {
        try
        {
            if (reader.BaseStream.Position >= reader.BaseStream.Length || reader.ReadByte() != Format)
            {
                return Array.Empty<byte>();
            }

            int length = reader.ReadInt32();
            return length is > 0 and <= 64 ? reader.ReadBytes(length) : Array.Empty<byte>();
        }
        catch (Exception)
        {
            return Array.Empty<byte>();
        }
    }

    /// <summary>The host's check of a joiner's proof against this game's password for its room (counted when refused).</summary>
    public static Outcome Check(string roomName, byte[] proof)
    {
        string password = Current;
        if (password.Length == 0)
        {
            return Outcome.Open;
        }

        if (proof == null || proof.Length == 0)
        {
            RefusedMissing++;
            return Outcome.Missing;
        }

        byte[] expected = Proof(roomName, password);
        int difference = expected.Length ^ proof.Length;
        for (int i = 0; i < expected.Length && i < proof.Length; i++)
        {
            difference |= expected[i] ^ proof[i];
        }

        if (difference == 0)
        {
            return Outcome.Matches;
        }

        RefusedWrong++;
        return Outcome.Wrong;
    }

    /// <summary>The refusal's reason in words, as the joiner shows it.</summary>
    public static string Reason(Outcome outcome) => outcome switch
    {
        Outcome.Missing => "this room needs a password",
        Outcome.Wrong => "wrong password",
        _ => null,
    };
}
