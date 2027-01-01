// SPDX-License-Identifier: MPL-2.0
using System;
using System.IO;
using System.IO.Compression;

namespace SilkSongGodHome
{
    internal static class GodhomeFiles
    {
        internal const string Transitions = "gg_battle_transitions.bundle.gz";

        // GZip stores the original size in the last four bytes. Bound the
        // allocation and reject incomplete streams before passing them to Unity.
        internal static byte[] ReadTransitions()
        {
            using var source = typeof(GodhomeFiles).Assembly.GetManifestResourceStream("SilkSongGodHome.Assets." + Transitions)
                ?? throw new InvalidDataException("Missing embedded transition bundle.");
            if (source.Length < 18) throw new InvalidDataException("Truncated transition file.");
            source.Seek(-4, SeekOrigin.End);
            int length = new BinaryReader(source).ReadInt32();
            if (length <= 0 || length > 64 * 1024 * 1024)
                throw new InvalidDataException("Invalid transition bundle size.");
            source.Position = 0;
            using var gzip = new GZipStream(source, CompressionMode.Decompress);
            var data = new byte[length];
            int offset = 0;
            while (offset < length)
            {
                int n = gzip.Read(data, offset, length - offset);
                if (n == 0) throw new EndOfStreamException("Incomplete transition bundle.");
                offset += n;
            }
            if (gzip.ReadByte() != -1) throw new InvalidDataException("Transition bundle size mismatch.");
            return data;
        }
    }
}
