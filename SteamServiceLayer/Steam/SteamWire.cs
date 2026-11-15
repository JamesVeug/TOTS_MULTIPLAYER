namespace RealtimeService.Scripts.SteamLayer
{
    /// <summary>
    /// First byte of every frame exchanged between a client and the host.
    /// Clients only ever talk to the host; the host forwards what is meant for other clients.
    /// </summary>
    internal enum SteamMessageType : byte
    {
        /// <summary>Client to host, once, right after connecting: protocol version and the player's details.</summary>
        Hello = 1,
        /// <summary>Host to a client it accepted: the client's actor ID, the room and everyone in it.</summary>
        Welcome = 2,
        /// <summary>Host to a client it will not accept, with the reason. The connection closes after it.</summary>
        Refuse = 3,
        /// <summary>Host to clients: somebody entered the room.</summary>
        PlayerJoined = 4,
        /// <summary>Host to clients: somebody left the room.</summary>
        PlayerLeft = 5,
        /// <summary>Client to host: change my own name, colour or ping.</summary>
        SetProperties = 6,
        /// <summary>Host to clients: a player's name, colour or ping changed.</summary>
        PlayerProperties = 7,
        /// <summary>Host to clients: the room's settings changed.</summary>
        RoomProperties = 8,
        /// <summary>Client to host: a game packet and who it is for.</summary>
        Route = 9,
        /// <summary>Host to client: a game packet and the actor ID of the player who sent it.</summary>
        Deliver = 10,
    }

    /// <summary>Who a client's game packet is for.</summary>
    internal enum SteamRouteMode : byte
    {
        Targets = 0,
        Others = 1,
        Everyone = 2,
    }

    internal static class SteamWire
    {
        /// <summary>Raised whenever the frames below change shape. A host refuses a client with a different number.</summary>
        public const int ProtocolVersion = 1;

        // First byte of every Steam message: is it a whole frame, or one piece of a frame too large for one message?
        public const byte Whole = 0;
        public const byte FragmentMore = 1;
        public const byte FragmentLast = 2;

        /// <summary>
        /// Largest piece of a frame put in one Steam message. Steam refuses messages over 512 KB
        /// (k_cbMaxSteamNetworkingSocketsMessageSizeSend), and a whole save can be larger than that.
        /// </summary>
        public const int MaxChunkSize = 256 * 1024;

        /// <summary>A peer that sends a frame larger than this is dropped rather than buffered without limit.</summary>
        public const int MaxFrameSize = 64 * 1024 * 1024;

        public const int MaxNameLength = 64;
    }
}
