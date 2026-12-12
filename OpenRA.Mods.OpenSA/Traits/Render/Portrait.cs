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

using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Render
{
	[Desc("Artwork and description shown in the sidebar portrait area when this actor is hovered or selected.")]
	public class PortraitInfo : TraitInfo<Portrait>, Requires<RenderSpritesInfo>
	{
		[SequenceReference]
		[Desc("Sequence of the actor's image that holds the portrait.")]
		public readonly string Sequence = "portrait";

		[FieldLoader.Require]
		[FluentReference]
		[Desc("Text shown above the portrait, e.g. which faction the actor belongs to.")]
		public readonly string Category = null;

		[Desc("Show the actor's name below the portrait.")]
		public readonly bool ShowName = true;
	}

	public class Portrait { }
}
