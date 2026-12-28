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

using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits
{
	[Desc("Turns actor 45 degrees left or right at random when idle.")]
	public class CustomTurnOnIdleInfo : ConditionalTraitInfo, Requires<MobileInfo>
	{
		[Desc("Minimum amount of ticks the actor will wait before the turn.")]
		public readonly int MinDelay = 20;

		[Desc("Maximum amount of ticks (inclusive) the actor will wait before the turn.")]
		public readonly int MaxDelay = 145;

		public override object Create(ActorInitializer init) { return new CustomTurnOnIdle(init, this); }
	}

	public class CustomTurnOnIdle : ConditionalTrait<CustomTurnOnIdleInfo>, INotifyIdle, INotifyBecomingIdle
	{
		static readonly WAngle TurnStep = new(128);

		readonly Mobile mobile;
		int currentDelay;
		bool isTurning;
		WAngle targetFacing;

		public CustomTurnOnIdle(ActorInitializer init, CustomTurnOnIdleInfo info)
			: base(info)
		{
			mobile = init.Self.Trait<Mobile>();
			currentDelay = RandomDelay(init.World.SharedRandom);
		}

		int RandomDelay(MersenneTwister random)
		{
			return random.Next(Info.MinDelay, Info.MaxDelay + 1);
		}

		void INotifyBecomingIdle.OnBecomingIdle(Actor self)
		{
			// An activity interrupted the turn, so the old target facing is outdated
			if (!isTurning)
				return;

			isTurning = false;
			currentDelay = RandomDelay(self.World.SharedRandom);
		}

		void INotifyIdle.TickIdle(Actor self)
		{
			if (IsTraitDisabled || mobile.IsTraitDisabled || mobile.IsTraitPaused)
				return;

			if (!isTurning)
			{
				if (--currentDelay > 0)
					return;

				var turnLeft = self.World.SharedRandom.Next(2) == 0;
				targetFacing = turnLeft ? mobile.Facing + TurnStep : mobile.Facing - TurnStep;
				isTurning = true;
			}

			mobile.Facing = Util.TickFacing(mobile.Facing, targetFacing, mobile.TurnSpeed);

			// The next delay starts once the turn is finished
			if (mobile.Facing == targetFacing)
			{
				isTurning = false;
				currentDelay = RandomDelay(self.World.SharedRandom);
			}
		}
	}
}
