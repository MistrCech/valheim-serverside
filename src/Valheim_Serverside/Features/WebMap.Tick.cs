using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WebMap
	{
		// Called from ServersidePlugin.Update while the mod is installed.
		public static void Tick()
		{
			if (!Configuration.webMapEnabled.Value || !ZNet.instance || !ZNet.instance.IsServer() || ZDOMan.instance == null || !ZoneSystem.instance || !Resolve())
			{
				return;
			}
			float now = Time.realtimeSinceStartup;
			Load();
			Report();
			if (!s_announced)
			{
				s_announced = true;
				float radius = Configuration.webMapExploreRadius.Value;
				ServersidePlugin.logger.LogInfo($"Web map: writing {s_publicDir}{Path.DirectorySeparatorChar}live.json every {Configuration.webMapInterval.Value} s"
					+ (Configuration.webMapPlaces.Value ? ", places.json" : "") + $" and the explored maps ({s_accounts.Count} account(s) so far) in {s_dir}; "
					+ $"a player explores a disc of {Mathf.Max(1, Mathf.CeilToInt(radius / PixelMetres))} cells ({radius:0} m), "
					+ (Configuration.webMapOnlyPublicPositions.Value ? "only players who show their position are listed" : "every player online is listed")
					+ (string.IsNullOrEmpty(Configuration.webMapPortalPrefix.Value) ? ", no portals" : $", the portals tagged {Configuration.webMapPortalPrefix.Value}")
					+ (Configuration.webMapBases.Value ? $", base squares of {Configuration.webMapBaseCell.Value} m" : ", no base squares") + ".");
			}
			if (now >= s_nextExplore)
			{
				s_nextExplore = now + ExploreEvery;
				TrackPlayers();
			}
			CountBases(now);
			if (now >= s_nextLive)
			{
				s_nextLive = now + Configuration.webMapInterval.Value;
				string live = LiveJson(), path = Path.Combine(s_publicDir, "live.json");
				Enqueue(() => WriteText(path, live));
			}
			if (Configuration.webMapPlaces.Value && now >= s_nextPlaces)
			{
				string places = PlacesJson();
				s_nextPlaces = now + (places == null ? 30f : PlacesEvery);
				if (places != null)
				{
					string path = Path.Combine(s_dir, "places.json");
					Enqueue(() => WriteText(path, places));
				}
			}
			if (now >= s_nextSave)
			{
				s_nextSave = now + SaveEvery;
				SaveExplored(false);
			}
		}

		private static void Final()
		{
			if (!Configuration.webMapEnabled.Value || s_dir == null || !s_loaded)
			{
				return;
			}
			try
			{
				Report();
				SaveExplored(true);
			}
			catch (Exception e)
			{
				ServersidePlugin.logger.LogWarning($"Web map: the last write failed: {e.Message}");
			}
		}

		[HarmonyPatch(typeof(ZNet), "SaveWorld")]
		public static class ZNet_SaveWorld_Patch
		{
			static void Postfix()
			{
				Final();
			}
		}

		[HarmonyPatch(typeof(ZNet), nameof(ZNet.Shutdown))]
		public static class ZNet_Shutdown_Patch
		{
			static void Prefix()
			{
				Final();
			}
		}
	}
}
