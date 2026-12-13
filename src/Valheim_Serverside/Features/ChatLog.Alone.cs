using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;

namespace Valheim_Serverside.Features
{
	public partial class ChatLog
	{
		/*
			A player who is alone shouts to nobody. Where the game has a relations provider (Steam's has), the sender's game sends one copy of a
			shout to each other player of its player list that has a character (Chat.CheckPermissionsAndSendChatMessageRPCsAsync, game 1.0.32), and
			the server sees a copy only on its way to another player.

			So, with [ChatLog] AloneEntry set, while at most one player of the list has a character, every player list the server sends gets one
			more entry at its end: that name, a character id of a game that is not connected, a user id no account has, no position. The player's
			game sends its shouts there too, through the server; the reader above writes them, and the server passes them to nobody (there is no
			such peer). A second player makes the entry go with the next list (every two seconds at most): the copies to that player pass the
			server anyway.

			What the entry changes in the player's game (decomp, game 1.0.32): the list of players in the menu shows it; the map does not (no public
			position); kills, cooking stations and fishing floats look players up by ids it does not have; ZNet.GetNrOfPlayers counts it, so a
			creature drop marked "one per player" gives one piece more while the entry is there. It comes last, because RelationsManager takes the
			first entry of the list for the host.
		*/
		private const long Nobody = 0x4E6F626F6479L;

		// The name of the entry, cleaned as a chat line's name is; empty: no entry.
		internal static string AloneName()
		{
			string name = Configuration.chatLogAloneEntry.Value;
			return string.IsNullOrEmpty(name) ? "" : ChatIn.Clean(name, ChatIn.MaxName);
		}

		// The user id the client keys a name on: of a platform no account is on, the same for the same name.
		internal static string UserFor(string name)
		{
			return "Chat_" + ((uint)name.GetStableHashCode()).ToString(CultureInfo.InvariantCulture);
		}

		private static bool Alone(List<ZNet.PlayerInfo> players)
		{
			int characters = 0;
			foreach (ZNet.PlayerInfo player in players)
			{
				if (!player.m_characterID.IsNone())
				{
					characters++;
				}
			}
			return characters <= 1;
		}

		// The player list as the game writes it (ZNet.WritePlayerInfo), then the entry for a player who is alone when it is due, then extraName
		// (ChatIn's speaker, no character) when it is not null.
		internal static ZPackage WritePlayers(List<ZNet.PlayerInfo> players, string extraName, string extraUser)
		{
			string alone = On() ? AloneName() : "";
			bool withAlone = alone.Length > 0 && Alone(players);
			ZPackage pkg = new ZPackage();
			pkg.Write(players.Count + (withAlone ? 1 : 0) + (extraName != null ? 1 : 0));
			foreach (ZNet.PlayerInfo player in players)
			{
				pkg.Write(player.m_name);
				pkg.Write(player.m_characterID);
				pkg.Write(player.m_userInfo.m_id.ToString());
				pkg.Write(player.m_userInfo.m_displayName);
				pkg.Write(player.m_userInfo.m_serverAssignedDisplayName);
				pkg.Write(player.m_userInfo.m_playfabId);
				pkg.Write(player.m_publicPosition);
				if (player.m_publicPosition)
				{
					pkg.Write(player.m_position);
				}
			}
			if (withAlone)
			{
				WriteEntry(pkg, alone, new ZDOID(Nobody, 1u), UserFor(alone));
			}
			if (extraName != null)
			{
				WriteEntry(pkg, extraName, ZDOID.None, extraUser);
			}
			return pkg;
		}

		private static void WriteEntry(ZPackage pkg, string name, ZDOID character, string user)
		{
			pkg.Write(name);
			pkg.Write(character);
			pkg.Write(user);
			pkg.Write("");
			pkg.Write("");
			pkg.Write("");
			pkg.Write(false);
		}

		// Every list the server sends to its players is written here (ZNet.SendPlayerList); the server's own list is not changed.
		[HarmonyPatch(typeof(ZNet), "WritePlayerInfo")]
		public static class ZNet_WritePlayerInfo_Patch
		{
			static void Postfix(List<ZNet.PlayerInfo> playerInfoList, ref ZPackage __result)
			{
				if (playerInfoList == null || !On() || AloneName().Length == 0 || !Alone(playerInfoList))
				{
					return;
				}
				try
				{
					__result = WritePlayers(playerInfoList, null, null);
				}
				catch (Exception e)
				{
					s_faults.Warn(e);
				}
			}
		}
	}
}
