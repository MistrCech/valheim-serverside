using System.Text;

namespace Valheim_Serverside.Features
{
	// What the plugin's JSON-line files (the death log, the chat log) have in common.
	internal static class LogFormat
	{
		// A JSON string (or null): quotes, backslashes and control characters escaped, so a name or a chat text cannot break the line; a lone surrogate is written as an escape.
		public static string Json(string text)
		{
			if (text == null)
			{
				return "null";
			}
			StringBuilder b = new StringBuilder(text.Length + 2);
			b.Append('"');
			for (int i = 0; i < text.Length; i++)
			{
				char ch = text[i];
				switch (ch)
				{
					case '"': b.Append("\\\""); break;
					case '\\': b.Append("\\\\"); break;
					case '\n': b.Append("\\n"); break;
					case '\r': b.Append("\\r"); break;
					case '\t': b.Append("\\t"); break;
					default:
						bool pair = char.IsHighSurrogate(ch) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]);
						if (pair)
						{
							b.Append(ch).Append(text[++i]);
						}
						else if (ch < 0x20 || ch == 0x7f || ch == '\u2028' || ch == '\u2029' || char.IsSurrogate(ch) || char.IsControl(ch))
						{
							b.Append("\\u").Append(((int)ch).ToString("x4"));
						}
						else
						{
							b.Append(ch);
						}
						break;
				}
			}
			return b.Append('"').ToString();
		}

		// The account id as the guard log writes it (AntiCheat.Who: <name> (<id>, character <n>)).
		public static string Account(ZNetPeer peer)
		{
			return peer != null && peer.m_socket != null ? peer.m_socket.GetHostName() : "?";
		}
	}
}
