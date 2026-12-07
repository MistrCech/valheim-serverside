using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	// The character guard's and the item ledger's own log, next to the world save: <world>.guard.log.
	public static class GuardLog
	{
		private static string s_path;

		public static void Write(string line)
		{
			try
			{
				if (s_path == null)
				{
					if (ZNet.World == null)
					{
						return;
					}
					s_path = Path.Combine(SaveSystem.GetWorldsSaveRootPath(ZNet.World.m_fileSource), ZNet.World.m_name + ".guard.log");
				}
				File.AppendAllText(s_path, DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss'Z' ", CultureInfo.InvariantCulture) + line + Environment.NewLine);
				ActivityLog.Guard(line);
			}
			catch (Exception e)
			{
				ServersidePlugin.logger.LogWarning($"Guard log: {e.Message}");
			}
		}
	}
}
