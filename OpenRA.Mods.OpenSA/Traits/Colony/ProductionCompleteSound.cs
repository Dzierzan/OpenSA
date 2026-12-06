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

using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Colony
{
	[Desc("Plays a sound to the local player when this actor produces a unit while it is selected.")]
	public class ProductionCompleteSoundInfo : TraitInfo, Requires<ProductionInfo>
	{
		[FieldLoader.Require]
		[Desc("Sound to play when a unit is produced.")]
		public readonly string Sound = null;

		[Desc("Volume modifier for the sound.")]
		public readonly float Volume = 1f;

		public override object Create(ActorInitializer init) { return new ProductionCompleteSound(this); }
	}

	public class ProductionCompleteSound : INotifyProduction
	{
		readonly ProductionCompleteSoundInfo info;

		public ProductionCompleteSound(ProductionCompleteSoundInfo info)
		{
			this.info = info;
		}

		void INotifyProduction.UnitProduced(Actor self, Actor other, CPos exit)
		{
			if (self.Owner != self.World.LocalPlayer || !self.World.Selection.Contains(self))
				return;

			Game.Sound.Play(SoundType.UI, info.Sound, info.Volume);
		}
	}
}
