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

using System.Collections.Generic;
using OpenRA.Mods.Common.Lint;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.OpenSA.Traits.Player;
using OpenRA.Mods.OpenSA.Traits.World;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	[ChromeLogicArgsHotkeys("IncreaseKey", "DecreaseKey")]
	public class GameSpeedHotkeyLogic : ChromeLogic
	{
		[ObjectCreator.UseCtor]
		public GameSpeedHotkeyLogic(Widget widget, ModData modData, World world, Dictionary<string, MiniYaml> logicArgs)
		{
			var increase = logicArgs.TryGetValue("IncreaseKey", out var yaml) ? modData.Hotkeys[yaml.Value] : new HotkeyReference();
			var decrease = logicArgs.TryGetValue("DecreaseKey", out yaml) ? modData.Hotkeys[yaml.Value] : new HotkeyReference();

			var speedManager = world.WorldActor.Trait<GameSpeedManager>();

			((LogicKeyListenerWidget)widget).AddHandler(e =>
			{
				if (e.Event != KeyInputEvent.Down || !speedManager.CanChangeSpeed())
					return false;

				string order;
				if (increase.IsActivatedBy(e))
					order = GameSpeedOrders.Increase;
				else if (decrease.IsActivatedBy(e))
					order = GameSpeedOrders.Decrease;
				else
					return false;

				// Not an immediate order: these are resolved on the same tick by all clients, replays and saved games.
				if (!e.IsRepeat)
					world.IssueOrder(new Order(order, world.LocalPlayer.PlayerActor, false));

				return true;
			});
		}
	}
}
