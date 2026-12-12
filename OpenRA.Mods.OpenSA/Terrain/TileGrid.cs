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

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Support;

namespace OpenRA.Mods.OpenSA.Terrain
{
	// Swarm Assault terrain is a grid of 48x48 tiles. Each one is a 2x2 template whose top left cell
	// sits on even cell coordinates, so tiles never overlap or straddle each other.
	public static class TileGrid
	{
		public static bool IsEven(int value) => (value & 1) == 0;

		public static CPos Snap(CPos cell) => new(cell.X & ~1, cell.Y & ~1);

		// Which tile of its 2x2 template a cell shows.
		public static byte IndexAt(CPos cell) => (byte)((cell.X & 1) + 2 * (cell.Y & 1));

		// Paints random whole templates on the grid. Cells where canPaint is false keep their tile.
		public static void Fill(Map map, MersenneTwister random, FillCollection collection, Func<CPos, bool> canPaint)
		{
			var size = map.MapSize;
			for (var y = 0; y < size.Height; y += 2)
			{
				for (var x = 0; x < size.Width; x += 2)
				{
					TerrainTemplateInfo template = null;
					for (var i = 0; i < 4; i++)
					{
						var cell = new CPos(x + (i & 1), y + (i >> 1));
						if (!map.Tiles.Contains(cell) || !canPaint(cell))
							continue;

						template ??= collection.Templates[random.PickWeighted(collection.Weights)];
						map.Tiles[cell] = new TerrainTile(template.Id, (byte)i);
					}
				}
			}
		}
	}

	// Plain 2x2 templates with weights, read from a tileset MultiBrush collection.
	public sealed class FillCollection
	{
		public readonly TerrainTemplateInfo[] Templates;
		public readonly int[] Weights;

		public FillCollection(ITemplatedTerrainInfo terrainInfo, string name)
		{
			if (!terrainInfo.MultiBrushCollections.TryGetValue(name, out var infos) || infos.Length == 0)
				throw new YamlException($"Tileset {terrainInfo.Id} has no MultiBrush collection `{name}`");

			var templates = new List<TerrainTemplateInfo>();
			foreach (var info in infos)
			{
				if (info.Templates.Length != 1 || info.Actors.Length != 0 || info.Tiles.Length != 0)
					throw new YamlException($"MultiBrush collection `{name}` may only hold single templates");

				if (!terrainInfo.Templates.TryGetValue(info.Templates[0].Type, out var template) || template.Size != new int2(2, 2))
					throw new YamlException($"MultiBrush collection `{name}` uses template {info.Templates[0].Type}, which is not a 2x2 template");

				templates.Add(template);
			}

			Templates = templates.ToArray();
			Weights = infos.Select(i => i.Weight).ToArray();
		}
	}
}
