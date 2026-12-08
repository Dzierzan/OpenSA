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
using System.Linq;
using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.OpenSA.Traits.World;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	// Engine copy that holds back the observer switch and post-game flow until the game over transition ends.
	public class CustomLoadIngamePlayerOrObserverUILogic : ChromeLogic
	{
		bool loadingObserverWidgets = false;
		bool transitionStarted;
		bool transitionFinished;
		Action pendingGameOver;

		[ObjectCreator.UseCtor]
		public CustomLoadIngamePlayerOrObserverUILogic(Widget widget, World world)
		{
			var ingameRoot = widget.Get("INGAME_ROOT");
			var worldRoot = ingameRoot.Get("WORLD_ROOT");
			var menuRoot = ingameRoot.Get("MENU_ROOT");
			var playerRoot = worldRoot.Get("PLAYER_ROOT");
			var transition = ingameRoot.GetOrNull<GameOverTransitionWidget>("GAME_OVER_TRANSITION");

			// Skirmish bots never get a win state of their own, so with only one human the game ends with the local player.
			var soloHuman = world.LobbyInfo.NonBotClients.Count() == 1;

			void SwitchToObserver()
			{
				if (!Game.IsCurrentWorld(world))
					return;

				playerRoot.RemoveChildren();
				Game.LoadWidget(world, "OBSERVER_WIDGETS", playerRoot, []);
			}

			void StartTransition()
			{
				if (transitionStarted || transition == null || world.LocalPlayer == null || world.LocalPlayer.WinState == WinState.Undefined)
					return;

				transitionStarted = true;
				transition.Start(world.LocalPlayer.WinState == WinState.Won, world.LocalPlayer.Faction.InternalName, () =>
				{
					if (!Game.IsCurrentWorld(world))
						return;

					transitionFinished = true;
					SwitchToObserver();

					var gameOver = pendingGameOver;
					pendingGameOver = null;

					// If skipped before MissionObjectives' GameOverDelay ran out, end the game now so the post-game screen shows straight away.
					if (gameOver != null)
						gameOver();
					else if (!world.IsGameOver && (soloHuman || world.Players.All(p => p.NonCombatant || p.WinState != WinState.Undefined || !p.HasObjectives)))
						world.EndGame();
				});
			}

			if (world.LocalPlayer == null)
				Game.LoadWidget(world, "OBSERVER_WIDGETS", playerRoot, []);
			else
			{
				var playerWidgets = Game.LoadWidget(world, "PLAYER_WIDGETS", playerRoot, []);
				var sidebarTicker = playerWidgets.Get<LogicTickerWidget>("SIDEBAR_TICKER");
				var objectives = world.LocalPlayer.PlayerActor.Info.TraitInfoOrDefault<MissionObjectivesInfo>();

				sidebarTicker.OnTick = () =>
				{
					// Switch to observer mode after win/loss
					if (world.LocalPlayer.WinState != WinState.Undefined && !loadingObserverWidgets)
					{
						loadingObserverWidgets = true;

						// The transition switches to observer mode once it has finished.
						if (transition != null)
							StartTransition();
						else
							Game.RunAfterDelay(objectives?.GameOverDelay ?? 0, SwitchToObserver);
					}
				};
			}

			Game.LoadWidget(world, "DEBUG_WIDGETS", worldRoot, []);
			Game.LoadWidget(world, "TRANSIENTS_PANEL", worldRoot, []);

			void ShowPostGame()
			{
				if (!Game.IsCurrentWorld(world))
					return;

				Ui.CloseWindow();
				menuRoot.RemoveChildren();

				// The world keeps running through the transition; pause it once the menu shows, or after the end video.
				void PauseWorld() => world.WorldActor.TraitOrDefault<KeepSimulatingAfterGameOver>()?.PauseForPostGame(world);
				var videoPlaying = false;

				if (world.LocalPlayer != null)
				{
					var scriptContext = world.WorldActor.TraitOrDefault<LuaScript>();
					var missionData = world.WorldActor.Info.TraitInfoOrDefault<MissionDataInfo>();
					if (missionData != null && !(scriptContext != null && scriptContext.FatalErrorOccurred))
					{
						var won = world.LocalPlayer.WinState == WinState.Won;
						var video = won ? missionData.WinVideo : missionData.LossVideo;
						var playVideo = !won || Game.ModData.GetSettings<AccessibilitySettings>().PlayMissionWinVideo;
						if (playVideo && !string.IsNullOrEmpty(video) && Game.ModData.DefaultFileSystem.Exists(video))
						{
							videoPlaying = true;
							PlayEndVideo(world, video, PauseWorld);
						}
					}
				}

				var optionsButton = playerRoot.GetOrNull<MenuButtonWidget>("OPTIONS_BUTTON");
				if (optionsButton != null)
					Sync.RunUnsynced(world, optionsButton.OnClick);

				if (!videoPlaying)
					PauseWorld();
			}

			world.GameOver += () =>
			{
				// The game may end before the sidebar ticker noticed the local player's win state.
				StartTransition();

				if (transitionStarted && !transitionFinished)
					pendingGameOver = ShowPostGame;
				else
					ShowPostGame();
			};
		}

		// Like Media.PlayFMVFullscreen, but on a black screen that fades out to the post-game menu.
		static void PlayEndVideo(World world, string video, Action onFinished)
		{
			var player = (FadingVideoPlayerWidget)Game.OpenWindow(world, "MISSION_END_VIDEO");
			var music = Game.Sound.MusicPlaying;
			if (music)
				Game.Sound.PauseMusic();

			void Finish()
			{
				if (music)
					Game.Sound.PlayMusic();

				Ui.CloseWindow();
				onFinished();
			}

			if (!player.Play(video, Finish))
				Finish();
		}
	}
}
