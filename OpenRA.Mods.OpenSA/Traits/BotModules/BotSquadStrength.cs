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

using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.BotModules
{
	[Desc("How strong the AI considers this unit when it decides if a colony has gathered a big enough squad.",
		"Units without this trait count as 0.")]
	public class BotSquadStrengthInfo : TraitInfo<BotSquadStrength>
	{
		[FieldLoader.Require]
		public readonly int Strength = 0;
	}

	public class BotSquadStrength { }
}
