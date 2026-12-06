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
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.MapGenerator;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.World
{
	[TraitLocation(SystemActors.EditorWorld)]
	[Desc("Random map generator for OpenSA tilesets: clear ground with lakes, rock fields and vegetation patches.",
		"There are no cliffs and no resources. Unclaimed colonies are placed as expansions.")]
	public sealed class OpenSAMapGeneratorInfo : MapGeneratorBaseInfo
	{
		const int FractionMax = Terraformer.FractionMax;
		const int EntityBonusMax = 1000000;

		/// <summary>Plants are given as a count per this many playable cells.</summary>
		const int PlantsMax = 10000;

		sealed class Parameters
		{
			[FieldLoader.Require]
			public readonly int Seed = default;
			[FieldLoader.Require]
			public readonly int Rotations = default;
			[FieldLoader.LoadUsing(nameof(MirrorLoader))]
			public readonly Symmetry.Mirror Mirror = default;
			[FieldLoader.Require]
			public readonly int Players = default;

			[FieldLoader.Require]
			public readonly int TerrainFeatureSize = default;
			[FieldLoader.Require]
			public readonly int RockFeatureSize = default;
			[FieldLoader.Require]
			public readonly int TerrainSmoothing = default;
			[FieldLoader.Require]
			public readonly int SmoothingThreshold = default;

			[FieldLoader.Require]
			public readonly int Water = default;
			[FieldLoader.Require]
			public readonly int MinimumLandWaterThickness = default;
			[FieldLoader.Require]
			public readonly int Rock = default;
			[FieldLoader.Require]
			public readonly int MinimumRockThickness = default;
			[FieldLoader.Require]
			public readonly int RockContourSpacing = default;
			[FieldLoader.Require]
			public readonly int Vegetation = default;
			[FieldLoader.Require]
			public readonly int MinimumVegetationThickness = default;
			[FieldLoader.Require]
			public readonly int VegetationContourSpacing = default;

			[FieldLoader.Require]
			public readonly bool CreateEntities = default;
			[FieldLoader.Require]
			public readonly int AreaEntityBonus = default;
			[FieldLoader.Require]
			public readonly int PlayerCountEntityBonus = default;
			[FieldLoader.Require]
			public readonly int CentralSpawnReservationFraction = default;
			[FieldLoader.Require]
			public readonly int SpawnRegionSize = default;
			[FieldLoader.Require]
			public readonly int SpawnBuildSize = default;
			[FieldLoader.Require]
			public readonly int MinimumSpawnRadius = default;
			[FieldLoader.Require]
			public readonly int SpawnReservation = default;
			[FieldLoader.Require]
			public readonly int Colonies = default;
			[FieldLoader.Require]
			public readonly int ColonyReservation = default;
			[FieldLoader.Require]
			public readonly string ColonyOwner = default;
			[FieldLoader.LoadUsing(nameof(ColonyWeightsLoader))]
			public readonly IReadOnlyDictionary<string, int> ColonyWeights = default;
			[FieldLoader.Require]
			public readonly int Plants = default;
			[FieldLoader.Require]
			public readonly int MinimumPlantSpacing = default;

			// Plant actor -> terrain type -> weight, multiplied with the brush weight. Unlisted plants grow anywhere.
			[FieldLoader.LoadUsing(nameof(PlantTerrainWeightsLoader))]
			public readonly IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> PlantTerrainWeights = default;

			[FieldLoader.Require]
			public readonly ushort LandTile = default;
			[FieldLoader.Require]
			public readonly string WaterSegmentType = default;
			[FieldLoader.Require]
			public readonly string RockSegmentType = default;
			[FieldLoader.Require]
			public readonly string VegetationSegmentType = default;

			[FieldLoader.Ignore]
			public readonly IReadOnlyList<MultiBrush> SegmentedBrushes;
			[FieldLoader.Ignore]
			public readonly IReadOnlyList<MultiBrush> LandBrushes;
			[FieldLoader.Ignore]
			public readonly IReadOnlyList<MultiBrush> WaterBrushes;
			[FieldLoader.Ignore]
			public readonly IReadOnlyList<MultiBrush> RockBrushes;
			[FieldLoader.Ignore]
			public readonly IReadOnlyList<MultiBrush> VegetationBrushes;
			[FieldLoader.Ignore]
			public readonly IReadOnlyList<MultiBrush> PlantBrushes;

			// Plant brush weights per terrain index.
			[FieldLoader.Ignore]
			public readonly IReadOnlyList<int[]> PlantWeightsByTerrain;

			[FieldLoader.Ignore]
			public readonly IReadOnlySet<byte> PlayableTerrain;
			[FieldLoader.Ignore]
			public readonly IReadOnlySet<byte> ZoneableTerrain;

			public Parameters(Map map, MiniYaml my)
			{
				FieldLoader.Load(this, my);

				var terrainInfo = (ITemplatedTerrainInfo)map.Rules.TerrainInfo;

				IReadOnlyList<MultiBrush> LoadBrushes(string key)
				{
					var name = my.NodeWithKey(key).Value.Value;
					if (!terrainInfo.MultiBrushCollections.ContainsKey(name))
						throw new YamlException($"Tileset {terrainInfo.Id} has no MultiBrush collection `{name}` ({key})");

					return MultiBrush.LoadCollection(map, name);
				}

				IReadOnlySet<byte> ParseTerrainIndexes(string key)
				{
					return my.NodeWithKey(key).Value.Value
						.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
						.Select(terrainInfo.GetTerrainIndex)
						.ToFrozenSet();
				}

				SegmentedBrushes = LoadBrushes("SegmentedBrushes");
				LandBrushes = LoadBrushes("LandBrushes");
				WaterBrushes = LoadBrushes("WaterBrushes");
				RockBrushes = LoadBrushes("RockBrushes");
				VegetationBrushes = LoadBrushes("VegetationBrushes");
				PlantBrushes = LoadBrushes("PlantBrushes");

				PlayableTerrain = ParseTerrainIndexes("PlayableTerrain");
				ZoneableTerrain = ParseTerrainIndexes("ZoneableTerrain");

				Validate(map, terrainInfo);

				var plantInfos = terrainInfo.MultiBrushCollections[my.NodeWithKey("PlantBrushes").Value.Value];
				PlantWeightsByTerrain = terrainInfo.TerrainTypes
					.Select(terrainType => PlantBrushes
						.Select((brush, i) => PlantWeight(brush, plantInfos[i], terrainType.Type))
						.ToArray())
					.ToArray();
			}

			int PlantWeight(MultiBrush brush, MultiBrushInfo info, string terrainType)
			{
				// Brushes that are not a single listed plant keep their tileset weight everywhere.
				if (info.Actors.Length != 1 || !PlantTerrainWeights.TryGetValue(info.Actors[0].Type, out var terrainWeights))
					return brush.Weight;

				terrainWeights.TryGetValue(terrainType, out var terrainWeight);
				try
				{
					return checked(brush.Weight * terrainWeight);
				}
				catch (OverflowException)
				{
					throw new MapGenerationException($"PlantTerrainWeights.{info.Actors[0].Type}.{terrainType} is too large");
				}
			}

			static object MirrorLoader(MiniYaml my)
			{
				if (Symmetry.TryParseMirror(my.NodeWithKey("Mirror").Value.Value, out var mirror))
					return mirror;
				else
					throw new YamlException($"Invalid Mirror value `{my.NodeWithKey("Mirror").Value.Value}`");
			}

			static object ColonyWeightsLoader(MiniYaml my)
			{
				return my.NodeWithKey("ColonyWeights").Value.ToDictionary(subMy =>
				{
					if (Exts.TryParseInt32Invariant(subMy.Value, out var f))
						return f;
					else
						throw new YamlException($"Invalid colony weight `{subMy.Value}`");
				});
			}

			static object PlantTerrainWeightsLoader(MiniYaml my)
			{
				var node = my.NodeWithKeyOrDefault("PlantTerrainWeights");
				if (node == null)
					return new Dictionary<string, IReadOnlyDictionary<string, int>>();

				return node.Value.ToDictionary(actorMy => (IReadOnlyDictionary<string, int>)actorMy.ToDictionary(terrainMy =>
				{
					if (Exts.TryParseInt32Invariant(terrainMy.Value, out var f))
						return f;
					else
						throw new YamlException($"Invalid plant terrain weight `{terrainMy.Value}`");
				}));
			}

			void Validate(Map map, ITemplatedTerrainInfo terrainInfo)
			{
				if (Rotations < 1)
					throw new MapGenerationException("Rotations must be >= 1");
				if (TerrainFeatureSize < 1 || RockFeatureSize < 1)
					throw new MapGenerationException("Feature sizes must be >= 1");
				if (TerrainSmoothing < 0 || TerrainSmoothing > MatrixUtils.MaxBinomialKernelRadius)
					throw new MapGenerationException($"TerrainSmoothing must be between 0 and {MatrixUtils.MaxBinomialKernelRadius} inclusive");
				if (SmoothingThreshold < (FractionMax + 1) / 2 || SmoothingThreshold > FractionMax)
					throw new MapGenerationException($"SmoothingThreshold must be between {(FractionMax + 1) / 2} and {FractionMax} inclusive");
				if (Water < 0 || Water > FractionMax)
					throw new MapGenerationException($"Water must be between 0 and {FractionMax} inclusive");
				if (Rock < 0 || Rock > FractionMax)
					throw new MapGenerationException($"Rock must be between 0 and {FractionMax} inclusive");
				if (Vegetation < 0 || Vegetation > FractionMax)
					throw new MapGenerationException($"Vegetation must be between 0 and {FractionMax} inclusive");
				if (Plants < 0 || Plants > PlantsMax)
					throw new MapGenerationException($"Plants must be between 0 and {PlantsMax} inclusive");
				if (MinimumPlantSpacing < 1)
					throw new MapGenerationException("MinimumPlantSpacing must be >= 1");
				if (MinimumLandWaterThickness < 1 || MinimumRockThickness < 1 || MinimumVegetationThickness < 1)
					throw new MapGenerationException("Minimum thicknesses must be >= 1");
				if (RockContourSpacing < 0 || VegetationContourSpacing < 0)
					throw new MapGenerationException("Contour spacings must be >= 0");
				if (Players < 0 || Players > 32)
					throw new MapGenerationException("Players must be between 0 and 32");
				if (AreaEntityBonus < 0 || PlayerCountEntityBonus < 0 || CentralSpawnReservationFraction < 0)
					throw new MapGenerationException("Entity bonuses must be >= 0");
				if (SpawnRegionSize < 1 || SpawnBuildSize < 1 || MinimumSpawnRadius < 1 || SpawnReservation < 1)
					throw new MapGenerationException("Spawn sizes must be >= 1");
				if (Colonies < 0 || ColonyReservation < 1)
					throw new MapGenerationException("Colonies must be >= 0 and ColonyReservation must be >= 1");
				foreach (var (actor, weight) in ColonyWeights)
				{
					if (weight < 0)
						throw new MapGenerationException("ColonyWeights.* must be >= 0");
					if (!map.Rules.Actors.ContainsKey(actor))
						throw new MapGenerationException($"ColonyWeights references unknown actor `{actor}`");
				}

				foreach (var (actor, terrainWeights) in PlantTerrainWeights)
				{
					if (!map.Rules.Actors.ContainsKey(actor))
						throw new MapGenerationException($"PlantTerrainWeights references unknown actor `{actor}`");

					foreach (var (terrainType, weight) in terrainWeights)
					{
						if (weight < 0)
							throw new MapGenerationException("PlantTerrainWeights.*.* must be >= 0");
						if (!terrainInfo.TerrainTypes.Any(t => t.Type == terrainType))
							throw new MapGenerationException($"PlantTerrainWeights.{actor} references unknown terrain type `{terrainType}`");
					}
				}

				if (!terrainInfo.Templates.TryGetValue(LandTile, out var landTemplate) || !landTemplate.Contains(0))
					throw new MapGenerationException("LandTile is not valid");

				var symmetryCount = Symmetry.RotateAndMirrorProjectionCount(Rotations, Mirror);
				if (Players % symmetryCount != 0)
					throw new MapGenerationException($"Total number of players must be a multiple of {symmetryCount}");
			}
		}

		public override Map Generate(ModData modData, MapGenerationArgs args)
		{
			var actorPlans = new List<ActorPlan>();
			var terrainInfo = modData.DefaultTerrainInfo[args.Tileset];
			var map = new Map(modData, terrainInfo, args.Size);
			var param = new Parameters(map, GenerateParameterYaml(modData, args));
			var terraformer = new Terraformer(args, map, modData, actorPlans, param.Mirror, param.Rotations);

			// Use `random` to derive separate independent random number generators.
			// Additions should be appended only, so that existing seeds stay stable.
			var random = new MersenneTwister(param.Seed);
			var pickAnyRandom = new MersenneTwister(random.Next());
			var landRandom = new MersenneTwister(random.Next());
			var elevationRandom = new MersenneTwister(random.Next());
			var coastTilingRandom = new MersenneTwister(random.Next());
			var rockElevationRandom = new MersenneTwister(random.Next());
			var rockTilingRandom = new MersenneTwister(random.Next());
			var vegetationTilingRandom = new MersenneTwister(random.Next());
			var playerRandom = new MersenneTwister(random.Next());
			var colonyRandom = new MersenneTwister(random.Next());
			var plantRandom = new MersenneTwister(random.Next());
			var plantTilingRandom = new MersenneTwister(random.Next());

			terraformer.InitMap();

			// Plain ground everywhere, then sprinkle in the other ground variants.
			foreach (var mpos in map.AllCells.MapCoords)
				map.Tiles[mpos] = terraformer.PickTile(pickAnyRandom, param.LandTile);

			terraformer.PaintArea(
				landRandom,
				CellLayerUtils.Create(map, (MPos _) => MultiBrush.Replaceability.Any),
				param.LandBrushes);

			var elevation = terraformer.ElevationNoiseMatrix(
				elevationRandom,
				param.TerrainFeatureSize,
				param.TerrainSmoothing);

			// Lakes and coasts. Water is on the right-hand side of the Water segments.
			var land = new CellLayer<bool>(map);
			land.Clear(true);
			if (param.Water > 0)
			{
				var waterPlan = terraformer.SliceElevation(elevation, null, param.Water);
				waterPlan = MatrixUtils.BooleanBlotch(
					waterPlan,
					param.TerrainSmoothing,
					param.SmoothingThreshold, FractionMax,
					param.MinimumLandWaterThickness,
					/*bias=*/param.Water > FractionMax / 2);

				var waterSides = PaintRegions(
					terraformer, map, param, coastTilingRandom, waterPlan,
					param.WaterSegmentType, param.MinimumLandWaterThickness, param.WaterBrushes)
						?? throw new MapGenerationException("Could not fit tiles for coasts");

				land = CellLayerUtils.Map(waterSides, s => s == Terraformer.Side.Out);
			}

			// Rock fields, kept away from the water.
			var rock = new CellLayer<bool>(map);
			var rockElevation = terraformer.ElevationNoiseMatrix(
				rockElevationRandom,
				param.RockFeatureSize,
				param.TerrainSmoothing);
			if (param.Rock > 0)
			{
				var rockPlan = terraformer.SliceElevation(
					rockElevation,
					CellLayerUtils.ToMatrix(terraformer.ImproveSymmetry(land, false, (a, b) => a && b), false),
					param.Rock,
					param.RockContourSpacing);
				rockPlan = MatrixUtils.BooleanBlotch(
					rockPlan,
					param.TerrainSmoothing,
					param.SmoothingThreshold, FractionMax,
					param.MinimumRockThickness,
					/*bias=*/false);

				var rockSides = PaintRegions(
					terraformer, map, param, rockTilingRandom, rockPlan,
					param.RockSegmentType, param.MinimumRockThickness, param.RockBrushes)
						?? throw new MapGenerationException("Could not fit tiles for rock fields");

				rock = CellLayerUtils.Map(rockSides, s => s == Terraformer.Side.In);
			}

			// Vegetation grows in the heart of the rock fields, as its transitions are rock-vegetation.
			if (param.Rock > 0 && param.Vegetation > 0)
			{
				var vegetationPlan = terraformer.SliceElevation(
					rockElevation,
					CellLayerUtils.ToMatrix(terraformer.ImproveSymmetry(rock, false, (a, b) => a && b), false),
					param.Vegetation,
					param.VegetationContourSpacing);
				vegetationPlan = MatrixUtils.BooleanBlotch(
					vegetationPlan,
					param.TerrainSmoothing,
					param.SmoothingThreshold, FractionMax,
					param.MinimumVegetationThickness,
					/*bias=*/false);

				_ = PaintRegions(
					terraformer, map, param, vegetationTilingRandom, vegetationPlan,
					param.VegetationSegmentType, param.MinimumVegetationThickness, param.VegetationBrushes)
						?? throw new MapGenerationException("Could not fit tiles for vegetation");
			}

			var playable = terraformer.ChoosePlayableRegion(
				terraformer.CheckSpace(param.PlayableTerrain, true, false, true))
					?? throw new MapGenerationException("could not find a playable region");

			var minimumPlayableSpace = (int)(param.Players * Math.PI * param.SpawnBuildSize * param.SpawnBuildSize);
			if (playable.Count(p => p) < minimumPlayableSpace)
				throw new MapGenerationException("playable space is too small");

			if (param.CreateEntities)
			{
				var zoneable = terraformer.GetZoneable(param.ZoneableTerrain, playable);
				var zoneableArea = zoneable.Count(v => v);
				var symmetryCount = Symmetry.RotateAndMirrorProjectionCount(param.Rotations, param.Mirror);
				var entityMultiplier =
					(long)zoneableArea * param.AreaEntityBonus +
					(long)param.Players * param.PlayerCountEntityBonus;
				var perSymmetryEntityMultiplier = entityMultiplier / symmetryCount;

				// Player spawns. The starting colony is built down and to the right of the spawn.
				// Small maps cannot afford the full spawn reservation.
				var spawnReservation = Math.Clamp(
					Math.Min(map.MapSize.Width, map.MapSize.Height) / 5,
					param.MinimumSpawnRadius + 2,
					Math.Max(param.SpawnReservation, param.MinimumSpawnRadius + 2));
				var symmetryPlayers = param.Players / symmetryCount;
				for (var iteration = 0; iteration < symmetryPlayers; iteration++)
				{
					var chosenCPos = terraformer.ChooseSpawnInZoneable(
						playerRandom,
						zoneable,
						param.CentralSpawnReservationFraction,
						param.MinimumSpawnRadius,
						param.SpawnRegionSize,
						spawnReservation)
							?? throw new MapGenerationException("Not enough room for player spawns");

					var spawn = new ActorPlan(map, "mpspawn")
					{
						Location = chosenCPos - new CVec(param.SpawnBuildSize / 2, param.SpawnBuildSize / 2),
					};

					terraformer.ProjectPlaceDezoneActor(spawn, zoneable, new WDist(spawnReservation * 1024));
				}

				// Unclaimed colonies to fight over.
				if (param.ColonyWeights.Count > 0)
				{
					var (colonyTypes, colonyWeights) = Terraformer.SplitDictionary(param.ColonyWeights);
					var targetColonyCount = (int)(param.Colonies * perSymmetryEntityMultiplier / EntityBonusMax);
					for (var i = 0; i < targetColonyCount; i++)
					{
						var type = colonyTypes[colonyRandom.PickWeighted(colonyWeights)];
						if (!AddOwnedActor(terraformer, map, colonyRandom, zoneable, type, param.ColonyOwner, new WDist(param.ColonyReservation * 1024)))
							break;
					}
				}

				// Plants scattered over all playable ground, each standing on its own like in the original
				// maps, keeping the player and colony sites clear.
				if (param.Plants > 0)
				{
					var plantable = terraformer.GetZoneable(param.PlayableTerrain, playable);
					var playableArea = playable.Count(v => v);

					foreach (var actorPlan in terraformer.ActorsOfType("mpspawn"))
						terraformer.DezoneActor(actorPlan, plantable, new WDist(param.SpawnBuildSize * 1536));

					foreach (var colonyType in param.ColonyWeights.Keys)
						foreach (var actorPlan in terraformer.ActorsOfType(colonyType))
							terraformer.DezoneActor(actorPlan, plantable, new WDist(param.ColonyReservation * 1024 / 2));

					var plantCount = (int)((long)playableArea * param.Plants / PlantsMax / symmetryCount);
					var plantMask = ScatterPlants(terraformer, map, plantRandom, plantable, plantCount, param.MinimumPlantSpacing);
					PaintPlants(terraformer, map, param, plantTilingRandom, plantMask);
				}
			}

			terraformer.ReorderPlayerSpawns();
			terraformer.BakeMap();

			return map;
		}

		/// <summary>
		/// Trace the borders of plan (true regions on the right-hand side), tile them with the given
		/// segment type and fill the inside of the regions with the given brushes.
		/// </summary>
		static CellLayer<Terraformer.Side> PaintRegions(
			Terraformer terraformer,
			Map map,
			Parameters param,
			MersenneTwister random,
			Matrix<bool> plan,
			string segmentType,
			int minimumThickness,
			IReadOnlyList<MultiBrush> insideBrushes)
		{
			var contours = CellLayerUtils.FromMatrixPoints(MatrixUtils.BordersToPoints(plan), map.Tiles);
			var tilingPaths = contours
				.Select(contour =>
					TilingPath.QuickCreate(
						map,
						param.SegmentedBrushes,
						contour,
						Math.Max(1, (minimumThickness - 1) / 2),
						segmentType,
						segmentType)
							.ExtendEdge(4))
				.ToArray();

			return terraformer.PaintLoopsAndFill(
				random,
				tilingPaths,
				plan[0] ? Terraformer.Side.In : Terraformer.Side.Out,
				null,
				insideBrushes,
				null,
				0);
		}

		/// <summary>
		/// Pick up to count random cells (and their symmetry projections) from zoneable, so that
		/// no two picked cells are closer than spacing. Returns the picked cells as a mask.
		/// </summary>
		// Pick a plant for each masked cell, weighted by the terrain under it. Cells where no plant fits stay empty.
		static void PaintPlants(
			Terraformer terraformer,
			Map map,
			Parameters param,
			MersenneTwister random,
			CellLayer<bool> mask)
		{
			var terrainInfo = map.Rules.TerrainInfo;
			foreach (var mpos in map.AllCells.MapCoords)
			{
				if (!mask[mpos])
					continue;

				var weights = param.PlantWeightsByTerrain[terrainInfo.GetTerrainIndex(map.Tiles[mpos])];
				if (!weights.Any(w => w > 0))
					continue;

				var brush = param.PlantBrushes[random.PickWeighted(weights)];
				if (brush.HasActors)
					brush.Paint(map, terraformer.ActorPlans, mpos.ToCPos(map) - brush.FirstCell, null, MultiBrush.Replaceability.Actor, random);
			}
		}

		static CellLayer<bool> ScatterPlants(
			Terraformer terraformer,
			Map map,
			MersenneTwister random,
			CellLayer<bool> zoneable,
			int count,
			int spacing)
		{
			var mask = new CellLayer<bool>(map);
			var candidates = map.AllCells.MapCoords.Where(mpos => zoneable[mpos]).ToList();
			var radius = new WDist(spacing * 1024);
			var placed = 0;
			while (placed < count && candidates.Count > 0)
			{
				var i = random.Next(candidates.Count);
				var mpos = candidates[i];
				candidates[i] = candidates[^1];
				candidates.RemoveAt(candidates.Count - 1);
				if (!zoneable[mpos])
					continue;

				var projections = Symmetry.RotateAndMirrorCPos(
					mpos.ToCPos(map), zoneable, terraformer.Rotations, terraformer.WMirror);
				if (!projections.All(cpos => zoneable.Contains(cpos) && zoneable[cpos]))
					continue;

				// Projections that land too close to each other would put plants side by side.
				if (projections.Length > 1 && Symmetry.ProjectionProximity(projections) < spacing)
					continue;

				foreach (var cpos in projections)
				{
					mask[cpos] = true;
					CellLayerUtils.OverCircle(
						cellLayer: zoneable,
						wCenter: CellLayerUtils.CPosToWPos(cpos, map.Grid.Type),
						wRadius: radius,
						outside: false,
						action: (m, _, _, _) => zoneable[m] = false);
				}

				placed++;
			}

			return mask;
		}

		/// <summary>Like Terraformer.AddActor, but with a specific owner.</summary>
		static bool AddOwnedActor(
			Terraformer terraformer,
			Map map,
			MersenneTwister random,
			CellLayer<bool> zoneable,
			string actorType,
			string owner,
			WDist dezoneRadius)
		{
			var actorPlan = new ActorPlan(map, actorType);
			actorPlan.Reference.RemoveAll<OwnerInit>();
			actorPlan.Reference.Add(new OwnerInit(owner));

			var requiredSpace = actorPlan.MaxSpan() * 1024 / 1448 + 2;
			var (chosenCPos, chosenValue) = terraformer.ChooseInZoneable(random, zoneable, requiredSpace);
			if (chosenValue < requiredSpace)
				return false;

			actorPlan.WPosCenterLocation = CellLayerUtils.CPosToWPos(chosenCPos, map.Grid.Type);
			terraformer.ProjectPlaceDezoneActor(actorPlan, zoneable, dezoneRadius);
			return true;
		}

		public override object Create(ActorInitializer init)
		{
			return new OpenSAMapGenerator(init, this);
		}
	}

	public class OpenSAMapGenerator : MapGeneratorBase
	{
		public OpenSAMapGenerator(ActorInitializer init, OpenSAMapGeneratorInfo info)
			: base(init, info) { }
	}
}
