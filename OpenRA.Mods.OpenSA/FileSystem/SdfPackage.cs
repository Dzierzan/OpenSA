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
using System.IO;
using OpenRA.FileSystem;
using OpenRA.Primitives;

namespace OpenRA.Mods.OpenSA.FileSystem
{
	public class SdfPackageLoader : IPackageLoader
	{
		public sealed class SdfSegmentStream : SegmentStream
		{
			public long SdfPosition { get; }

			public SdfSegmentStream(Stream stream, long offset)
				: base(stream, 0, stream.Length)
			{
				SdfPosition = offset;
			}

			// The underlying stream is owned by the package, so it must not be disposed here.
#pragma warning disable CA2215
			protected override void Dispose(bool disposing)
			{
			}
#pragma warning restore CA2215
		}

		public sealed class SdfPackage : IReadOnlyPackage
		{
			public string Name { get; }
			public IEnumerable<string> Contents { get { return index.Keys; } }

			readonly Dictionary<string, long> index = [];
			readonly Stream s;

			public SdfPackage(Stream sBase, string filename)
			{
				s = sBase;
				Name = filename;

				var numFiles = sBase.ReadUInt32();

				for (var i = 0; i < numFiles; i++)
				{
					var fileName = sBase.ReadASCII(64).Replace("\0", string.Empty);
					sBase.Position += 28;

					while (index.ContainsKey(fileName + ".SDF"))
						fileName += "_Z";

					index.Add(fileName + ".SDF", sBase.Position - 28);
				}
			}

			public Stream GetStream(string filename)
			{
				if (!index.TryGetValue(filename, out var e))
					return null;

				return new SdfSegmentStream(s, e);
			}

			public IReadOnlyPackage OpenPackage(string filename, OpenRA.FileSystem.FileSystem context)
			{
				// Not implemented
				return null;
			}

			public bool Contains(string filename)
			{
				return index.ContainsKey(filename);
			}

			public void Dispose()
			{
				s.Dispose();
			}
		}

		public bool TryParsePackage(Stream s, string filename, OpenRA.FileSystem.FileSystem context,
			out IReadOnlyPackage package)
		{
			if (!filename.EndsWith("SDF", StringComparison.Ordinal))
			{
				package = null;
				return false;
			}

			package = new SdfPackage(s, filename);
			return true;
		}
	}
}
