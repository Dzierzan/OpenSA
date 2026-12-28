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

using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits
{
	[Desc("Wanders around aimlessly while idle. Picks the distance at random from a list of radiuses and can play a sound when the actor moves.")]
	public class CustomWandersInfo : ConditionalTraitInfo, Requires<IMoveInfo>
	{
		[Desc("Possible move radiuses (in cells). One is picked for every wander.")]
		public readonly ImmutableArray<int> WanderMoveRadius = [1];

		[Desc("Chance of each entry in WanderMoveRadius, in the same order. Needs exactly one share per radius.",
			"Shares are relative to their sum, so they don't have to add up to 100.",
			"Leave empty to give every radius a share of 50, which makes them equally likely.")]
		public readonly ImmutableArray<int> WanderMoveRadiusShares = [];

		[Desc("Number of ticks to wait before decreasing the effective move radius.")]
		public readonly int ReduceMoveRadiusDelay = 5;

		[Desc("Minimum amount of ticks the actor will sit idly before starting to wander.")]
		public readonly int MinMoveDelay = 0;

		[Desc("Maximum amount of ticks the actor will sit idly before starting to wander.")]
		public readonly int MaxMoveDelay = 0;

		[Desc("The terrain types that this actor should avoid wandering on to.")]
		public readonly FrozenSet<string> AvoidTerrainTypes = [];

		[Desc("Sounds to play when the actor starts to move, picked at random. Leave empty for no sound.")]
		public readonly ImmutableArray<string> Sounds = [];

		[Desc("Do the sounds play under shroud or fog.")]
		public readonly bool AudibleThroughFog = false;

		public override object Create(ActorInitializer init) { return new CustomWanders(init.Self, this); }

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);

			var radiuses = WanderMoveRadius.Length;
			var shares = WanderMoveRadiusShares.Length;
			var prefix = $"{GetType().Name[..^4]} on actor `{ai.Name}`: ";

			if (radiuses == 0)
				throw new YamlException(prefix + "WanderMoveRadius needs at least one value.");

			if (WanderMoveRadius.Any(r => r < 1))
				throw new YamlException(prefix + "every WanderMoveRadius value must be 1 or more.");

			if (shares > 0 && shares != radiuses)
				throw new YamlException(prefix + $"WanderMoveRadius has {radiuses} value(s), but WanderMoveRadiusShares has {shares}. " +
					"Set exactly one share per radius, or remove WanderMoveRadiusShares to make every radius equally likely.");

			if (shares > 0 && (WanderMoveRadiusShares.Any(s => s < 0) || WanderMoveRadiusShares.All(s => s == 0)))
				throw new YamlException(prefix + "WanderMoveRadiusShares can't be negative and at least one must be above 0.");

			if (ReduceMoveRadiusDelay < 1)
				throw new YamlException(prefix + "ReduceMoveRadiusDelay must be 1 or more.");

			if (MaxMoveDelay < MinMoveDelay)
				throw new YamlException(prefix + "MaxMoveDelay can't be lower than MinMoveDelay.");
		}
	}

	public class CustomWanders : ConditionalTrait<CustomWandersInfo>, INotifyIdle, INotifyBecomingIdle, INotifyMoving
	{
		protected readonly IMove Move;
		readonly IMoveInfo moveInfo;

		int countdown;
		int ticksIdle;
		int effectiveMoveRadius;

		// Wander move that has not played its sound yet
		Activity pendingMove;

		public CustomWanders(Actor self, CustomWandersInfo info)
			: base(info)
		{
			Move = self.Trait<IMove>();
			moveInfo = self.Info.TraitInfo<IMoveInfo>();
			PrepareNextWander(self);
		}

		void PrepareNextWander(Actor self)
		{
			var random = self.World.SharedRandom;
			countdown = random.Next(Info.MinMoveDelay, Info.MaxMoveDelay);
			ticksIdle = 0;

			var index = Info.WanderMoveRadiusShares.Length > 0
				? random.PickWeighted(Info.WanderMoveRadiusShares.AsSpan())
				: random.Next(Info.WanderMoveRadius.Length);

			effectiveMoveRadius = Info.WanderMoveRadius[index];
		}

		void INotifyBecomingIdle.OnBecomingIdle(Actor self)
		{
			pendingMove = null;
			PrepareNextWander(self);
		}

		void INotifyIdle.TickIdle(Actor self)
		{
			if (IsTraitDisabled)
				return;

			if (--countdown > 0)
				return;

			var targetCell = PickTargetLocation(self);
			if (!targetCell.HasValue)
				return;

			pendingMove = CreateWanderActivity(self, targetCell.Value);
			self.QueueActivity(pendingMove);
		}

		protected virtual Activity CreateWanderActivity(Actor self, CPos targetCell)
		{
			return Move.MoveTo(targetCell, targetLineColor: moveInfo.GetTargetLineColor());
		}

		CPos? PickTargetLocation(Actor self)
		{
			var map = self.World.Map;
			var facing = new WAngle(self.World.SharedRandom.Next(1024));
			var target = self.CenterPosition + new WVec(0, -1024 * effectiveMoveRadius, 0).Rotate(WRot.FromYaw(facing));
			var targetCell = map.CellContaining(target);

			// Try again next tick, with a smaller radius if there is no valid cell for a while
			if (!map.Contains(targetCell))
			{
				if (++ticksIdle % Info.ReduceMoveRadiusDelay == 0 && effectiveMoveRadius > 1)
					effectiveMoveRadius--;

				return null;
			}

			if (Info.AvoidTerrainTypes.Contains(map.GetTerrainInfo(targetCell).Type))
				return null;

			return targetCell;
		}

		void INotifyMoving.MovementTypeChanged(Actor self, MovementType type)
		{
			if (pendingMove == null || !type.HasMovementType(MovementType.Horizontal))
				return;

			// Another order may have replaced the wander before the actor set off
			var isWandering = self.CurrentActivity == pendingMove && !pendingMove.IsCanceling;
			pendingMove = null;

			if (!isWandering || Info.Sounds.Length == 0)
				return;

			var pos = self.CenterPosition;
			if (Info.AudibleThroughFog || (!self.World.ShroudObscures(pos) && !self.World.FogObscures(pos)))
				Game.Sound.Play(SoundType.World, Info.Sounds, self.World, pos);
		}
	}
}
