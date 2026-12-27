#region Copyright & License Information
/*
 * Copyright The OpenSA Developers (see CREDITS)
 * This file is part of OpenSA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Widgets
{
	// Missions in the order the mission browser lists them.
	public static class MissionList
	{
		[FluentReference]
		const string LooseMissions = "label-missions-title";

		// A mission played by the local player, not a skirmish, multiplayer game or replay.
		public static bool IsPlayingMission(World world)
		{
			return world.Type == WorldType.Regular && !world.IsReplay && world.LocalPlayer != null &&
				world.Map.Visibility.HasFlag(MapVisibility.MissionSelector) && world.LobbyInfo.NonBotClients.Count() == 1;
		}

		public static IEnumerable<LobbyOption> GetOptions(MapPreview map)
		{
			return map.PlayerActorInfo.TraitInfos<ILobbyOptions>()
				.Concat(map.WorldActorInfo.TraitInfos<ILobbyOptions>())
				.SelectMany(t => t.LobbyOptions(map));
		}

		public static List<(string Title, List<MapPreview> Previews)> GetGroups(ModData modData)
		{
			var groups = new List<(string Title, List<MapPreview> Previews)>();
			var listed = new HashSet<string>();

			// Add a group for each campaign
			if (modData.Manifest.Missions.Length > 0)
			{
				var stringPool = new HashSet<string>(); // Reuse common strings in YAML
				var yaml = MiniYaml.Merge(modData.Manifest.Missions.Select(
					m => MiniYaml.FromStream(modData.DefaultFileSystem.Open(m), m, stringPool: stringPool)));

				foreach (var kv in yaml)
				{
					var missionMapPaths = kv.Value.Nodes.Select(n => n.Key).ToList();

					var previews = modData.MapCache
						.Where(p => p.Class == MapClassification.System && p.Status == MapStatus.Available)
						.Select(p => new
						{
							Preview = p,
							Index = missionMapPaths.IndexOf(Path.GetFileName(p.Path))
						})
						.Where(x => x.Index != -1)
						.OrderBy(x => x.Index)
						.Select(x => x.Preview)
						.ToList();

					if (previews.Count != 0)
					{
						groups.Add((FluentProvider.GetMessage(kv.Key), previews));
						listed.UnionWith(previews.Select(p => p.Uid));
					}
				}
			}

			// Add an additional group for loose missions
			var loosePreviews = modData.MapCache
				.Where(p => p.Status == MapStatus.Available &&
					p.Visibility.HasFlag(MapVisibility.MissionSelector) &&
					!listed.Contains(p.Uid))
				.ToList();

			if (loosePreviews.Count != 0)
				groups.Add((FluentProvider.GetMessage(LooseMissions), loosePreviews));

			return groups;
		}

		// The mission after the given one in the same group, or null if it is the last one.
		public static MapPreview GetNext(ModData modData, string uid)
		{
			// The map may have been changed on disk while it was played.
			uid = modData.MapCache.GetUpdatedMap(uid) ?? uid;
			foreach (var (_, previews) in GetGroups(modData))
			{
				var index = previews.FindIndex(p => p.Uid == uid);
				if (index >= 0)
					return index + 1 < previews.Count ? previews[index + 1] : null;
			}

			return null;
		}
	}
}
