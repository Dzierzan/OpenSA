#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.OpenSA.Traits.World;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	// Engine copy of GameTimerLogic that counts in the speed the game started with, so the clock doesn't jump
	// when the game speed is changed.
	public class CustomGameTimerLogic : ChromeLogic
	{
		[FluentReference]
		const string Paused = "label-paused";

		[FluentReference]
		const string MaxSpeed = "label-max-speed";

		[FluentReference("percentage")]
		const string Speed = "label-replay-speed";

		[FluentReference("percentage")]
		const string Complete = "label-replay-complete";

		[ObjectCreator.UseCtor]
		public CustomGameTimerLogic(Widget widget, ModData modData, OrderManager orderManager, World world)
		{
			var timer = widget.GetOrNull<LabelWidget>("GAME_TIMER");
			var status = widget.GetOrNull<LabelWidget>("GAME_TIMER_STATUS");
			var tlm = world.WorldActor.TraitOrDefault<TimeLimitManager>();
			var timestep = world.WorldActor.TraitOrDefault<GameSpeedManager>()?.InitialTimestep ?? world.Timestep;
			var startTick = Ui.LastTickTime.Value;

			bool ShouldShowStatus() => (world.Paused || world.ReplayTimestep != world.Timestep)
				&& (Ui.LastTickTime.Value - startTick) / 1000 % 2 == 0;

			bool Paused() => world.Paused || world.ReplayTimestep == 0;

			var pausedText = FluentProvider.GetMessage(CustomGameTimerLogic.Paused);
			var maxSpeedText = FluentProvider.GetMessage(MaxSpeed);
			var speedText = new CachedTransform<int, string>(p =>
					FluentProvider.GetMessage(Speed, "percentage", p));

			if (timer != null)
			{
				timer.GetText = () =>
				{
					if (status == null && Paused() && ShouldShowStatus())
						return pausedText;

					var timeLimit = tlm?.TimeLimit ?? 0;
					var displayTick = timeLimit > 0 ? timeLimit - world.WorldTick : world.WorldTick;
					return WidgetUtils.FormatTime(Math.Max(0, displayTick), timestep);
				};
			}

			if (status != null)
			{
				// Blink the status line
				status.IsVisible = ShouldShowStatus;
				status.GetText = () =>
				{
					if (Paused())
						return pausedText;

					if (world.ReplayTimestep == 1)
						return maxSpeedText;

					return speedText.Update(world.Timestep * 100 / world.ReplayTimestep);
				};
			}

			var timerText = new CachedTransform<int, string>(p =>
				FluentProvider.GetMessage(Complete, "percentage", p));
			if (timer is LabelWithTooltipWidget timerTooltip)
			{
				var connection = orderManager.Connection as ReplayConnection;
				if (connection != null && connection.FinalGameTick != 0)
					timerTooltip.GetTooltipText = () => timerText.Update(world.WorldTick * 100 / connection.FinalGameTick);
				else if (connection != null && connection.TickCount != 0)
					timerTooltip.GetTooltipText = () => timerText.Update(orderManager.NetFrameNumber * 100 / connection.TickCount);
				else
					timerTooltip.GetTooltipText = null;
			}
		}
	}
}
