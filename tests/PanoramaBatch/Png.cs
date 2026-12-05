// A minimal 8-bit RGB PNG writer (filter Sub on every row, zlib by ZLibStream): deterministic bytes for the same pixels.

using System.IO;
using System.IO.Compression;

namespace PanoramaBatch
{
    internal static class Png
    {
        private static readonly uint[] Crc = MakeCrc();

        private static uint[] MakeCrc()
        {
            var t = new uint[256];
            for (uint n = 0; n < 256; n++)
            {
                uint c = n;
                for (int k = 0; k < 8; k++)
                    c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                t[n] = c;
            }
            return t;
        }

        private static void U32(Stream s, uint v)
        {
            s.WriteByte((byte)(v >> 24));
            s.WriteByte((byte)(v >> 16));
            s.WriteByte((byte)(v >> 8));
            s.WriteByte((byte)v);
        }

        private static void Chunk(Stream s, string type, byte[] data)
        {
            byte[] t = System.Text.Encoding.ASCII.GetBytes(type);
            U32(s, (uint)data.Length);
            s.Write(t, 0, 4);
            s.Write(data, 0, data.Length);
            uint c = 0xFFFFFFFFu;
            foreach (byte b in t) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
            foreach (byte b in data) c = Crc[(c ^ b) & 0xFF] ^ (c >> 8);
            U32(s, c ^ 0xFFFFFFFFu);
        }

        public static byte[] EncodeRgb(byte[] rgb, int w, int h)
        {
            var raw = new byte[h * (w * 3 + 1)];
            for (int y = 0; y < h; y++)
            {
                int o = y * (w * 3 + 1);
                raw[o] = 1;
                for (int i = 0; i < w * 3; i++)
                    raw[o + 1 + i] = (byte)(rgb[y * w * 3 + i] - (i >= 3 ? rgb[y * w * 3 + i - 3] : 0));
            }
            byte[] z;
            using (var ms = new MemoryStream())
            {
                using (var zs = new ZLibStream(ms, CompressionLevel.Optimal, true))
                    zs.Write(raw, 0, raw.Length);
                z = ms.ToArray();
            }
            using var png = new MemoryStream();
            png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            var ihdr = new byte[13];
            ihdr[0] = (byte)(w >> 24); ihdr[1] = (byte)(w >> 16); ihdr[2] = (byte)(w >> 8); ihdr[3] = (byte)w;
            ihdr[4] = (byte)(h >> 24); ihdr[5] = (byte)(h >> 16); ihdr[6] = (byte)(h >> 8); ihdr[7] = (byte)h;
            ihdr[8] = 8; ihdr[9] = 2;
            Chunk(png, "IHDR", ihdr);
            Chunk(png, "IDAT", z);
            Chunk(png, "IEND", System.Array.Empty<byte>());
            return png.ToArray();
        }

        /// <summary>Reads back an 8-bit RGB PNG (all five filters: this writer's None / Sub / Up, T346 PosterPng's Paeth too); null for anything else.</summary>
        public static byte[] DecodeRgb(byte[] png, out int w, out int h)
        {
            w = h = 0;
            if (png.Length < 33 || png[0] != 137 || png[1] != 80)
                return null;
            var idat = new MemoryStream();
            for (int o = 8; o + 8 <= png.Length;)
            {
                int len = png[o] << 24 | png[o + 1] << 16 | png[o + 2] << 8 | png[o + 3];
                string type = System.Text.Encoding.ASCII.GetString(png, o + 4, 4);
                if (type == "IHDR")
                {
                    w = png[o + 8] << 24 | png[o + 9] << 16 | png[o + 10] << 8 | png[o + 11];
                    h = png[o + 12] << 24 | png[o + 13] << 16 | png[o + 14] << 8 | png[o + 15];
                    if (png[o + 16] != 8 || png[o + 17] != 2)
                        return null;
                }
                else if (type == "IDAT")
                    idat.Write(png, o + 8, len);
                o += 12 + len;
            }
            idat.Position = 0;
            var raw = new MemoryStream();
            using (var zs = new ZLibStream(idat, CompressionMode.Decompress))
                zs.CopyTo(raw);
            byte[] r = raw.ToArray();
            int stride = w * 3;
            if (r.Length != h * (stride + 1))
                return null;
            var outp = new byte[h * stride];
            for (int y = 0; y < h; y++)
            {
                byte f = r[y * (stride + 1)];
                if (f > 4)
                    return null;
                for (int i = 0; i < stride; i++)
                {
                    byte v = r[y * (stride + 1) + 1 + i];
                    int left = i >= 3 ? outp[y * stride + i - 3] : 0, up = y > 0 ? outp[(y - 1) * stride + i] : 0;
                    int ul = i >= 3 && y > 0 ? outp[(y - 1) * stride + i - 3] : 0;
                    int pred = f == 0 ? 0 : f == 1 ? left : f == 2 ? up : f == 3 ? (left + up) / 2 : Paeth(left, up, ul);
                    outp[y * stride + i] = (byte)(v + pred);
                }
            }
            return outp;
        }

        private static int Paeth(int a, int b, int c)
        {
            int p = a + b - c, pa = System.Math.Abs(p - a), pb = System.Math.Abs(p - b), pc = System.Math.Abs(p - c);
            return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
        }

        public static byte[] Crop(byte[] rgb, int w, int x0, int y0, int cw, int ch)
        {
            var o = new byte[cw * ch * 3];
            for (int y = 0; y < ch; y++)
                System.Array.Copy(rgb, ((y0 + y) * w + x0) * 3, o, y * cw * 3, cw * 3);
            return o;
        }
    }
}
