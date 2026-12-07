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
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.BotModules
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Put this on the Player actor. Gathers units into squads that go after enemy colony buildings one by one.")]
	public class ColonyAssaultBotModuleInfo : ConditionalTraitInfo
	{
		[ActorReference]
		[Desc("Actor types that never join a squad.")]
		public readonly HashSet<string> ExcludeFromSquadsTypes = [];

		[Desc("Minimum number of units gathered at home before a squad is sent out.")]
		public readonly int SquadSize = 8;

		[Desc("Random number of up to this many units is added to the squad size.")]
		public readonly int SquadSizeRandomBonus = 5;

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

	public class ColonyAssaultBotModule : ConditionalTrait<ColonyAssaultBotModuleInfo>, IBotTick, IBotRespondToAttack
	{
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
		readonly List<Actor> unitsAtHome = [];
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
				CreateSquad();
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
			unitsAtHome.RemoveAll(CannotBeOrdered);

			var newUnits = world.ActorsHavingTrait<Mobile>()
				.Where(a => a.Owner == player && !activeUnits.Contains(a)
					&& !Info.ExcludeFromSquadsTypes.Contains(a.Info.Name)
					&& a.Info.HasTraitInfo<AttackBaseInfo>());

			foreach (var a in newUnits)
			{
				activeUnits.Add(a);
				unitsAtHome.Add(a);
			}
		}

		void CreateSquad()
		{
			var squadSize = Info.SquadSize + random.Next(Info.SquadSizeRandomBonus + 1);
			if (unitsAtHome.Count < squadSize)
				return;

			var squad = new AssaultSquad();
			squad.Units.UnionWith(unitsAtHome);
			unitsAtHome.Clear();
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
