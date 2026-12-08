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

using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;

namespace OpenRA.Mods.OpenSA.Traits.Colony
{
	[Desc("Production that keeps the exit free. Units produced onto a rally point on the exit cell walk on to the nearest free cell, " +
		"and busy friendly units standing on an exit are moved aside.")]
	public class ColonyProductionInfo : ProductionInfo
	{
		[Desc("How many cells around the exit to search for a free cell.")]
		public readonly int SearchRadius = 4;

		[Desc("Ticks to wait between attempts to move units off a blocked exit.")]
		public readonly int ClearExitInterval = 25;

		public override object Create(ActorInitializer init) { return new ColonyProduction(init, this); }
	}

	public class ColonyProduction : Production, INotifyProduction
	{
		readonly ColonyProductionInfo info;
		RallyPoint rallyPoint;
		CVec dimensions;
		int nextClearTick;

		public ColonyProduction(ActorInitializer init, ColonyProductionInfo info)
			: base(init, info)
		{
			this.info = info;
		}

		protected override void Created(Actor self)
		{
			rallyPoint = self.TraitOrDefault<RallyPoint>();
			dimensions = self.Info.TraitInfoOrDefault<BuildingInfo>()?.Dimensions ?? new CVec(1, 1);
			base.Created(self);
		}

		public override bool Produce(Actor self, ActorInfo producee, string productionType, TypeDictionary inits, int refundableValue)
		{
			if (base.Produce(self, producee, productionType, inits, refundableValue))
				return true;

			if (IsTraitDisabled || IsTraitPaused || self.World.WorldTick < nextClearTick)
				return false;

			nextClearTick = self.World.WorldTick + info.ClearExitInterval;
			foreach (var exit in self.Exits(productionType))
				MoveBlockersAside(self, self.Location + exit.Info.ExitCell);

			return false;
		}

		// The engine only nudges idle units off an exit, so a unit that is shooting blocks it forever
		void MoveBlockersAside(Actor self, CPos exitCell)
		{
			foreach (var blocker in self.World.ActorMap.GetActorsAt(exitCell).ToList())
			{
				if (blocker == self || blocker.IsIdle || !self.Owner.IsAlliedWith(blocker.Owner))
					continue;

				var mobile = blocker.TraitOrDefault<Mobile>();
				if (mobile == null || mobile.IsTraitDisabled || mobile.IsTraitPaused || mobile.IsImmovable || mobile.IsLeaving())
					continue;

				var cell = FindFreeCell(self, mobile, exitCell);
				if (cell != null)
					blocker.QueueActivity(false, mobile.MoveTo(cell.Value));
			}
		}

		void INotifyProduction.UnitProduced(Actor self, Actor other, CPos exit)
		{
			// Only the default rally point sits on the exit cell, a unit left standing there blocks the next one
			if (rallyPoint != null && rallyPoint.Path.Count > 0 && rallyPoint.Path[^1] != exit)
				return;

			var mobile = other.TraitOrDefault<Mobile>();
			if (mobile == null)
				return;

			var cell = FindFreeCell(self, mobile, exit);
			if (cell != null)
				other.QueueActivity(true, mobile.MoveTo(cell.Value));
		}

		// Nearest free cell to the exit, outside the colony's area so units don't overlap its walls
		CPos? FindFreeCell(Actor self, Mobile mobile, CPos exitCell)
		{
			var topLeft = self.Location;
			var center = self.CenterPosition;
			var map = self.World.Map;

			var cells = map.FindTilesInAnnulus(exitCell, 1, info.SearchRadius)
				.Where(c => !InsideColony(c, topLeft) && mobile.CanEnterCell(c) && mobile.CanStayInCell(c))
				.OrderBy(c => (c - exitCell).LengthSquared)
				.ThenByDescending(c => (map.CenterOfCell(c) - center).HorizontalLengthSquared);

			foreach (var c in cells)
				return c;

			return null;
		}

		bool InsideColony(CPos cell, CPos topLeft)
		{
			return cell.X >= topLeft.X && cell.X < topLeft.X + dimensions.X
				&& cell.Y >= topLeft.Y && cell.Y < topLeft.Y + dimensions.Y;
		}
	}
}
