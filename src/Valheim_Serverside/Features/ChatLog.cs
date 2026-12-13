using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		One line per chat message in <world>.chat.log, for a reader outside the game (a bot that relays the chat); docs/CHATLOG.md has the rules.

		What the game sends, and so what the server can see (decomp Talker.cs, Chat.cs):
		- say and whisper: the routed RPC "Say" to the sender's own character (int type, UserInfo user, string text),
		- shout: the routed RPC "ChatMessage" to nobody in particular (Vector3 position, int type, UserInfo user, string text);
		  the same RPC with type 3 and no text is a map ping.
		Where the game has a relations provider the sender's game sends one copy to each recipient instead of one to everybody, so the same message
		can arrive several times (hence the two seconds in which the same text of the same player counts once), or, for a player who is alone, not at all
		(unless [ChatLog] AloneEntry is set: ChatLog.Alone.cs).

		A reader only: nothing is dropped, nothing is changed, but for the entry of [ChatLog] AloneEntry in the player lists the server sends. Off,
		nothing of this runs (no patch is applied).
	*/
	public partial class ChatLog : IFeature
	{
		public bool FeatureEnabled()
		{
			return Configuration.chatLogEnabled.Value;
		}

		private const int MaxText = 500;
		private const float SameMessageSeconds = 2f;

		private static readonly int s_say = "Say".GetStableHashCode();
		private static readonly int s_chat = "ChatMessage".GetStableHashCode();
		private static readonly Dictionary<string, float> s_recent = new Dictionary<string, float>();
		private static readonly List<string> s_old = new List<string>();
		private static string s_path;
		private static readonly FaultLog s_faults = new FaultLog("Chat log");

		private static bool On()
		{
			return Configuration.chatLogEnabled.Value && ZNet.instance != null && ZNet.instance.IsServer();
		}

		// Called once when the plugin is installed.
		public static void Announce()
		{
			string alone = AloneName();
			ServersidePlugin.logger.LogInfo($"Chat log: on, whispers {(Configuration.chatLogWhispers.Value ? "written" : "not written")}, "
				+ (alone.Length > 0 ? "a player who is alone gets the list entry '" + alone + "'" : "no list entry for a player who is alone"));
		}

		// A reader of the routed RPCs, like DeathLog's: compares the method by hash before it reads anything more, reads from the package and puts the
		// position back, and never drops anything.
		[HarmonyPatch(typeof(ZRoutedRpc), "RPC_RoutedRPC")]
		public static class ZRoutedRpc_RPC_RoutedRPC_Patch
		{
			[HarmonyPriority(Priority.Last)]
			static void Prefix(ZRpc rpc, ZPackage pkg, bool __runOriginal)
			{
				// a message another prefix dropped never reaches anybody
				if (pkg == null || !__runOriginal || !On())
				{
					return;
				}
				int start = pkg.GetPos();
				try
				{
					pkg.ReadLong();
					pkg.ReadLong();
					pkg.ReadLong();
					ZDOID target = pkg.ReadZDOID();
					int method = pkg.ReadInt();
					if (method != s_say && method != s_chat)
					{
						return;
					}
					// the sender is the connection, never the id the package says
					ZNetPeer peer = ZNet.instance.GetPeer(rpc);
					if (peer == null)
					{
						return;
					}
					bool say = method == s_say;
					if (say ? (!Peers.OwnsCharacter(peer) || target != peer.m_characterID) : !target.IsNone())
					{
						return;
					}
					ZPackage parameters = pkg.ReadPackage();
					if (!say)
					{
						parameters.ReadVector3();
					}
					int type = parameters.ReadInt();
					parameters.ReadString();
					parameters.ReadString();
					string text = parameters.ReadString();
					Note(peer, type, text);
				}
				catch (Exception e)
				{
					s_faults.Warn(e);
				}
				finally
				{
					pkg.SetPos(start);
				}
			}
		}

		private static void Note(ZNetPeer peer, int type, string text)
		{
			if (type < 0 || type > 2 || string.IsNullOrWhiteSpace(text) || (type == 0 && !Configuration.chatLogWhispers.Value))
			{
				return;
			}
			text = Cut(text.Trim());
			float now = Time.realtimeSinceStartup;
			string key = peer.m_uid.ToString(CultureInfo.InvariantCulture) + "|" + type.ToString(CultureInfo.InvariantCulture) + "|" + text;
			if (s_recent.TryGetValue(key, out float before) && now - before <= SameMessageSeconds)
			{
				return;
			}
			s_old.Clear();
			foreach (KeyValuePair<string, float> kv in s_recent)
			{
				if (now - kv.Value > SameMessageSeconds)
				{
					s_old.Add(kv.Key);
				}
			}
			foreach (string old in s_old)
			{
				s_recent.Remove(old);
			}
			s_recent[key] = now;
			string kind = type == 0 ? "whisper" : type == 1 ? "say" : "shout";
			Append("{\"time\":" + LogFormat.Json(DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture))
				+ ",\"player\":" + LogFormat.Json(peer.m_playerName)
				+ ",\"id\":" + LogFormat.Json(LogFormat.Account(peer))
				+ ",\"type\":" + LogFormat.Json(kind)
				+ ",\"text\":" + LogFormat.Json(text) + "}");
		}

		// At most MaxText characters, a surrogate pair never split.
		private static string Cut(string text)
		{
			if (text.Length <= MaxText)
			{
				return text;
			}
			int length = char.IsHighSurrogate(text[MaxText - 1]) ? MaxText - 1 : MaxText;
			return text.Substring(0, length);
		}

		// <world>.chat.log next to the world save, as GuardLog finds its file; UTF-8, LF.
		private static void Append(string line)
		{
			try
			{
				if (s_path == null)
				{
					if (ZNet.World == null)
					{
						return;
					}
					s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(ZNet.World.m_fileSource), ZNet.World.m_name + ".chat.log");
				}
				File.AppendAllText(s_path, line + "\n", new UTF8Encoding(false));
			}
			catch (Exception e)
			{
				s_faults.Warn(e);
			}
		}
	}
}
