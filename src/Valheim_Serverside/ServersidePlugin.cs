using BepInEx;
using BepInEx.Logging;
using FeaturesLib;
using HarmonyLib;
using PatchingLib;
using PluginConfiguration;
using Requirements;
using System;
using System.Collections.Generic;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;

namespace Valheim_Serverside
{

	[Harmony]
	[BepInPlugin(PluginGUID, PluginName, PluginVersion)]
	[BepInDependency(ValheimPlusPluginId, BepInDependency.DependencyFlags.SoftDependency)]

	public class ServersidePlugin : BaseUnityPlugin
	{
		// Kept from Serverside Simulations (the original this is forked from), so other mods that
		// detect it by GUID still do and the two cannot be loaded side by side.
		public const string PluginGUID = "MVP.Valheim_Serverside_Simulations";
		public const string PluginName = "Sarkastic.gg Dedicated Simulation";
		public const string PluginVersion = "1.41.1";

		private static ServersidePlugin context;
		public static ServersidePlugin instance => context;

		public static Configuration configuration;

		public static Harmony harmony;

		public const string ValheimPlusPluginId = "org.bepinex.plugins.valheim_plus";

		public static ManualLogSource logger;

		private void Awake()
		{
			context = this;
			logger = Logger;

			Configuration.Load(Config);

			if (!ModIsEnabled())
			{
				Logger.LogInfo($"{PluginName} is disabled. (configuration)");
				return;
			}
			else if (!IsDedicated())
			{
				Logger.LogInfo($"{PluginName} is disabled. (not a dedicated server)");
				return;
			}
			Logger.LogInfo($"Installing {PluginName}");

			// Independent of the patches, so they stay on even if Core fails to apply and the server runs vanilla.
			LimitJobWorkers(Configuration.unityJobWorkers.Value);
			ProcessPlacement.Apply(Configuration.cpuAffinity.Value, Configuration.processPriority.Value, message => Logger.LogInfo(message));
			LimitPhysicsCatchUp(Configuration.maxCatchUpMs.Value);
			if (Configuration.consoleCommandsEnabled.Value)
			{
				ServerConsole.Start();
				consoleStarted = true;
			}

			harmony = new Harmony(PluginGUID);

			AvailableFeatures availableFeatures = new AvailableFeatures();
			availableFeatures.AddFeature(new Features.Core());
			availableFeatures.AddFeature(new Features.MaxObjectsPerFrame());
			availableFeatures.AddFeature(new Features.Networking());
			availableFeatures.AddFeature(new Features.Performance());
			availableFeatures.AddFeature(new Features.Fixes());
			availableFeatures.AddFeature(new Features.StatCredit());
			availableFeatures.AddFeature(new Features.StationRefund());
			availableFeatures.AddFeature(new Features.Debugging());
			availableFeatures.AddFeature(new Features.Compat_ValheimPlus());
			availableFeatures.AddFeature(new Features.Compat_ValheimCommunityPatch());
			availableFeatures.AddFeature(new Features.DungeonLoadGuard());
			availableFeatures.AddFeature(new Features.CharacterGuard());
			availableFeatures.AddFeature(new Features.ItemLedger());
			availableFeatures.AddFeature(new Features.FireControl());
			availableFeatures.AddFeature(new Features.NightSpawnGuard());
			availableFeatures.AddFeature(new Features.WorldIndex());
			availableFeatures.AddFeature(new Features.GuardianStones());
			availableFeatures.AddFeature(new Features.LocationIcons());
			availableFeatures.AddFeature(new Features.PortalLock());
			availableFeatures.AddFeature(new Features.WardGuard());
			availableFeatures.AddFeature(new Features.DvergrTrade());
			availableFeatures.AddFeature(new Features.Decay());
			availableFeatures.AddFeature(new Features.AntiCheat());
			availableFeatures.AddFeature(new Features.DeathLog());
			availableFeatures.AddFeature(new Features.WorldStats());
			availableFeatures.AddFeature(new Features.ChatLog());
			availableFeatures.AddFeature(new Features.ActivityLog());
			availableFeatures.AddFeature(new Features.RpcCensus());
			availableFeatures.AddFeature(new Features.WebMap());
			availableFeatures.AddFeature(new Features.PlayerLimit());
			availableFeatures.AddFeature(new Features.PublicWithoutPassword());

			PatchRequirements patchRequirements = new PatchRequirements();
			patchRequirements.AddRequirement(new PatchRequirement.DebugBuild());

			if (!PatchFeatures(availableFeatures, new HarmonyFeaturesPatcher(patchRequirements)))
			{
				return;
			}

			VanillaDrift.Check(Logger);
			installed = true;
			if (Configuration.chatLogEnabled.Value)
			{
				Features.ChatLog.Announce();
			}
			if (Configuration.chatInEnabled.Value)
			{
				Features.ChatIn.Announce();
			}
			Logger.LogInfo($"{PluginName} installed");
		}

		private static bool consoleStarted;
		private static bool installed;

