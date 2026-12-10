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
using System.Text.RegularExpressions;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	// Plays the in-game chat line sounds, using a separate sound for successful cheat lines.
	// IngameChatLogic's own ChatLineSound must be silenced on the same widget.
	public class CheatChatSoundLogic : ChromeLogic, INotificationHandler<TextNotification>
	{
		const string DebugPrefix = "Debug";
		const string Placeholder = "\u0001";

		static readonly string[] CheatMessages =
		[
			"notification-cheat-used",
			"notification-cheat-enabled",
			"notification-cheat-disabled",
		];

		readonly Ruleset modRules;
		readonly World world;
		readonly string chatLineSound = ChromeMetrics.Get<string>("ChatLineSound");
		readonly string cheatSound;
		readonly Regex[] cheatPatterns;

		[ObjectCreator.UseCtor]
		public CheatChatSoundLogic(World world, ModData modData, Dictionary<string, MiniYaml> logicArgs)
		{
			modRules = modData.DefaultRules;
			this.world = world;

			if (logicArgs.TryGetValue("CheatSound", out var yaml))
				cheatSound = yaml.Value;

			// Turn the localized cheat messages into patterns with wildcards in place of their arguments.
			cheatPatterns = CheatMessages
				.Select(key => FluentProvider.GetMessage(key, "cheat", Placeholder, "player", Placeholder, "suffix", Placeholder))
				.Select(m => new Regex("^" + string.Join(".*", m.Split(Placeholder).Select(Regex.Escape)) + "$", RegexOptions.Singleline))
				.ToArray();
		}

		bool IsCheatLine(TextNotification notification)
		{
			return notification.ClientId == TextNotificationsManager.SystemClientId &&
				notification.Pool == TextNotificationPool.System &&
				notification.Prefix == DebugPrefix &&
				cheatPatterns.Any(p => p.IsMatch(notification.Text));
		}

		void INotificationHandler<TextNotification>.Handle(TextNotification notification)
		{
			// Mirror IngameChatLogic's filtering so only lines it shows make a sound.
			if (notification.Pool != TextNotificationPool.Chat &&
				notification.Pool != TextNotificationPool.System &&
				notification.Pool != TextNotificationPool.Mission)
				return;

			var isSystem = notification.ClientId == TextNotificationsManager.SystemClientId;
			if (!isSystem && TextNotificationsManager.MutedPlayers[notification.ClientId])
				return;

			if (!isSystem && Game.Settings.Game.HideReplayChat && world.IsReplay)
				return;

			var sound = cheatSound != null && IsCheatLine(notification) ? cheatSound : chatLineSound;
			Game.Sound.PlayNotification(modRules, null, "Sounds", sound, null);
		}
	}
}
