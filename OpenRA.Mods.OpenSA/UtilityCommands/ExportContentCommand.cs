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
using OpenRA.Mods.Common.AudioLoaders;
using OpenRA.Mods.Common.SpriteLoaders;
using OpenRA.Mods.OpenSA.AudioLoaders;
using OpenRA.Mods.OpenSA.FileSystem;
using OpenRA.Mods.OpenSA.SpriteLoaders;
using OpenRA.Primitives;

namespace OpenRA.Mods.OpenSA.UtilityCommands
{
	sealed class ExportContentCommand : IUtilityCommand
	{
		string IUtilityCommand.Name => "--export-sa-content";

		bool IUtilityCommand.ValidateArguments(string[] args)
		{
			return args.Length >= 3;
		}

		[Desc("CONTENTDIR", "OUTPUTDIR",
			"Export every sprite (ANI/DDF) and sound (SDF) from the original Swarm Assault containers in CONTENTDIR " +
			"(the folder holding Sprites/ and Sounds/) to PngSheet PNGs and WAV files in OUTPUTDIR. " +
			"Every exported file is read back and compared against the original data.")]
		void IUtilityCommand.Run(Utility utility, string[] args)
		{
			// HACK: The engine code assumes that Game.modData is set.
			Game.ModData = utility.ModData;

			var contentDir = args[1];
			var outputDir = args[2];
			var failures = 0;

			foreach (var name in new[] { "Game", "Start" })
			{
				var ddfPath = Path.Combine(contentDir, "Sprites", name + ".DDF");
				var aniPath = Path.Combine(contentDir, "Sprites", name + ".ANI");
				var package = new DdfPackageLoader.DdfPackage(File.OpenRead(ddfPath), File.OpenRead(aniPath), name + ".DDF");
				failures += ExportSprites(package, Path.Combine(outputDir, name, "sprites"));
			}

			foreach (var name in new[] { "Game", "Start" })
			{
				var sdfPath = Path.Combine(contentDir, "Sounds", name + ".SDF");
				var package = new SdfPackageLoader.SdfPackage(File.OpenRead(sdfPath), name + ".SDF");
				failures += ExportSounds(package, Path.Combine(outputDir, name, "sounds"));
			}

			Console.WriteLine(failures == 0 ? "All exported files verified." : $"{failures} exported files FAILED verification.");
		}

		static Color[] ReadPalette(OpenRA.FileSystem.IReadOnlyPackage package)
		{
			var colors = new Color[Palette.Size];
			using (var s = package.GetStream("OpenSA.PAL"))
			{
				for (var i = 0; i < Palette.Size; i++)
				{
					var r = s.ReadUInt8();
					var g = s.ReadUInt8();
					var b = s.ReadUInt8();
					var a = s.ReadUInt8();

					// Same rule as PaletteFromDdf: only entries flagged with 4 are opaque.
					colors[i] = Color.FromArgb(a == 4 ? 0xff : 0x00, r, g, b);
				}
			}

			return colors;
		}

		static int ExportSprites(DdfPackageLoader.DdfPackage package, string outputDir)
		{
			Directory.CreateDirectory(outputDir);
			var palette = ReadPalette(package);
			var failures = 0;
			var count = 0;

			// Palette as a 16x16 indexed PNG, usable with PaletteFromPng.
			new Png(Enumerable.Range(0, Palette.Size).Select(i => (byte)i).ToArray(), SpriteFrameType.Indexed8, 16, 16, palette)
				.Save(Path.Combine(outputDir, "OpenSA.png"));

			var ddfLoader = new DdfLoader();
			var aniLoader = new AniLoader();

			foreach (var file in package.Contents)
			{
				var isAni = file.EndsWith(".ANI", StringComparison.Ordinal);
				if (!isAni && !file.EndsWith(".DDF", StringComparison.Ordinal))
					continue;

				ISpriteFrame[] frames;
				using (var s = package.GetStream(file))
				{
					var loader = isAni ? aniLoader : (ISpriteLoader)ddfLoader;
					if (!loader.TryParseSprite(s, file, out frames, out _))
					{
						Console.WriteLine($"Unable to parse {file}");
						failures++;
						continue;
					}
				}

				var typeDir = Path.Combine(outputDir, isAni ? "ani" : "ddf");
				Directory.CreateDirectory(typeDir);
				var outputPath = Path.Combine(typeDir, Path.GetFileNameWithoutExtension(file) + ".png");
				var missing = frames.Count(f => f == null);
				if (missing > 0)
					Console.WriteLine($"{file}: {missing} of {frames.Length} frames are missing and were exported as empty frames.");

				WriteSheet(frames, palette, outputPath);
				if (!VerifySheet(frames, outputPath))
				{
					Console.WriteLine($"Verification failed: {outputPath}");
					failures++;
				}

				count++;
			}

			Console.WriteLine($"{package.Name}: exported {count} sprites to {outputDir}");
			return failures;
		}

		static string Format(float value) => value.ToString(CultureInfo.InvariantCulture);

