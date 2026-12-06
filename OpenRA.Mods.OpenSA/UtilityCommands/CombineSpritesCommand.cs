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
using OpenRA.Mods.OpenSA.FileSystem;
using OpenRA.Mods.OpenSA.SpriteLoaders;
using OpenRA.Primitives;

namespace OpenRA.Mods.OpenSA.UtilityCommands
{
	sealed class CombineSpritesCommand : IUtilityCommand
	{
		string IUtilityCommand.Name => "--combine-sa-sprites";

		bool IUtilityCommand.ValidateArguments(string[] args)
		{
			return args.Length >= 3;
		}

		const string SourcePrefix = "sprites/";

		// Sequences that are drawn by UI widgets. These must not be padded, so they get their own sheets.
		static readonly string[] UiSequences = ["icon", "icon-clicked", "portrait", "name"];

		// Original sprites that have already been replaced by reworked versions in bits/.
		static readonly string[] SupersededSprites =
		[
			"WEAPON_ARROW", "WEAPON_BRAKEBOMB", "WEAPON_MISSILE", "WEAPON_ROCKET", "WEAPON_SONIC", "WEAPON_SPEAR", "WEAPON_THORN", "WEAPON_WHIP",
			"UNANTSOB_STB", "UNANTSOB_STBL", "UNANTSOB_STBR", "UNANTSOB_STL", "UNANTSOB_STR", "UNANTSOB_STT", "UNANTSOB_STTL", "UNANTSOB_STTR",
			"UNDRABOB_WAB", "UNDRABOB_WABL", "UNDRABOB_WABR", "UNDRABOB_WAL", "UNDRABOB_WAR", "UNDRABOB_WAT", "UNDRABOB_WATL", "UNDRABOB_WATR",
		];

		sealed class Group
		{
			public string Name;
			public string Folder;
			public Color[] Palette;
			public readonly List<string> Anis = [];
			public readonly Dictionary<string, int> Base = [];
		}

		sealed class Usage
		{
			public YamlLines Doc;
			public int Line;
			public string Image;
			public string Sequence;
			public string Ani;
			public bool IsCursor;
		}

