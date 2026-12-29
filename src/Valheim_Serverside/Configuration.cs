using BepInEx.Configuration;

namespace PluginConfiguration
{
	public partial class Configuration
	{
		public static ConfigEntry<bool> modEnabled;

		public static ConfigEntry<bool> maxObjectsPerFrameEnabled;
		public static ConfigEntry<int> maxObjectsPerFrame;

		public static ConfigEntry<bool> networkingEnabled;
		public static ConfigEntry<int> networkQueueSizeKB;
		public static ConfigEntry<int> networkSendRateMinKB;
		public static ConfigEntry<int> networkSendRateMaxKB;
		public static ConfigEntry<int> networkStatsMinutes;

		public static ConfigEntry<bool> consoleCommandsEnabled;
		public static ConfigEntry<int> unityJobWorkers;
		public static ConfigEntry<string> cpuAffinity;
		public static ConfigEntry<string> processPriority;
		public static ConfigEntry<int> maxPlayers;
		public static ConfigEntry<bool> publicWithoutPassword;
		public static ConfigEntry<int> messageLineLength;
		public static ConfigEntry<float> messageSecondsPerLine;

		public static ConfigEntry<int> sendIntervalMs;
		public static ConfigEntry<int> maxCatchUpMs;
		public static ConfigEntry<int> maxZonesPerTick;
		public static ConfigEntry<int> performanceStatsMinutes;
		public static ConfigEntry<int> serverTargetFps;

		public static ConfigEntry<int> maxGiveAmount;
		public static ConfigEntry<int> maxSpawnAmount;
		public static ConfigEntry<int> consoleInputCodePage;

		public static ConfigEntry<bool> fixSaveClientChanges;
		public static ConfigEntry<bool> fixDungeonLoadGuard;
		public static ConfigEntry<bool> compatVcpSpawnQueue;
		public static ConfigEntry<bool> compatVcpUnload;
		public static ConfigEntry<bool> fixTeleportGhosts;
		public static ConfigEntry<bool> fixServerSmoke;
		public static ConfigEntry<bool> fixAntiSting;
		public static ConfigEntry<bool> fixStatCredit;
		public static ConfigEntry<bool> fixStationRefund;

		public static ConfigEntry<bool> characterGuardEnabled;
		public static ConfigEntry<Valheim_Serverside.Features.CharacterGuard.NewCharacterPolicy> characterGuardNewCharacters;
		public static ConfigEntry<Valheim_Serverside.Features.CharacterGuard.Action> characterGuardNewCharacterAction;
		public static ConfigEntry<Valheim_Serverside.Features.CharacterGuard.Action> characterGuardChangedAway;
		public static ConfigEntry<Valheim_Serverside.Features.CharacterGuard.Action> characterGuardMissingProgress;
		public static ConfigEntry<bool> characterGuardExemptAdmins;
		public static ConfigEntry<string> characterGuardFreshEvent;
		public static ConfigEntry<string> characterGuardNewMessage;
		public static ConfigEntry<string> characterGuardChangedMessage;
		public static ConfigEntry<string> characterGuardForbiddenNames;
		public static ConfigEntry<Valheim_Serverside.Features.CharacterGuard.Action> characterGuardForbiddenNameAction;
		public static ConfigEntry<string> characterGuardForbiddenNamesExempt;
		public static ConfigEntry<string> characterGuardForbiddenNameMessage;

		public static ConfigEntry<Valheim_Serverside.Features.ItemLedger.Mode> itemLedgerMode;
		public static ConfigEntry<string> itemLedgerItems;
		public static ConfigEntry<string> itemLedgerExtra;
		public static ConfigEntry<string> itemLedgerExclude;
		public static ConfigEntry<bool> itemLedgerExemptAdmins;
		public static ConfigEntry<float> itemLedgerGraceHours;
		public static ConfigEntry<string> itemLedgerAltarMessage;
		public static ConfigEntry<bool> itemLedgerLogAll;
		public static ConfigEntry<string> itemLedgerMessage;
		public static ConfigEntry<float> itemLedgerKickMinutes;

		public static ConfigEntry<bool> nightSpawnGuardEnabled;

