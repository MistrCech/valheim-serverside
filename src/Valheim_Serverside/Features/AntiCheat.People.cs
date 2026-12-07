using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class AntiCheat
	{
		// ---- what the game knows -------------------------------------------------------------------------------------------

		// Every piece the game itself lets a player place: those in the build table of any item (the hammer, the hoe, the cultivator ...), and those
		// that an item's attack puts down (Attack.m_spawnOnTrigger with a Piece goes through Player.PlacePiece too, and so writes a creator).
		private static HashSet<int> Buildable()
		{
			if (s_buildable == null)
			{
				HashSet<int> set = new HashSet<int>();
				List<string> byAttack = new List<string>();
				int tools = 0;
				foreach (GameObject go in ObjectDB.instance.m_items)
				{
					ItemDrop.ItemData.SharedData shared = go ? go.GetComponent<ItemDrop>()?.m_itemData?.m_shared : null;
					if (shared == null)
					{
						continue;
					}
					PieceTable table = shared.m_buildPieces;
					if (table != null && table.m_pieces != null)
					{
						tools++;
						foreach (GameObject piece in table.m_pieces)
						{
							if (piece)
							{
								set.Add(piece.name.GetStableHashCode());
							}
						}
					}
					foreach (Attack attack in new[] { shared.m_attack, shared.m_secondaryAttack })
					{
						GameObject spawned = attack != null ? attack.m_spawnOnTrigger : null;
						if (spawned && spawned.GetComponent<Piece>() && set.Add(spawned.name.GetStableHashCode()))
						{
							byAttack.Add(spawned.name + " (" + go.name + ")");
						}
					}
				}
				s_buildable = set;
				ServersidePlugin.logger.LogInfo($"Anti-cheat: {set.Count} pieces in the build tables of {tools} tool(s) of the game and put down by attacks [{string.Join(", ", byAttack)}]; action {Configuration.antiCheatAction.Value}, admins {(Configuration.antiCheatExemptAdmins.Value ? "exempt" : "held to it as well")}.");
			}
			return s_buildable;
		}

		private static Info InfoOf(int hash)
		{
			if (s_info.TryGetValue(hash, out Info info))
			{
				return info;
			}
			GameObject prefab = ZNetScene.instance.GetPrefab(hash);
			if (prefab == null)
			{
				return null;
			}
			Piece piece = prefab.GetComponent<Piece>();
			ItemDrop drop = prefab.GetComponent<ItemDrop>();
			Plant plant = prefab.GetComponent<Plant>();
			info = new Info
			{
				name = prefab.name,
				buildable = Buildable().Contains(hash),
				piece = piece != null,
				plant = plant != null,
				character = prefab.GetComponent<Character>() != null,
				container = prefab.GetComponent<Container>() != null,
				item = drop != null && drop.m_itemData != null && drop.m_itemData.m_shared != null,
				// Vines are put against a wall and turned to it, and so are a few other pieces; they are not judged by their turn.
				tilting = (plant != null && plant.m_attachDistance > 0f)
			};
			if (info.item)
			{
				info.data = drop.m_itemData;
				info.maxStack = Mathf.Max(1, drop.m_itemData.m_shared.m_maxStackSize);
				info.maxQuality = Mathf.Max(1, drop.m_itemData.m_shared.m_maxQuality);
			}
			if (piece != null)
			{
				info.allowedInDungeons = piece.m_allowedInDungeons;
				info.onlyInBiome = piece.m_onlyInBiome;
				info.cultivatedOnly = piece.m_cultivatedGroundOnly;
			}
			s_info[hash] = info;
			return info;
		}

		// ---- people -------------------------------------------------------------------------------------------------------

		// The id of the player whose connection this is, from its own character; a character that another game made says nothing about this one.
		private static long PlayerId(ZNetPeer peer)
		{
			if (peer == null || peer.m_characterID.IsNone() || peer.m_characterID.UserID != peer.m_uid)
			{
				return 0L;
			}
			ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
			return character != null ? character.GetLong(ZDOVars.s_playerID, 0L) : 0L;
		}

		private static bool IsAdmin(ZNetPeer peer)
		{
			return Configuration.antiCheatExemptAdmins.Value && peer != null && peer.m_socket != null && ZNet.instance.IsAdmin(peer.m_socket.GetHostName());
		}

		// The same, remembered for a few seconds per session: a game makes objects by the hundred and the account does not change.
		private static bool AdminOf(ZNetPeer peer)
		{
			if (s_adminAt.TryGetValue(peer.m_uid, out KeyValuePair<float, bool> known) && Time.time - known.Key < 10f)
			{
				return known.Value;
			}
			bool admin = IsAdmin(peer);
			s_adminAt[peer.m_uid] = new KeyValuePair<float, bool>(Time.time, admin);
			return admin;
		}

		private static bool IsAdminAccount(string account)
		{
			return Configuration.antiCheatExemptAdmins.Value && !string.IsNullOrEmpty(account) && ZNet.instance.IsAdmin(account);
		}

		private static string Who(ZNetPeer peer)
		{
			return $"{Clean(peer.m_playerName)} ({(peer.m_socket != null ? peer.m_socket.GetHostName() : "?")}, character {PlayerId(peer)})";
		}

		private static string WhoIs(long user, ZNetPeer peer)
		{
			if (peer != null)
			{
				return s_who[user] = Who(peer);
			}
			return s_who.TryGetValue(user, out string known) ? known + " (left)" : $"a game with session {user} (left)";
		}

		// A player's name goes into a log line: no line breaks or other control characters, or a name could forge a line.
		private static string Clean(string name)
		{
			if (string.IsNullOrEmpty(name))
			{
				return "?";
			}
			char[] c = name.ToCharArray();
			for (int i = 0; i < c.Length; i++)
			{
				if (char.IsControl(c[i]))
				{
					c[i] = ' ';
				}
			}
			return new string(c);
		}

		private static string At(Vector3 p)
		{
			return $"{p.x:0},{p.z:0}";
		}

		private static bool Rate(string key, float seconds)
		{
			if (s_rate.Count > 4000)
			{
				s_rate.Clear();
			}
			if (s_rate.TryGetValue(key, out float last) && Time.time - last < seconds)
			{
				return false;
			}
			s_rate[key] = Time.time;
			return true;
		}

		private static void Fault(Exception e)
		{
			if (Time.realtimeSinceStartup - s_errorsSince > 900f)
			{
				s_errorsSince = Time.realtimeSinceStartup;
				s_errors = 0;
			}
			if (s_errors++ < 20)
			{
				ServersidePlugin.logger.LogWarning($"Anti-cheat: {e}");
			}
		}
	}
}
