using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class ActivityLog
	{
		// ---- the tick -----------------------------------------------------------------------------------------------------

		// Called from ServersidePlugin.Update.
		public static void Tick()
		{
			if (!Configuration.activityLogEnabled.Value || Time.time < s_next)
			{
				return;
			}
			if (!Ready())
			{
				return;
			}
			s_next = Time.time + PollSeconds;
			try
			{
				Poll();
			}
			catch (Exception e)
			{
				Fault(e);
			}
			Flush();
		}

		// The feature starts when there is a server with a world: the folder is named, old days are deleted, "start" is the first line.
		private static bool Ready()
		{
			if (s_started)
			{
				return true;
			}
			if (!On() || ZNet.World == null || ZDOMan.instance == null)
			{
				return false;
			}
			s_started = true;
			s_dir = Path.Combine(SaveSystem.GetWorldsSaveRootPath(ZNet.World.m_fileSource), ZNet.World.m_name + ".activity");
			s_today = DateTime.UtcNow.ToString("yyyy-MM-dd", Inv);
			if (!s_quitHooked)
			{
				s_quitHooked = true;
				Application.quitting += Flush;
			}
			try
			{
				Retention();
			}
			catch (Exception e)
			{
				Fault(e);
			}
			Begin("start");
			Str(s_b, "version", ServersidePlugin.PluginVersion);
			Int(s_b, "days", Configuration.activityLogDays.Value);
			Raw(s_b, "posSecs", Configuration.activityLogPositionSeconds.Value.ToString("0.###", Inv));
			Raw(s_b, "capMB", Configuration.activityLogMaxMegabytes.Value.ToString("0.###", Inv));
			End();
			return true;
		}

		// Files named exactly yyyy-MM-dd.jsonl whose day is older than today - (Days - 1) are deleted; nothing else in the folder is touched.
		private static void Retention()
		{
			int days = Configuration.activityLogDays.Value;
			if (days <= 0 || !Directory.Exists(s_dir))
			{
				return;
			}
			DateTime oldest = DateTime.UtcNow.Date.AddDays(-(days - 1));
			foreach (string file in Directory.GetFiles(s_dir))
			{
				string name = Path.GetFileName(file);
				if (!s_fileName.IsMatch(name))
				{
					continue;
				}
				if (DateTime.TryParseExact(name.Substring(0, 10), "yyyy-MM-dd", Inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime day) && day.Date < oldest)
				{
					try
					{
						File.Delete(file);
					}
					catch (Exception e)
					{
						ServersidePlugin.logger.LogWarning($"Activity log: could not delete {file}: {e.Message}");
					}
				}
			}
		}

		private static void Poll()
		{
			float now = Time.time;
			string today = DateTime.UtcNow.ToString("yyyy-MM-dd", Inv);
			if (today != s_today)
			{
				s_today = today;
				Retention();
			}
			if (s_creatures == null && ZNetScene.instance != null && ZNetScene.instance.m_prefabs != null && ZNetScene.instance.m_prefabs.Count > 0)
			{
				BuildSets();
			}

			// who is there: a peer with a name appears, or is gone (ZNet.Disconnect has usually written the leave already)
			s_present.Clear();
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (peer == null || string.IsNullOrEmpty(peer.m_playerName))
				{
					continue;
				}
				s_present.Add(peer);
				if (!s_sessions.ContainsKey(peer))
				{
					Join(peer);
				}
			}
			s_gone.Clear();
			foreach (ZNetPeer peer in s_sessions.Keys)
			{
				if (!s_present.Contains(peer))
				{
					s_gone.Add(peer);
				}
			}
			foreach (ZNetPeer peer in s_gone)
			{
				Leave(s_sessions[peer]);
			}

			foreach (Session s in s_sessions.Values)
			{
				try
				{
					Sample(s, now);
					FlushAggregates(s, false);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
			Mobs(now);
		}

		// ---- the characters -----------------------------------------------------------------------------------------------

		private static float Stamina(ZDO z)
		{
			return z.GetFloat(ZDOVars.s_stamina, float.NaN);
		}

		// The character's health: stored, or (the game stores none at full health) its maximum, or unknown.
		private static float HealthOf(ZDO z)
		{
			float h = z.GetFloat(ZDOVars.s_health, -1f);
			return h >= 0f ? h : z.GetFloat(ZDOVars.s_maxHealth, float.NaN);
		}

		private static bool Same(float a, float b)
		{
			return (float.IsNaN(a) && float.IsNaN(b)) || Mathf.Abs(a - b) < 0.05f;
		}

		private static void Sample(Session s, float now)
		{
			ZNetPeer peer = s.peer;
			if (!Own(peer))
			{
				s.charId = ZDOID.None;
				return;
			}
			ZDO z = ZDOMan.instance.GetZDO(peer.m_characterID);
			if (z == null)
			{
				return;
			}
			Vector3 pos = z.GetPosition();
			s.pid = z.GetLong(ZDOVars.s_playerID, s.pid);
			bool dead = z.GetBool(ZDOVars.s_dead, false);
			float hp = HealthOf(z);
			if (peer.m_characterID != s.charId)
			{
				// the first spawn and every respawn
				s.charId = peer.m_characterID;
				s.sampled = false;
				s.equipKnown = false;
				s.dead = dead;
				s.wrote = false;
				s.winT0 = now;
				s.winDist = 0f;
				s.winMax = 0f;
				Who(Begin("spawn"), peer, s.pid);
				Raw(s_b, "pos", Vec(pos));
				End();
			}

			// equipment: all seven when any changes (the first sample after a spawn is only remembered)
			bool changed = false;
			for (int i = 0; i < 7; i++)
			{
				int item = z.GetInt(s_equipVars[i], 0);
				if (item != s.equip[i])
				{
					changed = true;
					s.equip[i] = item;
				}
			}
			if (changed && s.equipKnown)
			{
				Who(Begin("equip"), peer, s.pid);
				for (int i = 0; i < 7; i++)
				{
					Raw(s_b, s_equipKeys[i], ItemJson(s.equip[i]));
				}
				End();
			}
			s.equipKnown = true;

			if (dead && !s.dead)
			{
				Who(Begin("died"), peer, s.pid);
				Raw(s_b, "pos", Vec(pos));
				Flt(s_b, "hp", s.hp);
				End();
			}

			if (s.sampled)
			{
				float dt = Mathf.Max(0.001f, now - s.lastT);
				float dist = Vector3.Distance(pos, s.lastPos);
				if (dist > JumpMetres && !dead && !s.dead)
				{
					// a portal, a dungeon door, a teleport: not walking
					Who(Begin("jump"), peer, s.pid);
					Raw(s_b, "from", Vec(s.lastPos));
					Raw(s_b, "to", Vec(pos));
					Flt(s_b, "dist", dist);
					Flt(s_b, "dy", pos.y - s.lastPos.y);
					Flt(s_b, "secs", dt);
					End();
				}
				else
				{
					float flat = new Vector2(pos.x - s.lastPos.x, pos.z - s.lastPos.z).magnitude;
					s.winDist += flat;
					s.winMax = Mathf.Max(s.winMax, flat / dt);
				}
			}
			s.sampled = true;
			s.lastPos = pos;
			s.lastT = now;
			s.dead = dead;
			if (!float.IsNaN(hp))
			{
				s.hp = hp;
			}

			float window = Configuration.activityLogPositionSeconds.Value;
			if (now - s.winT0 >= window - 0.25f)
			{
				float secs = Mathf.Max(0.001f, now - s.winT0);
				float st = Stamina(z);
				bool still = s.wrote && Vector3.Distance(pos, s.wPos) < AfkMetres && Same(hp, s.wHp) && Same(st, s.wSt) && s.equip[0] == s.wR && s.equip[1] == s.wL;
				if (!still || now - s.wAt >= AfkSeconds)
				{
					Who(Begin("pos"), peer, s.pid);
					Raw(s_b, "pos", Vec(pos));
					Flt(s_b, "v", s.winDist / secs);
					Flt(s_b, "vmax", s.winMax);
					Flt(s_b, "hp", hp);
					Flt(s_b, "hpmax", z.GetFloat(ZDOVars.s_maxHealth, float.NaN));
					Flt(s_b, "st", st);
					Flt(s_b, "eitr", z.GetFloat(ZDOVars.s_eitr, float.NaN));
					Bool(s_b, "dead", dead);
					Raw(s_b, "r", ItemJson(s.equip[0]));
					Raw(s_b, "l", ItemJson(s.equip[1]));
					End();
					s.wrote = true;
					s.wPos = pos;
					s.wHp = hp;
					s.wSt = st;
					s.wR = s.equip[0];
					s.wL = s.equip[1];
					s.wAt = now;
				}
				s.winT0 = now;
				s.winDist = 0f;
				s.winMax = 0f;
			}
		}
	}
}
