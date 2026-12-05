// PosterPng.cs - T346 "Save as picture": the PNG file of the export, written by our own code instead of Texture2D.EncodeToPNG (a
// main-thread call that would stall the frame for a 4096 x 2560 picture: hundreds of ms).
//   FilterRow (Burst, one row per job index): the picture's RGBA canvas row to a PNG scanline (RGB, 8 bit), the filter of the four
//     (None, Sub, Up, Paeth) with the smallest sum of absolute bytes (the PNG spec's suggested heuristic, RFC 2083 section 9.6).
//   Zlib, Png, Write (the export's own thread, plain .NET: System.IO and System.IO.Compression only, no Unity or Game API): the zlib
//     stream (RFC 1950: the two header bytes, DeflateStream's raw deflate, the Adler-32), the IHDR / IDAT / IEND chunks with their
//     CRC-32, the file created new (an existing file is never overwritten: " (2)" and on; a failed write deletes its half file).
//   r9 (export hitch): the scanlines and the zlib stream are read from the caller's memory a chunk at a time (IByteSource; the game's
//     native buffers), through one reusable chunk. The 1.1 T346 writer copied 31 MB of parts to the managed heap and grew two
//     MemoryStreams per picture (about 70 MB of garbage per export). The bytes in the file are the same (PT-13).
// The test host (tests/PanoramaBatch) runs the same code and reads the file back with its own decoder (PT-9).

using System;
using System.IO;
using System.IO.Compression;

namespace SkiResortMod.Systems
{
    public static class PosterPng
    {
        /// <summary>Bytes per scanline: the filter byte, then RGB.</summary>
        public static int RowBytes(int w) => 1 + 3 * w;

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c;
            int pa = p > a ? p - a : a - p, pb = p > b ? p - b : b - p, pc = p > c ? p - c : c - p;
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        /// <summary>Channel k (0 r, 1 g, 2 b) of the canvas pixel (PackRgba: r in the low byte).</summary>
        private static int Channel(uint px, int k) => (int)((px >> (8 * k)) & 0xFF);

        private static int Predict(int filter, int a, int b, int c) =>
            filter == 1 ? a : filter == 2 ? b : filter == 4 ? Paeth(a, b, c) : 0;

        /// <summary>Scanline y of the picture into raw (at y * RowBytes(w)): the best of None / Sub / Up / Paeth.</summary>
        public static void FilterRow<TP, TB>(ref TP canvas, ref TB raw, int w, int y)
            where TP : struct, PanoramaPasses.IItems<uint> where TB : struct, PanoramaPasses.IItems<byte>
        {
            int best = 0;
            long bestSum = long.MaxValue;
            for (int fi = 0; fi < 4; fi++)
            {
                int filter = fi == 3 ? 4 : fi;
                long sum = 0;
                for (int x = 0; x < w && sum < bestSum; x++)
                {
                    uint px = canvas.Get(y * w + x);
                    uint left = x > 0 ? canvas.Get(y * w + x - 1) : 0u;
                    uint up = y > 0 ? canvas.Get((y - 1) * w + x) : 0u;
                    uint ul = x > 0 && y > 0 ? canvas.Get((y - 1) * w + x - 1) : 0u;
                    for (int k = 0; k < 3; k++)
                    {
                        int v = (Channel(px, k) - Predict(filter, Channel(left, k), Channel(up, k), Channel(ul, k))) & 0xFF;
                        sum += v < 128 ? v : 256 - v;
                    }
                }
                if (sum < bestSum)
                {
                    bestSum = sum;
                    best = filter;
                }
            }
            int at = y * RowBytes(w);
            raw.Set(at, (byte)best);
            for (int x = 0; x < w; x++)
            {
                uint px = canvas.Get(y * w + x);
                uint left = x > 0 ? canvas.Get(y * w + x - 1) : 0u;
                uint up = y > 0 ? canvas.Get((y - 1) * w + x) : 0u;
                uint ul = x > 0 && y > 0 ? canvas.Get((y - 1) * w + x - 1) : 0u;
                for (int k = 0; k < 3; k++)
                    raw.Set(at + 1 + 3 * x + k, (byte)((Channel(px, k) - Predict(best, Channel(left, k), Channel(up, k), Channel(ul, k))) & 0xFF));
            }
        }

        // ---- the file (worker thread) ---------------------------------------------------------------------------------------------------

        private static uint[] s_Crc;

        private static uint[] CrcTable()
        {
            uint[] t = s_Crc;
            if (t != null)
                return t;
            t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return s_Crc = t;
        }

        private static uint Crc(uint crc, byte[] b, int start, int count)
        {
            uint[] t = CrcTable();
            uint c = crc;
            for (int i = start; i < start + count; i++)
                c = t[(c ^ b[i]) & 0xFF] ^ (c >> 8);
            return c;
        }

        private static void BigEndian(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }

