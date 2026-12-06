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
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Mods.Common.SpriteLoaders;
using OpenRA.Primitives;

namespace OpenRA.Mods.OpenSA.UtilityCommands
{
	sealed class SheetToolCommand : IUtilityCommand
	{
		string IUtilityCommand.Name => "--sa-sheet";

		bool IUtilityCommand.ValidateArguments(string[] args)
		{
			return args.Length >= 3;
		}

		[Desc("info|transparent|rebuild ...",
			"info PNG...: print the palette and frame layout of indexed PNG sheets. " +
			"transparent PNG...: make palette index 0 transparent, keeping all pixels and metadata. " +
			"rebuild OUTPUT COLUMNS SPECFILE [--trim]: build a sheet with common frame bounds from the frames listed in SPECFILE, " +
			"one 'SOURCE.png FRAME [DX DY]' per line, keeping where every frame is drawn (moved by DX,DY). --trim first crops away the transparent border of every frame.")]
		void IUtilityCommand.Run(Utility utility, string[] args)
		{
			switch (args[1])
			{
				case "info":
					foreach (var path in args.Skip(2))
						Info(path);
					break;
				case "transparent":
					foreach (var path in args.Skip(2))
						MakeTransparent(path);
					break;
				case "rebuild":
					Rebuild(args[2], int.Parse(args[3], CultureInfo.InvariantCulture), args[4], args.Contains("--trim"));
					break;
				case "same":
				{
					var a = LoadFrames(args[2])[int.Parse(args[3], CultureInfo.InvariantCulture)];
					var b = LoadFrames(args[4])[int.Parse(args[5], CultureInfo.InvariantCulture)];
					Console.WriteLine(a.Size == b.Size && a.Offset == b.Offset && a.Data.AsSpan().SequenceEqual(b.Data) ? "identical" : "different");
					break;
				}

				default:
					throw new ArgumentException($"Unknown action {args[1]}");
			}
		}

		static Png Load(string path)
		{
			using (var s = File.OpenRead(path))
				return new Png(s);
		}

		static void Info(string path)
		{
			var png = Load(path);
			var used = new HashSet<byte>(png.Type == SpriteFrameType.Indexed8 ? png.Data : []);
			var p0 = png.Palette?[0];
			Console.WriteLine($"{Path.GetFileName(path)}: {png.Type} {png.Width}x{png.Height} " +
				(p0 != null ? $"index0={p0.Value.R},{p0.Value.G},{p0.Value.B},{p0.Value.A} " : "") +
				$"usesIndex0={used.Contains(0)} colors={used.Count} " +
				string.Join(" ", png.EmbeddedData.Select(kv => kv.Key + "=" + kv.Value)));
		}

		static void MakeTransparent(string path)
		{
			var png = Load(path);
			if (png.Type != SpriteFrameType.Indexed8)
			{
				Console.WriteLine($"{path}: not indexed, skipped");
				return;
			}

			var palette = png.Palette.ToArray();
			if (palette[0].A == 0)
			{
				Console.WriteLine($"{path}: already transparent");
				return;
			}

			palette[0] = Color.FromArgb(0, palette[0].R, palette[0].G, palette[0].B);

			// Keep every other entry opaque, as the PNG had no transparency before.
			for (var i = 1; i < palette.Length; i++)
				palette[i] = Color.FromArgb(255, palette[i].R, palette[i].G, palette[i].B);

			var before = LoadFrames(path);
			new Png(png.Data, png.Type, png.Width, png.Height, palette, png.EmbeddedData).Save(path);
			var after = LoadFrames(path);

			var same = before.Length == after.Length && before.Zip(after).All(p => p.First.Size == p.Second.Size &&
				p.First.Offset == p.Second.Offset && p.First.Data.AsSpan().SequenceEqual(p.Second.Data));
			Console.WriteLine($"{path}: index 0 is now transparent{(same ? "" : " -- FRAMES CHANGED")}");
		}

		static ISpriteFrame[] LoadFrames(string path)
		{
			using (var s = File.OpenRead(path))
			{
				if (!new PngSheetLoader().TryParseSprite(s, path, out var frames, out _))
					throw new InvalidDataException($"Unable to read {path}");

				return frames;
			}
		}

		sealed class TrimmedFrame : ISpriteFrame
		{
			public SpriteFrameType Type => SpriteFrameType.Indexed8;
			public Size Size { get; init; }
			public Size FrameSize => Size;
			public Vector2 Offset { get; init; }
			public byte[] Data { get; init; }
			public bool DisableExportPadding => true;
		}

		/// <summary>Crop away the transparent border of a frame, keeping where its pixels are drawn.</summary>
		static (ISpriteFrame Frame, Vector2 TopLeft) Trim(ISpriteFrame f, Vector2 topLeft)
		{
			int left = f.Size.Width, top = f.Size.Height, right = -1, bottom = -1;
			for (var y = 0; y < f.Size.Height; y++)
			{
				for (var x = 0; x < f.Size.Width; x++)
				{
					if (f.Data[y * f.Size.Width + x] == 0)
						continue;

					left = Math.Min(left, x);
					top = Math.Min(top, y);
					right = Math.Max(right, x);
					bottom = Math.Max(bottom, y);
				}
			}

			if (right < 0)
				return (new TrimmedFrame { Size = new Size(1, 1), Data = new byte[1] }, topLeft);

			var size = new Size(right - left + 1, bottom - top + 1);
			var data = new byte[size.Width * size.Height];
			for (var y = 0; y < size.Height; y++)
				Array.Copy(f.Data, (top + y) * f.Size.Width + left, data, y * size.Width, size.Width);

			var tl = topLeft + new Vector2(left, top);
			return (new TrimmedFrame { Size = size, Data = data, Offset = tl + size.ToVector2() / 2 }, tl);
		}

