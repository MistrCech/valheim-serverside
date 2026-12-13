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
		Chat from outside the game: every line a program appends to <world>.chat.in is shown to everybody as chat of the name the line gives;
		docs/CHATLOG.md has the rules. The other direction is ChatLog.

		How a vanilla client shows such a message (decomp Chat.cs, Terminal.cs, ZNet.cs, game 1.0.32):
		- the routed RPC "ChatMessage" (Vector3 position, int type, UserInfo user, string text) goes to Chat.OnNewChatMessage;
		- the line in the chat window takes its name from the client's own player list, looked up by the user id of the message
		  (Terminal.AddString -> ZNet.TryGetPlayerByPlatformUserID); a user id that is not in the list gives no line at all, only an error in the
		  player's log. The name the message carries is used for the text over the screen and nothing else;
		- the player list is whatever the server sent last (the RPC "PlayerList", every two seconds).
		So each message is sent as a pair on the same connection: a player list that holds the real players and one more entry, with the name of
		the line and a user id no account has, and right after it the message with that user id. The game's next list, two seconds later at most,
		drops the entry again; the server's own list and the world's player history never hold it.

		The message is of the type "normal" (a white line, the text as written) or, with [ChatIn] Shout, a shout (yellow, in capitals). The client
		shows either type when it arrives as this routed RPC, whatever the distance; only a shout can make a pin on the map, and this one comes
		from a point far outside the world, so no map shows it. The floating text of a message that is out of sight goes to the edge of the screen.

		A reader of a file and a sender only: no patch, nothing of the game is changed. Off, nothing of this runs.
	*/
	public static class ChatIn
	{
		private const int Chunk = 65536;
		private const int MaxName = 40;
		private const int MaxText = 256;
		private const int PerSecond = 5;
		private const int MaxWaiting = 100;
		private const int Normal = 1;
		private const int Shout = 2;

		private static readonly int s_chat = "ChatMessage".GetStableHashCode();
		private static readonly Vector3 s_from = new Vector3(0f, 0f, -1000000f);
		private static readonly Queue<KeyValuePair<string, string>> s_waiting = new Queue<KeyValuePair<string, string>>();
		private static readonly FaultLog s_faults = new FaultLog("Chat in");
		private static string s_path;
		private static long s_offset;
		private static float s_next;

		// Called once when the plugin is installed.
		public static void Announce()
		{
			ServersidePlugin.logger.LogInfo("Chat in: on, lines of <world>.chat.in are shown to everybody as " + (Configuration.chatInShout.Value ? "shouts" : "chat"));
		}

		// Called from ServersidePlugin.Update while the mod is installed.
		public static void Tick()
		{
			if (!Configuration.chatInEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer() || ZNet.World == null || ZRoutedRpc.instance == null
				|| Time.realtimeSinceStartup < s_next)
			{
				return;
			}
			s_next = Time.realtimeSinceStartup + 1f;
			try
			{
				Read();
			}
			catch (Exception e)
			{
				s_faults.Warn(e);
			}
			for (int i = 0; i < PerSecond && s_waiting.Count > 0; i++)
			{
				KeyValuePair<string, string> message = s_waiting.Dequeue();
				Show(message.Key, message.Value);
			}
		}

		// New whole lines of the file. What the file held when the server started is skipped (it was written for an earlier run); a file that got
		// shorter is read from its start; a line with no end yet waits for it.
		private static void Read()
		{
			if (s_path == null)
			{
				s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(ZNet.World.m_fileSource), ZNet.World.m_name + ".chat.in");
				FileInfo first = new FileInfo(s_path);
				s_offset = first.Exists ? first.Length : 0;
				return;
			}
			FileInfo info = new FileInfo(s_path);
			if (!info.Exists)
			{
				s_offset = 0;
				return;
			}
			long length = info.Length;
			if (length < s_offset)
			{
				s_offset = 0;
			}
			if (length == s_offset)
			{
				return;
			}
			byte[] data = new byte[Math.Min(Chunk, length - s_offset)];
			int read = 0;
			using (FileStream file = new FileStream(s_path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
			{
				file.Seek(s_offset, SeekOrigin.Begin);
				while (read < data.Length)
				{
					int got = file.Read(data, read, data.Length - read);
					if (got <= 0)
					{
						break;
					}
					read += got;
				}
			}
			int end = read > 0 ? Array.LastIndexOf(data, (byte)'\n', read - 1) + 1 : 0;
			if (end == 0)
			{
				if (read >= Chunk)
				{
					// a line longer than anything this reads is no chat line
					s_offset += read;
					s_faults.Warn("a line of the file is longer than " + Chunk + " bytes, skipped");
				}
				return;
			}
			s_offset += end;
			foreach (string line in new UTF8Encoding(false).GetString(data, 0, end).Split('\n'))
			{
				if (string.IsNullOrWhiteSpace(line))
				{
					continue;
				}
				// never the line itself in the log: it is somebody's chat
				if (!TryParse(line, out string name, out string text))
				{
					s_faults.Warn("a line of the file is not {\"name\":\"...\",\"text\":\"...\"}, skipped");
					continue;
				}
				name = Clean(name, MaxName);
				text = Clean(text, MaxText);
				if (name.Length == 0 || text.Length == 0)
				{
					continue;
				}
				if (s_waiting.Count >= MaxWaiting)
				{
					s_waiting.Dequeue();
					s_faults.Warn("more than " + MaxWaiting + " lines waiting (" + PerSecond + " are shown a second), the oldest dropped");
				}
				s_waiting.Enqueue(new KeyValuePair<string, string>(name, text));
			}
		}

		// What the client would take for mark-up (it puts the name into rich text as it is) and what breaks a line: '<' and '>' are dropped, control
		// characters, line breaks and direction overrides become a blank, runs of blanks one blank; then at most max characters, a pair of UTF-16
		// units that make one character never split and a lone half of a pair dropped.
		internal static string Clean(string value, int max)
		{
			StringBuilder b = new StringBuilder(value.Length);
			bool blank = false;
			for (int i = 0; i < value.Length; i++)
			{
				char ch = value[i];
				if (ch == '<' || ch == '>')
				{
					continue;
				}
				if (char.IsHighSurrogate(ch) && i + 1 < value.Length && char.IsLowSurrogate(value[i + 1]))
				{
					if (blank && b.Length > 0)
					{
						b.Append(' ');
					}
					blank = false;
					b.Append(ch).Append(value[++i]);
					continue;
				}
				if (char.IsSurrogate(ch))
				{
					continue;
				}
				if (char.IsWhiteSpace(ch) || char.IsControl(ch) || ch == '\u200b' || (ch >= '\u202a' && ch <= '\u202e') || (ch >= '\u2066' && ch <= '\u2069'))
				{
					blank = true;
					continue;
				}
				if (blank && b.Length > 0)
				{
					b.Append(' ');
				}
				blank = false;
				b.Append(ch);
			}
			if (b.Length > max)
			{
				b.Length = char.IsHighSurrogate(b[max - 1]) ? max - 1 : max;
			}
			return b.ToString().TrimEnd();
		}

		// One JSON object with the strings "name" and "text"; other keys are passed over when their value is a string, a number, true, false or null.
		internal static bool TryParse(string line, out string name, out string text)
		{
			name = null;
			text = null;
			int i = 0;
			Blanks(line, ref i);
			if (i >= line.Length || line[i] != '{')
			{
				return false;
			}
			i++;
			Blanks(line, ref i);
			if (i < line.Length && line[i] == '}')
			{
				i++;
			}
			else
			{
				while (true)
				{
					Blanks(line, ref i);
					if (!TryString(line, ref i, out string key))
					{
						return false;
					}
					Blanks(line, ref i);
					if (i >= line.Length || line[i] != ':')
					{
						return false;
					}
					i++;
					Blanks(line, ref i);
					if (i >= line.Length)
					{
						return false;
					}
					if (line[i] == '"')
					{
						if (!TryString(line, ref i, out string value))
						{
							return false;
						}
						if (key == "name")
						{
							name = value;
						}
						else if (key == "text")
						{
							text = value;
						}
					}
					else
					{
						int start = i;
						while (i < line.Length && line[i] != ',' && line[i] != '}')
						{
							char ch = line[i];
							if (ch == '{' || ch == '[' || ch == '"')
							{
								return false;
							}
							i++;
						}
						if (i == start)
						{
							return false;
						}
					}
					Blanks(line, ref i);
					if (i >= line.Length)
					{
						return false;
					}
					if (line[i] == ',')
					{
						i++;
						continue;
					}
					if (line[i] == '}')
					{
						i++;
						break;
					}
					return false;
				}
			}
			Blanks(line, ref i);
			return i == line.Length && name != null && text != null;
		}

		private static void Blanks(string line, ref int i)
		{
			while (i < line.Length && (line[i] == ' ' || line[i] == '\t' || line[i] == '\r' || line[i] == '\n'))
			{
				i++;
			}
		}

		private static bool TryString(string line, ref int i, out string value)
		{
			value = null;
			if (i >= line.Length || line[i] != '"')
			{
				return false;
			}
			i++;
			StringBuilder b = new StringBuilder();
			while (i < line.Length)
			{
				char ch = line[i++];
				if (ch == '"')
				{
					value = b.ToString();
					return true;
				}
				if (ch != '\\')
				{
					b.Append(ch);
					continue;
				}
				if (i >= line.Length)
				{
					return false;
				}
				char escape = line[i++];
				switch (escape)
				{
					case '"': b.Append('"'); break;
					case '\\': b.Append('\\'); break;
					case '/': b.Append('/'); break;
					case 'b': b.Append('\b'); break;
					case 'f': b.Append('\f'); break;
					case 'n': b.Append('\n'); break;
					case 'r': b.Append('\r'); break;
					case 't': b.Append('\t'); break;
					case 'u':
						if (i + 4 > line.Length || !ushort.TryParse(line.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ushort unit))
						{
							return false;
						}
						b.Append((char)unit);
						i += 4;
						break;
					default:
						return false;
				}
			}
			return false;
		}

		// To every player who is in: the list with the extra entry, then the message that names it.
		private static void Show(string name, string text)
		{
			// a user id of a platform no account is on, the same for the same name
			string user = "Chat_" + ((uint)name.GetStableHashCode()).ToString(CultureInfo.InvariantCulture);
			List<ZNet.PlayerInfo> players = ZNet.instance.GetPlayerList();
			ZPackage list = new ZPackage();
			list.Write(players.Count + 1);
			foreach (ZNet.PlayerInfo player in players)
			{
				list.Write(player.m_name);
				list.Write(player.m_characterID);
				list.Write(player.m_userInfo.m_id.ToString());
				list.Write(player.m_userInfo.m_displayName);
				list.Write(player.m_userInfo.m_serverAssignedDisplayName);
				list.Write(player.m_userInfo.m_playfabId);
				list.Write(player.m_publicPosition);
				if (player.m_publicPosition)
				{
					list.Write(player.m_position);
				}
			}
			list.Write(name);
			list.Write(ZDOID.None);
			list.Write(user);
			list.Write("");
			list.Write("");
			list.Write("");
			list.Write(false);

			ZRoutedRpc routed = ZRoutedRpc.instance;
			ZRoutedRpc.RoutedRPCData data = new ZRoutedRpc.RoutedRPCData
			{
				m_msgID = routed.m_id + routed.m_rpcMsgID++,
				m_senderPeerID = routed.m_id,
				m_targetPeerID = ZRoutedRpc.Everybody,
				m_targetZDO = ZDOID.None,
				m_methodHash = s_chat,
			};
			data.m_parameters.Write(s_from);
			data.m_parameters.Write(Configuration.chatInShout.Value ? Shout : Normal);
			data.m_parameters.Write(name);
			data.m_parameters.Write(user);
			data.m_parameters.Write(text);
			ZPackage wire = new ZPackage();
			data.Serialize(wire);

			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (!peer.IsReady())
				{
					continue;
				}
				try
				{
					peer.m_rpc.Invoke("PlayerList", list);
					peer.m_rpc.Invoke("RoutedRPC", wire);
				}
				catch (Exception e)
				{
					s_faults.Warn(e);
				}
			}
		}
	}
}
