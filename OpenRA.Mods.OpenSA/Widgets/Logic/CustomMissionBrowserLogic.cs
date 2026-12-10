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
using System.IO;
using System.Linq;
using System.Threading;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Network;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	// Engine copy that skips the mission start video when it is disabled in the Accessibility settings.
	// Mission options share one panel with the preview; the Information button swaps them for the briefing.
	public class CustomMissionBrowserLogic : ChromeLogic
	{
		enum PlayingVideo { None, Info, Briefing, GameStart }

		[FluentReference]
		const string NoVideoTitle = "dialog-no-video.title";

		[FluentReference]
		const string NoVideoPrompt = "dialog-no-video.prompt";

		[FluentReference]
		const string NoVideoCancel = "dialog-no-video.cancel";

		[FluentReference]
		const string CantPlayTitle = "dialog-cant-play-video.title";

		[FluentReference]
		const string CantPlayPrompt = "dialog-cant-play-video.prompt";

		[FluentReference]
		const string CantPlayCancel = "dialog-cant-play-video.cancel";

		[FluentReference]
		const string NotAvailable = "label-not-available";

		// Listed first, in this order; other options follow by DisplayOrder.
		static readonly string[] DropdownOrder = ["difficulty", "gamespeed", "timelimit"];
		static readonly string[] CheckboxOrder = ["explored", "cheats", "fog"];

		readonly ModData modData;
		readonly Action onStart;
		readonly Widget optionsPanel;
		readonly Widget checkboxRowTemplate;
		readonly Widget dropdownRowTemplate;
		readonly LabelWidget description;
		readonly SpriteFont descriptionFont;
		readonly ScrollPanelWidget briefingPanel;
		readonly ButtonWidget startBriefingVideoButton;
		readonly ButtonWidget stopBriefingVideoButton;
		readonly ButtonWidget startInfoVideoButton;
		readonly ButtonWidget stopInfoVideoButton;
		readonly VideoPlayerWidget videoPlayer;
		readonly FadingVideoPlayerWidget fullscreenVideoPlayer;

		readonly ScrollPanelWidget missionList;
		readonly ScrollItemWidget headerTemplate;
		readonly ScrollItemWidget template;

		// For remembering options
		// TODO: this should be persistent across game sessions
		string selectedDifficulty;
		string selectedGameSpeed;

		MapPreview selectedMap;
		PlayingVideo playingVideo;
		bool showBriefing;
		bool hasBriefing;
		readonly Dictionary<string, string> missionOptions = [];

		[ObjectCreator.UseCtor]
		public CustomMissionBrowserLogic(Widget widget, ModData modData, World world, Action onStart, Action onExit, string initialMap)
		{
			this.modData = modData;
			this.onStart = onStart;
			Game.BeforeGameStart += OnGameStart;

			missionList = widget.Get<ScrollPanelWidget>("MISSION_LIST");

			headerTemplate = widget.Get<ScrollItemWidget>("HEADER");
			template = widget.Get<ScrollItemWidget>("TEMPLATE");

			var title = widget.GetOrNull<LabelWidget>("MISSIONBROWSER_TITLE");
			if (title != null)
			{
				var titleText = title.GetText();
				title.GetText = () => playingVideo != PlayingVideo.None ? selectedMap.Title : titleText;
			}

			widget.Get("MISSION_INFO").IsVisible = () => selectedMap != null;

			var previewWidget = widget.Get<MapPreviewWidget>("MISSION_PREVIEW");
			previewWidget.Preview = () => selectedMap;
			previewWidget.IsVisible = () => playingVideo == PlayingVideo.None;

			videoPlayer = widget.Get<VideoPlayerWidget>("MISSION_VIDEO");
			widget.Get("MISSION_BIN").IsVisible = () => playingVideo != PlayingVideo.None;
			fullscreenVideoPlayer = Ui.LoadWidget<FadingVideoPlayerWidget>("FULLSCREEN_PLAYER", Ui.Root, new WidgetArgs { { "world", world } });

			optionsPanel = widget.Get("MISSION_OPTIONS");
			checkboxRowTemplate = optionsPanel.Get("CHECKBOX_ROW_TEMPLATE");
			dropdownRowTemplate = optionsPanel.Get("DROPDOWN_ROW_TEMPLATE");
			optionsPanel.RemoveChildren();

			// The briefing takes the place of the options while it is shown.
			optionsPanel.IsVisible = () => !showBriefing;
			briefingPanel = widget.Get<ScrollPanelWidget>("MISSION_BRIEFING_PANEL");
			briefingPanel.IsVisible = () => showBriefing;
			description = briefingPanel.Get<LabelWidget>("MISSION_DESCRIPTION");
			description.GetText = () => "";
			descriptionFont = Game.Renderer.Fonts[description.Font];

			var informationButton = widget.Get<ButtonWidget>("INFORMATION_BUTTON");
			informationButton.IsVisible = () => hasBriefing && playingVideo == PlayingVideo.None;
			informationButton.GetText = () => showBriefing ? "Options" : "Information";
			informationButton.OnClick = () =>
			{
				showBriefing = !showBriefing;
				if (showBriefing)
					briefingPanel.ScrollToTop();
			};

			startBriefingVideoButton = widget.Get<ButtonWidget>("START_BRIEFING_VIDEO_BUTTON");
			stopBriefingVideoButton = widget.Get<ButtonWidget>("STOP_BRIEFING_VIDEO_BUTTON");
			stopBriefingVideoButton.IsVisible = () => playingVideo == PlayingVideo.Briefing;
			stopBriefingVideoButton.OnClick = () => StopVideo(videoPlayer);

			startInfoVideoButton = widget.Get<ButtonWidget>("START_INFO_VIDEO_BUTTON");
			stopInfoVideoButton = widget.Get<ButtonWidget>("STOP_INFO_VIDEO_BUTTON");
			stopInfoVideoButton.IsVisible = () => playingVideo == PlayingVideo.Info;
			stopInfoVideoButton.OnClick = () => StopVideo(videoPlayer);

			var allPreviews = new List<MapPreview>();
			missionList.RemoveChildren();

			// Add a group for each campaign
			if (modData.Manifest.Missions.Length > 0)
			{
				var stringPool = new HashSet<string>(); // Reuse common strings in YAML
				var yaml = MiniYaml.Merge(modData.Manifest.Missions.Select(
					m => MiniYaml.FromStream(modData.DefaultFileSystem.Open(m), m, stringPool: stringPool)));

				foreach (var kv in yaml)
				{
					var missionMapPaths = kv.Value.Nodes.Select(n => n.Key).ToList();

					var previews = modData.MapCache
						.Where(p => p.Class == MapClassification.System && p.Status == MapStatus.Available)
						.Select(p => new
						{
							Preview = p,
							Index = missionMapPaths.IndexOf(Path.GetFileName(p.Path))
						})
						.Where(x => x.Index != -1)
						.OrderBy(x => x.Index)
						.Select(x => x.Preview)
						.ToList();

					if (previews.Count != 0)
					{
						CreateMissionGroup(kv.Key, previews, onExit);
						allPreviews.AddRange(previews);
					}
				}
			}

			// Add an additional group for loose missions
			var loosePreviews = modData.MapCache
				.Where(p => p.Status == MapStatus.Available &&
					p.Visibility.HasFlag(MapVisibility.MissionSelector) &&
					!allPreviews.Any(a => a.Uid == p.Uid))
				.ToList();

			if (loosePreviews.Count != 0)
			{
				CreateMissionGroup("Missions", loosePreviews, onExit);
				allPreviews.AddRange(loosePreviews);
			}

			if (allPreviews.Count > 0)
			{
				var uid = modData.MapCache.GetUpdatedMap(initialMap);
				var map = uid == null ? null : modData.MapCache[uid];
				if (map != null && map.Visibility.HasFlag(MapVisibility.MissionSelector))
				{
					SelectMap(map);
					missionList.ScrollToSelectedItem();
				}
				else
					SelectMap(allPreviews[0]);
			}

			// Preload map preview to reduce jank
			new Thread(() =>
			{
				foreach (var p in allPreviews)
					p.GetMinimap();
			}).Start();

			var startButton = widget.Get<ButtonWidget>("STARTGAME_BUTTON");
			startButton.OnClick = () => StartMissionClicked(onExit);
			startButton.IsDisabled = () => selectedMap == null;

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				showBriefing = false;
				StopVideo(videoPlayer);
				Ui.CloseWindow();
				onExit();
			};
		}

		void OnGameStart()
		{
			Ui.CloseWindow();

			DiscordService.UpdateStatus(DiscordState.PlayingCampaign);

			onStart();
		}

		bool disposed;
		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				Game.BeforeGameStart -= OnGameStart;
			}

			base.Dispose(disposing);
		}

		void CreateMissionGroup(string title, IEnumerable<MapPreview> previews, Action onExit)
		{
			var header = ScrollItemWidget.Setup(headerTemplate, () => false, () => { });
			header.Get<LabelWidget>("LABEL").GetText = () => title;
			missionList.AddChild(header);

			foreach (var preview in previews)
			{
				var item = ScrollItemWidget.Setup(template,
					() => selectedMap != null && selectedMap.Uid == preview.Uid,
					() => SelectMap(preview),
					() => StartMissionClicked(onExit));

				var label = item.Get<LabelWithTooltipWidget>("TITLE");
				WidgetUtils.TruncateLabelToTooltip(label, preview.Title);

				missionList.AddChild(item);
			}
		}

		void SelectMap(MapPreview preview)
		{
			selectedMap = preview;
			showBriefing = false;

			// Loaded right away: RebuildOptions needs WorldActorInfo too, and a background
			// load made the buttons blink while switching missions.
			var missionData = preview.WorldActorInfo?.TraitInfoOrDefault<MissionDataInfo>();

			var briefingVideo = missionData?.BriefingVideo;
			var briefingVideoVisible = briefingVideo != null;

			var infoVideo = missionData?.BackgroundVideo;
			var infoVideoVisible = infoVideo != null;

			var briefing = missionData == null ? null :
				preview.TryGetMessage(missionData.Briefing, out var translation) ? translation : missionData.Briefing;

			hasBriefing = !string.IsNullOrWhiteSpace(briefing);
			var wrapped = hasBriefing ? WidgetUtils.WrapText(briefing, description.Bounds.Width, descriptionFont) : "";
			description.GetText = () => wrapped;
			description.Bounds.Height = hasBriefing ? descriptionFont.Measure(wrapped).Y : 0;
			briefingPanel.Layout.AdjustChildren();

			startBriefingVideoButton.IsVisible = () => briefingVideoVisible && playingVideo != PlayingVideo.Briefing;
			startBriefingVideoButton.OnClick = () => PlayVideo(videoPlayer, briefingVideo, PlayingVideo.Briefing);

			startInfoVideoButton.IsVisible = () => infoVideoVisible && playingVideo != PlayingVideo.Info;
			startInfoVideoButton.OnClick = () => PlayVideo(videoPlayer, infoVideo, PlayingVideo.Info);

			RebuildOptions();
		}

		void RebuildOptions()
		{
			if (selectedMap == null || selectedMap.WorldActorInfo == null)
				return;

			missionOptions.Clear();
			optionsPanel.RemoveChildren();

			var allOptions = selectedMap.PlayerActorInfo.TraitInfos<ILobbyOptions>()
					.Concat(selectedMap.WorldActorInfo.TraitInfos<ILobbyOptions>())
					.SelectMany(t => t.LobbyOptions(selectedMap))
					.Where(o => o.IsVisible)
					.OrderBy(o => o.DisplayOrder).ToArray();

			BuildOptions(allOptions);
		}

		// The panel doesn't scroll, so rows are stacked by hand.
		void AddOptionsRow(Widget row)
		{
			row.Bounds.Y = optionsPanel.Children.Count > 0 ? optionsPanel.Children[^1].Bounds.Bottom : 5;
			optionsPanel.AddChild(row);
		}

		static int OrderIndex(string[] order, string id)
		{
			var index = Array.IndexOf(order, id);
			return index < 0 ? order.Length : index;
		}

		void SetMapDifficulty(LobbyOption option)
		{
			selectedDifficulty ??= option.DefaultValue;
			if (option.Values.ContainsKey(selectedDifficulty))
				missionOptions[option.Id] = selectedDifficulty;
			else
				missionOptions[option.Id] = option.DefaultValue;
		}

		void SetMapSpeed(LobbyOption option)
		{
			selectedGameSpeed ??= option.DefaultValue;
			if (option.Values.ContainsKey(selectedGameSpeed))
				missionOptions[option.Id] = selectedGameSpeed;
			else
				missionOptions[option.Id] = option.DefaultValue;
		}

		void OnOptionSelected(string optionId, string value)
		{
			// Only remember when the user manually changes the value
			if (optionId == "difficulty")
				selectedDifficulty = value;
			else if (optionId == "gamespeed")
				selectedGameSpeed = value;

			missionOptions[optionId] = value;
		}

		void BuildOptions(LobbyOption[] allOptions)
		{
			// OrderBy is stable, so options not listed keep their DisplayOrder.
			foreach (var option in allOptions.Where(o => o is not LobbyBooleanOption).OrderBy(o => OrderIndex(DropdownOrder, o.Id)))
			{
				if (option.Id == "difficulty")
					SetMapDifficulty(option);
				else if (option.Id == "gamespeed")
					SetMapSpeed(option);
				else
					missionOptions[option.Id] = option.DefaultValue;

				var row = dropdownRowTemplate.Clone();
				SetupDropdown(row.Get<DropDownButtonWidget>("DROPDOWN"), option);
				row.Get<LabelWidget>("DESC").GetText = () => option.Name + ":";
				AddOptionsRow(row);
			}

			Widget checkboxRow = null;
			var checkboxColumns = new Queue<CheckboxWidget>();
			foreach (var option in allOptions.Where(o => o is LobbyBooleanOption).OrderBy(o => OrderIndex(CheckboxOrder, o.Id)))
			{
				missionOptions[option.Id] = option.DefaultValue;

				if (checkboxColumns.Count == 0)
				{
					checkboxRow = checkboxRowTemplate.Clone();
					foreach (var child in checkboxRow.Children)
						if (child is CheckboxWidget childCheckbox)
							checkboxColumns.Enqueue(childCheckbox);

					AddOptionsRow(checkboxRow);
				}

				var checkbox = checkboxColumns.Dequeue();

				checkbox.GetText = () => option.Name;
				if (option.Description != null)
				{
					var (text, desc) = LobbyUtils.SplitOnFirstToken(option.Description);
					checkbox.GetTooltipText = () => text;
					checkbox.GetTooltipDesc = () => desc;
				}

				checkbox.IsVisible = () => true;
				checkbox.IsChecked = () => missionOptions[option.Id] == "True";
				checkbox.IsDisabled = () => option.IsLocked;
				checkbox.OnClick = () =>
				{
					if (missionOptions[option.Id] == "True")
						missionOptions[option.Id] = "False";
					else
						missionOptions[option.Id] = "True";
				};
			}
		}

		void SetupDropdown(DropDownButtonWidget dropdown, LobbyOption option)
		{
			dropdown.GetText = () =>
			{
				if (option.Values.TryGetValue(missionOptions[option.Id], out var value))
					return value;

				return FluentProvider.GetMessage(NotAvailable);
			};

			if (option.Description != null)
			{
				var (text, desc) = LobbyUtils.SplitOnFirstToken(option.Description);
				dropdown.GetTooltipText = () => text;
				dropdown.GetTooltipDesc = () => desc;
			}

			dropdown.IsVisible = () => true;
			dropdown.IsDisabled = () => option.IsLocked;

			dropdown.OnMouseDown = _ =>
			{
				ScrollItemWidget SetupItem(KeyValuePair<string, string> c, ScrollItemWidget template)
				{
					bool IsSelected() => missionOptions[option.Id] == c.Key;
					void OnClick() => OnOptionSelected(option.Id, c.Key);

					var item = ScrollItemWidget.Setup(template, IsSelected, OnClick);
					item.Get<LabelWidget>("LABEL").GetText = () => c.Value;
					return item;
				}

				dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", option.Values.Count * 30, option.Values, SetupItem);
			};
		}

		float cachedSoundVolume;
		float cachedMusicVolume;
		void MuteSounds()
		{
			cachedSoundVolume = Game.Sound.SoundVolume;
			cachedMusicVolume = Game.Sound.MusicVolume;
			Game.Sound.SoundVolume = Game.Sound.MusicVolume = 0;
		}

		void UnMuteSounds()
		{
			if (cachedSoundVolume > 0)
				Game.Sound.SoundVolume = cachedSoundVolume;

			if (cachedMusicVolume > 0)
				Game.Sound.MusicVolume = cachedMusicVolume;
		}

		void PlayVideo(VideoPlayerWidget player, string video, PlayingVideo pv, Action onComplete = null)
		{
			if (!modData.DefaultFileSystem.Exists(video))
			{
				ConfirmationDialogs.ButtonPrompt(modData,
					title: NoVideoTitle,
					text: NoVideoPrompt,
					onCancel: () => { },
					cancelText: NoVideoCancel);
			}
			else
			{
				StopVideo(player);

				showBriefing = false;
				playingVideo = pv;
				player.LoadAndPlay(video);

				if (player.Video == null)
				{
					StopVideo(player);

					ConfirmationDialogs.ButtonPrompt(modData,
						title: CantPlayTitle,
						text: CantPlayPrompt,
						onCancel: () => { },
						cancelText: CantPlayCancel);
				}
				else
				{
					// video playback runs asynchronously
					player.PlayThen(() =>
					{
						StopVideo(player);
						onComplete?.Invoke();
					});

					// Mute other distracting sounds
					MuteSounds();
				}
			}
		}

		void StopVideo(VideoPlayerWidget player)
		{
			if (playingVideo == PlayingVideo.None)
				return;

			UnMuteSounds();
			player.Stop();
			playingVideo = PlayingVideo.None;
		}

		void StartMissionClicked(Action onExit)
		{
			showBriefing = false;
			StopVideo(videoPlayer);

			// If selected mission becomes unavailable, exit MissionBrowser to refresh
			var map = modData.MapCache.GetUpdatedMap(selectedMap.Uid);
			if (map == null)
			{
				Game.Disconnect();
				Ui.CloseWindow();
				onExit();
				return;
			}

			selectedMap = modData.MapCache[map];
			var orders = new List<Order>();

			foreach (var option in missionOptions)
				orders.Add(Order.Command($"option {option.Key} {option.Value}"));

			orders.Add(Order.Command($"state {Session.ClientState.Ready}"));

			var missionData = selectedMap.WorldActorInfo.TraitInfoOrDefault<MissionDataInfo>();
			var playStartVideo = modData.GetSettings<AccessibilitySettings>().PlayMissionStartVideo;
			if (playStartVideo && missionData != null && missionData.StartVideo != null && modData.DefaultFileSystem.Exists(missionData.StartVideo))
			{
				// The screen stays black after the fade while the mission loads.
				void StartMission()
				{
					// Stop the menu music first, or it can be heard for a moment while the mission loads.
					Game.Sound.StopMusic();
					UnMuteSounds();
					playingVideo = PlayingVideo.None;
					Game.CreateAndStartLocalServer(selectedMap.Uid, orders);
				}

				// Mute only once the video sound has started: it takes the sound volume at that moment.
				playingVideo = PlayingVideo.GameStart;
				if (fullscreenVideoPlayer.Play(missionData.StartVideo, StartMission))
					MuteSounds();
				else
					StartMission();
			}
			else
				Game.CreateAndStartLocalServer(selectedMap.Uid, orders);
		}
	}
}
