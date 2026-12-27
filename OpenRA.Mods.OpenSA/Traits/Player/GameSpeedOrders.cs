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

using OpenRA.Mods.OpenSA.Traits.World;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Player
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Lets the player change the game speed for everyone. Requires GameSpeedManager on the world actor.")]
	public class GameSpeedOrdersInfo : TraitInfo<GameSpeedOrders> { }

	public class GameSpeedOrders : IResolveOrder
	{
		public const string Increase = "IncreaseGameSpeed";
		public const string Decrease = "DecreaseGameSpeed";
		public const string Set = "SetGameSpeed";

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			switch (order.OrderString)
			{
				case Increase:
					self.World.WorldActor.Trait<GameSpeedManager>().StepSpeed(self.Owner, 1);
					break;
				case Decrease:
					self.World.WorldActor.Trait<GameSpeedManager>().StepSpeed(self.Owner, -1);
					break;
				case Set:
					self.World.WorldActor.Trait<GameSpeedManager>().SetSpeed(self.Owner, order.TargetString);
					break;
			}
		}
	}
}
