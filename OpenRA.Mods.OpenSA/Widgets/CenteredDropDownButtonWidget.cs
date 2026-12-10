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

namespace OpenRA.Mods.OpenSA.Widgets
{
	// Centers the text over the whole button instead of only the part left of the arrow.
	public class CenteredDropDownButtonWidget : DropDownButtonWidget
	{
		[ObjectCreator.UseCtor]
		public CenteredDropDownButtonWidget(ModData modData)
			: base(modData) { }

		protected CenteredDropDownButtonWidget(CenteredDropDownButtonWidget widget)
			: base(widget) { }

		public override int UsableWidth => Bounds.Width;

		public override CenteredDropDownButtonWidget Clone() { return new CenteredDropDownButtonWidget(this); }
	}
}
