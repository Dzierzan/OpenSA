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
using System.Diagnostics;
using System.Numerics;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Video;
using OpenRA.Widgets;

namespace OpenRA.Mods.OpenSA.Widgets
{
	// Fullscreen video player on a solid background that fades the last frame out instead of cutting away.
	public class FadingVideoPlayerWidget : Widget
	{
		public Hotkey CancelKey = new(Keycode.ESCAPE, Modifiers.None);
		public bool Skippable = true;
		public float AspectRatio = 1.2f;

		[Desc("Size of the video area, centred in the widget.")]
		public int2 VideoSize = new(320, 240);

		public Color BackgroundColor = Color.Black;

		[Desc("Milliseconds for the last video frame to fade into the background.")]
		public int VideoFadeDuration = 1000;

		[Desc("Milliseconds for the background to fade away afterwards. 0 keeps the background on screen.")]
		public int BackgroundFadeDuration = 0;

		enum State { Idle, Playing, Fading, Done }

		readonly Stopwatch playTime = new();
		State state;
		IVideo video;
		Sheet videoSheet;
		Sprite videoSprite;
		int textureWidth;
		int textureHeight;
		float invLength;
		long fadeStart;
		Action onComplete;

		int FadeDuration => Math.Max(0, VideoFadeDuration) + Math.Max(0, BackgroundFadeDuration);

		public bool Play(string filename, Action onComplete)
		{
			CloseVideo();

			var stream = Game.ModData.DefaultFileSystem.Open(filename);
			video = VideoLoader.GetVideo(stream, true, Game.ModData.VideoLoaders);
			if (video == null)
				return false;

			invLength = video.Framerate * 1f / video.FrameCount;
			textureWidth = Exts.NextPowerOf2(video.Width);
			textureHeight = Exts.NextPowerOf2(video.Height);
			videoSheet = new Sheet(SheetType.BGRA, new Size(textureWidth, textureHeight));
			videoSheet.GetTexture().ScaleFilter = TextureScaleFilter.Linear;
			videoSheet.GetTexture().SetData(video.CurrentFrameData, textureWidth, textureHeight);
			videoSprite = new Sprite(videoSheet, new Rectangle(0, 0, video.Width, video.Height), TextureChannel.RGBA);

			this.onComplete = onComplete;
			state = State.Playing;

			Game.Sound.StopVideo();
			if (video.HasAudio)
				Game.Sound.PlayVideo(video.AudioData, video.AudioChannels, video.SampleBits, video.SampleRate);

			playTime.Restart();
			return true;
		}

		void BeginFade()
		{
			if (state != State.Playing)
				return;

			playTime.Stop();
			Game.Sound.StopVideo();
			state = State.Fading;
			fadeStart = Game.RunTime;
		}

		public override void Tick()
		{
			if (state != State.Fading || Game.RunTime - fadeStart < FadeDuration)
				return;

			state = State.Done;
			var complete = onComplete;
			onComplete = null;

			// The callback may change the widget tree, which can't happen while it is being ticked.
			if (complete != null)
				Game.RunAfterTick(complete);
		}

		void AdvanceVideo()
		{
			int nextFrame;
			if (video.HasAudio && !Game.Sound.DummyEngine)
				nextFrame = (int)OpenRA.Graphics.Util.Lerp(0, video.FrameCount, Game.Sound.VideoSeekPosition * invLength);
			else
				nextFrame = (int)OpenRA.Graphics.Util.Lerp(0, video.FrameCount, (float)playTime.Elapsed.TotalSeconds * invLength);

			// The audio position drops back to zero once the sound has finished.
			if (nextFrame >= video.FrameCount || nextFrame < video.CurrentFrameIndex)
			{
				BeginFade();
				return;
			}

			var advanced = false;
			while (nextFrame > video.CurrentFrameIndex)
			{
				video.AdvanceFrame();
				advanced = true;
			}

			if (advanced)
				videoSheet.GetTexture().SetData(video.CurrentFrameData, textureWidth, textureHeight);
		}

		public override void Draw()
		{
			if (state == State.Idle)
				return;

			if (state == State.Playing)
				AdvanceVideo();

			var videoAlpha = 1f;
			var backgroundAlpha = 1f;
			if (state != State.Playing)
			{
				var t = Game.RunTime - fadeStart;
				videoAlpha = VideoFadeDuration > 0 ? 1f - Math.Clamp((float)t / VideoFadeDuration, 0f, 1f) : 0f;
				if (BackgroundFadeDuration > 0)
					backgroundAlpha = 1f - Math.Clamp((float)(t - VideoFadeDuration) / BackgroundFadeDuration, 0f, 1f);
			}

			var rb = RenderBounds;
			if (backgroundAlpha > 0f)
				WidgetUtils.FillRectWithColor(rb, Color.FromArgb((int)(BackgroundColor.A * backgroundAlpha), BackgroundColor));

			if (videoSprite == null || videoAlpha <= 0f)
				return;

			var scale = Math.Min((float)VideoSize.X / video.Width, VideoSize.Y / (video.Height * AspectRatio));
			var width = MathF.Ceiling(video.Width * scale);
			var height = MathF.Ceiling(video.Height * AspectRatio * scale);
			var left = rb.X + (rb.Width - width) / 2;
			var top = rb.Y + (rb.Height - height) / 2;

			Game.Renderer.RgbaSpriteRenderer.DrawSprite(videoSprite,
				new Vector3(left, top, 0), new Vector3(left + width, top, 0),
				new Vector3(left + width, top + height, 0), new Vector3(left, top + height, 0),
				Vector3.One, videoAlpha);
		}

		public override bool HandleKeyPress(KeyInput e)
		{
			if (state == State.Idle || state == State.Done || !Skippable || e.Event != KeyInputEvent.Down || Hotkey.FromKeyInput(e) != CancelKey)
				return false;

			// A second press skips the fade as well.
			if (state == State.Fading)
				fadeStart = Game.RunTime - FadeDuration;
			else
				BeginFade();

			return true;
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			// Block the UI underneath until the background has gone.
			return state == State.Playing || state == State.Fading || (state == State.Done && BackgroundFadeDuration <= 0);
		}

		public override string GetCursor(int2 pos)
		{
			return null;
		}

		void CloseVideo()
		{
			if (state == State.Playing)
				Game.Sound.StopVideo();

			state = State.Idle;
			playTime.Reset();
			onComplete = null;
			video = null;
			videoSprite = null;
			videoSheet?.Dispose();
			videoSheet = null;
		}

		public override void Removed()
		{
			CloseVideo();
			base.Removed();
		}
	}
}