		[Desc("CONTENTDIR", "MODDIR",
			"Combine the original Swarm Assault sprites (ANI files in CONTENTDIR/Sprites) referenced as sprites/*.png by the " +
			"sequences and cursors of MODDIR into one sheet per actor in MODDIR/bits, rewrite the YAML to use them, and " +
			"export every other unused sprite to MODDIR/bits/unused.")]
		void IUtilityCommand.Run(Utility utility, string[] args)
		{
			// HACK: The engine code assumes that Game.modData is set.
			Game.ModData = utility.ModData;

			var contentDir = args[1];
			var modDir = args[2];
			var bitsDir = Path.Combine(modDir, "bits");

			var game = OpenDdf(contentDir, "Game");
			var start = OpenDdf(contentDir, "Start");
			var gamePalette = ReadPalette(game);
			var startPalette = ReadPalette(start);
			var aniLoader = new AniLoader();

			var frameCache = new Dictionary<(DdfPackageLoader.DdfPackage, string), ISpriteFrame[]>();
			ISpriteFrame[] LoadFrames(DdfPackageLoader.DdfPackage package, string ani)
			{
				if (!frameCache.TryGetValue((package, ani), out var frames))
				{
					using (var s = package.GetStream(ani + ".ANI"))
						if (s == null || !aniLoader.TryParseSprite(s, ani, out frames, out _) || frames.Any(f => f == null))
							throw new InvalidDataException($"Unable to load {ani}.ANI from {package.Name}");

					frameCache[(package, ani)] = frames;
				}

				return frames;
			}

			var existingBits = new HashSet<string>(Directory.GetFiles(bitsDir).Select(Path.GetFileNameWithoutExtension), StringComparer.OrdinalIgnoreCase);

			// Collect every reference to an exported container sprite.
			var docs = utility.ModData.Manifest.Sequences.Select(s => new YamlLines(Path.Combine(modDir, s[(s.IndexOf('|') + 1)..]))).ToList();
			var cursorDocs = utility.ModData.Manifest.Cursors.Select(s => new YamlLines(Path.Combine(modDir, s[(s.IndexOf('|') + 1)..]))).ToList();
			var usages = new List<Usage>();

			foreach (var doc in docs)
			{
				for (var i = 0; i < doc.Count; i++)
				{
					if (doc.Key(i) != "Filename" || !doc.Value(i).StartsWith(SourcePrefix, StringComparison.Ordinal))
						continue;

					var image = doc.Key(doc.Ancestor(i, 0));
					var sequence = doc.Key(doc.Ancestor(i, 1));
					usages.Add(new Usage { Doc = doc, Line = i, Image = image, Sequence = sequence, Ani = AniName(doc.Value(i)) });
				}
			}

			foreach (var doc in cursorDocs)
				for (var i = 0; i < doc.Count; i++)
					if (doc.IsNode(i) && doc.Indent(i) == 1 && doc.Key(i).StartsWith(SourcePrefix, StringComparison.Ordinal))
						usages.Add(new Usage { Doc = doc, Line = i, Ani = AniName(doc.Key(i)), IsCursor = true });

			// Decide which sheet every sprite goes to.
			string GroupKey(Usage u)
			{
				if (u.IsCursor)
					return "cursor:" + u.Ani;

				if (UiSequences.Contains(u.Sequence))
					return "ui:" + u.Image + "-" + (u.Sequence == "icon-clicked" ? "icon" : u.Sequence);

				return "image:" + u.Image;
			}

			var groups = new Dictionary<string, Group>();
			var groupOfAni = new Dictionary<string, Group>();
			var usedNames = new HashSet<string>(existingBits, StringComparer.OrdinalIgnoreCase);
			var renamed = new List<string>();

			string UniqueName(string name, string ani)
			{
				if (usedNames.Add(name))
					return name;

				var alternative = name + "_" + PrefixOf(ani);
				if (!usedNames.Add(alternative))
					throw new InvalidOperationException($"Unable to find a unique sheet name for {name}");

				renamed.Add($"{name} -> {alternative}");
				return alternative;
			}

			foreach (var u in usages)
			{
				if (groupOfAni.ContainsKey(u.Ani))
					continue;

				// Sprites that are shared between several images go to a sheet shared by exactly that set of images.
				var keys = usages.Where(x => x.Ani == u.Ani).Select(GroupKey).Distinct().Order(StringComparer.Ordinal).ToList();
				var key = keys.Count > 1 ? "shared:" + string.Join(",", keys) : keys[0];
				if (!groups.TryGetValue(key, out var group))
				{
					string name;
					if (key.StartsWith("cursor:", StringComparison.Ordinal))
						name = u.Ani;
					else if (keys.Count == 1)
						name = key[(key.IndexOf(':') + 1)..];
					else
					{
						// A pair like ants_colony and ants_colony_turret is named after the more specific image,
						// anything shared more widely after the sprite itself.
						var names = keys.Select(k => k[(k.IndexOf(':') + 1)..]).OrderBy(n => n.Length).ToList();
						name = names.Count == 2 && names[1].StartsWith(names[0], StringComparison.Ordinal) ? names[1] : PrefixOf(u.Ani);
					}

					group = groups[key] = new Group { Name = UniqueName(name, u.Ani), Folder = bitsDir, Palette = gamePalette };
				}

				group.Anis.Add(u.Ani);
				groupOfAni[u.Ani] = group;
			}

			var report = new Report();
			foreach (var group in groups.Values)
			{
				var isUi = UiSequences.Any(s => group.Name.EndsWith("-" + s, StringComparison.Ordinal));
				var isCursor = usages.Any(u => u.IsCursor && u.Ani == group.Anis[0]);
				WriteGroup(group, a => LoadFrames(game, a), report, isUi || isCursor);
			}

			// Rewrite the YAML bottom-up, so that inserted lines don't move the lines still to be edited.
			foreach (var u in usages.OrderByDescending(u => u.Line))
			{
				var group = groupOfAni[u.Ani];
				var newPath = $"bits/{group.Name}.png";
				var offset = group.Base[u.Ani];

				if (u.IsCursor)
				{
					u.Doc.SetKey(u.Line, newPath);
					if (offset != 0)
						throw new InvalidOperationException("Cursor sheets must start at frame 0.");

					continue;
				}

				u.Doc.SetValue(u.Line, newPath);
				var siblings = u.Doc.Children(u.Doc.Ancestor(u.Line, u.Doc.Indent(u.Line) - 1)).ToList();
				var startLine = siblings.Cast<int?>().FirstOrDefault(l => u.Doc.Key(l.Value) == "Start");
				if (siblings.Any(l => u.Doc.Key(l) == "Frames" || u.Doc.Key(l) == "ShadowStart" || (u.Doc.Key(l) == "Length" && u.Doc.Value(l) == "*")))
					throw new InvalidOperationException($"{u.Doc.Path}:{u.Line + 1}: unsupported frame selection for {u.Ani}");

				if (offset == 0)
					continue;

				if (startLine != null)
					u.Doc.SetValue(startLine.Value, (int.Parse(u.Doc.Value(startLine.Value), CultureInfo.InvariantCulture) + offset).ToString(CultureInfo.InvariantCulture));
				else
					u.Doc.InsertAfter(u.Line, "Start", offset.ToString(CultureInfo.InvariantCulture));
			}

			foreach (var doc in docs.Concat(cursorDocs))
				doc.Save();

			Console.WriteLine($"Wrote {groups.Count} sheets for {groupOfAni.Count} used sprites.");
			foreach (var r in renamed)
				Console.WriteLine($"Renamed to avoid overwriting an existing bits file: {r}");

			// Export everything else.
			var unusedDir = Path.Combine(bitsDir, "unused");
			var unusedGroups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
			var skipped = new List<string>();
			foreach (var ani in AniNames(game))
			{
				if (groupOfAni.ContainsKey(ani))
					continue;

				if (SupersededSprites.Contains(ani))
				{
					skipped.Add(ani);
					continue;
				}

				var key = PrefixOf(ani);
				if (!unusedGroups.TryGetValue(key, out var group))
					group = unusedGroups[key] = new Group { Name = key, Folder = unusedDir, Palette = gamePalette };

				group.Anis.Add(ani);
			}

			var gameAnis = AniNames(game).ToHashSet();
			var menuGroups = new Dictionary<string, Group>(StringComparer.OrdinalIgnoreCase);
			var duplicates = 0;
			foreach (var ani in AniNames(start))
			{
				if (gameAnis.Contains(ani) && SameFrames(LoadFrames(game, ani), LoadFrames(start, ani)))
				{
					duplicates++;
					continue;
				}

				var key = PrefixOf(ani);
				if (!menuGroups.TryGetValue(key, out var group))
					group = menuGroups[key] = new Group { Name = key, Folder = Path.Combine(unusedDir, "menu"), Palette = startPalette };

				group.Anis.Add(ani);
			}

			foreach (var group in unusedGroups.Values)
				WriteGroup(group, a => LoadFrames(game, a), report, false);

			foreach (var group in menuGroups.Values)
				WriteGroup(group, a => LoadFrames(start, a), report, false);

			Console.WriteLine($"Wrote {unusedGroups.Count} sheets for {unusedGroups.Values.Sum(g => g.Anis.Count)} unused Game.DDF sprites.");
			Console.WriteLine($"Wrote {menuGroups.Count} sheets for {menuGroups.Values.Sum(g => g.Anis.Count)} Start.DDF sprites " +
				$"({duplicates} identical copies of Game.DDF sprites skipped).");
			Console.WriteLine($"Skipped {skipped.Count} sprites already replaced in bits: {string.Join(", ", skipped)}");

			// Images that are not part of any animation.
			foreach (var (package, label) in new[] { (game, "Game"), (start, "Start") })
			{
				var referenced = ReferencedDdfs(contentDir, label);
				var orphans = package.Contents.Where(c => c.EndsWith(".DDF", StringComparison.Ordinal))
					.Select(c => c[..^4]).Where(c => !referenced.Contains(c)).ToList();
				Console.WriteLine($"{label}.DDF: {orphans.Count(o => o.StartsWith("TE", StringComparison.Ordinal))} tile images and " +
					$"{orphans.Count(o => !o.StartsWith("TE", StringComparison.Ordinal))} other images are not used by any animation: " +
					string.Join(", ", orphans.Where(o => !o.StartsWith("TE", StringComparison.Ordinal))));
			}

			report.Print();
		}

