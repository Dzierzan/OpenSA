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
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Radar
{
	[Desc("Draws colonies as a solid square on the minimap. While producing, the inner ring takes RingColor",
		"and a segment in the owner's color steps around it clockwise, in sync for all colonies.")]
	public class CustomAppearsOnRadarInfo : TraitInfo
	{
		public readonly CVec Offset = CVec.Zero;

		[Desc("Ticks the bright segment stays in place before stepping on.")]
		public readonly int StepTicks = 5;

		[Desc("Number of ring cells lit at once. The segment advances by this many cells each step.")]
		public readonly int SegmentLength = 2;

		[Desc("Color of the inner ring while producing.")]
		public readonly Color RingColor = Color.FromArgb(0, 0, 255);

		public override object Create(ActorInitializer init)
		{
			return new CustomAppearsOnRadar(init.Self, this);
		}
	}

	public class CustomAppearsOnRadar : INotifyCreated, IRadarSignature
	{
		// Clockwise from the top left corner of the 4x4 ring inside the 6x6 square.
		static readonly CVec[] RingCells =
		[
			new(1, 1), new(2, 1), new(3, 1), new(4, 1),
			new(4, 2), new(4, 3), new(4, 4), new(3, 4),
			new(2, 4), new(1, 4), new(1, 3), new(1, 2)
		];

		readonly IEnumerable<ProductionQueue> productionQueues;
		readonly CustomAppearsOnRadarInfo info;

		IRadarColorModifier modifier;
		bool isLarge;

		public CustomAppearsOnRadar(Actor self, CustomAppearsOnRadarInfo info)
		{
			productionQueues = self.TraitsImplementing<ProductionQueue>();
			this.info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			modifier = self.TraitsImplementing<IRadarColorModifier>().FirstOrDefault();
			var dim = self.TraitOrDefault<Building>()?.Info.Dimensions ?? new CVec(0, 0);
			isLarge = dim.X == 6 && dim.Y == 6;
		}

		void IRadarSignature.PopulateRadarSignatureCells(Actor self, List<(CPos Cell, Color Color)> destinationBuffer)
		{
			var color = self.OwnerColor();
			if (modifier != null)
				color = modifier.RadarColorOverride(self, color);

			if (!isLarge)
			{
				destinationBuffer.Add((self.Location, color));
				return;
			}

			var isProducing = productionQueues.Any(queue => queue.AllQueued().Any());

			// Driven by the world clock so every producing colony animates in step.
			var segment = Math.Max(1, info.SegmentLength);
			var steps = Math.Max(1, RingCells.Length / segment);
			var first = (self.World.WorldTick / Math.Max(1, info.StepTicks)) % steps * segment;

			for (var y = 0; y < 6; y++)
			{
				for (var x = 0; x < 6; x++)
				{
					var cell = new CVec(x, y);
					var cellColor = color;

					var ringIndex = isProducing ? Array.IndexOf(RingCells, cell) : -1;
					if (ringIndex >= 0 && (ringIndex - first + RingCells.Length) % RingCells.Length >= segment)
						cellColor = info.RingColor;

					destinationBuffer.Add((self.Location + cell + info.Offset, cellColor));
				}
			}
		}
	}
}
