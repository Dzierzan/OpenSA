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

using OpenRA.Mods.Common.MapGenerator;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.OpenSA.Terrain;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.World
{
	[TraitLocation(SystemActors.EditorWorld)]
	[Desc("Clears a map with whole 2x2 templates from a tileset MultiBrush collection, on the tile grid.")]
	public sealed class OpenSAClearMapGeneratorInfo : MapGeneratorBaseInfo
	{
		protected override int GetPlayerCount(MapGenerationArgs args) => 0;

		public override Map Generate(ModData modData, MapGenerationArgs args)
		{
			var collection = GenerateParameterYaml(modData, args).NodeWithKey("Brushes").Value.Value;
			var terrainInfo = modData.DefaultTerrainInfo[args.Tileset];
			var map = new Map(modData, terrainInfo, args.Size);
			var terraformer = new Terraformer(args, map, modData, [], Symmetry.Mirror.None, 1);

			terraformer.InitMap();
			TileGrid.Fill(map, new MersenneTwister(), new FillCollection((ITemplatedTerrainInfo)terrainInfo, collection), _ => true);
			terraformer.BakeMap();

			return map;
		}

		public override object Create(ActorInitializer init)
		{
			return new OpenSAClearMapGenerator(init, this);
		}
	}

	public class OpenSAClearMapGenerator : MapGeneratorBase
	{
		public OpenSAClearMapGenerator(ActorInitializer init, OpenSAClearMapGeneratorInfo info)
			: base(init, info) { }
	}
}
