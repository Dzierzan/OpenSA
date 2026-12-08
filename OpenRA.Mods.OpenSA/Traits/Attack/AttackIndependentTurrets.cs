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
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits.Attack
{
	[Desc("Every turret listed in Turrets picks and fires at its own target.",
		"A player attack order is fired upon by every turret that can reach it, the other turrets keep choosing their own targets.",
		"Use TurretArmament to measure each turret's range from the turret instead of the actor's center.")]
	public class AttackIndependentTurretsInfo : AttackTurretedInfo
	{
		public override object Create(ActorInitializer init) { return new AttackIndependentTurrets(init.Self, this); }
	}

	public class AttackIndependentTurrets : AttackTurreted, IOverrideAutoTarget
	{
		sealed class TurretState
		{
			public readonly Turreted Turret;
			public readonly Armament[] Armaments;
			public Target Target = Target.Invalid;
			public int NextScanTime;

			public TurretState(Turreted turret, Armament[] armaments)
			{
				Turret = turret;
				Armaments = armaments;
			}
		}

		readonly List<(Activity Activity, Target Target, bool ForceAttack)> queuedOrders = [];

		TurretState[] states = [];
		AutoTarget autoTarget;
		AutoTargetPriority[] targetPriorities = [];

		// Target of the current player attack order, shared by all turrets that can reach it
		Target orderTarget = Target.Invalid;
		bool orderForceAttack;

		Activity lastActivity;
		AttackSource lastActivitySource;
		UnitStance lastStance;
		OpenRA.Player lastOwner;
		bool wasAiming;

		public AttackIndependentTurrets(Actor self, AttackIndependentTurretsInfo info)
			: base(self, info) { }

		protected override void Created(Actor self)
		{
			base.Created(self);

			autoTarget = self.TraitOrDefault<AutoTarget>();
			targetPriorities = self.TraitsImplementing<AutoTargetPriority>().OrderByDescending(p => p.Info.Priority).ToArray();
			states = turrets.Select(t => new TurretState(t, Armaments.Where(a => a.Info.Turret == t.Name).ToArray())).ToArray();
			lastOwner = self.Owner;
			lastStance = CurrentStance();
		}

		UnitStance CurrentStance()
		{
			return autoTarget != null && !autoTarget.IsTraitDisabled ? autoTarget.Stance : UnitStance.HoldFire;
		}

		void ClearTargets(bool clearOrder)
		{
			if (clearOrder)
			{
				orderTarget = Target.Invalid;
				queuedOrders.Clear();
			}

			foreach (var s in states)
				s.Target = Target.Invalid;
		}

		protected override void Tick(Actor self)
		{
			if (self.Owner != lastOwner)
			{
				lastOwner = self.Owner;
				ClearTargets(true);
			}

			// Drop auto-chosen targets when switching to a more restrictive stance
			var stance = CurrentStance();
			if (stance < lastStance)
				ClearTargets(false);

			lastStance = stance;

			UpdateQueuedOrders(self);

			var aiming = false;
			if (IsTraitDisabled)
				ClearTargets(true);
			else if (!IsTraitPaused && self.IsInWorld && (positionable is not Mobile mobile || mobile.CanInteractWithGroundLayer(self)))
			{
				if (orderTarget.Type != TargetType.Invalid)
				{
					orderTarget = orderTarget.Recalculate(self.Owner, out _);

					// Like an immobile AttackTurreted, give up the order once no turret can reach the target
					if (!states.Any(s => CanReach(self, s, orderTarget, orderForceAttack)))
						orderTarget = Target.Invalid;
				}

				foreach (var s in states)
					aiming |= TickTurret(self, s, stance);
			}

			IsAiming = aiming;
			if (!wasAiming && IsAiming)
				foreach (var n in notifyAiming)
					n.StartedAiming(self, this);
			else if (wasAiming && !IsAiming)
				foreach (var n in notifyAiming)
					n.StoppedAiming(self, this);

			wasAiming = IsAiming;
		}

		void UpdateQueuedOrders(Actor self)
		{
			for (var i = 0; i < queuedOrders.Count; i++)
			{
				var (activity, target, forceAttack) = queuedOrders[i];
				if (self.CurrentActivity == activity || activity.State == ActivityState.Active)
				{
					orderTarget = target;
					orderForceAttack = forceAttack;
				}
				else if (activity.State == ActivityState.Queued)
					continue;

				queuedOrders.RemoveAt(i--);
			}
		}

		bool TickTurret(Actor self, TurretState s, UnitStance stance)
		{
			if (s.Turret.IsTraitDisabled || s.Turret.IsTraitPaused)
			{
				s.Target = Target.Invalid;
				return false;
			}

			Target target;
			bool forceAttack;
			if (orderTarget.Type != TargetType.Invalid && CanReach(self, s, orderTarget, orderForceAttack))
			{
				target = orderTarget;
				forceAttack = orderForceAttack;
			}
			else if (stance > UnitStance.HoldFire)
			{
				// Keep the own target while it can be reached, otherwise look for a new one
				if (s.Target.Type != TargetType.Invalid && !CanReach(self, s, s.Target, false))
					s.Target = Target.Invalid;

				if (s.Target.Type == TargetType.Invalid && stance >= UnitStance.Defend && --s.NextScanTime <= 0)
				{
					s.NextScanTime = self.World.SharedRandom.Next(autoTarget.Info.MinimumScanTimeInterval, autoTarget.Info.MaximumScanTimeInterval);
					s.Target = ScanForTarget(self, s);
				}

				target = s.Target;
				forceAttack = false;
			}
			else
			{
				s.Target = Target.Invalid;
				return false;
			}

			if (target.Type == TargetType.Invalid)
				return false;

			if (s.Turret.FaceTarget(self, target))
			{
				var owner = TargetOwner(target);
				foreach (var a in s.Armaments)
					if (CanArmamentReach(self, a, target, forceAttack, owner))
						a.CheckFire(self, facing, target);
			}

			return true;
		}

		static OpenRA.Player TargetOwner(in Target target)
		{
			if (target.Type == TargetType.Actor)
				return target.Actor.Owner;

			if (target.Type == TargetType.FrozenActor)
				return target.FrozenActor.Owner;

			return null;
		}

		bool CanReach(Actor self, TurretState s, in Target target, bool forceAttack)
		{
			if (!target.IsValidFor(self))
				return false;

			if (target.Type == TargetType.Actor && !target.Actor.CanBeViewedByPlayer(self.Owner))
				return false;

			if (target.Type == TargetType.FrozenActor && !target.FrozenActor.IsValid)
				return false;

			if (!forceAttack && (target.RequiresForceFire || (target.Type == TargetType.Terrain && !Info.TargetTerrainWithoutForceFire)))
				return false;

			if (!TargetInFiringArc(self, target, Info.FacingTolerance))
				return false;

			var owner = TargetOwner(target);
			foreach (var a in s.Armaments)
				if (CanArmamentReach(self, a, target, forceAttack, owner))
					return true;

			return false;
		}

		static bool CanArmamentReach(Actor self, Armament a, in Target target, bool forceAttack, OpenRA.Player owner)
		{
			if (a.IsTraitDisabled)
				return false;

			var relationships = forceAttack ? a.Info.ForceTargetRelationships : a.Info.TargetRelationships;
			if (owner != null && !relationships.HasRelationship(self.Owner.RelationshipWith(owner)))
				return false;

			if (!a.Weapon.IsValidAgainst(target, self.World, self))
				return false;

			var origin = a is TurretArmament ta ? ta.RangeOrigin(self) : self.CenterPosition;
			return target.IsInRange(origin, a.MaxRange()) && (a.Weapon.MinRange == WDist.Zero || !target.IsInRange(origin, a.Weapon.MinRange));
		}

		// Same rules as AutoTarget, but limited to what this turret can hit and preferring targets close to the turret
		Target ScanForTarget(Actor self, TurretState s)
		{
			var attackStances = PlayerRelationship.None;
			var maxRange = WDist.Zero;
			foreach (var a in s.Armaments)
			{
				if (a.IsTraitDisabled)
					continue;

				attackStances |= a.Info.TargetRelationships;
				var range = a.MaxRange();
				if (range > maxRange)
					maxRange = range;
			}

			if (attackStances == PlayerRelationship.None || maxRange == WDist.Zero)
				return Target.Invalid;

			var turretOffset = s.Turret.Position(self);
			var turretPos = self.CenterPosition + turretOffset;
			var scanRange = maxRange + new WDist(turretOffset.Length);

			var chosen = Target.Invalid;
			var chosenPriority = int.MinValue;
			var chosenDistance = long.MaxValue;

			void Consider(in Target target, OpenRA.Player owner, BitSet<TargetableType> targetTypes)
			{
				if (target.Type == TargetType.Invalid)
					return;

				var priority = TargetPriority(self, owner, targetTypes);
				if (priority == int.MinValue || priority < chosenPriority)
					return;

				var distance = (target.CenterPosition - turretPos).LengthSquared;
				if (priority == chosenPriority && distance >= chosenDistance)
					return;

				if (!CanReach(self, s, target, false))
					return;

				chosen = target;
				chosenPriority = priority;
				chosenDistance = distance;
			}

			foreach (var actor in self.World.FindActorsInCircle(self.CenterPosition, scanRange))
			{
				if (attackStances == PlayerRelationship.Enemy && !actor.AppearsHostileTo(self))
					continue;

				if (!actor.CanBeViewedByPlayer(self.Owner) || PreventsAutoTarget(self, actor))
					continue;

				Consider(Target.FromActor(actor), actor.Owner, actor.GetEnabledTargetTypes());
			}

			if (Info.TargetFrozenActors)
			{
				foreach (var fa in self.Owner.FrozenActorLayer.FrozenActorsInCircle(self.World, self.CenterPosition, scanRange))
				{
					if (attackStances == PlayerRelationship.Enemy && self.Owner.RelationshipWith(fa.Owner) == PlayerRelationship.Ally)
						continue;

					// Bots don't understand visibility changes, see AutoTarget
					if (self.Owner.IsBot && fa.Actor == null)
						continue;

					Consider(Target.FromFrozenActor(fa), fa.Owner, fa.TargetTypes);
				}
			}

			return chosen;
		}

		int TargetPriority(Actor self, OpenRA.Player owner, BitSet<TargetableType> targetTypes)
		{
			// targetPriorities is sorted by descending priority
			var relationship = self.Owner.RelationshipWith(owner);
			foreach (var p in targetPriorities)
			{
				if (p.IsTraitDisabled)
					continue;

				var info = p.Info;
				if (info.ValidRelationships.HasRelationship(relationship) && info.ValidTargets.Overlaps(targetTypes) && !info.InvalidTargets.Overlaps(targetTypes))
					return info.Priority;
			}

			return int.MinValue;
		}

		static bool PreventsAutoTarget(Actor attacker, Actor target)
		{
			foreach (var deat in target.TraitsImplementing<IDisableEnemyAutoTarget>())
				if (deat.DisableEnemyAutoTarget(target, attacker))
					return true;

			return false;
		}

		public override Activity GetAttackActivity(
			Actor self, AttackSource source, in Target newTarget, bool allowMove, bool forceAttack, Color? targetLineColor = null)
		{
			lastActivitySource = source;
			lastActivity = base.GetAttackActivity(self, source, newTarget, allowMove, forceAttack, targetLineColor);
			return lastActivity;
		}

		public override void OnResolveAttackOrder(Actor self, Activity activity, in Target target, bool queued, bool forceAttack)
		{
			// Attacks picked by AutoTarget (idle scans, return fire) only go to turrets that have nothing to shoot at
			if (activity != lastActivity || lastActivitySource != AttackSource.Default)
			{
				foreach (var s in states)
					if (s.Target.Type == TargetType.Invalid && CanReach(self, s, target, forceAttack))
						s.Target = target;

				return;
			}

			if (queued)
			{
				queuedOrders.Add((activity, target, forceAttack));
				return;
			}

			queuedOrders.Clear();
			orderTarget = target;
			orderForceAttack = forceAttack;
		}

		// Replaces AttackFollow's override, whose persistent targets are not used here
		bool IOverrideAutoTarget.TryGetAutoTargetOverride(Actor self, out Target target)
		{
			target = orderTarget;
			return orderTarget.Type != TargetType.Invalid;
		}

		public override void OnStopOrder(Actor self)
		{
			ClearTargets(true);
			base.OnStopOrder(self);
		}
	}
}
