using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	/*
		Characters whose name contains a forbidden word (ForbiddenNames), checked once at every join, as soon as the character's id is known and before
		the freshness decision. A name check and nothing more: the name and each word are normalised the same way (Normalise), then "the name contains the word".
	*/
	public partial class CharacterGuard
	{
		// A word that normalises to fewer characters than this would match half the names there are.
		private const int MinWordLength = 3;

		private sealed class Word
		{
			public string raw, normal;
		}

		private static string s_wordsFrom;
		private static List<Word> s_words = new List<Word>();

		/*
			Letters that look like others, in the order of the rules: Unicode decomposition (FormKD) with the combining marks dropped and lower case; look-alikes to one
			letter (0 o; 1 l | ! Cyrillic i I -> i; 3 and Cyrillic e -> e; 4 @ Cyrillic a -> a; 5 $ Cyrillic dze -> s; 7 Cyrillic te -> t; Cyrillic o -> o; Cyrillic er -> p;
			c, Cyrillic es, Cyrillic ka, q -> k; v -> u; z -> s); everything that is not a letter or a digit dropped; a run of the same character made one.
		*/
		internal static string Normalise(string text)
		{
			if (string.IsNullOrEmpty(text))
			{
				return "";
			}
			string decomposed;
			try
			{
				decomposed = text.Normalize(NormalizationForm.FormKD);
			}
			catch (Exception)
			{
				decomposed = text;
			}
			StringBuilder b = new StringBuilder(decomposed.Length);
			foreach (char original in decomposed)
			{
				UnicodeCategory category = char.GetUnicodeCategory(original);
				if (category == UnicodeCategory.NonSpacingMark || category == UnicodeCategory.SpacingCombiningMark || category == UnicodeCategory.EnclosingMark)
				{
					continue;
				}
				char c = LookAlike(char.ToLowerInvariant(original));
				if (!char.IsLetterOrDigit(c) || (b.Length > 0 && b[b.Length - 1] == c))
				{
					continue;
				}
				b.Append(c);
			}
			return b.ToString();
		}

		private static char LookAlike(char c)
		{
			switch (c)
			{
				case '0': case 'о': return 'o';
				case '1': case 'l': case '|': case '!': case 'і': case 'І': return 'i';
				case '3': case 'е': return 'e';
				case '4': case '@': case 'а': return 'a';
				case '5': case '$': case 'ѕ': return 's';
				case '7': case 'т': return 't';
				case 'р': return 'p';
				case 'c': case 'с': case 'к': case 'q': return 'k';
				case 'v': return 'u';
				case 'z': return 's';
				default: return c;
			}
		}

		// The words of a comma separated list, as written and normalised; a word shorter than MinWordLength after normalising is left out (and named in tooShort).
		private static List<Word> ParseWords(string list, List<string> tooShort)
		{
			List<Word> words = new List<Word>();
			foreach (string piece in (list ?? "").Split(','))
			{
				string raw = piece.Trim();
				if (raw.Length == 0)
				{
					continue;
				}
				string normal = Normalise(raw);
				if (normal.Length < MinWordLength)
				{
					tooShort?.Add(raw);
				}
				else
				{
					words.Add(new Word { raw = raw, normal = normal });
				}
			}
			return words;
		}

		// The word of the list, as it was written there, that the name contains; null if none (or an empty list).
		internal static string ForbiddenWordIn(string name, string list)
		{
			return ForbiddenWordIn(name, ParseWords(list, null));
		}

		private static string ForbiddenWordIn(string name, List<Word> words)
		{
			if (words.Count == 0)
			{
				return null;
			}
			string normal = Normalise(name);
			foreach (Word word in words)
			{
				if (normal.Contains(word.normal))
				{
					return word.raw;
				}
			}
			return null;
		}

		private static List<Word> ForbiddenWords()
		{
			string list = Configuration.characterGuardForbiddenNames.Value ?? "";
			if (!string.Equals(list, s_wordsFrom, StringComparison.Ordinal))
			{
				s_wordsFrom = list;
				s_words = ParseWords(list, null);
			}
			return s_words;
		}

		private static string[] ExemptEntries()
		{
			return (Configuration.characterGuardForbiddenNamesExempt.Value ?? "").Split(',').Select(e => e.Trim()).Where(e => e.Length > 0).ToArray();
		}

		// What the start line says about the names: nothing when no word is configured.
		private static string ForbiddenNamesStartLine()
		{
			List<string> tooShort = new List<string>();
			List<Word> words = ParseWords(Configuration.characterGuardForbiddenNames.Value, tooShort);
			foreach (string raw in tooShort)
			{
				ServersidePlugin.logger.LogWarning($"Character guard: ForbiddenNames: \"{raw}\" is shorter than {MinWordLength} characters once normalised and is ignored");
			}
			if (words.Count == 0)
			{
				return "";
			}
			return $" Forbidden names: {words.Count} word(s), action {Configuration.characterGuardForbiddenNameAction.Value}, {ExemptEntries().Length} exemption(s).";
		}

		/*
			True when the character is turned away for its name (the kick is scheduled and the guard's other decisions are not made); false when it is let in or only logged.
			Called once for a session, the first time the character's id is known.
		*/
		private static bool NameTurnsAway(ZNetPeer peer, Session session, long id)
		{
			Action action = Configuration.characterGuardForbiddenNameAction.Value;
			List<Word> words = ForbiddenWords();
			if (action == Action.Ignore || words.Count == 0)
			{
				return false;
			}
			string account = peer.m_socket.GetHostName();
			if (Configuration.characterGuardExemptAdmins.Value && ZNet.instance.IsAdmin(account))
			{
				return false;
			}
			string word = ForbiddenWordIn(peer.m_playerName, words);
			if (word == null)
			{
				return false;
			}
			string idText = id.ToString(CultureInfo.InvariantCulture);
			if (ExemptEntries().Any(e => string.Equals(e, idText, StringComparison.Ordinal) || string.Equals(e, account, StringComparison.OrdinalIgnoreCase)))
			{
				return false;
			}
			string what = $"{peer.m_playerName} ({account}) joined with a name this server does not allow (it contains \"{word}\")";
			GuardLog.Write(what + (action == Action.Kick ? ": kicked" : ": logged"));
			if (action == Action.Log)
			{
				ServersidePlugin.logger.LogWarning("Character guard: " + what);
				return false;
			}
			// shown in the middle of the screen as the new-character kick is, and held for as long
			float delay = Mathf.Max(KickDelaySeconds, PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, Configuration.characterGuardForbiddenNameMessage.Value));
			ServersidePlugin.logger.LogWarning($"Character guard: {what}. Kicking in {delay:0} s.");
			session.decided = true;
			session.kickAt = Time.time + delay;
			return true;
		}
	}
}