		sealed class Report
		{
			public int Sheets;
			public int Frames;
			public int ShiftedFrames;
			public int Failures;
			public long SourceArea;
			public long SheetArea;
			public readonly List<string> Shifted = [];
			public readonly List<string> Padded = [];

			public void Print()
			{
				Console.WriteLine($"{Sheets} sheets, {Frames} frames, {Failures} verification failures.");
				Console.WriteLine($"Frame area: {SourceArea} px before, {SheetArea} px after padding to common bounds.");
				Console.WriteLine($"{ShiftedFrames} frames had odd-sized bounds that could not share the sheet's half-pixel alignment and moved by half a pixel:");
				foreach (var s in Shifted)
					Console.WriteLine("  " + s);

				foreach (var p in Padded)
					Console.WriteLine("WARNING: " + p);
			}
		}

		static string AniName(string path) => Path.GetFileNameWithoutExtension(path);

		static string PrefixOf(string ani)
		{
			var underscore = ani.IndexOf('_');
			if (underscore > 0)
				return ani[..underscore];

			var trimmed = ani.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
			return trimmed.Length > 0 ? trimmed : ani;
		}

		static IEnumerable<string> AniNames(DdfPackageLoader.DdfPackage package)
		{
			return package.Contents.Where(c => c.EndsWith(".ANI", StringComparison.Ordinal)).Select(c => c[..^4]);
		}

