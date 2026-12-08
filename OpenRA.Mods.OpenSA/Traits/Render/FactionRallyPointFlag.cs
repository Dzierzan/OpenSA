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
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Render
{
	[Desc("Draws the rally point flag of the owner's faction instead of RallyPoint's own flag.")]
	public class FactionRallyPointFlagInfo : TraitInfo, Requires<RallyPointInfo>
	{
		public readonly string Image = "rallypoint";

		[Desc("Flag sequence per faction internal name.")]
		public readonly Dictionary<string, string> FlagSequences = [];

		[Desc("Used when the owner's faction has no entry in FlagSequences. Leave empty to draw no flag.")]
		public readonly string DefaultFlagSequence = null;

		[PaletteReference]
		public readonly string Palette = "rallyflags";

		public override object Create(ActorInitializer init) { return new FactionRallyPointFlag(this); }
	}

	public class FactionRallyPointFlag : INotifyCreated, INotifyAddedToWorld, INotifyRemovedFromWorld
	{
		readonly FactionRallyPointFlagInfo info;
		FactionRallyPointFlagEffect effect;

		public FactionRallyPointFlag(FactionRallyPointFlagInfo info)
		{
			this.info = info;
		}

		void INotifyCreated.Created(Actor self)
		{
			effect = new FactionRallyPointFlagEffect(self, self.Trait<RallyPoint>(), info);
		}

		void INotifyAddedToWorld.AddedToWorld(Actor self)
		{
			self.World.AddFrameEndTask(w => w.Add(effect));
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self)
		{
			self.World.AddFrameEndTask(w => w.Remove(effect));
		}
	}

	sealed class FactionRallyPointFlagEffect : IEffect, IEffectAboveShroud
	{
		readonly Actor building;
		readonly RallyPoint rallyPoint;
		readonly FactionRallyPointFlagInfo info;
		readonly Animation flag;
		string sequence;

		public FactionRallyPointFlagEffect(Actor building, RallyPoint rallyPoint, FactionRallyPointFlagInfo info)
		{
			this.building = building;
			this.rallyPoint = rallyPoint;
			this.info = info;
			flag = new Animation(building.World, info.Image);
		}

		// Follows the owner, so a captured colony shows its new owner's flag
		string CurrentSequence()
		{
			var faction = building.Owner.Faction.InternalName;
			return info.FlagSequences.TryGetValue(faction, out var s) ? s : info.DefaultFlagSequence;
		}

		void IEffect.Tick(OpenRA.World world)
		{
			var wanted = CurrentSequence();
			if (wanted != sequence)
			{
				sequence = wanted;
				if (sequence != null)
					flag.PlayRepeating(sequence);
			}
			else if (sequence != null)
				flag.Tick();

			if (!building.IsInWorld || building.IsDead)
				world.AddFrameEndTask(w => w.Remove(this));
		}

		IEnumerable<IRenderable> IEffect.Render(WorldRenderer wr) { return SpriteRenderable.None; }

		IEnumerable<IRenderable> IEffectAboveShroud.RenderAboveShroud(WorldRenderer wr)
		{
			if (sequence == null || !building.IsInWorld || !building.Owner.IsAlliedWith(building.World.LocalPlayer))
				return SpriteRenderable.None;

			if (!building.World.Selection.Contains(building) || rallyPoint.Path.Count == 0)
				return SpriteRenderable.None;

			var pos = building.World.Map.CenterOfCell(rallyPoint.Path[^1]);
			return flag.Render(pos, wr.Palette(info.Palette));
		}
	}
}
