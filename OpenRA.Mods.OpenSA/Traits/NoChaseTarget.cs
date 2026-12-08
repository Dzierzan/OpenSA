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

using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.OpenSA.Traits.Attack;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits
{
	[Desc("Units with CustomAttackFrontal never chase this actor.",
		"They only auto-target it while it is within their weapon range.")]
	public class NoChaseTargetInfo : TraitInfo<NoChaseTarget> { }

	public class NoChaseTarget : IDisableEnemyAutoTarget
	{
		public static bool IsNoChaseTarget(in Target target)
		{
			return target.Type == TargetType.Actor && target.Actor.Info.HasTraitInfo<NoChaseTargetInfo>();
		}

		bool IDisableEnemyAutoTarget.DisableEnemyAutoTarget(Actor self, Actor attacker)
		{
			// Skip the scan result when it would start a chase, attackers without CustomAttackFrontal are left alone
			var target = Target.FromActor(self);
			var hasNoChaseAttack = false;
			foreach (var attack in attacker.TraitsImplementing<CustomAttackFrontal>())
			{
				if (attack.IsTraitDisabled)
					continue;

				hasNoChaseAttack = true;
				if (attack.HasTargetInRange(attacker, target))
					return false;
			}

			return hasNoChaseAttack;
		}
	}
}
