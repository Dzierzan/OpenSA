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
using System.Numerics;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets
{
	// Swarm Assault style "You win" / "Game over" transition. Times are in milliseconds.
	public class GameOverTransitionWidget : Widget
	{
		// Artwork. PNG files are loaded directly (indexed or RGB(A)), so they don't need power-of-two sizes.
		[Desc("Artwork shown when the local player wins: a grid of equally sized frames, read row by row.")]
		public string WinImage = "gameoverwin.png";

		[Desc("Artwork shown when the local player loses: a grid of equally sized frames, read row by row.")]
		public string LoseImage = "gameover.png";

		[Desc("Size of one artwork frame in the grid.")]
		public int2 FrameSize = new(156, 32);

		[Desc("Frame indices of one full flip of the artwork, starting upright. Leave empty to flip FinalFrame procedurally.")]
		public int[] SpinFrames = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];

		[Desc("Frame index of the upright artwork shown once it has settled.")]
		public int FinalFrame = 0;

		[Desc("Chrome collection (chrome.yaml) holding the faction emblems, one region per faction internal name.")]
		public string EmblemCollection = "gameover-emblems";

		public bool ShowEmblemOnWin = true;
		public bool ShowEmblemOnLoss = true;

		// Layout
		[Desc("Multiplier for the original artwork size.")]
		public float TextScale = 1f;

		[Desc("Multiplier for the original emblem size.")]
		public float EmblemScale = 1f;

		[Desc("Also multiply the sizes by the current world zoom, so the artwork keeps its size relative to the game world like in the original.")]
		public bool ScaleWithWorldZoom = true;

		[Desc("Offset in pixels of the meeting point from the screen center.")]
		public int2 CenterOffset = int2.Zero;

		public bool NearestScaling = true;

		// Sounds
		public string WinStartSound = "sa|bits/sounds/GAMEOVERWOW.wav";
		public string WinLandSound = "sa|bits/sounds/GAMEOVERBOOM.wav";
		public string LoseStartSound = "sa|bits/sounds/GAMEOVERWOW.wav";
		public string LoseLandSound = "sa|bits/sounds/GAMEOVERBOOM.wav";
		public float SoundVolume = 1f;

		// Timing (milliseconds)
		[Desc("Delay between the local player's game ending and the artwork starting to enter.")]
		public int StartDelay = 0;

		[Desc("How long the artwork and emblem take to travel from the screen edges to the center.")]
		public int EntryDuration = 2100;

		[Desc("Ease-out strength of the entry movement: 1 is constant speed, 2 slows down quadratically towards the center.")]
		public float EntryEasePower = 2f;

		[Desc("How long the artwork keeps flipping (slowing down) in the center before it settles upright.")]
		public int SettleDuration = 1600;

		[Desc("Flip position the artwork enters with: 0 is upright, 0.5 is upside down.")]
		public float StartFlipPhase = 0.5f;

		[Desc("Flip speed while the artwork is entering, in full flips per second.")]
		public float FlipsPerSecond = 0.78f;

		[Desc("Minimum number of flips after the entry. The artwork then keeps flipping until the next upright position.")]
		public float SettleMinFlips = 0.5f;

		[Desc("How long the settled artwork stays on screen before the usual post-game flow continues.")]
		public int HoldDuration = 3600;

		[Desc("Optional fade out at the end of the hold. 0 cuts straight to the post-game flow.")]
		public int FadeOutDuration = 0;

		[Desc("Delay after the artwork starts entering before the start sound plays.")]
		public int StartSoundDelay = 0;

		[Desc("Delay after the artwork and emblem stop moving (end of the entry) before the land sound plays. May be negative.")]
		public int LandSoundOffset = 0;

		bool running;
		bool won;
		long startTime;
		bool startSoundPlayed;
		bool landSoundPlayed;
		Sprite[] spinSprites;
		Sprite finalSprite;
		Sprite emblemSprite;
		SheetBuilder sheetBuilder;
		Action onComplete;
		ISound startSound;
		ISound landSound;
		readonly WorldRenderer worldRenderer;

		[ObjectCreator.UseCtor]
		public GameOverTransitionWidget(WorldRenderer worldRenderer)
		{
			this.worldRenderer = worldRenderer;
		}

		int SettleTime => StartDelay + EntryDuration + SettleDuration;
		int FadeOutTime => SettleTime + HoldDuration;
		int EndTime => FadeOutTime + FadeOutDuration;

		public void Start(bool won, string faction, Action onComplete)
		{
			if (running)
				return;

			this.won = won;
			this.onComplete = onComplete;

			sheetBuilder?.Dispose();
			sheetBuilder = new SheetBuilder(SheetType.BGRA, 1024);

			var frames = LoadFrames(won ? WinImage : LoseImage);
			spinSprites = new Sprite[SpinFrames.Length];
			for (var i = 0; i < SpinFrames.Length; i++)
				spinSprites[i] = FrameOrNull(frames, SpinFrames[i]);

			finalSprite = FrameOrNull(frames, FinalFrame);

			emblemSprite = null;
			if ((won ? ShowEmblemOnWin : ShowEmblemOnLoss) && !string.IsNullOrEmpty(faction))
				emblemSprite = LoadChromeRegion(EmblemCollection, faction);

			if (NearestScaling)
				foreach (var sheet in sheetBuilder.AllSheets)
					sheet.GetTexture().ScaleFilter = TextureScaleFilter.Nearest;

			startTime = Game.RunTime;
			startSoundPlayed = landSoundPlayed = false;
			running = true;
		}

		Sprite LoadImage(string file)
		{
			if (string.IsNullOrEmpty(file))
				return null;

			try
			{
				using (var stream = Game.ModData.DefaultFileSystem.Open(file))
					return sheetBuilder.Add(new Png(stream));
			}
			catch (Exception e)
			{
				Log.Write("debug", $"GameOverTransition: failed to load `{file}`: {e.Message}");
				return null;
			}
		}

		// Copied into our own sheet so nearest filtering doesn't affect the shared chrome sheet.
		Sprite LoadChromeRegion(string collectionName, string region)
		{
			if (string.IsNullOrEmpty(collectionName) || !ChromeProvider.Collections.TryGetValue(collectionName, out var collection)
				|| collection.Image == null || !collection.Regions.TryGetValue(region, out var rect))
				return null;

			try
			{
				Png png;
				using (var stream = Game.ModData.DefaultFileSystem.Open(collection.Image))
					png = new Png(stream);

				var indexed = png.Type == SpriteFrameType.Indexed8;
				var data = new byte[rect.Width * rect.Height * (indexed ? 1 : 4)];
				var i = 0;
				for (var y = rect.Top; y < rect.Bottom; y++)
				{
					for (var x = rect.Left; x < rect.Right; x++)
					{
						var o = (y * png.Width + x) * png.PixelStride;
						if (indexed)
							data[i++] = png.Data[o];
						else
						{
							data[i++] = png.Data[o];
							data[i++] = png.Data[o + 1];
							data[i++] = png.Data[o + 2];
							data[i++] = png.Type == SpriteFrameType.Rgba32 ? png.Data[o + 3] : byte.MaxValue;
						}
					}
				}

				var type = indexed ? SpriteFrameType.Indexed8 : SpriteFrameType.Rgba32;
				return sheetBuilder.Add(new Png(data, type, rect.Width, rect.Height, indexed ? png.Palette : null));
			}
			catch (Exception e)
			{
				Log.Write("debug", $"GameOverTransition: failed to load `{collectionName}.{region}`: {e.Message}");
				return null;
			}
		}

		Sprite[] LoadFrames(string file)
		{
			var image = LoadImage(file);
			if (image == null || FrameSize.X <= 0 || FrameSize.Y <= 0)
				return [];

			var columns = image.Bounds.Width / FrameSize.X;
			var rows = image.Bounds.Height / FrameSize.Y;
			var frames = new Sprite[columns * rows];
			for (var i = 0; i < frames.Length; i++)
			{
				var x = image.Bounds.X + i % columns * FrameSize.X;
				var y = image.Bounds.Y + i / columns * FrameSize.Y;
				frames[i] = new Sprite(image.Sheet, new Rectangle(x, y, FrameSize.X, FrameSize.Y), image.Channel);
			}

			return frames;
		}

		static Sprite FrameOrNull(Sprite[] frames, int index)
		{
			return index >= 0 && index < frames.Length ? frames[index] : null;
		}

		public override void Removed()
		{
			base.Removed();
			sheetBuilder?.Dispose();
			sheetBuilder = null;
		}

		ISound PlaySound(string sound)
		{
			return string.IsNullOrEmpty(sound) ? null : Game.Sound.Play(SoundType.UI, sound, SoundVolume);
		}

		void Finish()
		{
			running = false;
			var callback = onComplete;
			onComplete = null;

			// The callback rebuilds the ingame widget tree (observer widgets, menu),
			// so it must not run while the UI is still iterating widgets.
			if (callback != null)
				Game.RunAfterTick(callback);
		}

		// Stops the animation and its sounds and continues with the post-game flow right away.
		public void Skip()
		{
			if (!running)
				return;

			Game.Sound.StopSound(startSound);
			Game.Sound.StopSound(landSound);
			startSound = landSound = null;
			startSoundPlayed = landSoundPlayed = true;
			Finish();
		}

		public override bool HandleKeyPress(KeyInput e)
		{
			if (!running || e.Key != Keycode.ESCAPE)
				return false;

			if (e.Event == KeyInputEvent.Down && !e.IsRepeat)
				Skip();

			// Swallow both press and release so ESC doesn't also open the ingame menu.
			return true;
		}

		public override void Tick()
		{
			if (!running)
				return;

			var t = Game.RunTime - startTime;

			if (!startSoundPlayed && t >= StartDelay + StartSoundDelay)
			{
				startSoundPlayed = true;
				startSound = PlaySound(won ? WinStartSound : LoseStartSound);
			}

			if (!landSoundPlayed && t >= StartDelay + EntryDuration + LandSoundOffset)
			{
				landSoundPlayed = true;
				landSound = PlaySound(won ? WinLandSound : LoseLandSound);
			}

			if (t >= EndTime)
				Finish();
		}

		static float Clamp01(float v) => Math.Max(0f, Math.Min(1f, v));

		// Flip position in full flips; whole numbers are upright.
		float FlipsAt(long tt)
		{
			var rate = FlipsPerSecond / 1000f;
			if (tt < EntryDuration)
				return StartFlipPhase + rate * Math.Max(0, tt);

			var atMeet = StartFlipPhase + rate * EntryDuration;
			var target = MathF.Ceiling(atMeet + SettleMinFlips);
			if (SettleDuration <= 0 || tt >= EntryDuration + SettleDuration)
				return target;

			// Cubic Hermite: leaves the entry at the entry flip rate and stops (zero rate) upright.
			var s = (float)(tt - EntryDuration) / SettleDuration;
			var startSlope = rate * SettleDuration;
			var remaining = target - atMeet;
			var h = startSlope * (s - 2 * s * s + s * s * s) + remaining * (3 * s * s - 2 * s * s * s);
			return atMeet + h;
		}

		public override void Draw()
		{
			if (!running)
				return;

			var t = Game.RunTime - startTime;
			if (t < StartDelay)
				return;

			var tt = t - StartDelay;
			var alpha = FadeOutDuration > 0 ? 1f - Clamp01((float)(t - FadeOutTime) / FadeOutDuration) : 1f;

			// Use the current window size so the motion adapts to resolution, UI scale and window resizes.
			var screen = Game.Renderer.Resolution;
			var center = new Vector2(screen.Width / 2f + CenterOffset.X, screen.Height / 2f + CenterOffset.Y);
			var linear = EntryDuration > 0 ? Clamp01((float)tt / EntryDuration) : 1f;
			var entry = 1f - MathF.Pow(1f - linear, Math.Max(1f, EntryEasePower));
			var zoom = ScaleWithWorldZoom && worldRenderer != null ? worldRenderer.Viewport.Zoom : 1f;

			if (emblemSprite != null)
			{
				// Slides up from just below the bottom edge.
				var size = new Vector2(emblemSprite.Size.X, emblemSprite.Size.Y) * EmblemScale * zoom;
				var startY = screen.Height + size.Y / 2f;
				var pos = new Vector2(center.X, startY + (center.Y - startY) * entry);
				DrawSprite(emblemSprite, pos, size, false, alpha);
			}

			var settled = tt >= EntryDuration + SettleDuration;
			var reference = finalSprite ?? (spinSprites.Length > 0 ? spinSprites[0] : null);
			if (reference == null)
				return;

			// Tumbles down from just above the top edge, drawn on top of the emblem.
			var textSize = new Vector2(reference.Size.X, reference.Size.Y) * TextScale * zoom;
			var textStartY = -textSize.Y / 2f;
			var textPos = new Vector2(center.X, textStartY + (center.Y - textStartY) * entry);

			if (settled)
			{
				DrawSprite(reference, textPos, textSize, false, alpha);
				return;
			}

			var phase = FlipsAt(tt) % 1f;
			if (spinSprites.Length > 0)
			{
				var frame = spinSprites[Math.Min(spinSprites.Length - 1, (int)(phase * spinSprites.Length))];
				DrawSprite(frame ?? reference, textPos, textSize, false, alpha);
			}
			else
			{
				// Procedural flip around the horizontal axis: height follows cos(angle), mirrored when upside down.
				var cos = MathF.Cos(phase * 2 * MathF.PI);
				DrawSprite(reference, textPos, new Vector2(textSize.X, textSize.Y * MathF.Abs(cos)), cos < 0, alpha);
			}
		}

		static void DrawSprite(Sprite sprite, Vector2 center, Vector2 size, bool flipVertically, float alpha)
		{
			if (sprite == null || alpha <= 0f || size.X <= 0f || size.Y <= 0f)
				return;

			var left = center.X - size.X / 2f;
			var right = center.X + size.X / 2f;
			var top = center.Y - size.Y / 2f;
			var bottom = center.Y + size.Y / 2f;
			if (flipVertically)
				(top, bottom) = (bottom, top);

			// Corners in sprite order: top-left, top-right, bottom-right, bottom-left.
			Game.Renderer.RgbaSpriteRenderer.DrawSprite(sprite,
				new Vector3(left, top, 0), new Vector3(right, top, 0), new Vector3(right, bottom, 0), new Vector3(left, bottom, 0),
				Vector3.One, alpha);
		}
	}
}
