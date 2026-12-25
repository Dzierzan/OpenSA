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
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Attack
{
	[Desc("Armament that needs a valid target to fire, but launches each projectile in a random direction around the actor.",
		"Projectiles land as far away as the target is.")]
	public class ScatterArmamentInfo : ArmamentInfo
	{
		public override object Create(ActorInitializer init) { return new ScatterArmament(init.Self, this); }
	}

	public class ScatterArmament : Armament
	{
		public ScatterArmament(Actor self, ScatterArmamentInfo info)
			: base(self, info) { }

		protected override void FireBarrel(Actor self, IFacing facing, in Target target, Barrel barrel)
		{
			var origin = self.CenterPosition;
			var targetPosition = Weapon.TargetActorCenter ? target.CenterPosition : target.Positions.ClosestToIgnoringPath(origin);
			var direction = WRot.FromYaw(new WAngle(self.World.SharedRandom.Next(1024)));
			var scattered = Target.FromPos(origin + (targetPosition - origin).Rotate(direction));

			base.FireBarrel(self, facing, scattered, barrel);
		}
	}
}
