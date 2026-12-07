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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Attack
{
	[Desc("Armament whose range is measured from its turret's position instead of the actor's center.")]
	public class TurretArmamentInfo : ArmamentInfo
	{
		public override object Create(ActorInitializer init) { return new TurretArmament(init.Self, this); }
	}

	public class TurretArmament : Armament
	{
		Turreted turret;

		public TurretArmament(Actor self, TurretArmamentInfo info)
			: base(self, info) { }

		protected override void Created(Actor self)
		{
			turret = self.TraitsImplementing<Turreted>().FirstOrDefault(t => t.Name == Info.Turret);
			base.Created(self);
		}

		public WPos RangeOrigin(Actor self)
		{
			return turret != null ? self.CenterPosition + turret.Position(self) : self.CenterPosition;
		}

		protected override bool CanFire(Actor self, in Target target)
		{
			if (IsReloading || IsTraitPaused)
				return false;

			if (turret != null && !turret.HasAchievedDesiredFacing)
				return false;

			var origin = RangeOrigin(self);
			if (!target.IsInRange(origin, MaxRange()) || (Weapon.MinRange != WDist.Zero && target.IsInRange(origin, Weapon.MinRange)))
				return false;

			return Weapon.IsValidAgainst(target, self.World, self);
		}
	}
}
