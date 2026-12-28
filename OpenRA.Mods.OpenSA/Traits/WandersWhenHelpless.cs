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

using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.OpenSA.Traits.Attack;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits
{
	[Desc("Moves to a random nearby location when damaged by an enemy that this actor can't attack or reach.",
		"Never interrupts player orders or a fight with a target that can be reached.")]
	public class WandersWhenHelplessInfo : ConditionalTraitInfo, Requires<MobileInfo>, Requires<AutoTargetInfo>
	{
		[Desc("Minimum distance (in cells) to wander.")]
		public readonly int MinWanderRadius = 2;

		[Desc("Maximum distance (in cells) to wander.")]
		public readonly int MaxWanderRadius = 4;

		public override object Create(ActorInitializer init) { return new WandersWhenHelpless(init.Self, this); }

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			if (MinWanderRadius < 1 || MaxWanderRadius < MinWanderRadius)
				throw new YamlException($"WandersWhenHelpless on actor `{ai.Name}`: " +
					"MinWanderRadius must be 1 or more and MaxWanderRadius can't be lower than MinWanderRadius.");
		}
	}

	public class WandersWhenHelpless : ConditionalTrait<WandersWhenHelplessInfo>, INotifyDamage, ITick
	{
		const int MaxPickAttempts = 10;

		readonly Mobile mobile;
		readonly AutoTarget autoTarget;
		readonly AttackBase[] attacks;

		Actor attacker;

		public WandersWhenHelpless(Actor self, WandersWhenHelplessInfo info)
			: base(info)
		{
			mobile = self.Trait<Mobile>();
			autoTarget = self.Trait<AutoTarget>();
			attacks = self.TraitsImplementing<AttackBase>().ToArray();
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			// Handled in Tick, so that AutoTarget can always try to retaliate first
			if (e.Damage.Value > 0)
				attacker = e.Attacker;
		}

		void ITick.Tick(Actor self)
		{
			if (attacker == null)
				return;

			var enemy = attacker;
			attacker = null;

			if (IsTraitDisabled || mobile.IsTraitDisabled || mobile.IsTraitPaused)
				return;

			// The player wants units on hold fire to stay passive
			if (autoTarget.IsTraitDisabled || autoTarget.Stance < UnitStance.ReturnFire)
				return;

			if (enemy.IsDead || !enemy.IsInWorld || enemy.OccupiesSpace == null || enemy.AppearsFriendlyTo(self))
				return;

			if (!self.IsIdle && !IsInHopelessAutoAttack(self))
				return;

			if (enemy.CanBeViewedByPlayer(self.Owner) && CanFight(self, Target.FromActor(enemy)))
				return;

			var cell = PickWanderCell(self);
			if (cell.HasValue)
				self.QueueActivity(false, mobile.MoveTo(cell.Value, targetLineColor: mobile.Info.TargetLineColor));
		}

		// AutoTarget also chases targets that can't be reached. Player orders are never seen as hopeless.
		bool IsInHopelessAutoAttack(Actor self)
		{
			foreach (var attack in attacks)
				if (attack is CustomAttackFrontal frontal && frontal.IsAutoAttacking(self))
					return !CanFight(self, frontal.AutoAttackTarget);

			return false;
		}

		bool CanFight(Actor self, in Target target)
		{
			var canChase = autoTarget.AllowMove && !NoChaseTarget.IsNoChaseTarget(target);

			foreach (var attack in attacks)
			{
				if (attack.IsTraitDisabled || !attack.ChooseArmamentsForTarget(target, false).Any())
					continue;

				var range = attack.GetMaximumRangeVersusTarget(target);
				if (target.IsInRange(self.CenterPosition, range) || (canChase && CanReachFiringPosition(self, target, range)))
					return true;
			}

			return false;
		}

		bool CanReachFiringPosition(Actor self, in Target target, WDist range)
		{
			// The target's own cell may be blocked (colonies) or on other terrain, so look at every cell it can be shot from
			var map = self.World.Map;
			foreach (var cell in map.FindTilesInCircle(map.CellContaining(target.CenterPosition), (range.Length + 1023) / 1024))
				if (target.IsInRange(map.CenterOfCell(cell), range) && PathMightExist(self, cell))
					return true;

			return false;
		}

		bool PathMightExist(Actor self, CPos cell)
		{
			return mobile.PathFinder.PathMightExistForLocomotorBlockedByImmovable(mobile.Locomotor, self.Location, cell);
		}

		CPos? PickWanderCell(Actor self)
		{
			var map = self.World.Map;
			var random = self.World.SharedRandom;
			for (var i = 0; i < MaxPickAttempts; i++)
			{
				var radius = random.Next(Info.MinWanderRadius, Info.MaxWanderRadius + 1);
				var offset = new WVec(0, -1024 * radius, 0).Rotate(WRot.FromYaw(new WAngle(random.Next(1024))));
				var cell = map.CellContaining(self.CenterPosition + offset);

				if (cell != self.Location && map.Contains(cell) && mobile.CanStayInCell(cell)
					&& mobile.CanEnterCell(cell, self, BlockedByActor.Stationary) && PathMightExist(self, cell))
					return cell;
			}

			return null;
		}
	}
}
