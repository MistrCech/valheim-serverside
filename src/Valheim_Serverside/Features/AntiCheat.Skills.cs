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
		// ---- Stamina ------------------------------------------------------------------------------------------------------------

		private static void Swung(ZNetPeer peer, ZDO character, Fighter f, float now, float stamina)
		{
			if (stamina < 0f || now - f.lastAttack < SameAttackSeconds)
			{
				return;
			}
			ItemDrop.ItemData.SharedData weapon = WeaponIn(character, out int quality, out string name);
			if (weapon == null || weapon.m_attack == null)
			{
				return;
			}
			float cost = weapon.m_attack.m_attackStamina;
			if (weapon.m_secondaryAttack != null && !string.IsNullOrEmpty(weapon.m_secondaryAttack.m_attackAnimation))
			{
				cost = Mathf.Min(cost, weapon.m_secondaryAttack.m_attackStamina);
			}
			if (cost < 4f)
			{
				return;
			}
			f.lastAttack = now;
			f.attacks.Add(new Beat { at = now, stamina = stamina, revision = character.DataRevision });
			f.attacks.RemoveAll(a => now - a.at > StaminaWindowSeconds);
			int needed = Configuration.antiCheatStaminaAttacks.Value;
			if (f.attacks.Count < needed)
			{
				return;
			}
			float min = f.attacks.Min(a => a.stamina), maxStamina = f.attacks.Max(a => a.stamina);
			uint first = f.attacks.Min(a => a.revision), last = f.attacks.Max(a => a.revision);
			if (maxStamina - min < 1f && min > 0f && last - first >= 10)
			{
				// The hit samples alone are not enough: a player whose stamina is back at the top at every attack gives constant hit samples too. The game waits
				// a second after an attack before it regenerates, so an honest character shows (top - cost) in the half-second samples taken in between.
				float since = f.attacks[0].at;
				List<Beat> between = f.ticks.Where(t => t.at >= since).ToList();
				if (between.Count < MinTickSamples)
				{
					return;
				}
				float tickMin = between.Min(t => t.stamina), tickMax = between.Max(t => t.stamina);
				if (tickMax - tickMin >= 1f || tickMin <= 0f)
				{
					return;
				}
				Finding(Rule.Stamina, peer, name, $"{f.attacks.Count} attacks in {now - f.attacks[0].at:0.#} s with a weapon that costs {cost:0.#}, stamina stayed at {maxStamina:0.#} at the hits and {tickMin:0.#}..{tickMax:0.#} in {between.Count} samples between them", character.GetPosition());
				f.attacks.Clear();
				f.ticks.Clear();
			}
		}

		// Every half second, for each fighter who has attacked within the window: the stamina its character shows now (what Swung compares with the hit samples).
		private static void SampleStamina()
		{
			float now = Time.time;
			foreach (Fighter f in s_fighters.Values)
			{
				f.ticks.RemoveAll(t => now - t.at > StaminaWindowSeconds);
				if (f.attacks.Count == 0 || now - f.attacks[f.attacks.Count - 1].at > StaminaWindowSeconds)
				{
					continue;
				}
				ZNetPeer peer = ZNet.instance.GetPeer(f.user);
				ZDO character = peer != null ? Fighting(peer) : null;
				float stamina = character != null ? character.GetFloat(ZDOVars.s_stamina, -1f) : -1f;
				if (stamina >= 0f)
				{
					f.ticks.Add(new Beat { at = now, stamina = stamina, revision = character.DataRevision });
				}
			}
		}

		// ---- Skills ----------------------------------------------------------------------------------------------------------------

		private class SkillAccount
		{
			public long id;
			public string name = "";
			public bool exact;
			public DateTime since;
			public readonly Dictionary<int, float> first = new Dictionary<int, float>();
			public readonly Dictionary<int, double> xp = new Dictionary<int, double>();
		}

		private static readonly Dictionary<long, SkillAccount> s_skillAccounts = new Dictionary<long, SkillAccount>();
		private static string s_skillsPath;
		private static DateTime s_skillsStarted;
		private static bool s_skillsLoaded;
		private static bool s_skillsFailed;
		private static bool s_skillsDirty;
		private static float s_skillsNextSave;
		private const float OpenWaitSeconds = 15f;
		private const float SkillsSaveSeconds = 300f;

		// The account of the character this peer plays, opened when it is first seen: exact (every skill starts at 0) when the character guard says it is new
		// and fresh (and the ledger's grace is over), else unverified. The raid list that decides it comes from the player's game a moment after it joins, so
		// an account that is not exact yet is tried again until OpenWaitSeconds after the player was first seen.
		private static SkillAccount AccountOf(ZNetPeer peer, ZDO character, Fighter f)
		{
			long id = character.GetLong(ZDOVars.s_playerID, 0L);
			if (id == 0L || s_skillsFailed)
			{
				return null;
			}
			if (!s_skillsLoaded)
			{
				LoadSkills();
				if (s_skillsFailed)
				{
					return null;
				}
			}
			if (s_skillAccounts.TryGetValue(id, out SkillAccount account))
			{
				account.name = peer.m_playerName;
				return account;
			}
			CharacterGuard.EnsureFootprint();
			bool fresh = (DateTime.UtcNow - s_skillsStarted).TotalHours >= Configuration.itemLedgerGraceHours.Value && CharacterGuard.IsBrandNew(peer, character, id);
			if (!fresh && Time.time - f.seen < OpenWaitSeconds)
			{
				return null;
			}
			CombatBounds();
			account = new SkillAccount { id = id, name = peer.m_playerName, exact = fresh, since = DateTime.UtcNow };
			if (fresh)
			{
				foreach (Skills.SkillType skill in TrackedSkills)
				{
					account.first[(int)skill] = 0f;
					account.xp[(int)skill] = 0.0;
				}
			}
			s_skillAccounts[id] = account;
			s_skillsDirty = true;
			GuardLog.Write($"{peer.m_playerName} ({id}): skills account opened, " + (fresh ? "exact from zero (a new, fresh character)" : "what it could do when counting began is unknown; judged on its growth from its first levels seen"));
			return account;
		}

		// The most one hit raises a skill by is the hit's own word: held to the most any attack in the game gives.
		private static float s_raiseCap;

		private static float RaiseCap()
		{
			if (s_raiseCap > 0f)
			{
				return s_raiseCap;
			}
			float most = 1f;
			try
			{
				foreach (GameObject prefab in ObjectDB.instance.m_items)
				{
					ItemDrop.ItemData.SharedData shared = prefab ? prefab.GetComponent<ItemDrop>()?.m_itemData?.m_shared : null;
					if (shared == null)
					{
						continue;
					}
					foreach (Attack attack in new[] { shared.m_attack, shared.m_secondaryAttack })
					{
						if (attack != null && !float.IsNaN(attack.m_raiseSkillAmount))
						{
							most = Mathf.Max(most, attack.m_raiseSkillAmount);
						}
					}
				}
			}
			catch (Exception e)
			{
				Fault(e);
				return 100f;
			}
			s_raiseCap = Mathf.Min(most, 100f);
			return s_raiseCap;
		}

		private static void Learned(ZNetPeer peer, ZDO character, Fighter f, HitData hit, Vector3 pos)
		{
			SkillAccount account = AccountOf(peer, character, f);
			if (account == null)
			{
				return;
			}
			CombatBounds();
			Earned(account, (int)hit.m_skill, hit.m_skillRaiseAmount);
			// The level belongs to the weapon's own skill, which is not always the skill the experience goes to.
			Skills.SkillType of = LevelSkill(character, hit.m_skill);
			if (!IsTracked(of))
			{
				return;
			}
			int key = (int)of;
			float level = float.IsNaN(hit.m_skillLevel) ? 0f : Mathf.Clamp(hit.m_skillLevel, 0f, 1000f);
			if (!account.first.ContainsKey(key))
			{
				// First seen, not from zero: the most it could have had then is what the hit says.
				account.first[key] = account.exact ? 0f : level;
			}
			if (!account.xp.ContainsKey(key))
			{
				account.xp[key] = 0.0;
			}
			float least = Mathf.Max(0f, level - (s_skillBonus.TryGetValue(key, out float bonus) ? bonus : 0f));
			int claimed = Mathf.Clamp(Mathf.FloorToInt(least), 0, 100);
			int from = Mathf.Clamp(Mathf.FloorToInt(account.first[key]), 0, 100);
			float needed = s_levelCost[claimed] - s_levelCost[from];
			float allowed = Configuration.antiCheatSkillGainFactor.Value * (float)account.xp[key] + Configuration.antiCheatSkillAllowance.Value;
			if (needed <= allowed)
			{
				return;
			}
			if (f.skillFound.TryGetValue(key, out float last) && Time.time - last < 600f)
			{
				return;
			}
			f.skillFound[key] = Time.time;
			Finding(Rule.Skills, peer, "Player", $"{of} level >= {claimed} (sent {hit.m_skillLevel:0}), it has earned at most {account.xp[key]:0} experience of the {needed:0} needed since {account.since:yyyy-MM-dd}"
				+ (account.exact ? " (exact from zero)" : $" (first seen at {account.first[key]:0})"), pos);
		}

		private static void Earned(SkillAccount account, int key, float raise)
		{
			float step = s_skillStep.TryGetValue(key, out float s) ? s : 1f;
			account.xp.TryGetValue(key, out double xp);
			account.xp[key] = xp + (float.IsNaN(raise) ? 0f : Mathf.Clamp(raise, 0f, RaiseCap())) * 1.5f * step * Skills_GainRate();
			s_skillsDirty = true;
		}

		// ---- Rocks that StatCredit has handed to the player mining them: from then on that player's game lands its own hits and the server sees only what
		// the rock has left. Each time its data changes, or it is gone, counts as one hit of the kind that it was handed over with.
		private class Mined
		{
			public long user;
			public int skill;
			public float raise;
		}

		private const float MinedSeconds = 0.25f;      // no pickaxe lands swings faster
		private static readonly Dictionary<ZDOID, Mined> s_mined = new Dictionary<ZDOID, Mined>();
		private static readonly Dictionary<long, float> s_minedAt = new Dictionary<long, float>();

		internal static void HandedOver(ZDO zdo, long user, HitData hit)
		{
			if (!Configuration.antiCheatEnabled.Value || ModeOf(Rule.Skills) == Mode.Off || !IsTracked(hit.m_skill))
			{
				return;
			}
			if (s_mined.Count > 5000)
			{
				foreach (ZDOID gone in s_mined.Where(kv => ZDOMan.instance.GetZDO(kv.Key)?.GetOwner() != kv.Value.user).Select(kv => kv.Key).ToList())
				{
					s_mined.Remove(gone);
				}
			}
			s_mined[zdo.m_uid] = new Mined { user = user, skill = (int)hit.m_skill, raise = hit.m_skillRaiseAmount };
		}

		private static void MinedOn(ZDOID id, long user, bool gone)
		{
			if (!s_mined.TryGetValue(id, out Mined mined) || mined.user != user)
			{
				return;
			}
			if (gone)
			{
				s_mined.Remove(id);
			}
			if (s_minedAt.TryGetValue(user, out float last) && Time.time - last < MinedSeconds)
			{
				return;
			}
			ZNetPeer peer = ZNet.instance.GetPeer(user);
			ZDO character = peer != null ? ZDOMan.instance.GetZDO(peer.m_characterID) : null;
			// Judged and opened by the hits the server does see: here an account that exists is only added to.
			if (character == null || !s_skillAccounts.TryGetValue(character.GetLong(ZDOVars.s_playerID, 0L), out SkillAccount account))
			{
				return;
			}
			s_minedAt[user] = Time.time;
			CombatBounds();
			Earned(account, mined.skill, mined.raise);
		}

		[HarmonyPatch(typeof(ZDO), "Deserialize", typeof(ZPackage))]
		public static class ZDO_Deserialize_Mined_Patch
		{
			static void Postfix(ZDO __instance, bool __runOriginal)
			{
				if (s_mined.Count == 0 || s_sender == null || !__runOriginal)
				{
					return;
				}
				try
				{
					MinedOn(__instance.m_uid, s_sender.m_uid, false);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		[HarmonyPatch(typeof(ZDOMan), "HandleDestroyedZDO")]
		public static class ZDOMan_HandleDestroyedZDO_Mined_Patch
		{
			static void Prefix(ZDOID uid)
			{
				if (s_mined.Count == 0 || !s_mined.TryGetValue(uid, out Mined mined))
				{
					return;
				}
				try
				{
					MinedOn(uid, mined.user, true);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static float Skills_GainRate()
		{
			return Mathf.Max(0f, Game.m_skillGainRate);
		}

		// A terrain operation from the player's game (digging, levelling, paving) raises the pickaxe skill.
		private static void Dug(ZNetPeer peer, ZDO character)
		{
			Fighter f = FighterOf(peer);
			SkillAccount account = AccountOf(peer, character, f);
			if (account == null)
			{
				return;
			}
			int key = (int)Skills.SkillType.Pickaxes;
			if (!account.first.ContainsKey(key))
			{
				return;
			}
			CombatBounds();
			account.xp[key] += 1.5 * (s_skillStep.TryGetValue(key, out float step) ? step : 1f) * Skills_GainRate();
			s_skillsDirty = true;
		}

		/*
			<world>.skills.txt next to the world save. A "started" line, then one line per character, tab separated: id, exact or unknown, counting since,
			name, skill=first:xp,... (the first level seen and the experience counted since).
		*/
		private static void LoadSkills()
		{
			s_skillsLoaded = true;
			s_skillsStarted = DateTime.UtcNow;
			try
			{
				World world = ZNet.World;
				s_skillsPath = Path.Combine(SaveSystem.GetWorldsSaveRootPath(world.m_fileSource), world.m_name + ".skills.txt");
				string read = File.Exists(s_skillsPath) ? s_skillsPath : File.Exists(s_skillsPath + ".tmp") ? s_skillsPath + ".tmp" : null;
				if (read == null)
				{
					s_skillsDirty = true;
					return;
				}
				foreach (string line in File.ReadAllLines(read))
				{
					string[] fields = line.Split('\t');
					if (fields[0] == "started" && fields.Length > 1)
					{
						s_skillsStarted = ParseTime(fields[1]);
						continue;
					}
					if (line.StartsWith("#", StringComparison.Ordinal) || fields.Length < 5 || !long.TryParse(fields[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
					{
						continue;
					}
					SkillAccount account = new SkillAccount { id = id, exact = fields[1] == "exact", since = ParseTime(fields[2]), name = fields[3] };
					foreach (string pair in fields[4].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
					{
						string[] kv = pair.Split('=');
						string[] values = kv.Length == 2 ? kv[1].Split(':') : new string[0];
						if (values.Length == 2 && Enum.IsDefined(typeof(Skills.SkillType), kv[0]) && float.TryParse(values[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float first)
							&& double.TryParse(values[1], NumberStyles.Float, CultureInfo.InvariantCulture, out double xp))
						{
							int key = (int)Enum.Parse(typeof(Skills.SkillType), kv[0]);
							account.first[key] = first;
							account.xp[key] = xp;
						}
					}
					s_skillAccounts[id] = account;
				}
			}
			catch (Exception e)
			{
				s_skillsFailed = true;
				ServersidePlugin.logger.LogError($"Anti-cheat: could not read the skills ledger, so the Skills rule stays off until the server restarts: {e}");
				GuardLog.Write($"AntiCheat: could not read the skills ledger ({e.GetType().Name}: {e.Message}), so the Skills rule stays off until the server restarts");
			}
		}

		private static string FormatTime(DateTime t)
		{
			return t.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
		}

		private static DateTime ParseTime(string s)
		{
			return DateTime.TryParseExact(s, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime t) ? t : DateTime.UtcNow;
		}

		// Written to a temp file and moved over the old one, as the item ledger does.
		public static void SaveSkills()
		{
			if (!s_skillsLoaded || s_skillsFailed || s_skillsPath == null || !s_skillsDirty)
			{
				return;
			}
			s_skillsDirty = false;
			s_skillsNextSave = Time.time + SkillsSaveSeconds;
			try
			{
				List<string> lines = new List<string>
				{
					"# Sarkastic.gg Dedicated Simulation: skills ledger -- what each character's weapon skills could have grown to on this world. Tab separated:",
					"# id, exact/unknown (unknown = its levels when counting began are not known), counting since (UTC), name, skill=first level seen:experience counted since,...",
					"started\t" + FormatTime(s_skillsStarted),
				};
				foreach (SkillAccount a in s_skillAccounts.Values.OrderBy(a => a.since))
				{
					lines.Add(string.Join("\t", new[]
					{
						a.id.ToString(CultureInfo.InvariantCulture), a.exact ? "exact" : "unknown", FormatTime(a.since), (a.name ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '),
						string.Join(",", a.first.OrderBy(kv => kv.Key).Select(kv => $"{(Skills.SkillType)kv.Key}={kv.Value.ToString("0.##", CultureInfo.InvariantCulture)}:{(a.xp.TryGetValue(kv.Key, out double xp) ? xp : 0.0).ToString("0.###", CultureInfo.InvariantCulture)}")),
					}));
				}
				Files.WriteAllLines(s_skillsPath, lines);
			}
			catch (Exception e)
			{
				s_skillsDirty = true;
				ServersidePlugin.logger.LogWarning($"Anti-cheat: could not save {s_skillsPath}: {e.Message}");
			}
		}

		// The skills ledger is saved with the world (so that after a crash both come back from the same moment) and when a player leaves.
		[HarmonyPatch(typeof(ZNet), "SaveWorld")]
		public static class ZNet_SaveWorld_Patch
		{
			static void Postfix()
			{
				if (ModeOf(Rule.Skills) != Mode.Off && Configuration.antiCheatEnabled.Value)
				{
					SaveSkills();
				}
			}
		}

		[HarmonyPatch(typeof(ZNet), "Disconnect")]
		public static class ZNet_Disconnect_Patch
		{
			static void Prefix()
			{
				if (s_skillsLoaded && s_skillsDirty && Configuration.antiCheatEnabled.Value)
				{
					SaveSkills();
				}
			}
		}

		// ---- the combat tick: every half second the checks that wait for fresh data; every two seconds the accounts ------------------------

		private static void CombatTick()
		{
			if (ModeOf(Rule.Unhurt) != Mode.Off || ModeOf(Rule.Armor) != Mode.Off)
			{
				CombatBounds();
				JudgeTaken();
			}
			if (ModeOf(Rule.Stamina) != Mode.Off)
			{
				SampleStamina();
			}
			if (Time.time < s_nextCombatPlayers)
			{
				return;
			}
			s_nextCombatPlayers = Time.time + 2f;
			if (ModeOf(Rule.Skills) != Mode.Off)
			{
				foreach (ZNetPeer peer in ZNet.instance.GetPeers().ToList())
				{
					ZDO character = Fighting(peer);
					if (character != null)
					{
						AccountOf(peer, character, FighterOf(peer));
					}
				}
				if (s_skillsDirty && Time.time >= s_skillsNextSave)
				{
					SaveSkills();
				}
			}
			foreach (long user in s_fighters.Keys.Where(u => ZNet.instance.GetPeer(u) == null).ToList())
			{
				s_fighters.Remove(user);
			}
		}
	}
}
