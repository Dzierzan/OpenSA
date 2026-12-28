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
using OpenRA.Mods.OpenSA.Terrain;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.World
{
	[TraitLocation(SystemActors.EditorWorld)]
	[Desc("Random map generator for OpenSA tilesets: clear ground with lakes, rock fields and vegetation patches.",
		"There are no cliffs and no resources. Unclaimed colonies are placed as expansions,",
		"optionally guarded by turrets, along with unclaimed boosters.")]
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
			public readonly int Boosters = default;
			[FieldLoader.Require]
			public readonly int BoosterReservation = default;

			// Bonuses stop working when a player owns more boosters of one type than the rules cover.
			[FieldLoader.Require]
			public readonly int MaximumBoostersPerType = default;
			[FieldLoader.LoadUsing(nameof(BoosterWeightsLoader))]
			public readonly IReadOnlyDictionary<string, int> BoosterWeights = default;

			[FieldLoader.Require]
			public readonly int TurretsPerColony = default;
			[FieldLoader.Require]
			public readonly bool RandomTurrets = default;

			// Largest gap in cells between a colony and its turrets. One cell around the colony always stays free.
			[FieldLoader.Require]
			public readonly int MaximumTurretGap = default;

			// Radii in cells kept free of turrets around other turrets and around colony exits.
			[FieldLoader.Require]
			public readonly int TurretSpacing = default;
			[FieldLoader.Require]
			public readonly int ExitClearance = default;

			// Colony actor -> its own turret actor.
			[FieldLoader.LoadUsing(nameof(ColonyTurretsLoader))]
			public readonly IReadOnlyDictionary<string, string> ColonyTurrets = default;
			[FieldLoader.LoadUsing(nameof(RandomTurretWeightsLoader))]
			public readonly IReadOnlyDictionary<string, int> RandomTurretWeights = default;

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
			public readonly FillCollection LandBrushes;
			[FieldLoader.Ignore]
			public readonly FillCollection WaterBrushes;
			[FieldLoader.Ignore]
			public readonly FillCollection RockBrushes;
			[FieldLoader.Ignore]
			public readonly FillCollection VegetationBrushes;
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
				LandBrushes = new FillCollection(terrainInfo, my.NodeWithKey("LandBrushes").Value.Value);
				WaterBrushes = new FillCollection(terrainInfo, my.NodeWithKey("WaterBrushes").Value.Value);
				RockBrushes = new FillCollection(terrainInfo, my.NodeWithKey("RockBrushes").Value.Value);
				VegetationBrushes = new FillCollection(terrainInfo, my.NodeWithKey("VegetationBrushes").Value.Value);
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

			static object ColonyWeightsLoader(MiniYaml my) => LoadWeights(my, "ColonyWeights");

			static object BoosterWeightsLoader(MiniYaml my) => LoadWeights(my, "BoosterWeights");

			static object RandomTurretWeightsLoader(MiniYaml my) => LoadWeights(my, "RandomTurretWeights");

			static object ColonyTurretsLoader(MiniYaml my)
			{
				return my.NodeWithKey("ColonyTurrets").Value.ToDictionary(subMy => subMy.Value);
			}

			static Dictionary<string, int> LoadWeights(MiniYaml my, string key)
			{
				return my.NodeWithKey(key).Value.ToDictionary(subMy =>
				{
					if (Exts.TryParseInt32Invariant(subMy.Value, out var f))
						return f;
					else
						throw new YamlException($"Invalid {key} weight `{subMy.Value}`");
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
				if (Boosters < 0 || BoosterReservation < 1 || MaximumBoostersPerType < 0)
					throw new MapGenerationException("Boosters and MaximumBoostersPerType must be >= 0 and BoosterReservation must be >= 1");
				if (TurretsPerColony < 0 || MaximumTurretGap < 1 || TurretSpacing < 1 || ExitClearance < 0)
					throw new MapGenerationException("TurretsPerColony and ExitClearance must be >= 0, MaximumTurretGap and TurretSpacing must be >= 1");

				ValidateWeights(map, ColonyWeights, nameof(ColonyWeights));
				ValidateWeights(map, BoosterWeights, nameof(BoosterWeights));
				ValidateWeights(map, RandomTurretWeights, nameof(RandomTurretWeights));

				foreach (var colony in ColonyWeights.Keys)
				{
					if (!ColonyTurrets.TryGetValue(colony, out var turret))
						throw new MapGenerationException($"ColonyTurrets has no turret for `{colony}`");
					if (!map.Rules.Actors.ContainsKey(turret))
						throw new MapGenerationException($"ColonyTurrets references unknown actor `{turret}`");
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

			static void ValidateWeights(Map map, IReadOnlyDictionary<string, int> weights, string name)
			{
				foreach (var (actor, weight) in weights)
				{
					if (weight < 0)
						throw new MapGenerationException($"{name}.* must be >= 0");
					if (!map.Rules.Actors.ContainsKey(actor))
						throw new MapGenerationException($"{name} references unknown actor `{actor}`");
				}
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
			var boosterRandom = new MersenneTwister(random.Next());
			var turretRandom = new MersenneTwister(random.Next());

			terraformer.InitMap();

			// Ground everywhere. All terrain is painted as whole 2x2 templates on the tile grid.
			TileGrid.Fill(map, landRandom, param.LandBrushes, _ => true);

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

				// Unclaimed colonies to fight over. Each entry is a colony with its symmetry projections.
				var colonies = new List<ActorPlan[]>();
				if (param.ColonyWeights.Count > 0)
				{
					var (colonyTypes, colonyWeights) = Terraformer.SplitDictionary(param.ColonyWeights);
					var targetColonyCount = (int)(param.Colonies * perSymmetryEntityMultiplier / EntityBonusMax);
					for (var i = 0; i < targetColonyCount; i++)
					{
						var type = colonyTypes[colonyRandom.PickWeighted(colonyWeights)];
						var placed = AddOwnedActor(
							terraformer, map, colonyRandom, zoneable, type, param.ColonyOwner, new WDist(param.ColonyReservation * 1024));
						if (placed == null)
							break;

						colonies.Add(placed);
					}
				}

				// Unclaimed boosters, away from the colonies.
				var targetBoosterCount = (int)(param.Boosters * perSymmetryEntityMultiplier / EntityBonusMax);
				var (boosterTypes, boosterWeights) = Terraformer.SplitDictionary(param.BoosterWeights);
				for (var i = 0; i < targetBoosterCount; i++)
				{
					for (var j = 0; j < boosterTypes.Length; j++)
						if (terraformer.ActorsOfType(boosterTypes[j]).Count() + symmetryCount > param.MaximumBoostersPerType)
							boosterWeights[j] = 0;

					if (!boosterWeights.Any(w => w > 0))
						break;

					var type = boosterTypes[boosterRandom.PickWeighted(boosterWeights)];
					var placed = AddOwnedActor(
						terraformer, map, boosterRandom, zoneable, type, param.ColonyOwner, new WDist(param.BoosterReservation * 1024));
					if (placed == null)
						break;
				}

				if (param.TurretsPerColony > 0 && colonies.Count > 0)
					PlaceTurrets(terraformer, map, param, turretRandom, playable, colonies, new WDist(spawnReservation * 1024));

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

					foreach (var boosterType in param.BoosterWeights.Keys)
						foreach (var actorPlan in terraformer.ActorsOfType(boosterType))
							terraformer.DezoneActor(actorPlan, plantable, new WDist(3 * 1024));

					foreach (var turretType in param.ColonyTurrets.Values.Union(param.RandomTurretWeights.Keys))
						foreach (var actorPlan in terraformer.ActorsOfType(turretType))
							terraformer.DezoneActor(actorPlan, plantable, new WDist(2 * 1024));

					var plantCount = (int)((long)playableArea * param.Plants / PlantsMax / symmetryCount);
					var plantMask = ScatterPlants(terraformer, map, plantRandom, plantable, plantCount, param.MinimumPlantSpacing);
					PaintPlants(terraformer, map, param, plantTilingRandom, plantMask);
				}
			}

			terraformer.ReorderPlayerSpawns();
			terraformer.BakeMap();

			return map;
		}

		// Trace the borders of plan (true regions on the right-hand side), tile them with the given
		// segment type and fill the inside of the regions with the given brushes.
		static CellLayer<Terraformer.Side> PaintRegions(
			Terraformer terraformer,
			Map map,
			Parameters param,
			MersenneTwister random,
			Matrix<bool> plan,
			string segmentType,
			int minimumThickness,
			FillCollection insideBrushes)
		{
			plan = SnapPlanToTileGrid(plan);
			var contours = CellLayerUtils.FromMatrixPoints(MatrixUtils.BordersToPoints(plan), map.Tiles);
			var tilings = new MultiBrush[contours.Length];
			for (var i = 0; i < contours.Length; i++)
			{
				var tilingPath = TilingPath.QuickCreate(
					map,
					param.SegmentedBrushes,
					contours[i],
					Math.Max(1, (minimumThickness - 1) / 2),
					segmentType,
					segmentType)
						.ExtendEdge(4);
				tilingPath.Points = AlignPathStart(tilingPath.Points);

				tilings[i] = tilingPath.Tile(random);
				if (tilings[i] == null)
					return null;
			}

			foreach (var tiling in tilings)
				terraformer.PaintTiling(random, tiling, 0);

			var sides = terraformer.InsideOutside(tilings, plan[0] ? Terraformer.Side.In : Terraformer.Side.Out);
			TileGrid.Fill(map, random, insideBrushes, cpos => sides[cpos] == Terraformer.Side.In);
			return sides;
		}

		// Edge templates are 2x2 with the edge through their middle, so on the tile grid the borders
		// between terrain types run along odd cell lines. Reduce the plan to 2x2 blocks bounded by
		// those lines (blocks start at odd cells), keeping a block only if all its cells are planned.
		static Matrix<bool> SnapPlanToTileGrid(Matrix<bool> plan)
		{
			var size = plan.Size;
			var blocks = new Matrix<bool>(size.X / 2 + 1, size.Y / 2 + 1);
			for (var by = 0; by < blocks.Size.Y; by++)
			{
				for (var bx = 0; bx < blocks.Size.X; bx++)
				{
					var keep = true;
					for (var y = 2 * by - 1; y <= 2 * by; y++)
						for (var x = 2 * bx - 1; x <= 2 * bx; x++)
							if (plan.ContainsXY(x, y) && !plan[x, y])
								keep = false;

					blocks[bx, by] = keep;
				}
			}

			// Blocks touching only at a corner would need two edge templates on the same tile.
			bool changed;
			do
			{
				changed = false;
				for (var by = 0; by < blocks.Size.Y - 1; by++)
				{
					for (var bx = 0; bx < blocks.Size.X - 1; bx++)
					{
						var topLeft = blocks[bx, by];
						if (topLeft == blocks[bx + 1, by] || topLeft != blocks[bx + 1, by + 1] || topLeft == blocks[bx, by + 1])
							continue;

						if (topLeft)
							blocks[bx, by] = blocks[bx + 1, by + 1] = false;
						else
							blocks[bx + 1, by] = blocks[bx, by + 1] = false;

						changed = true;
					}
				}
			}
			while (changed);

			var snapped = new Matrix<bool>(size);
			for (var y = 0; y < size.Y; y++)
				for (var x = 0; x < size.X; x++)
					snapped[x, y] = blocks[(x + 1) / 2, (y + 1) / 2];

			return snapped;
		}

		// The tiler places every template relative to the previous one, so the whole tiling lands on
		// the tile grid when the first template does. A path heading left or right must start at
		// (even, odd), one heading up or down at (odd, even).
		static CPos[] AlignPathStart(CPos[] points)
		{
			if (points == null || points.Length < 2)
				return points;

			static bool IsValidStart(CPos point, CVec direction) =>
				direction.Y == 0
					? TileGrid.IsEven(point.X) && !TileGrid.IsEven(point.Y)
					: direction.X == 0 && !TileGrid.IsEven(point.X) && TileGrid.IsEven(point.Y);

			if (points[0] != points[^1])
			{
				var direction = points[1] - points[0];
				if (IsValidStart(points[0], direction) || !IsValidStart(points[0] - direction, direction))
					return points;

				return [points[0] - direction, .. points];
			}

			// Loops: start at the first valid point, preferably on a straight.
			var count = points.Length - 1;
			var start = -1;
			for (var i = 0; i < count; i++)
			{
				var direction = points[i + 1] - points[i];
				if (!IsValidStart(points[i], direction))
					continue;

				if (start < 0)
					start = i;

				if (points[i] - points[(i + count - 1) % count] == direction)
				{
					start = i;
					break;
				}
			}

			if (start <= 0)
				return points;

			var rotated = new CPos[points.Length];
			for (var i = 0; i < count; i++)
				rotated[i] = points[(start + i) % count];

			rotated[^1] = rotated[0];
			return rotated;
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

		// Turrets stand in a ring around the unclaimed colonies, clear of every colony exit.
		static void PlaceTurrets(
			Terraformer terraformer,
			Map map,
			Parameters param,
			MersenneTwister random,
			CellLayer<bool> playable,
			List<ActorPlan[]> colonies,
			WDist spawnReservation)
		{
			var zoneable = terraformer.GetZoneable(param.ZoneableTerrain, playable);
			foreach (var spawn in terraformer.ActorsOfType("mpspawn"))
				terraformer.DezoneActor(spawn, zoneable, spawnReservation);

			foreach (var boosterType in param.BoosterWeights.Keys)
				foreach (var booster in terraformer.ActorsOfType(boosterType))
					terraformer.DezoneActor(booster, zoneable, new WDist(3 * 1024));

			var allColonies = colonies.SelectMany(c => c).ToArray();
			foreach (var colony in allColonies)
			{
				// The colony and a free lane around it.
				foreach (var cpos in ColonySurroundings(colony, 1))
					if (zoneable.Contains(cpos))
						zoneable[cpos] = false;

				foreach (var exit in colony.Info.TraitInfos<ExitInfo>())
				{
					CellLayerUtils.OverCircle(
						cellLayer: zoneable,
						wCenter: CellLayerUtils.CPosToWPos(colony.Location + exit.ExitCell, map.Grid.Type),
						wRadius: new WDist(param.ExitClearance * 1024),
						outside: false,
						action: (mpos, _, _, _) => zoneable[mpos] = false);
				}
			}

			var (randomTypes, randomWeights) = Terraformer.SplitDictionary(param.RandomTurretWeights);
			var useRandomTypes = param.RandomTurrets && randomWeights.Any(w => w > 0);
			for (var i = 0; i < param.TurretsPerColony; i++)
			{
				foreach (var projections in colonies)
				{
					var type = useRandomTypes
						? randomTypes[random.PickWeighted(randomWeights)]
						: param.ColonyTurrets[projections[0].Reference.Type];

					// Exits always face the same way, so a symmetric spot can be free at one colony and
					// blocked at another. Then every colony gets a spot of its own.
					var spots = TurretSpots(map, param, zoneable, type, projections[0], allColonies)
						.Select(plan => Symmetry.RotateAndMirrorActorPlan(plan, terraformer.Rotations, terraformer.WMirror).ToArray())
						.Where(plans => IsSymmetricSpot(param, zoneable, plans, projections, allColonies))
						.ToList();
					if (spots.Count > 0)
					{
						foreach (var plan in spots[random.Next(spots.Count)])
							AddTurret(terraformer, param, zoneable, plan);

						continue;
					}

					foreach (var colony in projections)
					{
						var ownSpots = TurretSpots(map, param, zoneable, type, colony, allColonies).ToList();
						if (ownSpots.Count > 0)
							AddTurret(terraformer, param, zoneable, ownSpots[random.Next(ownSpots.Count)]);
					}
				}
			}
		}

		static void AddTurret(Terraformer terraformer, Parameters param, CellLayer<bool> zoneable, ActorPlan plan)
		{
			terraformer.ActorPlans.Add(plan);
			terraformer.DezoneActor(plan, zoneable, new WDist(param.TurretSpacing * 1024));
		}

		static bool IsSymmetricSpot(
			Parameters param, CellLayer<bool> zoneable, ActorPlan[] turrets, ActorPlan[] colonies, ActorPlan[] allColonies)
		{
			for (var i = 0; i < turrets.Length; i++)
				if (!IsTurretSpot(param, zoneable, turrets[i], colonies[i], allColonies))
					return false;

			return turrets.Length == 1 || Symmetry.ProjectionProximity(turrets.Select(t => t.Location).ToArray()) > param.TurretSpacing;
		}

		// A spot must be free, within reach of its colony and not as close to any other colony.
		static bool IsTurretSpot(
			Parameters param, CellLayer<bool> zoneable, ActorPlan turret, ActorPlan colony, ActorPlan[] allColonies)
		{
			var footprint = turret.Footprint().Keys.ToArray();
			if (!footprint.All(cpos => zoneable.Contains(cpos) && zoneable[cpos]))
				return false;

			var gap = GapToColony(footprint, colony);
			return gap <= param.MaximumTurretGap && allColonies.All(other => other == colony || GapToColony(footprint, other) > gap);
		}

		static IEnumerable<ActorPlan> TurretSpots(
			Map map, Parameters param, CellLayer<bool> zoneable, string type, ActorPlan colony, ActorPlan[] allColonies)
		{
			foreach (var cpos in ColonySurroundings(colony, param.MaximumTurretGap + 1))
			{
				var plan = OwnedActorPlan(map, type, param.ColonyOwner);
				plan.Location = cpos;
				if (IsTurretSpot(param, zoneable, plan, colony, allColonies))
					yield return plan;
			}
		}

		// Number of free cells between the footprint and the colony's area.
		static int GapToColony(CPos[] footprint, ActorPlan colony)
		{
			var area = ColonySurroundings(colony, 0);
			return footprint.Min(cpos => Math.Max(
				Math.Max(area.TopLeft.X - cpos.X, cpos.X - area.BottomRight.X),
				Math.Max(area.TopLeft.Y - cpos.Y, cpos.Y - area.BottomRight.Y))) - 1;
		}

		// All cells within margin of the colony's area, including the area itself.
		static CellRegion ColonySurroundings(ActorPlan colony, int margin)
		{
			var topLeft = colony.Location;
			var bottomRight = topLeft + colony.Info.TraitInfo<BuildingInfo>().Dimensions - new CVec(1, 1);
			return new CellRegion(colony.Map.Grid.Type, topLeft - new CVec(margin, margin), bottomRight + new CVec(margin, margin));
		}

		static ActorPlan OwnedActorPlan(Map map, string actorType, string owner)
		{
			var actorPlan = new ActorPlan(map, actorType);
			actorPlan.Reference.RemoveAll<OwnerInit>();
			actorPlan.Reference.Add(new OwnerInit(owner));
			return actorPlan;
		}

		// Like Terraformer.AddActor, but with a specific owner. Returns the placed projections or null without enough space.
		static ActorPlan[] AddOwnedActor(
			Terraformer terraformer,
			Map map,
			MersenneTwister random,
			CellLayer<bool> zoneable,
			string actorType,
			string owner,
			WDist dezoneRadius)
		{
			var actorPlan = OwnedActorPlan(map, actorType, owner);
			var requiredSpace = actorPlan.MaxSpan() * 1024 / 1448 + 2;
			var (chosenCPos, chosenValue) = terraformer.ChooseInZoneable(random, zoneable, requiredSpace);
			if (chosenValue < requiredSpace)
				return null;

			actorPlan.WPosCenterLocation = CellLayerUtils.CPosToWPos(chosenCPos, map.Grid.Type);
			var firstPlaced = terraformer.ActorPlans.Count;
			terraformer.ProjectPlaceDezoneActor(actorPlan, zoneable, dezoneRadius);
			return terraformer.ActorPlans.Skip(firstPlaced).ToArray();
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
