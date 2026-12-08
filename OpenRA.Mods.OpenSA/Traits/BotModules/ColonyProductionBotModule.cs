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

using System.Collections.Frozen;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Put this on the Player actor. Keeps every colony producing units on its own.")]
	public class ColonyProductionBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Production queues the AI uses for producing units.")]
		public readonly ImmutableArray<string> UnitQueues = [];

		[Desc("What units the AI should build.", "What relative share of the total army must be this type of unit.")]
		public readonly FrozenDictionary<string, int> UnitsToBuild = FrozenDictionary<string, int>.Empty;

		[Desc("Delay (in ticks) between checks for idle production queues.")]
		public readonly int ProductionInterval = 25;

		public override object Create(ActorInitializer init) { return new ColonyProductionBotModule(init.Self, this); }
	}

	public class ColonyProductionBotModule : ConditionalTrait<ColonyProductionBotModuleInfo>, IBotTick, INotifyActorDisposing
	{
		// Keep the next unit queued behind the one in progress, so production never stops between units.
		const int QueuedUnits = 2;

		readonly OpenRA.World world;
		readonly OpenRA.Player player;
		readonly HashSet<string> unitQueues;
		readonly ActorIndex.OwnerAndNames ownUnits;
		readonly Dictionary<string, int> unitCounts = [];

		HealColonyBotModule[] healModules = [];
		int ticks;

		public ColonyProductionBotModule(Actor self, ColonyProductionBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			unitQueues = info.UnitQueues.ToHashSet();
			ownUnits = new ActorIndex.OwnerAndNames(world, info.UnitsToBuild.Keys, player);
		}

		protected override void Created(Actor self)
		{
			healModules = self.TraitsImplementing<HealColonyBotModule>().ToArray();
			base.Created(self);
		}

		protected override void TraitEnabled(Actor self)
		{
			// Spread out the work of multiple bots.
			ticks = world.LocalRandom.Next(0, Info.ProductionInterval);
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--ticks > 0)
				return;

			ticks = Info.ProductionInterval;
			if (Info.UnitsToBuild.Count == 0)
				return;

			var countsReady = false;
			foreach (var tp in world.ActorsWithTrait<ProductionQueue>())
			{
				var queue = tp.Trait;
				if (tp.Actor.Owner != player || !queue.Enabled || !unitQueues.Contains(queue.Info.Type))
					continue;

				var missing = QueuedUnits - queue.AllQueued().Count();
				if (missing <= 0)
					continue;

				// Leave colonies that are healing alone, otherwise the heal module cancels the order right away.
				if (healModules.Any(m => !m.IsTraitDisabled && m.NeedsHealing(tp.Actor)))
					continue;

				if (!countsReady)
				{
					CountUnits();
					countsReady = true;
				}

				for (var i = 0; i < missing; i++)
				{
					var unit = ChooseUnitToBuild(queue);
					if (unit == null)
						break;

					// Count the ordered unit right away so the next pick takes the new mix into account.
					unitCounts[unit] = unitCounts.GetValueOrDefault(unit) + 1;
					bot.QueueOrder(Order.StartProduction(queue.Actor, unit, 1));
				}
			}
		}

		void CountUnits()
		{
			unitCounts.Clear();
			foreach (var a in ownUnits.Actors)
				if (!a.IsDead)
					unitCounts[a.Info.Name] = unitCounts.GetValueOrDefault(a.Info.Name) + 1;

			// Units already queued count too, otherwise every colony would queue the same type.
			foreach (var tp in world.ActorsWithTrait<ProductionQueue>())
			{
				if (tp.Actor.Owner != player || !unitQueues.Contains(tp.Trait.Info.Type))
					continue;

				foreach (var item in tp.Trait.AllQueued())
					if (Info.UnitsToBuild.ContainsKey(item.Item))
						unitCounts[item.Item] = unitCounts.GetValueOrDefault(item.Item) + 1;
			}
		}

		string ChooseUnitToBuild(ProductionQueue queue)
		{
			var total = unitCounts.Values.Sum();
			string desiredUnit = null;
			var desiredError = int.MaxValue;

			foreach (var unit in queue.BuildableItems().Shuffle(world.LocalRandom))
			{
				if (!Info.UnitsToBuild.TryGetValue(unit.Name, out var share))
					continue;

				var error = total > 0 ? unitCounts.GetValueOrDefault(unit.Name) * 100 / total - share : -1;
				if (error < 0)
					return unit.Name;

				if (error < desiredError)
				{
					desiredError = error;
					desiredUnit = unit.Name;
				}
			}

			return desiredUnit;
		}

		void INotifyActorDisposing.Disposing(Actor self)
		{
			ownUnits.Dispose();
		}
	}
}
