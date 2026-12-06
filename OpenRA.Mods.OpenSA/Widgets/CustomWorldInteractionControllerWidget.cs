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

using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets
{
	// Falls back to the in-game cursor instead of the menu cursor while drag-selecting over the world.
	public class CustomWorldInteractionControllerWidget : WorldInteractionControllerWidget
	{
		readonly string worldDefaultCursor = ChromeMetrics.Get<string>("WorldDefaultCursor");

		[ObjectCreator.UseCtor]
		public CustomWorldInteractionControllerWidget(World world, WorldRenderer worldRenderer)
			: base(world, worldRenderer) { }

		public override string GetCursor(int2 screenPos)
		{
			return base.GetCursor(screenPos) ?? worldDefaultCursor;
		}
	}
}
