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
		// ---- what is done -------------------------------------------------------------------------------------------------

		// True when the line was written (the first finding of its kind for the player in ten seconds); the ones that follow are counted.
		private static bool Hit(Rule rule, long user, ZNetPeer peer, ZDO zdo, string prefab, string detail, Vector3 pos)
		{
			Mode mode = ModeOf(rule);
			if (mode == Mode.Off)
			{
				return false;
			}
			s_hits[(int)rule]++;
			Action action = mode == Mode.On ? Configuration.antiCheatAction.Value : Action.Log;
			List<string> did = new List<string>();
			if (action >= Action.Revert && zdo != null && Revertible(rule))
			{
				Revert(zdo);
				s_reverted++;
				did.Add("taken away");
			}
			if (action == Action.Kick && peer != null && !s_noBlame)
			{
				if (Soft(rule) && Strike(user) < Configuration.antiCheatSoftStrikes.Value)
				{
					Warn(peer, user, rule);
					did.Add("warned, kicked the next time");
				}
				else if (!BeingKicked(user))
				{
					Schedule(peer, user, s_labels[(int)rule]);
					did.Add("kicked");
				}
				else
				{
					did.Add("already being kicked");
				}
			}
			string outcome = mode == Mode.LogOnly ? "LogOnly: let through" : action == Action.Log ? "only logged (Action Log)" : did.Count > 0 ? string.Join(", ", did) : "nothing to take away";
			string who = WhoIs(user, peer);
			string line = $"{who}: {s_labels[(int)rule]}: {prefab} at {At(pos)}: {detail}";
			string key = user + "|" + (int)rule;
			if (s_tallies.TryGetValue(key, out Tally tally))
			{
				tally.count++;
				tally.outcome = outcome;
				return false;
			}
			s_tallies[key] = new Tally { since = Time.time, count = 0, who = who, label = s_labels[(int)rule], outcome = outcome };
			Write($"{line}; {outcome}");
			return true;
		}

		// How many incidents in the last ten minutes a rule of the warn-first kind was broken in, this one included. Breaks less than IncidentSeconds
		// after the last one are the same incident: one mistake of an honest player can be several objects, and a warning needs time to be read.
		private static int Strike(long user)
		{
			if (!s_strikes.TryGetValue(user, out List<float> times))
			{
				s_strikes[user] = times = new List<float>();
			}
			times.RemoveAll(t => Time.time - t > 600f);
			if (times.Count == 0 || Time.time - times[times.Count - 1] >= IncidentSeconds)
			{
				times.Add(Time.time);
			}
			return times.Count;
		}

		private static void Warn(ZNetPeer peer, long user, Rule rule)
		{
			string message = (Configuration.antiCheatWarnMessage.Value ?? "").Replace("{0}", s_labels[(int)rule]);
			if (message.Length > 0 && Rate("warn" + user, 3f))
			{
				PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, message);
			}
		}

		// A kick another guard asks for (the item ledger): the same message, wait and memory as the rules' own. False when the anti-cheat
		// is off (nobody would run the kick), the player is gone, exempt as an admin or already being kicked.
		public static bool KickFor(long user, string why)
		{
			if (!Configuration.antiCheatEnabled.Value || ZNet.instance == null || !ZNet.instance.IsServer())
			{
				return false;
			}
			ZNetPeer peer = ZNet.instance.GetPeer(user);
			if (peer == null || IsAdmin(peer) || BeingKicked(user))
			{
				return false;
			}
			Schedule(peer, user, why);
			return true;
		}

		private static bool BeingKicked(long user)
		{
			return s_kickAt.ContainsKey(user) || (s_kicked.TryGetValue(user, out float at) && Time.time - at < KickMemorySeconds);
		}

		// At most a hundred and twenty lines a minute into the log, the rest counted: a game that makes a new session every few seconds cannot
		// fill the disk with lines about itself.
		private static void Write(string text)
		{
			if (Time.time - s_writeWindow > 60f)
			{
				if (s_writeSuppressed > 0)
				{
					string note = $"{s_writeSuppressed} more line(s) in the last minute were not written";
					ServersidePlugin.logger.LogWarning("Anti-cheat: " + note);
					GuardLog.Write("AntiCheat: " + note);
				}
				s_writeWindow = Time.time;
				s_writeCount = 0;
				s_writeSuppressed = 0;
			}
			if (++s_writeCount > 120)
			{
				s_writeSuppressed++;
				return;
			}
			ServersidePlugin.logger.LogWarning("Anti-cheat: " + text);
			GuardLog.Write("AntiCheat: " + text);
		}

		// The first finding of a kind for a player is written at once; the ones that follow are counted and written together.
		private static void Flush(bool all)
		{
			if (s_tallies.Count == 0)
			{
				return;
			}
			foreach (string key in s_tallies.Keys.ToList())
			{
				Tally tally = s_tallies[key];
				if (!all && Time.time - tally.since < 10f)
				{
					continue;
				}
				s_tallies.Remove(key);
				if (tally.count > 0)
				{
					Write($"{tally.who}: {tally.label}: and {tally.count} more in the last {Time.time - tally.since:0} s; {tally.outcome}");
				}
			}
		}

		// What a player's game has not got right, taken away the way the game takes down a piece that is not a WearNTear.
		private static void Revert(ZDO zdo)
		{
			zdo.SetOwner(ZDOMan.GetSessionID());
			ZNetView view = ZNetScene.instance.FindInstance(zdo);
			if (view)
			{
				ZNetScene.instance.Destroy(view.gameObject);
			}
			else
			{
				ZDOMan.instance.DestroyZDO(zdo);
			}
		}

		private static void Schedule(ZNetPeer peer, long user, string why)
		{
			string message = (Configuration.antiCheatMessage.Value ?? "").Replace("{0}", why);
			float held = message.Length > 0 ? PlayerMessages.Show(peer.m_uid, MessageHud.MessageType.Center, message) : 0f;
			// The kick waits until the message has been held, so that it can be read to its end.
			s_kickAt[user] = Time.time + Mathf.Max(KickDelaySeconds, held);
		}

		private static void RunKicks()
		{
			if (s_kickAt.Count == 0)
			{
				return;
			}
			foreach (long user in s_kickAt.Where(kv => Time.time >= kv.Value).Select(kv => kv.Key).ToList())
			{
				s_kickAt.Remove(user);
				s_kicked[user] = Time.time;
				s_kicks++;
				ZNetPeer peer = ZNet.instance.GetPeer(user);
				if (peer != null)
				{
					Write($"{Who(peer)} is kicked");
					ZNet.instance.InternalKick(peer);
				}
			}
		}
	}
}