		public static ConfigEntry<bool> portalLockEnabled;
		public static ConfigEntry<bool> portalLockExemptAdmins;
		public static ConfigEntry<string> portalLockPublicPrefix;
		public static ConfigEntry<float> portalLockExtraReach;
		public static ConfigEntry<string> portalLockMessage;
		public static ConfigEntry<string> portalLockPairingMessage;
		public static ConfigEntry<string> portalLockKeepClear;
		public static ConfigEntry<float> portalLockKeepClearRadius;
		public static ConfigEntry<string> portalLockKeepClearMessage;
		public static ConfigEntry<bool> portalLockProtect;
		public static ConfigEntry<string> portalLockProtectMessage;

		public static ConfigEntry<bool> wardGuardEnabled;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardStructures;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardInteractions;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardSpoofing;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardDestroyRequests;
		public static ConfigEntry<bool> wardGuardExemptAdmins;
		public static ConfigEntry<bool> wardGuardFlash;
		public static ConfigEntry<string> wardGuardMessage;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardOutsideWards;
		public static ConfigEntry<string> wardGuardOutsideWardsMessage;
		public static ConfigEntry<string> wardGuardTerrainMessage;
		public static ConfigEntry<bool> wardGuardOwnPieces;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardTombstones;
		public static ConfigEntry<string> wardGuardTombstonesMessage;
		public static ConfigEntry<int> wardGuardMaxActiveWards;
		public static ConfigEntry<string> wardGuardMaxActiveWardsMessage;
		public static ConfigEntry<bool> wardGuardDestroyLog;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardClaims;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardIndirectHits;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardTamedAnimals;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardVehicles;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardWrites;
		public static ConfigEntry<Valheim_Serverside.Features.WardGuard.Mode> wardGuardTerrain;
		public static ConfigEntry<float> wardGuardTerrainMargin;

		public static ConfigEntry<Valheim_Serverside.Features.Decay.Mode> decayMode;
		public static ConfigEntry<float> decayWardGraceDays;
		public static ConfigEntry<float> decayWardFadeDays;
		public static ConfigEntry<float> decayWorkbenchGraceDays;
		public static ConfigEntry<float> decayWorkbenchFadeDays;
		public static ConfigEntry<float> decayWorkbenchRadius;
		public static ConfigEntry<float> decayNoneGraceDays;
		public static ConfigEntry<float> decayNoneFadeDays;
		public static ConfigEntry<float> decayActiveMinutes;
		public static ConfigEntry<float> decayScanMinutes;
		public static ConfigEntry<int> decayMaxRemovals;
		public static ConfigEntry<bool> decayExemptAdmins;
		public static ConfigEntry<bool> decayLoginMessage;
		public static ConfigEntry<bool> decayTended;

		public static ConfigEntry<bool> rpcCensusEnabled;

		public static ConfigEntry<bool> webMapEnabled;
		public static ConfigEntry<string> webMapDirectory;
		public static ConfigEntry<string> webMapPublicDirectory;
		public static ConfigEntry<int> webMapInterval;
		public static ConfigEntry<bool> webMapOnlyPublicPositions;
		public static ConfigEntry<string> webMapPortalPrefix;
		public static ConfigEntry<bool> webMapBases;
		public static ConfigEntry<float> webMapExploreRadius;
		public static ConfigEntry<int> webMapBaseCell;
		public static ConfigEntry<int> webMapBaseMinPieces;
		public static ConfigEntry<bool> webMapPlaces;

