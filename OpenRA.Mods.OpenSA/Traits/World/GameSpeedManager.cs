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
using System.Reflection;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.World
{
	[TraitLocation(SystemActors.World)]
	[Desc("Changes the speed of a running game. Attach this to the world actor.")]
	public class GameSpeedManagerInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new GameSpeedManager(init.World); }
	}

	public class GameSpeedManager
	{
		public const string OptionId = "gamespeed";

		[FluentReference("player", "speed")]
		const string GameSpeedChanged = "notification-game-speed-changed";

		// The engine only sets these when the world is created.
		static readonly FieldInfo GameSpeedField = typeof(OpenRA.World).GetField(nameof(OpenRA.World.GameSpeed));
		static readonly FieldInfo TimestepField = typeof(OpenRA.World).GetField(nameof(OpenRA.World.Timestep));

		// Game time is always shown in the speed the game started with, so the clock doesn't jump when the speed changes.
		public readonly int InitialTimestep;

		readonly OpenRA.World world;
		readonly KeyValuePair<string, GameSpeed>[] speeds;
		readonly bool isLocked;
		int current;

		public GameSpeedManager(OpenRA.World world)
		{
			this.world = world;
			InitialTimestep = world.Timestep;

			// Slowest first
			speeds = Game.ModData.GetOrCreate<GameSpeeds>().Speeds.OrderByDescending(s => s.Value.Timestep).ToArray();
			current = Array.FindIndex(speeds, s => s.Value == world.GameSpeed);
			isLocked = world.LobbyInfo.GlobalSettings.LobbyOptions.TryGetValue(OptionId, out var option) && option.IsLocked;
		}

		// Whether the local player can send a speed order.
		public bool CanChangeSpeed()
		{
			var player = world.LocalPlayer;
			return !isLocked && !world.IsReplay && !world.IsGameOver && player != null && player.WinState == WinState.Undefined;
		}

		// The methods below must only be called from synced code, so that all clients switch on the same tick.
		public void StepSpeed(OpenRA.Player player, int step)
		{
			ChangeSpeed(player, (current + step).Clamp(0, speeds.Length - 1));
		}

		public void SetSpeed(OpenRA.Player player, string key)
		{
			ChangeSpeed(player, Array.FindIndex(speeds, s => s.Key == key));
		}

		void ChangeSpeed(OpenRA.Player player, int next)
		{
			if (isLocked || next < 0 || next == current || player.WinState != WinState.Undefined)
				return;

			current = next;
			var speed = speeds[current].Value;

			// The playback speed of replays belongs to the viewer.
			if (!world.IsReplay)
			{
				GameSpeedField.SetValue(world, speed);
				TimestepField.SetValue(world, speed.Timestep);
				world.ReplayTimestep = speed.Timestep;

				// Restart and Next Mission take their options from here.
				if (world.LobbyInfo.GlobalSettings.LobbyOptions.TryGetValue(OptionId, out var option))
					option.Value = option.PreferredValue = speeds[current].Key;
			}

			// No need to tell someone who plays alone about their own change.
			if (!world.IsLoadingGameSave && world.LobbyInfo.NonBotClients.Count() > 1)
				TextNotificationsManager.AddSystemLine(GameSpeedChanged,
					"player", player.ResolvedPlayerName, "speed", FluentProvider.GetMessage(speed.Name));
		}
	}
}
