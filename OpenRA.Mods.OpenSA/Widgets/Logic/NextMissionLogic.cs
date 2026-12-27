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
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Network;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	// Adds the Next Mission button on top of the ingame menu. Has to be listed after IngameMenuLogic, which creates the other buttons.
	public class NextMissionLogic : ChromeLogic
	{
		[FluentReference]
		const string NextMission = "button-ingame-menu-next-mission";

		readonly ModData modData;
		readonly World world;

		[ObjectCreator.UseCtor]
		public NextMissionLogic(Widget widget, ModData modData, World world, Dictionary<string, MiniYaml> logicArgs)
		{
			this.modData = modData;
			this.world = world;

			if (!MissionList.IsPlayingMission(world))
				return;

			var container = widget.Get("MENU_BUTTONS");
			var topButton = container.Get<ButtonWidget>("RESUME");
			var stride = FieldLoader.GetValue<int2>("ButtonStride", logicArgs["ButtonStride"].Value);

			var button = topButton.Clone();
			var text = FluentProvider.GetMessage(NextMission);
			button.Id = "NEXT_MISSION";
			button.GetText = () => text;

			// Make room above the other buttons and keep the menu centred.
			foreach (var other in container.Children.OfType<ButtonWidget>())
			{
				other.Bounds.X += stride.X;
				other.Bounds.Y += stride.Y;
			}

			container.Bounds.X -= stride.X / 2;
			container.Bounds.Y -= stride.Y / 2;
			container.Bounds.Width += stride.X;
			container.Bounds.Height += stride.Y;
			container.AddChild(button);

			var next = MissionList.GetNext(modData, world.Map.Uid);
			button.IsDisabled = () => next == null || world.LocalPlayer.WinState != WinState.Won;
			button.OnClick = () =>
			{
				widget.IsVisible = () => false;

				var exitDelay = world.WorldActor.TraitsImplementing<IObjectivesPanel>().FirstOrDefault()?.ExitDelay ?? 0;
				var mpe = world.WorldActor.TraitOrDefault<MenuPostProcessEffect>();
				if (mpe != null)
				{
					mpe.Fade(mpe.Info.GameExitEffect);
					exitDelay += 40 * mpe.Info.FadeLength;
				}

				Game.RunAfterDelay(exitDelay, () => PlayStartVideo(next));
			};
		}

		void PlayStartVideo(MapPreview map)
		{
			if (!Game.IsCurrentWorld(world))
				return;

			var video = map.WorldActorInfo?.TraitInfoOrDefault<MissionDataInfo>()?.StartVideo;
			if (modData.GetSettings<AccessibilitySettings>().PlayMissionStartVideo && video != null && modData.DefaultFileSystem.Exists(video))
			{
				Game.Sound.StopMusic();

				// The screen stays black after the video while the mission loads.
				var player = Ui.LoadWidget<FadingVideoPlayerWidget>("FULLSCREEN_PLAYER", Ui.Root, new WidgetArgs { { "world", world } });
				if (player.Play(video, () => StartMission(map)))
					return;
			}

			StartMission(map);
		}

		void StartMission(MapPreview map)
		{
			if (!Game.IsCurrentWorld(world))
				return;

			var orders = new List<Order>();

			// Keep the options shown in the ingame menu, where they can be changed after the mission.
			foreach (var option in MissionList.GetOptions(map).Where(o => o.IsVisible && !o.IsLocked))
			{
				var value = world.LobbyInfo.GlobalSettings.OptionOrDefault(option.Id, option.DefaultValue);
				if (option.Values.ContainsKey(value))
					orders.Add(Order.Command($"option {option.Id} {value}"));
			}

			orders.Add(Order.Command($"state {Session.ClientState.Ready}"));

			Game.Disconnect();
			Ui.ResetAll();

			// The finished mission is still drawn until the next one starts loading, which also removes this cover.
			Ui.LoadWidget("MISSION_LOADING_COVER", Ui.Root, []);
			Game.CreateAndStartLocalServer(map.Uid, orders);
		}
	}
}
