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

using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets.Logic
{
	public class ActorPortraitLogic : ChromeLogic
	{
		[ObjectCreator.UseCtor]
		public ActorPortraitLogic(Widget widget)
		{
			var portrait = widget.Get<ActorPortraitWidget>("PORTRAIT");

			var category = widget.GetOrNull<LabelWidget>("CATEGORY");
			if (category != null)
				category.GetText = () => portrait.Category;

			var name = widget.GetOrNull<LabelWidget>("NAME");
			if (name != null)
				name.GetText = () => portrait.ActorName;
		}
	}
}
