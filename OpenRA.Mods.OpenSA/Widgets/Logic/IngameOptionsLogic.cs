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
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.OpenSA.Traits.Player;
using OpenRA.Mods.OpenSA.Traits.World;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	// Engine copy of LobbyOptionsLogic for the ingame menu. The options can be changed once a mission is over.
	// The server no longer accepts option orders then, so the local lobby info is changed directly:
	// Restart sends it to the new server and Next Mission reads its options from it.
	// The game speed can also be changed while playing, which sends an order so that it changes for everyone.
	public class IngameOptionsLogic : ChromeLogic
	{
		[FluentReference]
		const string NotAvailable = "label-not-available";

		[ObjectCreator.UseCtor]
		public IngameOptionsLogic(Widget widget, World world, Func<MapPreview> getMap)
		{
			var panel = (ScrollPanelWidget)widget;
			var container = widget.Get("LOBBY_OPTIONS");
			var checkboxRowTemplate = container.Get("CHECKBOX_ROW_TEMPLATE");
			var dropdownRowTemplate = container.Get("DROPDOWN_ROW_TEMPLATE");
			container.RemoveChildren();
			container.Bounds.Height = 0;

			var map = getMap();
			if (map.WorldActorInfo == null)
				return;

			var states = world.LobbyInfo.GlobalSettings.LobbyOptions;
			var allOptions = MissionList.GetOptions(map)
				.Where(o => o.IsVisible && states.ContainsKey(o.Id))
				.OrderBy(o => o.DisplayOrder)
				.ToArray();

			var isMission = MissionList.IsPlayingMission(world);
			var speedManager = world.WorldActor.Trait<GameSpeedManager>();
			bool IsLiveSpeed(LobbyOption option) => option.Id == GameSpeedManager.OptionId && speedManager.CanChangeSpeed();
			bool IsDisabled(LobbyOption option) => !IsLiveSpeed(option) && (!isMission || !world.IsGameOver || states[option.Id].IsLocked);

			void SetValue(LobbyOption option, string value)
			{
				if (IsLiveSpeed(option))
				{
					world.IssueOrder(new Order(GameSpeedOrders.Set, world.LocalPlayer.PlayerActor, false) { TargetString = value });
					return;
				}

				// The game may have ended while the dropdown was open.
				if (IsDisabled(option))
					return;

				var state = states[option.Id];
				state.Value = state.PreferredValue = value;
			}

			Widget AddRow(Widget template)
			{
				var row = template.Clone();
				row.Bounds.Y = container.Bounds.Height;
				container.Bounds.Height += row.Bounds.Height;
				container.AddChild(row);
				return row;
			}

			var checkboxes = new Queue<CheckboxWidget>();
			foreach (var option in allOptions.Where(o => o is LobbyBooleanOption))
			{
				if (checkboxes.Count == 0)
					checkboxes = new Queue<CheckboxWidget>(AddRow(checkboxRowTemplate).Children.OfType<CheckboxWidget>());

				var checkbox = checkboxes.Dequeue();
				SetupTooltip(checkbox, option);
				checkbox.GetText = () => option.Name;
				checkbox.IsVisible = () => true;
				checkbox.IsChecked = () => states[option.Id].IsEnabled;
				checkbox.IsDisabled = () => IsDisabled(option);
				checkbox.OnClick = () => SetValue(option, (!states[option.Id].IsEnabled).ToString());
			}

			Widget dropdownRow = null;
			var dropdowns = new Queue<DropDownButtonWidget>();
			foreach (var option in allOptions.Where(o => o is not LobbyBooleanOption))
			{
				if (dropdowns.Count == 0)
				{
					dropdownRow = AddRow(dropdownRowTemplate);
					dropdowns = new Queue<DropDownButtonWidget>(dropdownRow.Children.OfType<DropDownButtonWidget>());
				}

				var dropdown = dropdowns.Dequeue();
				SetupTooltip(dropdown, option);
				var notAvailable = FluentProvider.GetMessage(NotAvailable);
				dropdown.GetText = () => option.Values.TryGetValue(states[option.Id].Value, out var label) ? label : notAvailable;
				dropdown.IsVisible = () => true;
				dropdown.IsDisabled = () => IsDisabled(option);
				dropdown.OnMouseDown = _ =>
				{
					ScrollItemWidget SetupItem(KeyValuePair<string, string> c, ScrollItemWidget template)
					{
						var item = ScrollItemWidget.Setup(template, () => states[option.Id].Value == c.Key, () => SetValue(option, c.Key));
						item.Get<LabelWidget>("LABEL").GetText = () => c.Value;
						return item;
					}

					dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", option.Values.Count * 30, option.Values, SetupItem);
				};

				var description = dropdownRow.GetOrNull<LabelWidget>(dropdown.Id + "_DESC");
				if (description != null)
				{
					description.GetText = () => option.Name + ":";
					description.IsVisible = () => true;
				}
			}

			panel.ContentHeight = container.Bounds.Y + container.Bounds.Height;
			panel.ScrollToTop();
		}

		static void SetupTooltip(ButtonWidget button, LobbyOption option)
		{
			if (option.Description == null)
				return;

			var (text, desc) = LobbyUtils.SplitOnFirstToken(option.Description);
			button.GetTooltipText = () => text;
			button.GetTooltipDesc = () => desc;
		}
	}
}
