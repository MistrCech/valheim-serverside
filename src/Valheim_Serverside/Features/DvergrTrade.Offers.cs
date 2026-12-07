using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class DvergrTrade
	{
		// ---- Offers -------------------------------------------------------------------------------------------------

		// "TrophySeeker:3 > BlackMarble:20, TrophySeekerBrute:1 > Ward:24" -> the offers; read again when the configured text changes.
		private static void RefreshOffers()
		{
			RefreshOffers(s_prices, Configuration.dvergrTradeOffers.Value, "Offers", "offer(s)");
			RefreshOffers(s_pricesAshlands, Configuration.dvergrTradeOffersAshlands.Value, "OffersAshlands", "offer(s) for the Ashlands");
		}

		// The list of the camp this ward belongs to. By the land its location is placed for, not the ground under the ward: that can be a neighbour's at the edge of a biome.
		private static Prices PricesOf(ZDO ward)
		{
			if (s_pricesAshlands.offers.Count == 0)
			{
				return s_prices;
			}
			Vector3 at = ward.GetPosition();
			Heightmap.Biome land = ZoneSystem.instance.m_locationInstances.TryGetValue(ZoneSystem.GetZone(at), out ZoneSystem.LocationInstance camp) && camp.m_location != null
				? camp.m_location.m_biome
				: WorldGenerator.instance.GetBiome(at);
			return land == Heightmap.Biome.AshLands ? s_pricesAshlands : s_prices;
		}

		private static void RefreshOffers(Prices prices, string config, string setting, string what)
		{
			string text = config ?? "";
			if (prices.from == text)
			{
				return;
			}
			prices.from = text;
			prices.version++;
			List<Offer> offers = new List<Offer>();
			HashSet<string> priced = new HashSet<string>();
			foreach (string raw in text.Split(','))
			{
				string entry = raw.Trim();
				if (entry.Length == 0)
				{
					continue;
				}
				int arrow = entry.IndexOf('>');
				if (arrow < 0)
				{
					WarnOnce("offer/" + setting + "/" + entry, $"DvergrTrade: {setting}: the offer '{entry}' has no '>' between its price and its reward; skipped");
					continue;
				}
				Offer offer = new Offer();
				List<string> names = new List<string>();
				List<int> counts = new List<int>();
				bool valid = true;
				foreach (string part in entry.Substring(0, arrow).Split('+'))
				{
					if (!SplitCount(part, out string name, out int count) || !IsItem(name))
					{
						WarnOnce("offer/" + setting + "/" + entry, $"DvergrTrade: {setting}: the offer '{entry}': '{part.Trim()}' is not an item with a count; skipped");
						valid = false;
						break;
					}
					int at = names.IndexOf(name);
					if (at >= 0)
					{
						counts[at] += count;
					}
					else
					{
						names.Add(name);
						counts.Add(count);
					}
				}
				if (!valid)
				{
					continue;
				}
				string reward = entry.Substring(arrow + 1).Trim();
				if (!SplitCount(reward, out string rewardName, out int rewardCount, true))
				{
					WarnOnce("offer/" + setting + "/" + entry, $"DvergrTrade: {setting}: the offer '{entry}': the reward '{reward}' is not an item with a count, nor Ward:<hours>; skipped");
					continue;
				}
				if (string.Equals(rewardName, "Ward", StringComparison.OrdinalIgnoreCase))
				{
					int colon = reward.LastIndexOf(':');
					if (colon < 0 || !double.TryParse(reward.Substring(colon + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double hours) || hours <= 0d || double.IsInfinity(hours))
					{
						WarnOnce("offer/" + setting + "/" + entry, $"DvergrTrade: {setting}: the offer '{entry}': Ward needs hours above 0 (Ward:24, Ward:1.5); skipped");
						continue;
					}
					offer.hours = hours;
				}
				else if (!IsItem(rewardName))
				{
					WarnOnce("offer/" + setting + "/" + entry, $"DvergrTrade: {setting}: the offer '{entry}': the game has no item '{rewardName}'; skipped");
					continue;
				}
				offer.priceNames = names.ToArray();
				offer.priceCounts = counts.ToArray();
				offer.rewardName = rewardName;
				offer.rewardCount = rewardCount;
				// One price item belongs to one offer: with two that take the same item, which of them is paid would depend on the count.
				string shared = null;
				foreach (string name in offer.priceNames)
				{
					if (priced.Contains(name))
					{
						shared = name;
						break;
					}
				}
				if (shared != null)
				{
					WarnOnce("offer/" + setting + "/" + entry, $"DvergrTrade: {setting}: the offer '{entry}' takes {shared}, which an offer before it already takes; the first in the list wins, this one is skipped");
					continue;
				}
				foreach (string name in offer.priceNames)
				{
					priced.Add(name);
				}
				offers.Add(offer);
			}
			prices.offers = offers;
			ServersidePlugin.logger.LogInfo($"DvergrTrade: {offers.Count} {what}: {string.Join("; ", offers.ConvertAll(o => DescribePlain(o)))}");
		}

		// "Name:count" or just "Name" (count 1). With allowWard the name may be Ward and the count is not read here.
		private static bool SplitCount(string part, out string name, out int count, bool allowWard = false)
		{
			name = null;
			count = 1;
			string trimmed = part.Trim();
			int colon = trimmed.LastIndexOf(':');
			name = colon < 0 ? trimmed : trimmed.Substring(0, colon).Trim();
			if (name.Length == 0)
			{
				return false;
			}
			if (allowWard && string.Equals(name, "Ward", StringComparison.OrdinalIgnoreCase))
			{
				return true;
			}
			if (colon >= 0 && (!int.TryParse(trimmed.Substring(colon + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out count) || count < 1 || count > 10000))
			{
				return false;
			}
			return true;
		}

		private static bool IsItem(string prefab)
		{
			GameObject item = ObjectDB.instance.GetItemPrefab(prefab);
			return item && item.GetComponent<ItemDrop>();
		}

		private static string Token(string prefab)
		{
			GameObject item = ObjectDB.instance.GetItemPrefab(prefab);
			return item ? item.GetComponent<ItemDrop>().m_itemData.m_shared.m_name : prefab;
		}

		// The item's name for the text of the sign: in SignLanguage, else as the server's language has it (English on a
		// dedicated server).
		private static string ServerName(string prefab)
		{
			string language = (Configuration.dvergrTradeSignLanguage.Value ?? "").Trim();
			if (language != s_namesLanguage)
			{
				s_names.Clear();
				s_signWords = language.Length > 0 ? Words(language) : null;
				s_namesLanguage = language;
			}
			if (s_names.TryGetValue(prefab, out string cached))
			{
				return cached;
			}
			string token = Token(prefab);
			string name = null;
			if (s_signWords != null && token.StartsWith("$", StringComparison.Ordinal))
			{
				s_signWords.TryGetValue(token.Substring(1), out name);
			}
			try
			{
				name = string.IsNullOrEmpty(name) && Localization.instance != null ? Localization.instance.Localize(token) : name;
			}
			catch (Exception)
			{
				// no localization on this server: the fallback below
			}
			if (string.IsNullOrEmpty(name) || name == token || name[0] == '[' || name[0] == '$')
			{
				name = token.StartsWith("$item_", StringComparison.Ordinal) ? token.Substring(6).Replace('_', ' ') : prefab;
			}
			s_names[prefab] = name;
			return name;
		}

		// The game's words in one language (key without the $ -> text), read from its own localization files. LoadCSV
		// only adds to the m_translations of the instance it is called on: one made without the constructor reads the
		// files and leaves Localization.instance, and so the language of everything else on the server, as it is.
		private static Dictionary<string, string> Words(string language)
		{
			Dictionary<string, string> words = new Dictionary<string, string>();
			try
			{
				Localization reader = (Localization)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(Localization));
				AccessTools.Field(typeof(Localization), "m_translations").SetValue(reader, words);
				foreach (TextAsset file in Resources.Load<LocalizationSettings>("LocalizationSettings").Localizations)
				{
					reader.LoadCSV(file, language);
				}
			}
			catch (Exception e)
			{
				ServersidePlugin.logger.LogWarning($"DvergrTrade: the game's words in SignLanguage {language} could not be read ({e.Message}); the sign keeps the server's names");
				return null;
			}
			if (words.Count == 0)
			{
				ServersidePlugin.logger.LogWarning($"DvergrTrade: the game has no language {language} (SignLanguage); the sign keeps the server's names");
				return null;
			}
			return words;
		}

		private static string Hours(double hours)
		{
			return hours.ToString("0.##", CultureInfo.InvariantCulture);
		}

		// a no-break space after the count, so neither the messages' wrap (it breaks at plain spaces) nor the sign's puts the
		// count on one line and the item on the next
		private static string Times(int count, string what)
		{
			return count.ToString(CultureInfo.InvariantCulture) + "\u00d7\u00a0" + what;
		}

		private static string WardText(double hours)
		{
			return (Configuration.dvergrTradeWardOffText.Value ?? "").Replace("{hours}", Hours(hours));
		}

		// One offer for a player's screen: item names are tokens, the player's own game puts them in their language.
		private static string DescribeToken(Offer offer)
		{
			StringBuilder text = new StringBuilder();
			for (int i = 0; i < offer.priceNames.Length; i++)
			{
				text.Append(i > 0 ? " + " : "").Append(Times(offer.priceCounts[i], Token(offer.priceNames[i])));
			}
			text.Append(" \u2192 ");
			text.Append(offer.hours > 0d ? WardText(offer.hours) : Times(offer.rewardCount, Token(offer.rewardName)));
			return text.ToString();
		}

		// One offer for the sign, which is not localized: the server's names.
		private static string DescribeSign(Offer offer)
		{
			StringBuilder text = new StringBuilder();
			for (int i = 0; i < offer.priceNames.Length; i++)
			{
				text.Append(i > 0 ? " + " : "").Append(Times(offer.priceCounts[i], ServerName(offer.priceNames[i])));
			}
			text.Append(": ");
			text.Append(offer.hours > 0d ? WardText(offer.hours) : Times(offer.rewardCount, ServerName(offer.rewardName)));
			return text.ToString();
		}

		// One offer for the log: prefab names.
		private static string DescribePlain(Offer offer)
		{
			StringBuilder text = new StringBuilder();
			for (int i = 0; i < offer.priceNames.Length; i++)
			{
				text.Append(i > 0 ? "+" : "").Append(offer.priceCounts[i]).Append("x ").Append(offer.priceNames[i]);
			}
			text.Append(" > ");
			text.Append(offer.hours > 0d ? "ward off " + Hours(offer.hours) + " h" : offer.rewardCount + "x " + offer.rewardName);
			return text.ToString();
		}

		private static string SignText(Prices prices)
		{
			string key = prices.version + "|" + Configuration.dvergrTradeSignTitle.Value + "|" + Configuration.dvergrTradeSignLanguage.Value + "|" + Configuration.dvergrTradeSignTextSize.Value + "|" + Configuration.dvergrTradeWardOffText.Value;
			if (key == prices.signKey)
			{
				return prices.signText;
			}
			// the game sizes a sign's text to fill its board, so it grew until one line broke ("... na 24" over "h"): each line in
			// <nobr> keeps it whole, and the text is sized to the longest instead (the hover text drops the tags)
			StringBuilder text = new StringBuilder();
			text.Append("<size=").Append(Configuration.dvergrTradeSignTextSize.Value).Append("%><nobr>").Append(Configuration.dvergrTradeSignTitle.Value).Append("</nobr>");
			foreach (Offer offer in prices.offers)
			{
				text.Append("\n<nobr>").Append(DescribeSign(offer)).Append("</nobr>");
			}
			text.Append("</size>");
			prices.signKey = key;
			prices.signText = text.ToString();
			ServersidePlugin.logger.LogInfo($"DvergrTrade: the sign{(prices == s_pricesAshlands ? " in the Ashlands" : "")} reads: {prices.signText.RemoveRichTextTags().Replace("\n", " / ")}");
			return prices.signText;
		}
	}
}
