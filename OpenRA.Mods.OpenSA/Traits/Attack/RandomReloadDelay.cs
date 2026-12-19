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
	[Desc("Randomises the reload of this actor's weapons between MinReloadDelay and MaxReloadDelay ticks.",
		"Applies to every armament of the actor, so they should all fire weapons with the same ReloadDelay.",
		"Armaments that reload on the same tick share one roll, so volleys stay together.")]
	public class RandomReloadDelayInfo : ConditionalTraitInfo, Requires<ArmamentInfo>
	{
		[FieldLoader.Require]
		[Desc("Shortest reload in ticks.")]
		public readonly int MinReloadDelay = 0;

		[FieldLoader.Require]
		[Desc("Longest reload in ticks.")]
		public readonly int MaxReloadDelay = 0;

		[Desc("Armament whose weapon ReloadDelay is the base the random delay is scaled against. Empty = first armament.")]
		public readonly string Armament = null;

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			if (MinReloadDelay <= 0 || MaxReloadDelay < MinReloadDelay)
				throw new YamlException($"RandomReloadDelay on '{ai.Name}' needs 0 < MinReloadDelay <= MaxReloadDelay.");

			base.RulesetLoaded(rules, ai);
		}

		public override object Create(ActorInitializer init) { return new RandomReloadDelay(this); }
	}

	public class RandomReloadDelay : ConditionalTrait<RandomReloadDelayInfo>, IReloadModifier
	{
		OpenRA.World world;
		int baseReloadDelay;
		int lastRollTick = -1;
		int lastModifier = 100;

		public RandomReloadDelay(RandomReloadDelayInfo info)
			: base(info) { }

		protected override void Created(Actor self)
		{
			var armaments = self.TraitsImplementing<Armament>();
			var armament = Info.Armament == null ? armaments.First() : armaments.First(a => a.Info.Name == Info.Armament);
			baseReloadDelay = armament.Weapon.ReloadDelay;
			world = self.World;

			base.Created(self);
		}

		int IReloadModifier.GetReloadModifier()
		{
			if (IsTraitDisabled)
				return 100;

			if (world.WorldTick != lastRollTick)
			{
				lastRollTick = world.WorldTick;
				var ticks = world.SharedRandom.Next(Info.MinReloadDelay, Info.MaxReloadDelay + 1);

				// Rounded up so the engine's truncating percentage maths lands on exactly this many ticks.
				lastModifier = (ticks * 100 + baseReloadDelay - 1) / baseReloadDelay;
			}

			return lastModifier;
		}
	}
}