		static string Format(float value) => value.ToString(CultureInfo.InvariantCulture);

		static float Frac(float v) => v - MathF.Floor(v);

		static void Rebuild(string output, int columns, string specFile, bool trim)
		{
			var sources = new Dictionary<string, (ISpriteFrame[] Frames, Color[] Palette)>();
			var frames = new List<ISpriteFrame>();
			var topLeft = new List<Vector2>();
			var labels = new List<string>();
			Color[] palette = null;

			foreach (var line in File.ReadAllLines(specFile).Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')))
			{
				var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
				if (!sources.TryGetValue(parts[0], out var source))
					source = sources[parts[0]] = (LoadFrames(parts[0]), Load(parts[0]).Palette.ToArray());

				palette ??= source.Palette;
				var index = int.Parse(parts[1], CultureInfo.InvariantCulture);
				var delta = parts.Length >= 4
					? new Vector2(float.Parse(parts[2], CultureInfo.InvariantCulture),
						float.Parse(parts[3], CultureInfo.InvariantCulture)) : Vector2.Zero;
				var f = source.Frames[index];
				var tl = f.Offset - f.Size.ToVector2() / 2 + delta;
				if (trim)
					(f, tl) = Trim(f, tl);

				frames.Add(f);
				topLeft.Add(tl);
				labels.Add($"{Path.GetFileName(parts[0])}[{index}]");
			}

			// Same alignment rules as --combine-sa-sprites: keep the most common half-pixel alignment.
			var fracX = topLeft.GroupBy(t => Frac(t.X)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
			var fracY = topLeft.GroupBy(t => Frac(t.Y)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
			var aligned = topLeft.Select(t => new Vector2(MathF.Floor(t.X - fracX) + fracX, MathF.Floor(t.Y - fracY) + fracY)).ToArray();
			var minX = aligned.Min(t => t.X);
			var minY = aligned.Min(t => t.Y);
			var positions = aligned.Select(t => new int2((int)MathF.Round(t.X - minX), (int)MathF.Round(t.Y - minY))).ToArray();
			var width = frames.Select((f, i) => positions[i].X + f.Size.Width).Max();
			var height = frames.Select((f, i) => positions[i].Y + f.Size.Height).Max();
			var offset = new Vector2(minX + width / 2f, minY + height / 2f);

			if (columns <= 0)
				columns = (int)Math.Ceiling(Math.Sqrt(frames.Count));

			var rows = (frames.Count + columns - 1) / columns;
			var sheetWidth = columns * width;
			var data = new byte[sheetWidth * rows * height];
			for (var i = 0; i < frames.Count; i++)
			{
				var f = frames[i];
				var x = i % columns * width + positions[i].X;
				var y = i / columns * height + positions[i].Y;
				for (var row = 0; row < f.Size.Height; row++)
					Array.Copy(f.Data, row * f.Size.Width, data, (y + row) * sheetWidth + x, f.Size.Width);
			}

			palette[0] = Color.FromArgb(0, palette[0].R, palette[0].G, palette[0].B);
			for (var i = 1; i < palette.Length; i++)
				palette[i] = Color.FromArgb(255, palette[i].R, palette[i].G, palette[i].B);

			var metadata = new Dictionary<string, string>
			{
				["FrameSize"] = $"{width},{height}",
				["FrameAmount"] = frames.Count.ToString(CultureInfo.InvariantCulture),
				["Offset"] = $"{Format(offset.X)},{Format(offset.Y)}"
			};

			new Png(data, SpriteFrameType.Indexed8, sheetWidth, rows * height, palette, metadata).Save(output);

			var loaded = LoadFrames(output);
			var failures = 0;
			var shifted = new List<string>();
			for (var i = 0; i < frames.Count; i++)
			{
				var f = frames[i];
				var l = loaded[i];
				var delta = l.Offset - l.Size.ToVector2() / 2 + positions[i].ToVector2() - topLeft[i];
				var ok = Math.Abs(delta.X) <= 0.5f && Math.Abs(delta.Y) <= 0.5f;
				for (var y = 0; ok && y < l.Size.Height; y++)
				{
					for (var x = 0; x < l.Size.Width; x++)
					{
						var fx = x - positions[i].X;
						var fy = y - positions[i].Y;
						var inside = fx >= 0 && fy >= 0 && fx < f.Size.Width && fy < f.Size.Height;
						if (l.Data[y * l.Size.Width + x] != (inside ? f.Data[fy * f.Size.Width + fx] : 0))
						{
							ok = false;
							break;
						}
					}
				}

				if (!ok)
					failures++;
				else if (delta != Vector2.Zero)
					shifted.Add(labels[i]);
			}

			Console.WriteLine($"{output}: {frames.Count} frames of {width}x{height}, offset {Format(offset.X)},{Format(offset.Y)}, " +
				$"{failures} verification failures, {shifted.Count} moved by half a pixel{(shifted.Count > 0 ? ": " + string.Join(", ", shifted) : "")}");
		}
	}
}
