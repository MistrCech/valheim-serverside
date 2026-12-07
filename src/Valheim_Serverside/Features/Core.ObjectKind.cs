using HarmonyLib;
using System.Collections.Generic;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class Core
	{
		/*
			What an object is does not change.

			Besides an object's data, every packet carries four things about it: its prefab, whether it is saved (Persistent),
			whether every game gets it wherever it is (Distant), and how early it is sent (Type). ZDO.Deserialize takes all four
			from the packet as they come. The game writes them once, when the object is made (ZNetView.Awake), and the only later
			change it makes itself is in the same Awake of the owner's game: Type and Distant are brought in line with the prefab,
			for an object stored before the prefab was changed.

			So, for an object the server already had: the prefab and Persistent stay as they were, and Type and Distant may only
			move to what the object's prefab says. Anything else is put back, and the object's revision is raised so that every
			game, the sender's too, gets the server's copy again. A new object is not looked at here (the game makes it with
			prefab 0 just before its first data is read).
		*/
		private struct Kind
		{
			public bool known;
			public int prefab;
			public bool persistent;
			public bool distant;
			public ZDO.ObjectType type;
		}

		private struct View
		{
			public bool known;
			public bool distant;
			public ZDO.ObjectType type;
		}

		private static ZNetPeer s_dataFrom;
		private static readonly Dictionary<int, View> s_views = new Dictionary<int, View>();
		private static readonly FaultLog s_kindFaults = new FaultLog("Core");

		// Only while data from a player's game is being read: who it came from.
		[HarmonyPatch(typeof(ZDOMan), "RPC_ZDOData")]
		public static class ZDOMan_RPC_ZDOData_Kind_Patch
		{
			static void Prefix(ZDOMan __instance, ZRpc rpc)
			{
				s_dataFrom = IsServer() ? __instance.FindPeer(rpc)?.m_peer : null;
			}

			static void Finalizer()
			{
				s_dataFrom = null;
			}
		}

		[HarmonyPatch(typeof(ZDO), "Deserialize")]
		public static class ZDO_Deserialize_Kind_Patch
		{
			static void Prefix(ZDO __instance, out Kind __state)
			{
				__state = default(Kind);
				int prefab = s_dataFrom != null ? __instance.GetPrefab() : 0;
				if (prefab == 0)
				{
					return;
				}
				__state.known = true;
				__state.prefab = prefab;
				__state.persistent = __instance.Persistent;
				__state.distant = __instance.Distant;
				__state.type = __instance.Type;
			}

			static void Postfix(ZDO __instance, Kind __state)
			{
				if (!__state.known)
				{
					return;
				}
				bool samePrefab = __instance.GetPrefab() == __state.prefab;
				if (samePrefab && __instance.Persistent == __state.persistent && __instance.Distant == __state.distant && __instance.Type == __state.type)
				{
					return;
				}
				string changed = null;
				if (!samePrefab)
				{
					changed = $"prefab {PrefabName(__instance.GetPrefab())}";
					__instance.m_prefab = __state.prefab;
				}
				if (__instance.Persistent != __state.persistent)
				{
					changed = Join(changed, $"saved {__instance.Persistent}");
					__instance.Persistent = __state.persistent;
				}
				View view = ViewOf(__state.prefab);
				if (__instance.Distant != __state.distant && !(view.known && view.distant == __instance.Distant))
				{
					changed = Join(changed, $"distant {__instance.Distant}");
					__instance.Distant = __state.distant;
				}
				if (__instance.Type != __state.type && !(view.known && view.type == __instance.Type))
				{
					changed = Join(changed, $"type {__instance.Type}");
					__instance.Type = __state.type;
				}
				if (changed == null)
				{
					return;
				}
				__instance.IncreaseDataRevision();
				ZNetPeer from = s_dataFrom;
				s_kindFaults.Warn($"{(from != null ? from.m_playerName : "?")} sent {PrefabName(__state.prefab)} {__instance.m_uid} as something it is not ({changed}); put back");
			}

			private static string Join(string a, string b)
			{
				return a == null ? b : a + ", " + b;
			}
		}

		// What the prefab itself says about its objects (ZNetView.m_distant and m_type); not known for a prefab this server has not got.
		private static View ViewOf(int prefab)
		{
			if (s_views.TryGetValue(prefab, out View view))
			{
				return view;
			}
			if (!ZNetScene.instance)
			{
				return default(View);
			}
			GameObject go = ZNetScene.instance.GetPrefab(prefab);
			ZNetView nview = go ? go.GetComponent<ZNetView>() : null;
			if (nview)
			{
				view.known = true;
				view.distant = nview.m_distant;
				view.type = nview.m_type;
			}
			s_views[prefab] = view;
			return view;
		}

		private static string PrefabName(int prefab)
		{
			GameObject go = ZNetScene.instance ? ZNetScene.instance.GetPrefab(prefab) : null;
			return go ? go.name : prefab.ToString();
		}
	}
}
