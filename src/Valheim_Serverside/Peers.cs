namespace Valheim_Serverside
{
	/*
		What the plugin takes as true about the game at the other end of a connection.

		A game tells the server which object is its character (the "CharacterID" RPC), and the server keeps whatever it was told
		in ZNetPeer.m_characterID. The first half of an object's id is the session that made it, so the character a game made
		itself carries that game's session. Every feature that asks "which player is this connection" asks here, and a
		connection that names an object another game made is nobody: it has no character and its player id is 0.
	*/
	public static class Peers
	{
		public static bool OwnsCharacter(ZNetPeer peer)
		{
			return peer != null && !peer.m_characterID.IsNone() && peer.m_characterID.UserID == peer.m_uid;
		}

		// The connection's own character, or null: none yet, not loaded, or the object it names is another game's.
		public static ZDO Character(ZNetPeer peer)
		{
			return OwnsCharacter(peer) && ZDOMan.instance != null ? ZDOMan.instance.GetZDO(peer.m_characterID) : null;
		}

		// The id of the player whose connection this is (the character's "playerID"), or 0.
		public static long PlayerId(ZNetPeer peer)
		{
			ZDO character = Character(peer);
			return character != null ? character.GetLong(ZDOVars.s_playerID, 0L) : 0L;
		}
	}
}
