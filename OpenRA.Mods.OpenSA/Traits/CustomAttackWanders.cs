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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits
{
	[Desc("Attack-moves to a random location while idle. Picks the distance at random from a list of radiuses and can play a sound when the actor moves.",
		"This can conflict with player orders, so it is best used for bots and creeps.")]
	public class CustomAttackWandersInfo : CustomWandersInfo, Requires<AttackMoveInfo>
	{
		public override object Create(ActorInitializer init) { return new CustomAttackWanders(init.Self, this); }
	}

	public class CustomAttackWanders : CustomWanders
	{
		readonly Color targetLineColor;

		public CustomAttackWanders(Actor self, CustomAttackWandersInfo info)
			: base(self, info)
		{
			targetLineColor = self.Info.TraitInfo<AttackMoveInfo>().TargetLineColor;
		}

		protected override Activity CreateWanderActivity(Actor self, CPos targetCell)
		{
			return new AttackMoveActivity(self, () => Move.MoveTo(targetCell, targetLineColor: targetLineColor));
		}
	}
}
