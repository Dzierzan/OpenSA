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
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.OpenSA.Traits
{
	[Desc("Play together with an attack.")]
	public class WithLoopedAttackSoundInfo : TraitInfo
	{
		[FieldLoader.Require]
		[Desc("Sound filename to use")]
		public readonly string[] Report = null;

		public readonly int Delay = 10;

		public override object Create(ActorInitializer init) { return new WithLoopedAttackSound(this); }
	}

	public class WithLoopedAttackSound : INotifyAttack, ITick, ITickRender, INotifyRemovedFromWorld
	{
		readonly WithLoopedAttackSoundInfo info;

		ISound sound;
		int tick;
		bool wasPaused;

		public WithLoopedAttackSound(WithLoopedAttackSoundInfo info)
		{
			this.info = info;
		}

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			sound ??= Game.Sound.PlayLooped(SoundType.World, info.Report.Random(self.World.SharedRandom), self.CenterPosition);

			tick = self.World.WorldTick + info.Delay;
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void ITick.Tick(Actor self)
		{
			if (sound != null && tick < self.World.WorldTick)
			{
				Game.Sound.StopSound(sound);
				sound = null;
			}
		}

		// TickRender keeps running while the world is paused, ITick doesn't
		void ITickRender.TickRender(WorldRenderer wr, Actor self)
		{
			var paused = self.World.Paused;
			if (paused == wasPaused)
				return;

			wasPaused = paused;
			if (sound == null)
				return;

			// While paused let the current play-through finish, then stay silent
			if (paused)
				Game.Sound.SetLooped(sound, false);
			else if (sound.Complete)
				sound = null;
			else
				Game.Sound.SetLooped(sound, true);
		}

		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self)
		{
			if (sound != null)
				Game.Sound.StopSound(sound);
		}
	}
}