		static void WriteSheet(ISpriteFrame[] frames, Color[] palette, string outputPath)
		{
			var sizes = frames.Select(f => f?.Size ?? new Size(0, 0)).ToArray();
			var offsets = frames.Select(f => f?.Offset ?? Vector2.Zero).ToArray();
			var uniform = frames.All(f => f != null) && sizes.All(s => s == sizes[0]) && offsets.All(o => o == offsets[0]);
			var regions = new Rectangle[frames.Length];
			int width, height;

			if (uniform)
			{
				// Regular grid, so that the sheet can be described by FrameSize/FrameAmount/Offset alone.
				var columns = (int)Math.Ceiling(Math.Sqrt(frames.Length));
				var rows = (frames.Length + columns - 1) / columns;
				width = columns * sizes[0].Width;
				height = rows * sizes[0].Height;
				for (var i = 0; i < frames.Length; i++)
					regions[i] = new Rectangle(i % columns * sizes[0].Width, i / columns * sizes[0].Height, sizes[0].Width, sizes[0].Height);
			}
			else
			{
				// Row packing in frame order; each frame keeps its own size and offset via Frame[i] metadata.
				var area = sizes.Sum(s => s.Width * s.Height);
				var rowWidth = Math.Max(sizes.Max(s => s.Width), (int)Math.Ceiling(Math.Sqrt(area) * 1.2));
				int x = 0, y = 0, rowHeight = 0;
				width = 0;
				for (var i = 0; i < frames.Length; i++)
				{
					if (x > 0 && x + sizes[i].Width > rowWidth)
					{
						x = 0;
						y += rowHeight;
						rowHeight = 0;
					}

					regions[i] = new Rectangle(x, y, sizes[i].Width, sizes[i].Height);
					x += sizes[i].Width;
					rowHeight = Math.Max(rowHeight, sizes[i].Height);
					width = Math.Max(width, x);
				}

				height = y + rowHeight;
			}

			width = Math.Max(width, 1);
			height = Math.Max(height, 1);
			var data = new byte[width * height];
			for (var i = 0; i < frames.Length; i++)
			{
				if (frames[i] == null)
					continue;

				var r = regions[i];
				for (var row = 0; row < r.Height; row++)
					Array.Copy(frames[i].Data, row * r.Width, data, (r.Y + row) * width + r.X, r.Width);
			}

			var metadata = new Dictionary<string, string>();
			if (uniform)
			{
				metadata["FrameSize"] = $"{sizes[0].Width},{sizes[0].Height}";
				metadata["FrameAmount"] = frames.Length.ToString(CultureInfo.InvariantCulture);
				metadata["Offset"] = $"{Format(offsets[0].X)},{Format(offsets[0].Y)}";
			}
			else
			{
				for (var i = 0; i < frames.Length; i++)
				{
					var r = regions[i];
					metadata[$"Frame[{i}]"] = $"{r.X},{r.Y},{r.Width},{r.Height};{Format(offsets[i].X)},{Format(offsets[i].Y)}";
				}
			}

			new Png(data, SpriteFrameType.Indexed8, width, height, palette, metadata).Save(outputPath);
		}

		static bool VerifySheet(ISpriteFrame[] frames, string path)
		{
			ISpriteFrame[] loaded;
			using (var s = File.OpenRead(path))
				if (!new PngSheetLoader().TryParseSprite(s, path, out loaded, out _))
					return false;

			if (loaded.Length != frames.Length)
				return false;

			for (var i = 0; i < frames.Length; i++)
			{
				var a = frames[i];
				var b = loaded[i];
				if (a == null)
				{
					if (b.Size.Width * b.Size.Height != 0)
						return false;

					continue;
				}

				if (a.Type != b.Type || a.Size != b.Size || a.FrameSize != b.FrameSize || a.Offset != b.Offset || !a.Data.AsSpan().SequenceEqual(b.Data))
					return false;
			}

			return true;
		}

		static int ExportSounds(SdfPackageLoader.SdfPackage package, string outputDir)
		{
			Directory.CreateDirectory(outputDir);
			var failures = 0;
			var count = 0;
			ISoundLoader sdfLoader = new SdfLoader();
			ISoundLoader wavLoader = new WavLoader();

			foreach (var file in package.Contents)
			{
				int channels, bits, rate;
				byte[] pcm;
				using (var s = package.GetStream(file))
				{
					if (!sdfLoader.TryParseSound(s, out var sound))
					{
						Console.WriteLine($"Unable to parse {file}");
						failures++;
						continue;
					}

					channels = sound.Channels;
					bits = sound.SampleBits;
					rate = sound.SampleRate;
					pcm = sound.GetPCMInputStream().ReadAllBytes();
				}

				var outputPath = Path.Combine(outputDir, Path.GetFileNameWithoutExtension(file) + ".wav");
				using (var output = File.Create(outputPath))
				using (var w = new BinaryWriter(output))
				{
					var blockAlign = channels * bits / 8;
					w.Write("RIFF"u8);
					w.Write(36 + pcm.Length);
					w.Write("WAVE"u8);
					w.Write("fmt "u8);
					w.Write(16);
					w.Write((short)1);
					w.Write((short)channels);
					w.Write(rate);
					w.Write(rate * blockAlign);
					w.Write((short)blockAlign);
					w.Write((short)bits);
					w.Write("data"u8);
					w.Write(pcm.Length);
					w.Write(pcm);
				}

				using (var s = File.OpenRead(outputPath))
				{
					if (!wavLoader.TryParseSound(s, out var wav) || wav.Channels != channels || wav.SampleBits != bits ||
						wav.SampleRate != rate || !wav.GetPCMInputStream().ReadAllBytes().AsSpan().SequenceEqual(pcm))
					{
						Console.WriteLine($"Verification failed: {outputPath}");
						failures++;
					}
				}

				count++;
			}

			Console.WriteLine($"{package.Name}: exported {count} sounds to {outputDir}");
			return failures;
		}
	}
}
