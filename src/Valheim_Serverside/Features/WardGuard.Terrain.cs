using FeaturesLib;
using HarmonyLib;
using PluginConfiguration;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Valheim_Serverside.Features
{
	public partial class WardGuard
	{
		/*
			Terrain: the ground is changed by RPC_ApplyOperation on the terrain's own object: a position, a rotation if the first bool is
			set, and the terrain tool (a hash that names a TerrainOp prefab). The copy is read here; the game reads the packet again.
		*/
		private static readonly List<ZDO> s_nearby = new List<ZDO>();

		// Every object of the sectors that a circle touches; the caller measures the distance.
		private static void Nearby(Vector3 centre, float radius, List<ZDO> into)
		{
			into.Clear();
			Vector2s low = ZoneSystem.GetZone(new Vector3(centre.x - radius, 0f, centre.z - radius));
			Vector2s high = ZoneSystem.GetZone(new Vector3(centre.x + radius, 0f, centre.z + radius));
			SimulationDistance none = new SimulationDistance(0, 0);
			for (int x = low.x; x <= high.x; x++)
			{
				for (int y = low.y; y <= high.y; y++)
				{
					ZDOMan.instance.FindSectorObjects(new Vector2s(x, y), none, into);
				}
			}
		}

		private static bool TerrainDecision(ZNetPeer peer, ZPackage pkg)
		{
			Mode mode = Configuration.wardGuardTerrain.Value;
			if ((Configuration.wardGuardStructures.Value == Mode.Off && Configuration.wardGuardOutsideWards.Value == Mode.Off) || IsAdmin(peer))
			{
				return true;
			}
			ZPackage op = pkg.ReadPackage().ReadPackage();
			Vector3 pos = op.ReadVector3();
			if (op.ReadBool())
			{
				op.ReadVector3();
			}
			TerrainOp.Settings settings = TerrainOp.Settings.Deserialize(op);
			if (settings == null)
			{
				return true;
			}
			if (TerrainRefused(peer, pos, settings.GetRadius(), out ZDO ward, out string why, out string place))
			{
				Report(peer, null, ward, "terrain", $"tried to change the ground at {place}, {why}", mode == Mode.On);
				return mode != Mode.On;
			}
			return true;
		}

		// The two tests of Terrain for an operation at `pos` that reaches `r` metres: true = refused; `why` is the end of the log line (what the operation
		// touches), `ward` the ward that is the reason in (a), `place` the position and radius as the lines write them.
		// (a) a switched-on ward whose list does not have the player, within its radius plus the operation's;
		// (b) a build of someone whose side the player is not on, near enough to be undermined.
		private static bool TerrainRefused(ZNetPeer peer, Vector3 pos, float r, out ZDO ward, out string why, out string place)
		{
			ward = null;
			why = null;
			Mode structures = Configuration.wardGuardStructures.Value;
			Mode outside = Configuration.wardGuardOutsideWards.Value;
			long player = PlayerId(peer);
			place = $"{pos.x:0},{pos.z:0} (radius {r:0.#} m)";
			if (structures != Mode.Off)
			{
				foreach (ZDOID id in WorldIndex.Wards)
				{
					ZDO candidate = ZDOMan.instance.GetZDO(id);
					if (candidate == null || !s_wardRadius.TryGetValue(candidate.GetPrefab(), out float radius) || !candidate.GetBool(ZDOVars.s_enabled))
					{
						continue;
					}
					Vector3 p = candidate.GetPosition();
					float reach = radius + r;
					float dx = p.x - pos.x;
					float dz = p.z - pos.z;
					if (dx * dx + dz * dz >= reach * reach || (player != 0L && OnList(candidate, player)))
					{
						continue;
					}
					ward = candidate;
					why = $"within reach of the ward of {Peers.CleanName(candidate.GetString(ZDOVars.s_creatorName, "?"))} at {Where(candidate)} whose list does not have them";
					return true;
				}
			}
			if (outside != Mode.Off)
			{
				float reach = r + Configuration.wardGuardTerrainMargin.Value;
				Nearby(pos, reach, s_nearby);
				ZDO found = null;
				foreach (ZDO zdo in s_nearby)
				{
					long builder = zdo.GetLong(ZDOVars.s_creator, 0L);
					if (builder == 0L)
					{
						continue;
					}
					Vector3 p = zdo.GetPosition();
					float dx = p.x - pos.x;
					float dz = p.z - pos.z;
					if (dx * dx + dz * dz >= reach * reach || BuildersSide(builder, player) || !BuildersOwn(p, builder, out _))
					{
						continue;
					}
					found = zdo;
					break;
				}
				s_nearby.Clear();
				if (found != null)
				{
					why = $"within {reach:0.#} m of {NameOf(found)} at {Where(found)} built by {PlayerName(Builder(found))} ({Builder(found)})";
					return true;
				}
			}
			return false;
		}

		/*
			The server keeps the terrain compilers. A compiler's operations reach the server's check only when the server owns it, and a player's game
			owns one in exactly one case: it created it (Heightmap.GetAndCreateTerrainCompiler, in a zone that had none loaded). Then every operation of
			that game in that zone runs in the game itself and the server only gets the data (s_TCData) in RPC_ZDOData. So, for a packet from a player's
			game (Terrain on, not an admin):
			- a ZDO the packet creates (CreateNewZDO is noted while the packet is read) that turns out, after Deserialize, to be a terrain compiler owned by
			  the sender is judged in the finalizer: a second compiler in a zone that already has one (the game keeps the one with the most operations, so a
			  forged one with a high count replaces a base's ground in every game) and one whose last operation (point, radius, in the header of s_TCData) is
			  one that Terrain would refuse are destroyed (On); whatever is kept is taken over by the server at once, so the next operation is routed
			  to the server and goes through TerrainDecision;
			- a game that takes an existing compiler over (it says it owns it now) is refused like a Claims claim, whatever Claims is set to.
			Everything of this is in Report with the kind "terrain". LogOnly logs and lets it be (the take-over line at most once a minute per player).
		*/
		private static ZNetPeer s_terrainFrom;
		private static readonly List<ZDO> s_made = new List<ZDO>();

		[HarmonyPatch(typeof(ZDOMan), "CreateNewZDO", typeof(ZDOID), typeof(Vector3), typeof(int))]
		public static class ZDOMan_CreateNewZDO_Terrain_Patch
		{
			static void Postfix(ZDO __result)
			{
				if (s_terrainFrom != null && __result != null)
				{
					s_made.Add(__result);
				}
			}
		}

		// Called from the finalizer of RPC_ZDOData; `from` is the sender's peer.
		private static void TerrainMade(ZNetPeer from)
		{
			Mode mode = Configuration.wardGuardTerrain.Value;
			if (mode == Mode.Off || !Ready())
			{
				return;
			}
			long server = ZDOMan.GetSessionID();
			List<ZDO> made = new List<ZDO>(s_made);
			s_made.Clear();
			foreach (ZDO zdo in made)
			{
				// the ZDO of the pool may have been reused or the object gone: only one still in the world, a compiler. Whoever the packet names as its
				// owner: a game names itself for what it made, a forged packet that names the server or someone else is judged the same way.
				if (zdo == null || ZDOMan.instance.GetZDO(zdo.m_uid) != zdo || !s_terrainComps.Contains(zdo.GetPrefab()))
				{
					continue;
				}
				Vector3 at = zdo.GetPosition();
				string reason = null;
				ZDO ward = null;
				// (a) a second compiler in the zone
				Vector2s zone = ZoneSystem.GetZone(at);
				List<ZDO> inZone = new List<ZDO>();
				Nearby(at, 0f, inZone);
				if (inZone.Any(o => o != zdo && o.m_uid != zdo.m_uid && s_terrainComps.Contains(o.GetPrefab()) && ZoneSystem.GetZone(o.GetPosition()) == zone))
				{
					reason = $"made a second terrain compiler in a zone that has one, at {at.x:0},{at.z:0}";
				}
				else
				{
					// (b) the last operation it holds
					byte[] data = zdo.GetByteArray(ZDOVars.s_TCData);
					if (data != null && data.Length > 0)
					{
						try
						{
							ZPackage header = new ZPackage(Utils.Decompress(data));
							header.ReadInt();
							int operations = header.ReadInt();
							Vector3 point = header.ReadVector3();
							float radius = header.ReadSingle();
							if (TerrainRefused(from, point, radius, out ward, out string why, out string place))
							{
								reason = $"made a new terrain compiler ({operations} operation(s)) with an operation at {place}, {why}";
							}
							else
							{
								// The last operation is only what the header says: the heights themselves are judged too, in cells of 2 m (a forged compiler
								// can lower a base's ground and name a last operation far from it). Vertex i is (i % pitch, i / pitch) of the zone's heightmap,
								// centred on the zone (Heightmap.WorldToVertex). Paint is only colour and is not judged.
								int count = header.ReadInt();
								int pitch = Mathf.RoundToInt(Mathf.Sqrt(count));
								if (count <= 0 || pitch * pitch != count)
								{
									throw new FormatException($"{count} heights");
								}
								int width = pitch - 1;
								float scale = ZoneSystem.c_ZoneSize / width;
								Vector3 centre = ZoneSystem.GetZonePos(zone);
								HashSet<int> cells = new HashSet<int>();
								for (int i = 0; i < count; i++)
								{
									if (!header.ReadBool())
									{
										continue;
									}
									float level = header.ReadSingle();
									float smooth = header.ReadSingle();
									if (Mathf.Abs(level) + Mathf.Abs(smooth) > 0.01f)
									{
										int cx = Mathf.FloorToInt((i % pitch) * scale / 2f);
										int cz = Mathf.FloorToInt((i / pitch) * scale / 2f);
										cells.Add(cx * 1000 + cz);
									}
								}
								foreach (int cell in cells)
								{
									Vector3 c = new Vector3(centre.x - width * scale / 2f + (cell / 1000) * 2f + 1f, 0f, centre.z - width * scale / 2f + (cell % 1000) * 2f + 1f);
									if (TerrainRefused(from, c, 1.5f, out ward, out why, out place))
									{
										reason = $"made a new terrain compiler ({operations} operation(s), the last at {point.x:0},{point.z:0}) whose ground is changed at {place}, {why}";
										break;
									}
								}
							}
						}
						catch (Exception e)
						{
							reason = $"made a new terrain compiler at {at.x:0},{at.z:0} whose data cannot be read ({e.GetType().Name})";
						}
					}
				}
				if (reason != null)
				{
					Report(from, null, ward, "terrain", reason, mode == Mode.On, subject: "new/" + zdo.m_uid);
					if (mode == Mode.On)
					{
						zdo.SetOwner(server);
						ZDOMan.instance.DestroyZDO(zdo);
						continue;
					}
				}
				// kept: the server owns it from now on, the player's next operation comes to the server
				zdo.SetOwner(server);
			}
		}
	}
}
