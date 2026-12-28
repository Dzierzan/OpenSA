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

using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Attack
{
	[Desc("Frontal attack that never moves to reach automatically chosen targets that have the NoChaseTarget trait.",
		"Such targets are only shot while they are in weapon range. Direct player orders can still chase them.")]
	public class CustomAttackFrontalInfo : AttackFrontalInfo
	{
		public override object Create(ActorInitializer init) { return new CustomAttackFrontal(init.Self, this); }
	}

	public class CustomAttackFrontal : AttackFrontal
	{
		// Last attack started by AutoTarget
		Activity autoAttack;

		public Target AutoAttackTarget { get; private set; }

		public CustomAttackFrontal(Actor self, CustomAttackFrontalInfo info)
			: base(self, info) { }

		public override Activity GetAttackActivity(
			Actor self, AttackSource source, in Target newTarget, bool allowMove, bool forceAttack, Color? targetLineColor = null)
		{
			if (source != AttackSource.Default && NoChaseTarget.IsNoChaseTarget(newTarget))
				allowMove = false;

			var activity = base.GetAttackActivity(self, source, newTarget, allowMove, forceAttack, targetLineColor);
			if (source == AttackSource.AutoTarget)
			{
				autoAttack = activity;
				AutoAttackTarget = newTarget;
			}

			return activity;
		}

		public bool IsAutoAttacking(Actor self)
		{
			return autoAttack != null && self.CurrentActivity == autoAttack;
		}

		public bool HasTargetInRange(Actor self, in Target target)
		{
			foreach (var armament in ChooseArmamentsForTarget(target, false))
				if (target.IsInRange(self.CenterPosition, armament.MaxRange()))
					return true;

			return false;
		}
	}
}
