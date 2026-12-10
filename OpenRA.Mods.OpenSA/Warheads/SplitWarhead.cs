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
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Warheads
{
	[Desc("A warhead that fires another weapon on impact.")]
	public class SplitWarhead : Warhead, IRulesetLoaded<WeaponInfo>
	{
		[WeaponReference]
		[FieldLoader.Require]
		[Desc("Has to be defined in weapons.yaml as well.")]
		public readonly string Weapon = null;

		[WeaponReference]
		[Desc("Fires when hitting invalid bounce terrain or an actor.")]
		public readonly string ExplodeWeapon = null;

		[Desc("Terrain where the projectile explodes instead of bouncing.")]
		public readonly HashSet<string> InvalidBounceTerrain = [];

		[Desc("Modify distance of each bounce by this percentage of previous distance.")]
		public readonly int BounceRangeModifier = 100;

		[Desc("Angles (1024 = 360 degrees) relative to the incoming travel direction for the split projectiles.")]
		public readonly WAngle[] SplitAngles = { WAngle.FromDegrees(-45), WAngle.FromDegrees(45) };

		WeaponInfo splitWeapon;
		WeaponInfo explodeWeapon;

		public void RulesetLoaded(Ruleset rules, WeaponInfo info)
		{
			if (!rules.Weapons.TryGetValue(Weapon.ToLowerInvariant(), out splitWeapon))
				throw new YamlException($"Weapons Ruleset does not contain an entry '{Weapon.ToLowerInvariant()}'");

			if (ExplodeWeapon != null)
				rules.Weapons.TryGetValue(ExplodeWeapon.ToLowerInvariant(), out explodeWeapon);
		}

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var firedBy = args.SourceActor;

			var world = firedBy.World;
			var map = world.Map;

			var position = args.ImpactPosition;
			var source = args.Source.Value;

			var cell = world.Map.CellContaining(position);
			if (!world.Map.Contains(cell))
				return;

			if (InvalidBounceTerrain.Contains(world.Map.GetTerrainInfo(cell).Type)
				|| world.ActorMap.AnyActorsAt(world.Map.CellContaining(position)))
			{
				explodeWeapon?.Impact(target, args);

				return;
			}

			// Horizontal travel direction of the incoming projectile; each split is rotated from it
			var travel = new WVec(position.X - source.X, position.Y - source.Y, 0);

			foreach (var splitAngle in SplitAngles)
			{
				var targetPosition = position + travel.Rotate(WRot.FromYaw(splitAngle)) * BounceRangeModifier / 100;

				var dat = world.Map.DistanceAboveTerrain(targetPosition);
				targetPosition += new WVec(0, 0, -dat.Length);

				var newTarget = Target.FromPos(targetPosition);

				var facing = (targetPosition - position).Yaw;

				var projectileArgs = new ProjectileArgs
				{
					Weapon = splitWeapon,
					Facing = facing,
					CurrentMuzzleFacing = () => facing,

					DamageModifiers = args.DamageModifiers,

					InaccuracyModifiers = !firedBy.IsDead ? firedBy.TraitsImplementing<IInaccuracyModifier>()
						.Select(a => a.GetInaccuracyModifier()).ToArray() : Array.Empty<int>(),

					RangeModifiers = !firedBy.IsDead ? firedBy.TraitsImplementing<IRangeModifier>()
						.Select(a => a.GetRangeModifier()).ToArray() : Array.Empty<int>(),

					Source = position,
					CurrentSource = () => position,
					SourceActor = firedBy,
					GuidedTarget = newTarget,
					PassiveTarget = targetPosition
				};

				if (projectileArgs.Weapon.Projectile != null)
				{
					var projectile = projectileArgs.Weapon.Projectile.Create(projectileArgs);
					if (projectile != null)
						firedBy.World.AddFrameEndTask(w => w.Add(projectile));

					if (projectileArgs.Weapon.Report != null && projectileArgs.Weapon.Report.Any())
						Game.Sound.Play(SoundType.World, projectileArgs.Weapon.Report.Random(firedBy.World.SharedRandom), target.CenterPosition);
				}
			}
		}
	}
}