        private static void Chunk(Stream s, string type, byte[] data, int count)
        {
            var head = new byte[8];
            BigEndian(head, 0, (uint)count);
            for (int i = 0; i < 4; i++)
                head[4 + i] = (byte)type[i];
            s.Write(head, 0, 8);
            uint crc = Crc(0xFFFFFFFFu, head, 4, 4);
            if (count > 0)
            {
                s.Write(data, 0, count);
                crc = Crc(crc, data, 0, count);
            }
            var tail = new byte[4];
            BigEndian(tail, 0, crc ^ 0xFFFFFFFFu);
            s.Write(tail, 0, 4);
        }

        // ---- r9: streamed from the caller's memory (the game: native buffers), one reusable chunk, nothing large on the managed heap ------

        /// <summary>Bytes the encoder reads in order, a chunk at a time (the game: a NativeArray; the host: an array).</summary>
        public interface IByteSource
        {
            long Length { get; }
            void Read(long at, byte[] buf, int count);
        }

        /// <summary>An array as a source (the host, the tests).</summary>
        public sealed class ArraySource : IByteSource
        {
            private readonly byte[] m_A;
            private readonly long m_N;

            public ArraySource(byte[] a, long n)
            {
                m_A = a;
                m_N = n;
            }

            public long Length => m_N;

            public void Read(long at, byte[] buf, int count) => Buffer.BlockCopy(m_A, (int)at, buf, 0, count);
        }

        /// <summary>The zlib stream of the filtered scanlines into z (RFC 1950): CMF 0x78 (deflate, 32 K window), FLG 0x9C (default level;
        /// 0x789C % 31 == 0), the raw deflate, the Adler-32 big-endian. The scanlines go to DeflateStream in chunk-sized parts (the chunk is
        /// the caller's, reused: ExportPartBytes, the same parts as the 1.1 T346 writer, so the same bytes). Returns the bytes written.</summary>
        public static long Zlib(IByteSource raw, Stream z, byte[] chunk)
        {
            long start = z.Position;
            uint s1 = 1, s2 = 0;
            z.WriteByte(0x78);
            z.WriteByte(0x9C);
            using (var d = new DeflateStream(z, CompressionLevel.Optimal, true))
                for (long at = 0; at < raw.Length;)
                {
                    int n = (int)Math.Min(chunk.Length, raw.Length - at);
                    raw.Read(at, chunk, n);
                    d.Write(chunk, 0, n);
                    for (int i = 0; i < n;)
                    {
                        int end = Math.Min(n, i + 5552);   // the largest run before the sums must be reduced (zlib's NMAX)
                        for (; i < end; i++)
                        {
                            s1 += chunk[i];
                            s2 += s1;
                        }
                        s1 %= 65521;
                        s2 %= 65521;
                    }
                    at += n;
                }
            var adler = new byte[4];
            BigEndian(adler, 0, (s2 << 16) | s1);
            z.Write(adler, 0, 4);
            return z.Position - start;
        }

        /// <summary>The PNG file into s: signature, IHDR (8-bit RGB), one IDAT of the zlib stream (read a chunk at a time), IEND.</summary>
        public static void Png(Stream s, int w, int h, IByteSource zlib, byte[] chunk)
        {
            s.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var ihdr = new byte[13];
            BigEndian(ihdr, 0, (uint)w);
            BigEndian(ihdr, 4, (uint)h);
            ihdr[8] = 8;    // bit depth
            ihdr[9] = 2;    // color type: RGB
            Chunk(s, "IHDR", ihdr, 13);
            // IDAT, streamed: length, type, the data, CRC-32 over type and data
            var head = new byte[8];
            BigEndian(head, 0, (uint)zlib.Length);
            for (int i = 0; i < 4; i++)
                head[4 + i] = (byte)"IDAT"[i];
            s.Write(head, 0, 8);
            uint crc = Crc(0xFFFFFFFFu, head, 4, 4);
            for (long at = 0; at < zlib.Length;)
            {
                int n = (int)Math.Min(chunk.Length, zlib.Length - at);
                zlib.Read(at, chunk, n);
                s.Write(chunk, 0, n);
                crc = Crc(crc, chunk, 0, n);
                at += n;
            }
            var tail = new byte[4];
            BigEndian(tail, 0, crc ^ 0xFFFFFFFFu);
            s.Write(tail, 0, 4);
            Chunk(s, "IEND", null, 0);
        }

        /// <summary>Creates the file in folder as name n = 1, 2, ... (fileName(n)), never over an existing file, and writes it with body.
        /// Returns the path.</summary>
        public static string Write(string folder, Func<int, string> fileName, Action<Stream> body)
        {
            Directory.CreateDirectory(folder);
            for (int n = 1; n < 1000; n++)
            {
                string path = Path.Combine(folder, fileName(n));
                if (File.Exists(path))
                    continue;
                FileStream f;
                try
                {
                    f = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                }
                catch (IOException) when (File.Exists(path))
                {
                    continue;   // made by someone else between the check and the create: the next number
                }
                try
                {
                    using (f)
                        body(f);
                }
                catch (Exception)
                {
                    try
                    {
                        File.Delete(path);   // no half picture left behind (a full disk, a canceled export)
                    }
                    catch (Exception)
                    {
                        // the write's own error is the one to report
                    }
                    throw;
                }
                return path;
            }
            throw new IOException("no free file name (999 pictures of this area today)");
        }
    }
}
