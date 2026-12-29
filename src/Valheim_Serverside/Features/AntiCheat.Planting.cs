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
		// ---- paid planting ------------------------------------------------------------------------------------------------

		private static bool PaidPlanting()
		{
			return Configuration.antiCheatPaidPlanting.Value && ModeOf(Rule.Rate) != Mode.Off;
		}

		// After each package of object data from a player's game: the stamina of the character and the item in its right hand, when either has
		// changed. The game writes the stamina into the character in every physics step in which it changed and sends it with everything else that
		// changed, new objects first, so the package that carries a press of the cultivator (or the next one) carries what the press cost. The
		// mods that plant a grid pay their price in the frame of the press, before the plants that come after the first one (PlantEasily plants
		// two a frame), or do not pay it.
		private static void Sample(ZNetPeer peer)
		{
			if (peer.m_characterID.IsNone() || peer.m_characterID.UserID != peer.m_uid || CharacterTampered(peer))
			{
				return;
			}
			ZDO character = ZDOMan.instance.GetZDO(peer.m_characterID);
			if (character == null)
			{
				return;
			}
			float value = character.GetFloat(ZDOVars.s_stamina, -1f);
			if (!(value >= 0f) || value > StaminaCap)
			{
				// absent, not a number, or more than any character has
				return;
			}
			int right = character.GetInt(ZDOVars.s_rightItem, 0);
			long user = peer.m_uid;
			if (!s_stamina.TryGetValue(user, out List<Stamina> list))
			{
				s_stamina[user] = list = new List<Stamina>();
			}
			if (list.Count > 0 && list[list.Count - 1].right == right && Mathf.Abs(list[list.Count - 1].value - value) < 0.0005f)
			{
				return;
			}
			s_serial.TryGetValue(user, out long serial);
			s_serial[user] = ++serial;
			list.Add(new Stamina { serial = serial, at = Time.time, value = value, right = right });
			// the newest sample older than the memory stays: its value still holds
			while (list.Count > 2 && Time.time - list[1].at > StaminaMemorySeconds)
			{
				list.RemoveAt(0);
			}
		}

		private struct Payment
		{
			public int paid;
			public float before;
			public float credit;
			public float cost;
			public string why;
		}

		// How many plants of a group the player's own game paid for: the stamina of the character went down, from what it was when the first plant
		// arrived (the sum of its falls up to PaidSeconds after the last plant that came), by at least PlantStamina for each (times the world's
		// stamina rate), and the cultivator was in the hand. The game takes the stamina of a press and the seed and the wear of the tool in the same
		// frame, and the mods that plant a grid do the same for each plant (or leave it out, each with a switch); the server sees the stamina only,
		// and cannot tell why it fell.
		private static Payment PaidFor(long user, Chain chain)
		{
			Payment p = new Payment { cost = Mathf.Max(0.1f, Configuration.antiCheatPlantStamina.Value) * Mathf.Max(0f, Game.m_staminaRate) };
			if (!s_stamina.TryGetValue(user, out List<Stamina> list) || list.Count == 0)
			{
				p.why = "the server has seen no stamina of the character";
				return p;
			}
			// the newest sample the server had before the first plant (one that has been forgotten since, in a very long group, is replaced by the oldest left)
			int b = -1;
			for (int i = 0; i < list.Count; i++)
			{
				if (list[i].serial <= chain.sample)
				{
					b = i;
				}
			}
			if (b < 0)
			{
				if (chain.sample == 0L)
				{
					p.why = "the server had seen no stamina of the character before the plants";
					return p;
				}
				b = 0;
			}
			if (list[b].right != s_cultivator)
			{
				p.why = "the cultivator is not in the player's hand";
				return p;
			}
			p.before = list[b].value;
			float falls = 0f;
			float low = list[b].value;
			// what the character had when the press began: the stamina may have regenerated a little between the sample and the plants
			float peak = list[b].value;
			bool fell = false;
			for (int i = b + 1; i < list.Count && list[i].at <= chain.lastAt + PaidSeconds; i++)
			{
				falls += Mathf.Max(0f, list[i - 1].value - list[i].value);
				low = Mathf.Min(low, list[i].value);
				fell |= list[i].value < list[i - 1].value;
				if (!fell)
				{
					peak = Mathf.Max(peak, list[i].value);
				}
			}
			falls = Mathf.Min(falls, list[b].value + RegenAllowance);
			p.credit = falls;
			p.paid = p.cost <= 0.0005f || falls / p.cost + 0.001f >= chain.count ? chain.count : Mathf.FloorToInt(falls / p.cost + 0.001f);
			if (p.paid < chain.count && p.cost > 0.0005f && low <= ExhaustedStamina && falls >= p.cost && peak > PressStamina)
			{
				// The stamina ran out inside the group. The game takes what there is and no more, and a mod that does not look at the stamina for the
				// extras (PlantEasily) plants the rest of the grid all the same: the group is as paid as the character's stamina could make it.
				p.paid = chain.count;
				p.why = null;
			}
			return p;
		}

		// The plants of one player that follow each other within MinInterval are a group: what one press of a mod that plants a row or a grid
		// makes. The game plants one in 0.4 s, so RatePlants of them or more inside MinInterval are not the game's (the rule that was set from the
		// real world); they are let through when the player's own game paid for them (PaidFor), the first ones that were paid for, in the order
		// they came. Each plant is judged as it comes, against the group so far; the plants that came before the group was a burst are taken now if
		// they are not paid for. A group that is not a burst is left alone, as it always was.
		private static bool Group(Born born, long user, ZNetPeer peer, ZDO zdo, Info info, long planted, Vector3 pos)
		{
			if (ModeOf(Rule.Rate) == Mode.Off)
			{
				return false;
			}
			long window = (long)(Mathf.Max(0.01f, Configuration.antiCheatMinInterval.Value) * TimeSpan.TicksPerSecond);
			int need = Mathf.Max(2, Configuration.antiCheatRatePlants.Value);
			if (!s_chains.TryGetValue(user, out List<Chain> chains))
			{
				s_chains[user] = chains = new List<Chain>();
			}
			Chain chain = null;
			for (int i = chains.Count - 1; i >= 0 && chain == null; i--)
			{
				// (differences in double: a forged planting time may be anything a long can hold)
				if (born.at - chains[i].lastAt <= StaleSeconds && (Math.Abs((double)planted - (double)chains[i].lastTicks) <= window || (chains[i].bursty && born.at - chains[i].lastAt <= ContinueSeconds)))
				{
					chain = chains[i];
				}
			}
			if (chain == null)
			{
				chain = new Chain { sample = born.sample, firstTicks = planted, lastTicks = planted };
				chains.Add(chain);
				if (chains.Count > MaxChains)
				{
					chains.RemoveAt(0);
				}
			}
			chain.count++;
			chain.lastTicks = Math.Max(chain.lastTicks, planted);
			chain.lastAt = Mathf.Max(chain.lastAt, born.at);
			if (chain.ids.Count < ChainIds)
			{
				chain.ids.Add(zdo.m_uid);
			}
			if (!chain.bursty)
			{
				int at = chain.times.BinarySearch(planted);
				chain.times.Insert(at < 0 ? ~at : at, planted);
				if (chain.times.Count > 64)
				{
					chain.times.RemoveAt(0);
				}
				for (int i = 0; i + need <= chain.times.Count && !chain.bursty; i++)
				{
					chain.bursty = (double)chain.times[i + need - 1] - (double)chain.times[i] <= window;
				}
				if (chain.bursty)
				{
					s_groups++;
				}
			}
			// What another game has written to a character says nothing about its player.
			if (!chain.bursty || CharacterTampered(peer))
			{
				return false;
			}
			Payment pay = PaidFor(user, chain);
			string seen = pay.why ?? $"the stamina of the character went down by {pay.credit:0.#} (from {pay.before:0.#}) where the game takes {pay.cost:0.##} for each plant";
			if (!chain.logged && Rate("paid" + user, 5f))
			{
				chain.logged = true;
				Write($"{WhoIs(user, peer)}: a group of {chain.count} or more plants, each within {Configuration.antiCheatMinInterval.Value:0.##} s of the one before ({info.name} at {At(pos)}): {seen}; {Mathf.Min(pay.paid, chain.count)} of {chain.count} paid for so far{(pay.paid >= chain.count ? ": let through" : "")}");
			}
			string detail = $"a group of {chain.count} plants, each within {Configuration.antiCheatMinInterval.Value:0.##} s of the one before (the game plants one in 0.4 s), and not paid for as the game does: {seen}";
			bool taken = false;
			for (int i = chain.dealt; i < chain.ids.Count; i++)
			{
				if (i < pay.paid)
				{
					s_paidPlants++;
					continue;
				}
				ZDO member = ZDOMan.instance.GetZDO(chain.ids[i]);
				if (member != null)
				{
					Hit(Rule.Rate, user, peer, member, info.name, detail, member.GetPosition());
				}
				if (chain.ids[i] == zdo.m_uid)
				{
					taken = true;
				}
			}
			chain.dealt = chain.ids.Count;
			if (chain.count > chain.ids.Count)
			{
				// beyond the plants the group remembers
				if (chain.count - 1 >= pay.paid)
				{
					Hit(Rule.Rate, user, peer, zdo, info.name, detail, pos);
					taken = true;
				}
				else
				{
					s_paidPlants++;
				}
			}
			return taken;
		}

		private static void Burst(long user, ZNetPeer peer, ZDO zdo, Info info, float at, Vector3 pos)
		{
			if (ModeOf(Rule.Burst) == Mode.Off)
			{
				return;
			}
			if (!s_bursts.TryGetValue(user, out Queue<float> times))
			{
				s_bursts[user] = times = new Queue<float>();
			}
			times.Enqueue(at);
			while (times.Count > 0 && at - times.Peek() > 3f)
			{
				times.Dequeue();
			}
			int limit = Mathf.Max(2, Configuration.antiCheatBurstPieces.Value);
			if (times.Count >= limit && Rate("burst" + user, 10f))
			{
				Hit(Rule.Burst, user, peer, zdo, info.name, $"{times.Count} pieces in 3 s (the game places one in 0.4 s)", pos);
			}
		}

		// A dropped item's data (ItemDrop.SaveToZDO): the 1.0 game keeps stack, quality and durability inside one blob; older saves had keys of their own.
		private static void ReadDrop(ZDO zdo, out int stack, out int quality, out float durability, out bool cheated, out int worldLevel)
		{
			cheated = false;
			worldLevel = zdo.GetInt(ZDOVars.s_worldLevel, 0);
			stack = zdo.GetInt(ZDOVars.s_stack, 1);
			quality = zdo.GetInt(ZDOVars.s_quality, 1);
			durability = zdo.GetFloat(ZDOVars.s_durability, 0f);
			byte[] data = zdo.GetByteArray(ZDOVars.s_itemData);
			if (data != null && data.Length > 2)
			{
				try
				{
					ZPackage package = new ZPackage(data);
					global::Version.Item version = (global::Version.Item)package.ReadByte();
					ItemDrop.ItemData itemData = new ItemDrop.ItemData();
					ItemDrop.ItemData.Load(package, itemData, version);
					stack = itemData.m_stack;
					quality = itemData.m_quality;
					durability = itemData.m_durability;
					cheated = itemData.m_cheated;
					worldLevel = itemData.m_worldLevel;
				}
				catch (Exception)
				{
					// not readable: the keys above stand
				}
			}
		}

		// What is wrong with an item that has this stack, quality and durability, or null.
		private static string TooMuch(Info info, int stack, int quality, float durability)
		{
			if (stack > info.maxStack)
			{
				return $"stack of {stack}, the most the item can have is {info.maxStack}";
			}
			// Quality has no ceiling in the game since 1.0: the upgrade station takes it one step at a time past the recipe's top, and an egg or a
			// fish carries the level of the creature. So it is checked only against MaxQuality when the owner set one (0 = not checked).
			int maxQuality = Configuration.antiCheatMaxQuality.Value;
			if (maxQuality > 0 && quality > Mathf.Max(info.maxQuality, maxQuality))
			{
				return $"quality {quality}, more than MaxQuality {maxQuality}";
			}
			if (info.data.m_shared.m_useDurability && durability > info.data.GetMaxDurability(Mathf.Max(1, quality)) * 1.01f + 1f)
			{
				return $"durability {durability:0}, the most it can have is {info.data.GetMaxDurability(Mathf.Max(1, quality)):0}";
			}
			return null;
		}

		private static void JudgeItem(ZDO zdo, ZNetPeer peer, long user, Info info, Vector3 pos)
		{
			if (ModeOf(Rule.CheatItem) != Mode.Off && Unobtainable(info.name.GetStableHashCode()))
			{
				Hit(Rule.CheatItem, user, peer, zdo, info.name, "dropped on the ground; no recipe, drop, chest, trader or anything else in the game gives it", pos);
				return;
			}
			ReadDrop(zdo, out int stack, out int quality, out float durability, out bool cheated, out int worldLevel);
			if (ModeOf(Rule.WorldLevel) != Mode.Off && worldLevel > WorldLevelBound())
			{
				Hit(Rule.WorldLevel, user, peer, zdo, info.name, "dropped on the ground: " + WorldLevelText(worldLevel), pos);
				return;
			}
			if (ModeOf(Rule.Quality) != Mode.Off && quality > QualityBound(info.maxQuality))
			{
				Hit(Rule.Quality, user, peer, zdo, info.name, $"dropped on the ground: quality {quality}, its recipe ends at {info.maxQuality}", pos);
				return;
			}
			if (ModeOf(Rule.Items) == Mode.Off)
			{
				return;
			}
			string wrong = TooMuch(info, stack, quality, durability);
			if (wrong != null)
			{
				Hit(Rule.Items, user, peer, zdo, info.name, wrong, pos);
			}
			else if (cheated)
			{
				// Items that a cheating game made carry the game's mark in their data (NoCheatedTag and CheaterBypass keep it from being written);
				// so do items an admin handed out, which is why it is only a trace.
				Hit(Rule.CheatObject, user, peer, zdo, info.name, "the item carries the game's mark for cheating", pos);
			}
		}

		private static string NameOfCharacter(long id)
		{
			return CharacterGuard.NameOfCharacter(id) ?? "character " + id;
		}
	}
}
