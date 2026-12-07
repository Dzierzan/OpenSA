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
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.OpenSA.Traits.Colony;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	// Shows the booster bonuses and the share of colonies, boosters and units the local player controls.
	public class ControlStatsLogic : ChromeLogic
	{
		[FluentReference("percent")]
		const string ProductionBonus = "label-control-stats-production-bonus";

		[FluentReference("percent")]
		const string FirepowerBonus = "label-control-stats-firepower-bonus";

		const int UpdateInterval = 5;

		readonly World world;
		readonly AccessibilitySettings settings;
		readonly HashSet<string> colonyTypes = [];
		readonly HashSet<string> boosterTypes = [];
		readonly HashSet<string> ignoredOwners;
		readonly string productionBooster;
		readonly string firepowerBooster;
		readonly int bonusPerBooster = 10;
		readonly int maxBoosters = 10;
		readonly int lineHeight = 20;
		readonly Widget[] lines;

		int productionBonus;
		int firepowerBonus;
		int colonies;
		int boosters;
		int units;
		bool hasBoosters;
		int lastUpdate = -UpdateInterval;

		[ObjectCreator.UseCtor]
		public ControlStatsLogic(Widget widget, World world, ModData modData, Dictionary<string, MiniYaml> logicArgs)
		{
			this.world = world;
			settings = modData.GetSettings<AccessibilitySettings>();

			ignoredOwners = logicArgs.TryGetValue("IgnoredOwners", out var yaml)
				? FieldLoader.GetValue<string[]>("IgnoredOwners", yaml.Value).ToHashSet()
				: [];

			productionBooster = logicArgs.TryGetValue("ProductionBooster", out yaml) ? yaml.Value : null;
			firepowerBooster = logicArgs.TryGetValue("FirepowerBooster", out yaml) ? yaml.Value : null;

			if (logicArgs.TryGetValue("BonusPerBooster", out yaml))
				bonusPerBooster = FieldLoader.GetValue<int>("BonusPerBooster", yaml.Value);

			if (logicArgs.TryGetValue("MaxBoosters", out yaml))
				maxBoosters = FieldLoader.GetValue<int>("MaxBoosters", yaml.Value);

			if (logicArgs.TryGetValue("LineHeight", out yaml))
				lineHeight = FieldLoader.GetValue<int>("LineHeight", yaml.Value);

			// Colonies are the producing colony buildings, boosters are listed explicitly.
			// Defeated variants count towards the type they turn back into.
			var boosterNames = new[] { productionBooster, firepowerBooster }.Where(n => n != null).ToHashSet();
			var actors = world.Map.Rules.Actors;
			foreach (var (name, info) in actors)
			{
				var spawns = info.TraitInfoOrDefault<DefeatedColonyInfo>()?.SpawnsActor;
				var source = spawns != null && actors.TryGetValue(spawns.ToLowerInvariant(), out var spawnsInfo) ? spawnsInfo : info;
				if (!source.HasTraitInfo<ColonyInfo>())
					continue;

				if (boosterNames.Contains(source.Name))
					boosterTypes.Add(name);
				else if (source.HasTraitInfo<ProductionInfo>())
					colonyTypes.Add(name);
			}

			var productionRow = widget.Get<LabelWidget>("PRODUCTION_BONUS");
			var productionText = new CachedTransform<int, string>(p => FluentProvider.GetMessage(ProductionBonus, "percent", p));
			productionRow.GetText = () => productionText.Update(productionBonus);
			productionRow.IsVisible = () => productionBonus > 0;

			var firepowerRow = widget.Get<LabelWidget>("FIREPOWER_BONUS");
			var firepowerText = new CachedTransform<int, string>(p => FluentProvider.GetMessage(FirepowerBonus, "percent", p));
			firepowerRow.GetText = () => firepowerText.Update(firepowerBonus);
			firepowerRow.IsVisible = () => firepowerBonus > 0;

			var boostersRow = widget.Get("BOOSTERS_ROW");
			boostersRow.IsVisible = () => hasBoosters;

			BindPercent(widget.Get("COLONIES_ROW"), () => colonies);
			BindPercent(boostersRow, () => boosters);
			BindPercent(widget.Get("UNITS_ROW"), () => units);

			lines = [productionRow, firepowerRow, widget.Get("HEADER"), widget.Get("COLONIES_ROW"), boostersRow, widget.Get("UNITS_ROW")];

			widget.IsVisible = () =>
			{
				var player = world.LocalPlayer;
				if (!settings.ShowControlStats || player == null || player.NonCombatant)
					return false;

				Update();
				return true;
			};
		}

		static void BindPercent(Widget row, Func<int> getPercent)
		{
			var label = row.Get<LabelWidget>("PERCENT");
			var cache = new CachedTransform<int, string>(p => p.ToString(NumberFormatInfo.CurrentInfo) + "%");
			label.GetText = () => cache.Update(getPercent());
		}

		void Update()
		{
			if (world.WorldTick - lastUpdate < UpdateInterval)
				return;

			lastUpdate = world.WorldTick;
			var player = world.LocalPlayer;

			var allColonies = 0;
			var ownColonies = 0;
			var allBoosters = 0;
			var ownBoosters = 0;
			var ownProductionBoosters = 0;
			var ownFirepowerBoosters = 0;

			var buildings = world.ActorsHavingTrait<Traits.Colony.Colony>().Concat(world.ActorsHavingTrait<DefeatedColony>());
			foreach (var a in buildings)
			{
				if (a.IsDead || !a.IsInWorld)
					continue;

				var own = a.Owner == player;
				if (colonyTypes.Contains(a.Info.Name))
				{
					allColonies++;
					if (own)
						ownColonies++;
				}
				else if (boosterTypes.Contains(a.Info.Name))
				{
					allBoosters++;
					if (!own)
						continue;

					ownBoosters++;
					if (a.Info.Name == productionBooster)
						ownProductionBoosters++;
					else if (a.Info.Name == firepowerBooster)
						ownFirepowerBoosters++;
				}
			}

			var allUnits = 0;
			var ownUnits = 0;
			foreach (var tp in world.ActorsWithTrait<IMove>())
			{
				var a = tp.Actor;
				if (a.IsDead || !a.IsInWorld || a.Owner.NonCombatant || ignoredOwners.Contains(a.Owner.InternalName) || !a.Info.HasTraitInfo<SelectableInfo>())
					continue;

				allUnits++;
				if (a.Owner == player)
					ownUnits++;
			}

			productionBonus = Math.Min(ownProductionBoosters, maxBoosters) * bonusPerBooster;
			firepowerBonus = Math.Min(ownFirepowerBoosters, maxBoosters) * bonusPerBooster;
			colonies = Percent(ownColonies, allColonies);
			boosters = Percent(ownBoosters, allBoosters);
			units = Percent(ownUnits, allUnits);
			hasBoosters = allBoosters > 0;

			// Stack the visible lines without gaps.
			var y = 0;
			foreach (var line in lines)
			{
				if (!line.IsVisible())
					continue;

				line.Bounds.Y = y;
				y += lineHeight;
			}
		}

		static int Percent(int own, int total)
		{
			return total == 0 ? 0 : (int)Math.Round(100.0 * own / total);
		}
	}
}
