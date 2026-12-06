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
using System.Collections.Immutable;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits
{
	[Desc("Plays a looping audio file at the actor position. Attach this to the `World` actor to cover the whole map.",
		"While the game is paused a looping sound finishes its current play-through and stops, then resumes on unpause.")]
	public class CustomAmbientSoundInfo : ConditionalTraitInfo
	{
		[FieldLoader.Require]
		public readonly ImmutableArray<string> SoundFiles = default;

		[Desc("Initial delay (in ticks) before playing the sound for the first time.",
			"Two values indicate a random delay range.")]
		public readonly ImmutableArray<int> Delay = [0];

		[Desc("Interval between playing the sound (in ticks).",
			"Two values indicate a random delay range.")]
		public readonly ImmutableArray<int> Interval = [0];

		public override object Create(ActorInitializer init) { return new CustomAmbientSound(init.Self, this); }
	}

	public class CustomAmbientSound : ConditionalTrait<CustomAmbientSoundInfo>, ITick, ITickRender, INotifyRemovedFromWorld
	{
		readonly bool loop;
		readonly HashSet<ISound> currentSounds = [];
		WPos cachedPosition;
		int delay;
		bool wasPaused;

		public CustomAmbientSound(Actor self, CustomAmbientSoundInfo info)
			: base(info)
		{
			delay = Common.Util.RandomInRange(self.World.SharedRandom, info.Delay);
			loop = Info.Interval.Length == 0 || (Info.Interval.Length == 1 && Info.Interval[0] == 0);
		}

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			currentSounds.RemoveWhere(s => s == null || s.Complete);

			if (self.OccupiesSpace != null)
			{
				var pos = self.CenterPosition;
				if (pos != cachedPosition)
				{
					foreach (var s in currentSounds)
						s.SetPosition(pos);

					cachedPosition = pos;
				}
			}

			if (delay < 0)
			{
				// A looped sound that ran out while paused is started again
				if (loop && currentSounds.Count == 0)
					StartSound(self);

				return;
			}

			if (--delay < 0)
			{
				StartSound(self);
				if (!loop)
					delay = Common.Util.RandomInRange(self.World.SharedRandom, Info.Interval);
			}
		}

		// TickRender keeps running while the world is paused, ITick doesn't
		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			var paused = self.World.Paused;
			if (paused == wasPaused)
				return;

			wasPaused = paused;
			if (!loop || IsTraitDisabled)
				return;

			if (paused)
			{
				// Let the current play-through finish, then stay silent
				foreach (var s in currentSounds)
					Game.Sound.SetLooped(s, false);

				return;
			}

			currentSounds.RemoveWhere(s => s == null || s.Complete);
			foreach (var s in currentSounds)
				Game.Sound.SetLooped(s, true);
		}

		void StartSound(Actor self)
		{
			var sound = Info.SoundFiles.RandomOrDefault(Game.CosmeticRandom);

			ISound s;
			if (self.OccupiesSpace != null)
			{
				cachedPosition = self.CenterPosition;
				s = loop ? Game.Sound.PlayLooped(SoundType.World, sound, cachedPosition) :
					Game.Sound.Play(SoundType.World, sound, self.CenterPosition);
			}
			else
				s = loop ? Game.Sound.PlayLooped(SoundType.World, sound) :
					Game.Sound.Play(SoundType.World, sound);

			currentSounds.Add(s);
		}

		void StopSound()
		{
			foreach (var s in currentSounds)
				Game.Sound.StopSound(s);

			currentSounds.Clear();
		}

		protected override void TraitEnabled(Actor self) { delay = Common.Util.RandomInRange(self.World.SharedRandom, Info.Delay); }
		protected override void TraitDisabled(Actor self) { StopSound(); }

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) { StopSound(); }
	}
}
