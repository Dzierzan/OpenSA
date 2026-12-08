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
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.OpenSA.Traits.Colony;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Put this on the Player actor. Every colony gathers the units it produces into its own squads,",
		"which go after enemy colony buildings one by one.")]
	public class ColonyAssaultBotModuleInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Actor types that never join a squad.")]
		public readonly HashSet<string> ExcludeFromSquadsTypes = [];

		[Desc("A colony sends out its units once they are at least this many, even if they are not strong enough yet.")]
		public readonly int SquadSize = 8;

		[Desc("Random number of up to this many units is added to the squad size.")]
		public readonly int SquadSizeRandomBonus = 5;

		[Desc("A colony sends out its units once their combined strength reaches this value.",
			"Unit strength is set with BotSquadStrength on the unit. Set to 0 to only use SquadSize.")]
		public readonly int SquadStrength = 70;

		[Desc("Random strength of up to this much is added to SquadStrength.")]
		public readonly int SquadStrengthRandomBonus = 30;

		[Desc("Strong units never leave in squads smaller than this.")]
		public readonly int MinSquadSize = 4;

		[Desc("Colonies within this many cells of each other (chained) may gather their units and attack together.")]
		public readonly int CombineRadius = 24;

		[Desc("Chance in percent that close colonies attack together. Rolled again after each attack.")]
		public readonly int CombineChance = 45;

		[Desc("Maximum number of colonies that attack together.")]
		public readonly int MaxCombinedColonies = 4;

		[Desc("Units not produced by a colony (e.g. placed on the map) join the closest own colony within this many cells.",
			"Otherwise they form squads with other homeless units.")]
		public readonly int MaxHomeDistance = 20;

		[Desc("Delay (in ticks) between looking for new units.")]
		public readonly int AssignRolesInterval = 25;

		[Desc("Delay (in ticks) between giving orders to squads.")]
		public readonly int SquadUpdateInterval = 25;

		[Desc("Delay (in ticks) before a squad moves on after its target was captured or destroyed. 25 ticks are one second at normal speed.")]
		public readonly int RetargetDelay = 250;

		[Desc("Radius in cells around a defeated target in which a squad waits for its unclaimed colony to be captured before RetargetDelay starts.")]
		public readonly int CaptureWaitRadius = 12;

		[Desc("Maximum time (in ticks) a squad waits for an unclaimed colony to be captured.")]
		public readonly int MaxCaptureWait = 750;

		[Desc("Chance in percent that a unit on its way to or attacking a colony turns on an enemy that hurts it.")]
		public readonly int FightBackChance = 10;

		[Desc("Minimum delay (in ticks) between two fight back rolls of the same unit.")]
		public readonly int FightBackRollInterval = 50;

		[ConsumedConditionReference]
		[Desc("While this condition is true squads attack-move to their targets and always fight back.")]
		public readonly BooleanExpression AggressiveCondition = null;

		[Desc("In aggressive mode, units closer than this many cells to their target attack it directly instead of attack-moving.")]
		public readonly int DirectAttackRange = 8;

		public override object Create(ActorInitializer init) { return new ColonyAssaultBotModule(init.Self, this); }
	}

	public class ColonyAssaultBotModule : ConditionalTrait<ColonyAssaultBotModuleInfo>, IBotTick, IBotRespondToAttack, INotifyOtherProduction
	{
		sealed class Home
		{
			public readonly List<Actor> UnitsAtHome = [];
			public int SquadSize;
			public int SquadStrength;
			public bool Combine;
		}

		sealed class AssaultSquad
		{
			public readonly HashSet<Actor> Units = [];
			public Actor Target;
			public bool HadTarget;
			public WPos LastTargetPosition;
			public int RetargetTicks;
			public int CaptureWaitTicks;
		}

		readonly OpenRA.World world;
		readonly OpenRA.Player player;
		readonly MersenneTwister random;

		readonly HashSet<Actor> activeUnits = [];
		readonly Dictionary<Actor, Home> homes = [];
		readonly Home homeless = new();
		readonly Dictionary<Actor, Actor> producedBy = [];
		readonly List<Actor> ownColonies = [];
		readonly List<Actor> lostHomes = [];
		readonly Dictionary<ActorInfo, int> unitStrength = [];
		readonly List<Actor> homeActors = [];
		readonly List<Actor> groupActors = [];
		readonly HashSet<Actor> grouped = [];
		readonly List<Home> group = [];
		readonly List<AssaultSquad> squads = [];
		readonly Dictionary<Actor, int> nextFightBackRoll = [];
		readonly Dictionary<Actor, Actor> fightingBack = [];

		bool aggressive;
		int assignRolesTicks;
		int squadUpdateTicks;

		public ColonyAssaultBotModule(Actor self, ColonyAssaultBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
			random = world.LocalRandom;
		}

		public override IEnumerable<VariableObserver> GetVariableObservers()
		{
			foreach (var observer in base.GetVariableObservers())
				yield return observer;

			if (Info.AggressiveCondition != null)
				yield return new VariableObserver(AggressiveConditionChanged, Info.AggressiveCondition.Variables);
		}

		void AggressiveConditionChanged(Actor self, IReadOnlyDictionary<string, int> conditions)
		{
			aggressive = Info.AggressiveCondition.Evaluate(conditions);
		}

		protected override void TraitEnabled(Actor self)
		{
			// Spread out the work of multiple bots.
			assignRolesTicks = random.Next(0, Info.AssignRolesInterval);
			squadUpdateTicks = random.Next(0, Info.SquadUpdateInterval);
			RollSquadSize(homeless);
		}

		void RollSquadSize(Home home)
		{
			home.SquadSize = Info.SquadSize + random.Next(Info.SquadSizeRandomBonus + 1);
			home.SquadStrength = Info.SquadStrength + random.Next(Info.SquadStrengthRandomBonus + 1);
			home.Combine = random.Next(100) < Info.CombineChance;
		}

		int StrengthOf(Actor a)
		{
			if (!unitStrength.TryGetValue(a.Info, out var strength))
			{
				strength = a.Info.TraitInfoOrDefault<BotSquadStrengthInfo>()?.Strength ?? 0;
				unitStrength.Add(a.Info, strength);
			}

			return strength;
		}

		void INotifyOtherProduction.UnitProducedByOther(Actor self, Actor producer, Actor produced, string productionType, TypeDictionary init)
		{
			if (!IsTraitDisabled && produced.Owner == player && producer.Owner == player)
				producedBy[produced] = producer;
		}

		bool CannotBeOrdered(Actor a)
		{
			return a == null || a.IsDead || !a.IsInWorld || a.Owner != player;
		}

		bool IsEnemy(Actor a)
		{
			return a != null && !a.IsDead && a.IsInWorld && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy;
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--assignRolesTicks <= 0)
			{
				assignRolesTicks = Info.AssignRolesInterval;
				FindNewUnits();
				CreateSquads();
			}

			if (--squadUpdateTicks <= 0)
			{
				squadUpdateTicks = Info.SquadUpdateInterval;
				foreach (var squad in squads)
					UpdateSquad(bot, squad);

				squads.RemoveAll(s => s.Units.Count == 0);
				CleanFightBackState();
			}
		}

		void FindNewUnits()
		{
			activeUnits.RemoveWhere(CannotBeOrdered);
			homeless.UnitsAtHome.RemoveAll(CannotBeOrdered);

			lostHomes.Clear();
			foreach (var (colony, home) in homes)
			{
				home.UnitsAtHome.RemoveAll(CannotBeOrdered);
				if (CannotBeOrdered(colony))
					lostHomes.Add(colony);
			}

			// Units of a lost colony move in with the closest colony that is left.
			var coloniesKnown = false;
			foreach (var colony in lostHomes)
			{
				var units = homes[colony].UnitsAtHome;
				homes.Remove(colony);
				if (units.Count == 0)
					continue;

				if (!coloniesKnown)
				{
					FindOwnColonies();
					coloniesKnown = true;
				}

				var newHome = ownColonies.Count > 0 ? GetHome(ownColonies.ClosestToIgnoringPath(colony.CenterPosition)) : homeless;
				newHome.UnitsAtHome.AddRange(units);
			}

			var maxHomeDistanceSquared = WDist.FromCells(Info.MaxHomeDistance).LengthSquared;
			foreach (var a in world.ActorsHavingTrait<Mobile>())
			{
				if (a.Owner != player || activeUnits.Contains(a)
					|| Info.ExcludeFromSquadsTypes.Contains(a.Info.Name) || !a.Info.HasTraitInfo<AttackBaseInfo>())
					continue;

				activeUnits.Add(a);

				if (producedBy.Remove(a, out var producer) && !CannotBeOrdered(producer))
				{
					GetHome(producer).UnitsAtHome.Add(a);
					continue;
				}

				if (!coloniesKnown)
				{
					FindOwnColonies();
					coloniesKnown = true;
				}

				var closest = ownColonies.ClosestToIgnoringPath(a.CenterPosition);
				if (closest != null && (closest.CenterPosition - a.CenterPosition).HorizontalLengthSquared <= maxHomeDistanceSquared)
					GetHome(closest).UnitsAtHome.Add(a);
				else
					homeless.UnitsAtHome.Add(a);
			}

			// Drop production notes of units that will never join a squad.
			if (producedBy.Count > 0)
				foreach (var a in producedBy.Keys.ToList())
					if (CannotBeOrdered(a) || activeUnits.Contains(a)
						|| Info.ExcludeFromSquadsTypes.Contains(a.Info.Name) || !a.Info.HasTraitInfo<AttackBaseInfo>())
						producedBy.Remove(a);
		}

		void FindOwnColonies()
		{
			ownColonies.Clear();
			ownColonies.AddRange(world.ActorsHavingTrait<Colony.Colony>().Where(a => a.Owner == player && !a.IsDead && a.IsInWorld));
		}

		Home GetHome(Actor colony)
		{
			if (!homes.TryGetValue(colony, out var home))
			{
				home = new Home();
				RollSquadSize(home);
				homes.Add(colony, home);
			}

			return home;
		}

		void CreateSquads()
		{
			// Colonies close to each other form a group. The group's first colony decides whether they attack together this time.
			homeActors.Clear();
			homeActors.AddRange(homes.Keys);
			homeActors.Sort((a, b) => a.ActorID.CompareTo(b.ActorID));
			grouped.Clear();

			var combineRadiusSquared = WDist.FromCells(Info.CombineRadius).LengthSquared;
			foreach (var first in homeActors)
			{
				if (!grouped.Add(first))
					continue;

				group.Clear();
				group.Add(homes[first]);

				if (homes[first].Combine)
				{
					// Chain colonies: a colony joins when it is close to any colony of the group.
					groupActors.Clear();
					groupActors.Add(first);
					for (var i = 0; i < groupActors.Count && groupActors.Count < Info.MaxCombinedColonies; i++)
					{
						foreach (var other in homeActors)
						{
							if (groupActors.Count >= Info.MaxCombinedColonies)
								break;

							if (grouped.Contains(other)
								|| (other.CenterPosition - groupActors[i].CenterPosition).HorizontalLengthSquared > combineRadiusSquared)
								continue;

							grouped.Add(other);
							groupActors.Add(other);
							group.Add(homes[other]);
						}
					}
				}

				CreateSquad(group);
			}

			group.Clear();
			group.Add(homeless);
			CreateSquad(group);
		}

		void CreateSquad(List<Home> group)
		{
			var count = 0;
			var squadSize = 0;
			var strength = 0;
			var squadStrength = 0;
			foreach (var home in group)
			{
				count += home.UnitsAtHome.Count;
				squadSize += home.SquadSize;
				squadStrength += home.SquadStrength;
				foreach (var a in home.UnitsAtHome)
					strength += StrengthOf(a);
			}

			var ready = count >= squadSize
				|| (Info.SquadStrength > 0 && count >= Info.MinSquadSize && strength >= squadStrength);

			if (!ready)
				return;

			var squad = new AssaultSquad();
			foreach (var home in group)
			{
				squad.Units.UnionWith(home.UnitsAtHome);
				home.UnitsAtHome.Clear();
				RollSquadSize(home);
			}

			if (group.Count > 1)
				AIUtils.BotDebug($"{player.PlayerName}: {group.Count} colonies send out a combined squad of {squad.Units.Count} units.");

			squads.Add(squad);
		}

		void UpdateSquad(IBot bot, AssaultSquad squad)
		{
			squad.Units.RemoveWhere(CannotBeOrdered);
			if (squad.Units.Count == 0)
				return;

			if (!IsEnemy(squad.Target))
			{
				if (squad.HadTarget)
				{
					// The target was destroyed or captured: hang around, pick up colony bits, then move on.
					squad.HadTarget = false;
					squad.Target = null;
					squad.RetargetTicks = Info.RetargetDelay;
					squad.CaptureWaitTicks = Info.MaxCaptureWait;
				}

				if (squad.CaptureWaitTicks > 0 && UnclaimedColonyNear(squad.LastTargetPosition))
				{
					squad.CaptureWaitTicks -= Info.SquadUpdateInterval;
					return;
				}

				if (squad.RetargetTicks > 0)
				{
					squad.RetargetTicks -= Info.SquadUpdateInterval;
					return;
				}

				squad.Target = FindTarget(squad);
				if (squad.Target == null)
					return;

				squad.HadTarget = true;
				AIUtils.BotDebug($"{player.PlayerName}: Squad of {squad.Units.Count} units goes after {squad.Target}.");
			}

			squad.LastTargetPosition = squad.Target.CenterPosition;
			OrderSquad(bot, squad);
		}

		bool UnclaimedColonyNear(WPos position)
		{
			return world.FindActorsInCircle(position, WDist.FromCells(Info.CaptureWaitRadius))
				.Any(a => !a.IsDead && a.Info.HasTraitInfo<DefeatedColonyInfo>());
		}

		Actor FindTarget(AssaultSquad squad)
		{
			var leader = squad.Units.First();
			var center = squad.Units.Select(a => a.CenterPosition).Average();

			var colonies = world.ActorsHavingTrait<Colony.Colony>().Where(IsEnemy).ToList();
			var target = ClosestReachable(colonies, leader, center);
			if (target != null)
				return target;

			// No colonies left to take: hunt down whatever enemy units remain.
			var enemyUnits = world.ActorsHavingTrait<Mobile>()
				.Where(a => IsEnemy(a) && !a.Owner.NonCombatant && a.Info.HasTraitInfo<ITargetableInfo>())
				.ToList();

			return ClosestReachable(enemyUnits, leader, center);
		}

		static Actor ClosestReachable(List<Actor> targets, Actor leader, WPos center)
		{
			if (targets.Count == 0)
				return null;

			return targets.WithPathFrom(leader)
				.MinByOrDefault(a => (a.CenterPosition - center).LengthSquared);
		}

		void OrderSquad(IBot bot, AssaultSquad squad)
		{
			var target = Target.FromActor(squad.Target);
			var directAttackRange = WDist.FromCells(Info.DirectAttackRange);
			var attackers = new List<Actor>();
			var attackMovers = new List<Actor>();

			foreach (var unit in squad.Units)
			{
				// Units fighting back or picking up colony bits are left alone until they are done.
				if (!unit.IsIdle)
					continue;

				if (aggressive && (unit.CenterPosition - squad.Target.CenterPosition).HorizontalLengthSquared > directAttackRange.LengthSquared)
					attackMovers.Add(unit);
				else
					attackers.Add(unit);
			}

			if (attackers.Count > 0)
				bot.QueueOrder(new Order("Attack", null, target, false, groupedActors: attackers.ToArray()));

			if (attackMovers.Count > 0)
				bot.QueueOrder(new Order("AttackMove", null, Target.FromCell(world, squad.Target.Location), false, groupedActors: attackMovers.ToArray()));
		}

		void IBotRespondToAttack.RespondToAttack(IBot bot, Actor self, AttackInfo e)
		{
			if (self.Owner != player || !activeUnits.Contains(self) || self.IsDead)
				return;

			var attacker = e.Attacker;
			if (!IsEnemy(attacker) || e.Damage.Value <= 0)
				return;

			// Flying creeps are only shot while in range, never chased
			if (attacker.Info.HasTraitInfo<NoChaseTargetInfo>())
				return;

			// Idle units already defend themselves through AutoTarget.
			if (self.IsIdle)
				return;

			if (fightingBack.TryGetValue(self, out var current) && IsEnemy(current))
				return;

			if (nextFightBackRoll.TryGetValue(self, out var nextRoll) && world.WorldTick < nextRoll)
				return;

			nextFightBackRoll[self] = world.WorldTick + Info.FightBackRollInterval;

			if (!aggressive && random.Next(100) >= Info.FightBackChance)
				return;

			var attackerTarget = Target.FromActor(attacker);
			if (!self.TraitsImplementing<AttackBase>().Any(ab => !ab.IsTraitDisabled && ab.HasAnyValidWeapons(attackerTarget)))
				return;

			fightingBack[self] = attacker;
			AIUtils.BotDebug($"{player.PlayerName}: {self} fights back against {attacker}.");
			bot.QueueOrder(new Order("Attack", self, attackerTarget, false));
		}

		void CleanFightBackState()
		{
			foreach (var unit in fightingBack.Keys.ToList())
				if (CannotBeOrdered(unit) || !IsEnemy(fightingBack[unit]))
					fightingBack.Remove(unit);

			foreach (var unit in nextFightBackRoll.Keys.ToList())
				if (CannotBeOrdered(unit))
					nextFightBackRoll.Remove(unit);
		}
	}
}
