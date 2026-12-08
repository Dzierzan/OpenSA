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
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.World
{
	[TraitLocation(SystemActors.World)]
	[Desc("Keeps the world simulating after the game has ended until the post-game menu shows, when only one human is playing.")]
	public class KeepSimulatingAfterGameOverInfo : TraitInfo<KeepSimulatingAfterGameOver> { }

	public class KeepSimulatingAfterGameOver : IGameOver, ITickRender
	{
		bool keepRunning;
		bool unpauseQueued;

		void IGameOver.GameOver(OpenRA.World world)
		{
			// With more than one human the unpause could land on different ticks per client and desync, so keep the engine pause.
			keepRunning = world.LobbyInfo.NonBotClients.Count() == 1;
		}

		// Called when the post-game menu shows, or when the end video before it finishes; the world stays paused from then on.
		public void PauseForPostGame(OpenRA.World world)
		{
			if (!keepRunning)
				return;

			keepRunning = false;
			world.SetLocalPauseState(true);
		}

		// World.EndGame sends a pause order that can't be revoked once the game is over, so lift it locally.
		// TickRender still runs while paused; the unpause itself waits for the end of a logic tick.
		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			if (!keepRunning || unpauseQueued || !self.World.Paused)
				return;

			unpauseQueued = true;
			self.World.AddFrameEndTask(w =>
			{
				unpauseQueued = false;
				if (keepRunning)
					w.SetLocalPauseState(false);
			});
		}
	}
}
