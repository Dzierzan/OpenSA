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
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	[SettingsModule.YamlNode("Accessibility", shared: false)]
	public class AccessibilitySettings : SettingsModule
	{
		public bool PlayMissionStartVideo = true;
		public bool PlayMissionWinVideo = true;
		public bool ShowControlStats = true;
	}

	public class AccessibilitySettingsLogic : ChromeLogic
	{
		readonly AccessibilitySettings accessibilitySettings;

		[ObjectCreator.UseCtor]
		public AccessibilitySettingsLogic(ModData modData, SettingsLogic settingsLogic, string panelID, string label)
		{
			accessibilitySettings = modData.GetSettings<AccessibilitySettings>();
			settingsLogic.RegisterSettingsPanel(panelID, label, InitPanel, ResetPanel);
		}

		Func<bool> InitPanel(Widget panel)
		{
			var scrollPanel = panel.Get<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");

			SettingsUtils.BindCheckboxPref(panel, "MISSION_START_VIDEO_CHECKBOX", accessibilitySettings, nameof(AccessibilitySettings.PlayMissionStartVideo));
			SettingsUtils.BindCheckboxPref(panel, "MISSION_WIN_VIDEO_CHECKBOX", accessibilitySettings, nameof(AccessibilitySettings.PlayMissionWinVideo));
			SettingsUtils.BindCheckboxPref(panel, "CONTROL_STATS_CHECKBOX", accessibilitySettings, nameof(AccessibilitySettings.ShowControlStats));

			SettingsUtils.AdjustSettingsScrollPanelLayout(scrollPanel);

			return () => false;
		}

		Action ResetPanel(Widget panel)
		{
			var defaults = new AccessibilitySettings();
			return () =>
			{
				accessibilitySettings.PlayMissionStartVideo = defaults.PlayMissionStartVideo;
				accessibilitySettings.PlayMissionWinVideo = defaults.PlayMissionWinVideo;
				accessibilitySettings.ShowControlStats = defaults.ShowControlStats;
			};
		}
	}
}
