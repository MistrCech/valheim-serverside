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
		// ---- The wards ------------------------------------------------------------------------------------------------

		// Every 30 s the wards are collected again, a few hundred sectors a frame (the world has some hundred thousand objects).
		private static void ScanStep()
		{
			if (!s_scanning)
			{
				if (Time.time < s_nextScan)
				{
					return;
				}
				s_scanning = true;
				s_scanIndex = 0;
				s_scanList.Clear();
			}
			if (!ZDOMan.instance.GetAllZDOsWithPrefabIterative(WardPrefab, s_scanList, ref s_scanIndex))
			{
				return;
			}
			s_scanning = false;
			s_nextScan = Time.time + 30f;
			s_scanSeen.Clear();
			s_scanIds.Clear();
			Dictionary<ZDOID, Vector3> off = new Dictionary<ZDOID, Vector3>();
			foreach (ZDO zdo in s_scanList)
			{
				if (!zdo.IsValid() || zdo.GetPrefab() != s_wardHash || !s_scanSeen.Add(zdo.m_uid))
				{
					continue;
				}
				s_scanIds.Add(zdo.m_uid);
				if (zdo.GetLong(s_keyOff, 0L) != 0L)
				{
					off[zdo.m_uid] = zdo.GetPosition();
				}
			}
			s_scanList.Clear();
			s_wardIds.Clear();
			s_wardIds.AddRange(s_scanIds);
			// The wards that are off are the ones whose data says so: rebuilt from it (this is also how they are found after a restart).
			// One bought off while the scan ran may have been read before it got its key: it stays while its data says so.
			foreach (KeyValuePair<ZDOID, Vector3> pair in s_off)
			{
				ZDO known = ZDOMan.instance.GetZDO(pair.Key);
				if (known != null && known.GetLong(s_keyOff, 0L) != 0L)
				{
					off[pair.Key] = pair.Value;
				}
			}
			if (off.Count != s_off.Count)
			{
				ServersidePlugin.logger.LogInfo($"DvergrTrade: {s_wardIds.Count} ward(s) in the world, {off.Count} switched off");
			}
			s_off.Clear();
			foreach (KeyValuePair<ZDOID, Vector3> pair in off)
			{
				s_off[pair.Key] = pair.Value;
			}
		}

		// Every two seconds: the wards that are off stay off, and those whose time is up are switched on.
		private static void WardTick()
		{
			if (s_off.Count == 0)
			{
				return;
			}
			s_offIds.Clear();
			foreach (ZDOID id in s_off.Keys)
			{
				s_offIds.Add(id);
			}
			long now = ZNet.instance.GetTime().Ticks;
			foreach (ZDOID id in s_offIds)
			{
				try
				{
					ZDO ward = ZDOMan.instance.GetZDO(id);
					long until = ward != null && ward.GetPrefab() == s_wardHash ? ward.GetLong(s_keyOff, 0L) : 0L;
					if (until == 0L)
					{
						s_off.Remove(id);
						continue;
					}
					// The time is in the ward's data, which is not the server's alone: never later than what can be paid for.
					long cap = now + (long)(WardCapDays * TimeSpan.TicksPerDay);
					if (until > cap)
					{
						s_faults.Warn($"the ward at {Where(ward.GetPosition())} was off for longer than {WardCapDays} days can buy; cut to that");
						until = cap;
						ward.Set(s_keyOff, until);
					}
					if (until > now)
					{
						if (ward.GetBool(ZDOVars.s_enabled))
						{
							SetWardEnabled(ward, false);
						}
						continue;
					}
					SetWardEnabled(ward, true);
					ward.RemoveLong(s_keyOff);
					ZDOMan.instance.SetDirtySector(ward);
					s_off.Remove(id);
					ServersidePlugin.logger.LogInfo($"DvergrTrade: the ward at {Where(ward.GetPosition())} is switched on again");
					Announce(ward.GetPosition(), Configuration.dvergrTradeMessageWardOn.Value, 0L);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static void SetWardEnabled(ZDO ward, bool on)
		{
			long server = ZDOMan.GetSessionID();
			if (ward.GetOwner() != server)
			{
				ward.SetOwner(server);
			}
			ward.Set(ZDOVars.s_enabled, on);
		}

		// Pays for hours of a ward switched off. Returns the hours it is off for from now.
		private static double SwitchOff(ZDO ward, double hours)
		{
			long now = ZNet.instance.GetTime().Ticks;
			long until = Math.Max(now, ward.GetLong(s_keyOff, 0L)) + (long)(hours * TimeSpan.TicksPerHour);
			long cap = now + (long)(WardCapDays * TimeSpan.TicksPerDay);
			if (until > cap)
			{
				until = cap;
			}
			long server = ZDOMan.GetSessionID();
			if (ward.GetOwner() != server)
			{
				ward.SetOwner(server);
			}
			ward.Set(s_keyOff, until);
			ward.Set(ZDOVars.s_enabled, false);
			s_off[ward.m_uid] = ward.GetPosition();
			Calm(ward);
			return (until - now) / (double)TimeSpan.TicksPerHour;
		}

		// A dvergr that is angry stays angry: nothing in the game calms one. The camp's are calmed when the ward is bought off.
		private static void Calm(ZDO ward)
		{
			Vector3 at = ward.GetPosition();
			long server = ZDOMan.GetSessionID();
			int calmed = 0;
			Nearby(at, s_campRadius, s_near);
			foreach (ZDO zdo in s_near)
			{
				if (!s_dvergr.Contains(zdo.GetPrefab()) || FlatSqr(zdo.GetPosition(), at) > s_campRadius * s_campRadius || !zdo.GetBool(ZDOVars.s_aggravated))
				{
					continue;
				}
				if (zdo.GetOwner() != server)
				{
					zdo.SetOwner(server);
				}
				zdo.Set(ZDOVars.s_aggravated, false);
				calmed++;
			}
			s_near.Clear();
			if (calmed > 0)
			{
				ServersidePlugin.logger.LogInfo($"DvergrTrade: {calmed} dvergr at {Where(at)} calmed");
			}
		}

		// The hours a ward is still off for (0: it is on).
		private static double RemainingHours(ZDO ward)
		{
			long until = ward != null ? ward.GetLong(s_keyOff, 0L) : 0L;
			long now = ZNet.instance.GetTime().Ticks;
			return until > now ? (until - now) / (double)TimeSpan.TicksPerHour : 0d;
		}

		// The state of a ward for the message to whoever opens the chest.
		private static string WardState(ZDO ward)
		{
			double hours = RemainingHours(ward);
			return hours > 0d ? (Configuration.dvergrTradeWardStateOff.Value ?? "").Replace("{hours}", Hours(hours)) : Configuration.dvergrTradeWardStateOn.Value ?? "";
		}
	}
}