		static DdfPackageLoader.DdfPackage OpenDdf(string contentDir, string name)
		{
			return new DdfPackageLoader.DdfPackage(
				File.OpenRead(Path.Combine(contentDir, "Sprites", name + ".DDF")),
				File.OpenRead(Path.Combine(contentDir, "Sprites", name + ".ANI")), name + ".DDF");
		}

		static Color[] ReadPalette(DdfPackageLoader.DdfPackage package)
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
					colors[i] = Color.FromArgb(a == 4 ? 0xff : 0x00, r, g, b);
				}
			}

			return colors;
		}

		static HashSet<string> ReferencedDdfs(string contentDir, string name)
		{
			var result = new HashSet<string>();
			using (var s = File.OpenRead(Path.Combine(contentDir, "Sprites", name + ".ANI")))
			{
				var numImages = s.ReadUInt32();
				for (var i = 0; i < numImages; i++)
				{
					s.Position += 32;
					result.Add(s.ReadASCII(32).Replace("\0", string.Empty));
					s.Position += 4 * 5;
					var numUnkB = s.ReadUInt32();
					var numPoints = s.ReadUInt32();
					s.Position += numUnkB * (32 + 32 + 4 * 4);
					s.Position += numPoints * (32 + 32 + 4 * 2);
				}
			}

			return result;
		}

		static bool SameFrames(ISpriteFrame[] a, ISpriteFrame[] b)
		{
			return a.Length == b.Length && a.Zip(b).All(p =>
				p.First.Size == p.Second.Size && p.First.Offset == p.Second.Offset && p.First.Data.AsSpan().SequenceEqual(p.Second.Data));
		}

		static string Format(float value) => value.ToString(CultureInfo.InvariantCulture);

		static float Frac(float v) => v - MathF.Floor(v);

		static void WriteGroup(Group group, Func<string, ISpriteFrame[]> load, Report report, bool mustNotPad)
		{
			var frames = new List<ISpriteFrame>();
			var labels = new List<string>();
			foreach (var ani in group.Anis)
			{
				group.Base[ani] = frames.Count;
				var aniFrames = load(ani);
				for (var i = 0; i < aniFrames.Length; i++)
					labels.Add($"{ani}[{i}]");

				frames.AddRange(aniFrames);
			}

			// Top-left corner of every frame relative to the actor position, as the original frames are drawn.
			var topLeft = frames.Select(f => f.Offset - f.Size.ToVector2() / 2).ToArray();

			// Frames with odd and even sizes have top-left corners that differ by half a pixel.
			// A common frame size and offset can only keep one of the two alignments, so keep the most common one.
			var fracX = topLeft.GroupBy(t => Frac(t.X)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
			var fracY = topLeft.GroupBy(t => Frac(t.Y)).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).First().Key;
			var aligned = topLeft.Select(t => new Vector2(MathF.Floor(t.X - fracX) + fracX, MathF.Floor(t.Y - fracY) + fracY)).ToArray();

			var minX = aligned.Min(t => t.X);
			var minY = aligned.Min(t => t.Y);
			var positions = aligned.Select(t => new int2((int)MathF.Round(t.X - minX), (int)MathF.Round(t.Y - minY))).ToArray();
			var width = frames.Select((f, i) => positions[i].X + f.Size.Width).Max();
			var height = frames.Select((f, i) => positions[i].Y + f.Size.Height).Max();
			var offset = new Vector2(minX + width / 2f, minY + height / 2f);

			if (mustNotPad && frames.Any(f => f.Size.Width != width || f.Size.Height != height))
				report.Padded.Add($"{group.Name} is drawn by the UI but its frames needed padding to share bounds.");

			var columns = (int)Math.Ceiling(Math.Sqrt(frames.Count));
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

			var metadata = new Dictionary<string, string>
			{
				["FrameSize"] = $"{width},{height}",
				["FrameAmount"] = frames.Count.ToString(CultureInfo.InvariantCulture),
				["Offset"] = $"{Format(offset.X)},{Format(offset.Y)}"
			};

			Directory.CreateDirectory(group.Folder);
			var path = Path.Combine(group.Folder, group.Name + ".png");
			if (File.Exists(path))
				throw new InvalidOperationException($"Refusing to overwrite {path}");

			new Png(data, SpriteFrameType.Indexed8, sheetWidth, rows * height, group.Palette, metadata).Save(path);

			// Read the sheet back and check that every frame is drawn at the same place with the same pixels.
			ISpriteFrame[] loaded;
			using (var s = File.OpenRead(path))
				if (!new PngSheetLoader().TryParseSprite(s, path, out loaded, out _))
					throw new InvalidDataException($"Unable to read back {path}");

			var shifted = 0;
			var ok = loaded.Length == frames.Count;
			for (var i = 0; ok && i < frames.Count; i++)
			{
				var f = frames[i];
				var l = loaded[i];
				var drawnAt = l.Offset - l.Size.ToVector2() / 2 + positions[i].ToVector2();
				var delta = drawnAt - topLeft[i];
				if (Math.Abs(delta.X) > 0.5f || Math.Abs(delta.Y) > 0.5f)
					ok = false;
				else if (delta != Vector2.Zero)
					shifted++;

				for (var y = 0; ok && y < l.Size.Height; y++)
				{
					for (var x = 0; x < l.Size.Width; x++)
					{
						var fx = x - positions[i].X;
						var fy = y - positions[i].Y;
						var inside = fx >= 0 && fy >= 0 && fx < f.Size.Width && fy < f.Size.Height;
						var expected = inside ? f.Data[fy * f.Size.Width + fx] : (byte)0;
						if (l.Data[y * l.Size.Width + x] != expected)
						{
							ok = false;
							break;
						}
					}
				}
			}

			if (!ok)
			{
				Console.WriteLine($"Verification failed: {path}");
				report.Failures++;
			}

			if (shifted > 0)
				report.Shifted.Add($"{Path.GetRelativePath(Path.GetDirectoryName(group.Folder) ?? "", path)}: {shifted} of {frames.Count}");

			report.Sheets++;
			report.Frames += frames.Count;
			report.ShiftedFrames += shifted;
			report.SourceArea += frames.Sum(f => (long)f.Size.Width * f.Size.Height);
			report.SheetArea += (long)frames.Count * width * height;
		}
	}

	/// <summary>Line based YAML editing that keeps comments and formatting intact.</summary>
	sealed class YamlLines
	{
		public readonly string Path;
		readonly List<string> lines;
		readonly string newline;

		public YamlLines(string path)
		{
			Path = path;
			var text = File.ReadAllText(path);
			newline = text.Contains("\r\n") ? "\r\n" : "\n";
			lines = text.Split(newline).ToList();
		}

		public int Count => lines.Count;

		string Content(int i)
		{
			var line = lines[i];
			var comment = line.IndexOf('#');
			return (comment >= 0 ? line[..comment] : line).TrimEnd();
		}

		public bool IsNode(int i) => Content(i).Trim().Length > 0;

		public int Indent(int i)
		{
			var line = lines[i];
			var n = 0;
			while (n < line.Length && line[n] == '\t')
				n++;

			return n;
		}

		public string Key(int i)
		{
			if (!IsNode(i))
				return null;

			var content = Content(i).Trim();
			var colon = content.IndexOf(':');
			return colon >= 0 ? content[..colon] : content;
		}

		public string Value(int i)
		{
			var content = Content(i).Trim();
			var colon = content.IndexOf(':');
			return colon >= 0 ? content[(colon + 1)..].Trim() : "";
		}

		/// <summary>The closest node above line i (or line i itself) at the given indentation.</summary>
		public int Ancestor(int i, int indent)
		{
			for (var j = i; j >= 0; j--)
				if (IsNode(j) && Indent(j) == indent)
					return j;

			throw new InvalidDataException($"{Path}:{i + 1}: no parent node");
		}

		public IEnumerable<int> Children(int parent)
		{
			var indent = Indent(parent);
			for (var j = parent + 1; j < lines.Count; j++)
			{
				if (!IsNode(j))
					continue;

				if (Indent(j) <= indent)
					yield break;

				if (Indent(j) == indent + 1)
					yield return j;
			}
		}

		public void SetValue(int i, string value)
		{
			var line = lines[i];
			var comment = line.IndexOf('#');
			var tail = comment >= 0 ? " " + line[comment..] : "";
			lines[i] = new string('\t', Indent(i)) + Key(i) + ": " + value + tail;
		}

		public void SetKey(int i, string key)
		{
			var line = lines[i];
			var colon = line.IndexOf(':');
			lines[i] = new string('\t', Indent(i)) + key + line[colon..];
		}

		public void InsertAfter(int i, string key, string value)
		{
			lines.Insert(i + 1, new string('\t', Indent(i)) + key + ": " + value);
		}

		public void Save()
		{
			File.WriteAllText(Path, string.Join(newline, lines));
		}
	}
}