		public static ConfigEntry<bool> antiCheatEnabled;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Action> antiCheatAction;
		public static ConfigEntry<bool> antiCheatExemptAdmins;
		public static ConfigEntry<string> antiCheatMessage;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatUnknownPrefabs;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatNotBuildable;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatCreator;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatDistance;
		public static ConfigEntry<float> antiCheatMaxDistance;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatRate;
		public static ConfigEntry<float> antiCheatMinInterval;
		public static ConfigEntry<int> antiCheatRatePlants;
		public static ConfigEntry<bool> antiCheatPaidPlanting;
		public static ConfigEntry<float> antiCheatPlantStamina;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatItems;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatCheatMarks;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatCheatMarksOther;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatFly;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatWards;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatNoBuild;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatBiome;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatDungeon;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatCultivated;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatBurst;
		public static ConfigEntry<int> antiCheatBurstPieces;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatHealth;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatRotation;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatFields;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatForged;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatIdentity;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatFlood;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatLevel;
		public static ConfigEntry<int> antiCheatMaxLevel;
		public static ConfigEntry<int> antiCheatMaxQuality;
		public static ConfigEntry<int> antiCheatSoftStrikes;
		public static ConfigEntry<string> antiCheatWarnMessage;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatTeleport;
		public static ConfigEntry<float> antiCheatTeleportMetres;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatSpeed;
		public static ConfigEntry<float> antiCheatSpeedLimit;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatUnhurt;
		public static ConfigEntry<int> antiCheatUnhurtHits;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatStamina;
		public static ConfigEntry<int> antiCheatStaminaAttacks;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatDamage;
		public static ConfigEntry<float> antiCheatMaxDamage;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatSkills;
		public static ConfigEntry<float> antiCheatSkillGainFactor;
		public static ConfigEntry<float> antiCheatSkillAllowance;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatVitals;
		public static ConfigEntry<float> antiCheatVitalsFactor;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatCheatItems;
		public static ConfigEntry<string> antiCheatCheatItemsAllowed;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatQuality;
		public static ConfigEntry<int> antiCheatQualityOver;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatWorldLevel;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatHits;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatDodge;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatArmor;
		public static ConfigEntry<int> antiCheatMaxWorldLevel;
		public static ConfigEntry<float> antiCheatDodgeSeconds;
		public static ConfigEntry<int> antiCheatArmorHits;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatAltered;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatRequests;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatWorldKeys;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatNoCreator;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatIndestructible;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatSummons;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatGhost;
		public static ConfigEntry<Valheim_Serverside.Features.AntiCheat.Mode> antiCheatRemovals;

		public static ConfigEntry<bool> guardianStonesEnabled;
		public static ConfigEntry<bool> welcomeEnabled;
		public static ConfigEntry<string> welcomeTitle;
		public static ConfigEntry<string> welcomeLines;
		public static ConfigEntry<bool> locationIconsEnabled;
		public static ConfigEntry<float> locationIconsDiscoverRadius;
		public static ConfigEntry<bool> guardianStonesExemptAdmins;
		public static ConfigEntry<string> guardianStonesMessage;

		public static ConfigEntry<bool> fireControlEnabled;
		public static ConfigEntry<float> fireControlMaxRadius;
		public static ConfigEntry<int> fireControlMaxSpread;
		public static ConfigEntry<bool> fireControlFireplaceIgnition;
		public static ConfigEntry<bool> fireControlOnlyProjectiles;

		public static ConfigEntry<bool> deathLogEnabled;

		public static ConfigEntry<bool> chatLogEnabled;
		public static ConfigEntry<bool> chatLogWhispers;
		public static ConfigEntry<string> chatLogAloneEntry;
		public static ConfigEntry<bool> chatInEnabled;
		public static ConfigEntry<bool> chatInShout;

		public static ConfigEntry<bool> activityLogEnabled;
		public static ConfigEntry<int> activityLogDays;
		public static ConfigEntry<float> activityLogPositionSeconds;
		public static ConfigEntry<float> activityLogMaxMegabytes;

		public static ConfigEntry<bool> dvergrTradeEnabled;
		public static ConfigEntry<string> dvergrTradeOffers;
		public static ConfigEntry<string> dvergrTradeOffersAshlands;
		public static ConfigEntry<float> dvergrTradeStandRange;
		public static ConfigEntry<string> dvergrTradeSignTitle;
		public static ConfigEntry<string> dvergrTradeSignLanguage;
		public static ConfigEntry<int> dvergrTradeSignTextSize;
		public static ConfigEntry<string> dvergrTradeWardOffText;
		public static ConfigEntry<string> dvergrTradeWardStateOn;
		public static ConfigEntry<string> dvergrTradeWardStateOff;
		public static ConfigEntry<string> dvergrTradeMessageOpen;
		public static ConfigEntry<string> dvergrTradeMessageTrade;
		public static ConfigEntry<string> dvergrTradeMessageMissing;
		public static ConfigEntry<string> dvergrTradeMessageFull;
		public static ConfigEntry<string> dvergrTradeMessageWardOff;
		public static ConfigEntry<string> dvergrTradeMessageWardOn;
		public static ConfigEntry<string> dvergrTradeMessageWardMax;
	}
}
