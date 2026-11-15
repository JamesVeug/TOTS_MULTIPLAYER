namespace RealtimeService.Scripts.SteamLayer
{
    public class SteamPlayer : IPlayer
    {
        public int UniqueID { get; }

        /// <summary>The player's Steam ID as text. The same for a player in every session.</summary>
        public string UserID { get; }

        /// <summary>Handed out by the host when the player enters the room. Never reused within a room.</summary>
        public int ActorID { get; }

        /// <summary>Steam rooms have no inactive players: a player whose connection drops has left.</summary>
        public bool IsActive { get { return true; } }

        public string Name
        {
            get
            {
                string name = m_Properties.Name;
                return string.IsNullOrEmpty(name) ? "Player " + ActorID : name;
            }
        }

        public bool IsHost { get; }
        public bool IsLocal { get; }

        public IRealtimePlayerProperties Properties { get { return m_Properties; } }

        internal SteamPlayerProperties SteamProperties { get { return m_Properties; } }

        private readonly SteamPlayerProperties m_Properties = new SteamPlayerProperties();

        public SteamPlayer(int actorID, int uniqueID, string userID, bool isHost, bool isLocal, IRealtimePlayerProperties shared)
        {
            ActorID = actorID;
            UniqueID = uniqueID;
            UserID = userID;
            IsHost = isHost;
            IsLocal = isLocal;

            m_Properties.CopySharedFrom(shared);
            m_Properties.UniqueID = uniqueID;
            m_Properties.UserID = userID;
            m_Properties.IsActive = true;
        }
    }
}
