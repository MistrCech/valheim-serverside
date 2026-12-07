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
		// ---- Stands ---------------------------------------------------------------------------------------------------

		private static void StandTick()
		{
			RefreshOffers();
			s_peerPositions.Clear();
			foreach (ZNetPeer peer in ZNet.instance.GetPeers())
			{
				if (peer.IsReady())
				{
					s_peerPositions.Add(peer.GetRefPos());
				}
			}
			if (s_peerPositions.Count == 0)
			{
				return;
			}
			float range = Configuration.dvergrTradeStandRange.Value;
			foreach (ZDOID id in s_wardIds)
			{
				ZDO ward = ZDOMan.instance.GetZDO(id);
				if (ward == null || ward.GetPrefab() != s_wardHash)
				{
					continue;
				}
				Vector3 at = ward.GetPosition();
				bool near = false;
				foreach (Vector3 peer in s_peerPositions)
				{
					if (FlatSqr(peer, at) <= range * range)
					{
						near = true;
						break;
					}
				}
				if (!near)
				{
					continue;
				}
				try
				{
					if (!s_stands.TryGetValue(id, out Stand stand))
					{
						stand = new Stand { ward = id };
						s_stands[id] = stand;
					}
					Maintain(ward, stand);
					Trade(ward, stand);
				}
				catch (Exception e)
				{
					Fault(e);
				}
			}
		}

		private static bool Exists(ZDOID id, int prefab)
		{
			if (id.IsNone())
			{
				return false;
			}
			ZDO zdo = ZDOMan.instance.GetZDO(id);
			return zdo != null && zdo.GetPrefab() == prefab;
		}

		// A stand that is there is left alone (but for the text of its sign); one that is not is found, put up or put up again.
		private static void Maintain(ZDO ward, Stand stand)
		{
			float now = Time.time;
			bool haveChest = Exists(stand.chest, s_chestHash);
			bool haveSign = Exists(stand.sign, s_signHash);
			if (!haveChest || !haveSign)
			{
				if (now >= stand.nextSearch)
				{
					stand.nextSearch = now + 5f;
					FindMarkers(ward, stand);
					haveChest = Exists(stand.chest, s_chestHash);
					haveSign = Exists(stand.sign, s_signHash);
				}
			}
			if (haveChest && haveSign)
			{
				stand.madeBefore = true;
				stand.missingSince = 0f;
				ZDO sign = ZDOMan.instance.GetZDO(stand.sign);
				string text = SignText(PricesOf(ward));
				if (sign.GetString(ZDOVars.s_text, "") != text)
				{
					// Someone has written on it (possible while the ward is off), or the offers changed.
					long server = ZDOMan.GetSessionID();
					if (sign.GetOwner() != server)
					{
						sign.SetOwner(server);
					}
					sign.Set(ZDOVars.s_text, text);
				}
				return;
			}
			if (haveChest || haveSign)
			{
				stand.madeBefore = true;
			}
			if (stand.madeBefore)
			{
				// Made before, and a part of it is gone (someone took it down): put up again after a while.
				if (stand.missingSince == 0f)
				{
					stand.missingSince = now;
				}
				if (now - stand.missingSince < RetrySeconds)
				{
					return;
				}
			}
			if (now < stand.retryAt)
			{
				return;
			}
			if (!haveChest && !haveSign)
			{
				PutUp(ward, stand);
			}
			else if (CampLoaded(ward, stand))
			{
				PutUpMissing(ward, stand, haveChest);
			}
		}

		// The stand's chest and sign by their markers, within 8 m of the ward.
		private static void FindMarkers(ZDO ward, Stand stand)
		{
			Vector3 at = ward.GetPosition();
			Nearby(at, 8f, s_near);
			foreach (ZDO zdo in s_near)
			{
				int prefab = zdo.GetPrefab();
				if ((prefab != s_chestHash && prefab != s_signHash) || (zdo.GetPosition() - at).sqrMagnitude > 64f)
				{
					continue;
				}
				int kind = zdo.GetInt(s_keyTrade, 0);
				if (prefab == s_chestHash && kind == 1 && !Exists(stand.chest, s_chestHash))
				{
					stand.chest = zdo.m_uid;
				}
				else if (prefab == s_signHash && kind == 2 && !Exists(stand.sign, s_signHash))
				{
					stand.sign = zdo.m_uid;
				}
			}
			s_near.Clear();
		}

		// True when the ward has an instance and so has every persistent object within 12 m of it: the camp is made, nothing is built into a wall that is not there yet.
		private static bool CampLoaded(ZDO ward, Stand stand)
		{
			int missing = 0;
			string first = null;
			if (ZNetScene.instance.FindInstance(ward) == null)
			{
				missing = 1;
				first = WardPrefab;
			}
			else
			{
				Vector3 at = ward.GetPosition();
				Nearby(at, 12f, s_near);
				foreach (ZDO zdo in s_near)
				{
					if (!zdo.Persistent || (zdo.GetPosition() - at).sqrMagnitude > 144f || ZNetScene.instance.GetPrefab(zdo.GetPrefab()) == null)
					{
						continue;
					}
					if (!ZNetScene.instance.HaveInstance(zdo))
					{
						if (missing++ == 0)
						{
							first = ZNetScene.instance.GetPrefab(zdo.GetPrefab()).name;
						}
					}
				}
				s_near.Clear();
			}
			if (missing == 0)
			{
				stand.waitingSince = 0f;
				return true;
			}
			if (stand.waitingSince == 0f)
			{
				stand.waitingSince = Time.time;
			}
			else if (!stand.waitLogged && Time.time - stand.waitingSince > 120f)
			{
				stand.waitLogged = true;
				ServersidePlugin.logger.LogWarning($"DvergrTrade: the ward at {Where(ward.GetPosition())} ({LocationOf(ward.GetPosition(), stand)}) has waited two minutes for {missing} object(s) of its camp to be made (first: {first}); the stand is put up when they are");
			}
			return false;
		}

		private static void PutUp(ZDO ward, Stand stand)
		{
			if (!CampLoaded(ward, stand))
			{
				return;
			}
			Vector3 at = ward.GetPosition();
			Vector3 forward = ward.GetRotation() * Vector3.forward;
			forward.y = 0f;
			forward = forward.sqrMagnitude < 0.0001f ? Vector3.forward : forward.normalized;
			if (s_rayMask < 0)
			{
				s_rayMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "terrain", "vehicle");
				s_boxMask = LayerMask.GetMask("Default", "static_solid", "Default_small", "piece", "vehicle");
			}
			foreach (float distance in s_distances)
			{
				for (int i = 0; i < 16; i++)
				{
					Vector3 direction = Quaternion.AngleAxis(i * 22.5f, Vector3.up) * forward;
					if (!TrySpot(at, direction, distance, out Vector3 chestAt, out Quaternion rotation, out Vector3 signAt))
					{
						continue;
					}
					ZDO chest = CreateObject(s_chestHash, chestAt, rotation);
					chest.Set(ZDOVars.s_addedDefaultItems, true);
					chest.Set(ZDOVars.s_cheated, 1);
					chest.Set(s_keyTrade, 1);
					ZDO sign = CreateObject(s_signHash, signAt, rotation);
					sign.Set(ZDOVars.s_text, SignText(PricesOf(ward)));
					sign.Set(s_keyTrade, 2);
					stand.chest = chest.m_uid;
					stand.sign = sign.m_uid;
					stand.madeBefore = true;
					stand.missingSince = 0f;
					ServersidePlugin.logger.LogInfo($"DvergrTrade: stand put up at {LocationOf(at, stand)}, ward {Where(at)}: chest {Offset(chestAt - at)}, sign {Offset(signAt - at)} from the ward");
					return;
				}
			}
			stand.retryAt = Time.time + RetrySeconds;
			if (!stand.noSpotLogged)
			{
				stand.noSpotLogged = true;
				ServersidePlugin.logger.LogWarning($"DvergrTrade: no free spot for a stand within 5 m of the ward at {LocationOf(at, stand)} {Where(at)}; trying again in ten minutes");
			}
		}

		// One part of a stand is gone: the other shows where it stood (same rotation, the sign 1.3 m to the chest's right).
		private static void PutUpMissing(ZDO ward, Stand stand, bool haveChest)
		{
			ZDO other = ZDOMan.instance.GetZDO(haveChest ? stand.chest : stand.sign);
			Quaternion rotation = other.GetRotation();
			Vector3 side = rotation * Vector3.right * SignOffset;
			if (haveChest)
			{
				ZDO sign = CreateObject(s_signHash, other.GetPosition() + side + Vector3.up * SignLift, rotation);
				sign.Set(ZDOVars.s_text, SignText(PricesOf(ward)));
				sign.Set(s_keyTrade, 2);
				stand.sign = sign.m_uid;
			}
			else
			{
				ZDO chest = CreateObject(s_chestHash, other.GetPosition() - side - Vector3.up * SignLift, rotation);
				chest.Set(ZDOVars.s_addedDefaultItems, true);
				chest.Set(ZDOVars.s_cheated, 1);
				chest.Set(s_keyTrade, 1);
				stand.chest = chest.m_uid;
			}
			stand.missingSince = 0f;
			ServersidePlugin.logger.LogInfo($"DvergrTrade: the {(haveChest ? "sign" : "chest")} of the stand at {LocationOf(ward.GetPosition(), stand)}, ward {Where(ward.GetPosition())}, is put up again");
		}

		// A spot for the chest (front away from the ward) with the sign beside it: level ground near the ward's height, free of anything.
		private static bool TrySpot(Vector3 ward, Vector3 direction, float distance, out Vector3 chestAt, out Quaternion rotation, out Vector3 signAt)
		{
			chestAt = default;
			signAt = default;
			rotation = Quaternion.LookRotation(direction, Vector3.up);
			if (!Ground(ward + direction * distance, ward.y, out chestAt))
			{
				return false;
			}
			if (Physics.CheckBox(chestAt + Vector3.up * 0.6f, s_chestHalf, rotation, s_boxMask, QueryTriggerInteraction.Ignore))
			{
				return false;
			}
			if (!Ground(chestAt + rotation * Vector3.right * SignOffset, ward.y, out signAt) || Mathf.Abs(signAt.y - chestAt.y) > 0.4f)
			{
				return false;
			}
			if (Physics.CheckBox(signAt + Vector3.up * 0.7f, s_signHalf, rotation, s_boxMask, QueryTriggerInteraction.Ignore))
			{
				return false;
			}
			signAt += Vector3.up * SignLift;
			return true;
		}

		// The ground below a point: 9 m down from 4 m above the ward's height, within 1.5 m of it, and level.
		private static bool Ground(Vector3 at, float wardY, out Vector3 ground)
		{
			ground = default;
			if (!Physics.Raycast(new Vector3(at.x, wardY + 4f, at.z), Vector3.down, out RaycastHit hit, 9f, s_rayMask, QueryTriggerInteraction.Ignore))
			{
				return false;
			}
			if (Mathf.Abs(hit.point.y - wardY) > 1.5f || hit.normal.y < 0.85f)
			{
				return false;
			}
			ground = hit.point;
			return true;
		}

		// What ZNetView.Awake does for a new object, without instantiating it: the game creates the object from this when it next loads the area.
		private static ZDO CreateObject(int prefabHash, Vector3 position, Quaternion rotation)
		{
			ZNetView view = ZNetScene.instance.GetPrefab(prefabHash).GetComponent<ZNetView>();
			ZDO zdo = ZDOMan.instance.CreateNewZDO(position, prefabHash);
			zdo.Persistent = view.m_persistent;
			zdo.Type = view.m_type;
			zdo.Distant = view.m_distant;
			zdo.SetPrefab(prefabHash);
			zdo.SetRotation(rotation);
			// Saved worlds only rewrite chunks marked as changed; SetRotation marks it only when the rotation differs from the default.
			ZDOMan.instance.SetDirtySector(zdo);
			return zdo;
		}
	}
}
