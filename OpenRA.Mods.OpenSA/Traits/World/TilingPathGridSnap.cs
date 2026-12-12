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
using OpenRA.Mods.Common.MapGenerator;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.OpenSA.Terrain;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.World
{
	[TraitLocation(SystemActors.EditorWorld)]
	[Desc("Moves Path Tiler plans by up to one cell so the tiled path lands on the 2x2 tile grid.")]
	public sealed class TilingPathGridSnapInfo : TraitInfo, Requires<TilingPathToolInfo>
	{
		public override object Create(ActorInitializer init) { return new TilingPathGridSnap(init.Self); }
	}

	public sealed class TilingPathGridSnap : ITickRender
	{
		readonly TilingPathTool tool;
		TilingPathTool.PathPlan checkedPlan;

		public TilingPathGridSnap(Actor self)
		{
			tool = self.Trait<TilingPathTool>();
		}

		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			var plan = tool.Plan;
			if (plan == checkedPlan)
				return;

			checkedPlan = plan;
			var offset = GridOffset(plan, tool.AutoStartDirectionMask);
			if (offset == CVec.Zero)
				return;

			checkedPlan = plan.Moved(offset);
			tool.SetPlan(checkedPlan);
		}

		// Every edge template is entered through the middle of one of its sides: a path heading
		// left or right must start at (even, odd), one heading up or down at (odd, even).
		// The rest of the tiling then follows the grid by itself.
		static CVec GridOffset(TilingPathTool.PathPlan plan, DirectionMask mask)
		{
			if (plan == null || plan.Rallies.Length < 2)
				return CVec.Zero;

			var autoStart = plan.AutoStart(mask);
			if (autoStart == Direction.None)
				return CVec.Zero;

			var direction = autoStart.ToCVec();
			var start = plan.FirstPoint;
			bool wantEvenX, wantEvenY;
			if (direction.X != 0 && direction.Y == 0)
				(wantEvenX, wantEvenY) = (true, false);
			else if (direction.X == 0 && direction.Y != 0)
				(wantEvenX, wantEvenY) = (false, true);
			else
				return CVec.Zero;

			return new CVec(
				TileGrid.IsEven(start.X) == wantEvenX ? 0 : 1,
				TileGrid.IsEven(start.Y) == wantEvenY ? 0 : 1);
		}
	}
}