		private void Update()
		{
			if (consoleStarted)
			{
				ServerConsole.ProcessPending();
			}
			if (installed)
			{
				Features.PerformanceStats.Frame();
				Safely(Features.CharacterGuard.Tick, "Character guard");
				Safely(Features.ItemLedger.Tick, "Item ledger");
				Safely(Features.FireControl.Tick, "Fire control");
				Safely(Features.WorldIndex.Tick, "World index");
				Safely(Features.GuardianStones.Tick, "Guardian stones");
				Safely(Features.LocationIcons.Tick, "Location icons");
				Safely(Features.PortalLock.Tick, "Portal lock");
				Safely(Features.Decay.Tick, "Decay");
				Safely(Features.WardGuard.Tick, "Ward guard");
				Safely(Features.DvergrTrade.Tick, "Dvergr trade");
				Safely(Features.AntiCheat.Tick, "Anti-cheat");
				Safely(Features.DeathLog.Tick, "Death log");
				Safely(Features.ChatIn.Tick, "Chat in");
				Safely(Features.ActivityLog.Tick, "Activity log");
				Safely(Features.WebMap.Tick, "Web map");
				Safely(PlayerMessages.Tick, "Player messages");
				RemindOfFailed();
			}
		}

		// A feature whose patches did not apply is off, whatever the config says: said again every half an hour, so it is not
		// one line that scrolled away at start-up.
		private static readonly List<string> s_failed = new List<string>();
		private static float s_nextReminder = 60f;

		private void RemindOfFailed()
		{
			if (s_failed.Count == 0 || Time.realtimeSinceStartup < s_nextReminder)
			{
				return;
			}
			s_nextReminder = Time.realtimeSinceStartup + 1800f;
			Logger.LogWarning($"NOT RUNNING, though enabled in the config: {string.Join(", ", s_failed)}. The patches did not apply at start-up (the error is in the log, at \"failed to apply\"); the game may have changed.");
		}

		// One feature's fault must not stop the other's tick, nor fill the log every frame.
		private static readonly FaultLog s_tickFaults = new FaultLog("Tick");

		private void Safely(System.Action tick, string feature)
		{
			try
			{
				tick();
			}
			catch (Exception e)
			{
				s_tickFaults.Warn(feature, e);
			}
		}

		private void FixedUpdate()
		{
			if (installed)
			{
				Features.PerformanceStats.FixedStep();
			}
		}

		/*
			Unity starts a job worker thread per CPU core (63 on a 64-thread host) and the idle ones
			still spin. Measured on a 24-thread machine, an idle server used 108% of a core with the
			default 23 workers and 31% with 4. Only ever lowers the count.
		*/
		private void LimitJobWorkers(int limit)
		{
			int current = JobsUtility.JobWorkerCount;
			if (limit <= 0 || limit >= current)
			{
				return;
			}
			JobsUtility.JobWorkerCount = limit;
			Logger.LogInfo($"Unity job worker threads: {current} -> {JobsUtility.JobWorkerCount}");
		}

		/*
			After a slow frame Unity runs the fixed update -- physics and, in Valheim, every character,
			creature AI and synced object (MonoUpdaters.FixedUpdate) -- once per fixed step it fell
			behind, up to the maximum allowed timestep: Valheim ships 200 ms, 10 steps. On a server
			that already has little headroom, the catch-up makes the next frame slow as well. A lower
			limit ends that spiral; the price is game time running slightly slow during such frames.
		*/
		private void LimitPhysicsCatchUp(int milliseconds)
		{
			if (milliseconds <= 0)
			{
				return;
			}
			float before = Time.maximumDeltaTime;
			Time.maximumDeltaTime = Mathf.Max(milliseconds / 1000f, Time.fixedDeltaTime);
			Logger.LogInfo($"Physics catch-up: at most {Mathf.RoundToInt(Time.maximumDeltaTime / Time.fixedDeltaTime)} fixed steps per frame "
				+ $"(fixed step {1000 * Time.fixedDeltaTime:0} ms, longest frame counted {1000 * before:0} -> {1000 * Time.maximumDeltaTime:0} ms)");
		}

		/*
			Each feature is patched through its own Harmony instance so a failure can be undone
			cleanly. A patch that fails usually means the game changed under it. Half of Core is
			worse than none -- e.g. objects created around players while zones are not -- so a
			Core failure removes every patch and leaves the server vanilla. Any other feature is
			just switched off.
		*/
		private bool PatchFeatures(AvailableFeatures availableFeatures, HarmonyFeaturesPatcher patcher)
		{
			List<Harmony> applied = new List<Harmony>();
			foreach (IFeature feature in availableFeatures.EnabledFeatures())
			{
				string featureName = feature.GetType().Name;
				Harmony featureHarmony = new Harmony($"{PluginGUID}.{featureName}");
				try
				{
					patcher.PatchAll(feature.GetType().GetNestedTypes(), featureHarmony);
					applied.Add(featureHarmony);
				}
				catch (Exception e)
				{
					featureHarmony.UnpatchSelf();
					if (feature is Features.Core)
					{
						Logger.LogError($"Core patches failed to apply; {PluginName} is disabled and the server runs vanilla. {e}");
						foreach (Harmony instance in applied)
						{
							instance.UnpatchSelf();
						}
						harmony.UnpatchSelf();
						return false;
					}
					s_failed.Add(featureName);
					Logger.LogError($"Feature {featureName} failed to apply and is disabled. {e}");
				}
			}
			return true;
		}

		public bool ModIsEnabled()
		{
			return Configuration.modEnabled.Value;
		}

		public static bool IsDedicated()
		{
			return new ZNet().IsDedicated();
		}
	}

}
