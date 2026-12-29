// ORE - Other Route Editor
// File: Imagery/ImageCodec.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-21 17:33 UTC  Created (P8 map imagery, build step 3). RgbaImage (8-bit RGBA, row 0 at the top) and ImageCodec:
//                         JPEG / PNG / GIF decoded with Windows' own GDI+ (System.Drawing, patched by Windows Update, no
//                         extra library), 24 / 32-bit BMP read directly on any system (used by the Linux test harness),
//                         PNG written with GDI+. Decode refuses images over 16384 px a side.
//   2026-12-21 17:45 UTC  GDI+ decode draws at the image's pixel size (DrawImageUnscaled scaled images that carry their own DPI).
//   2026-12-29 00:34 UTC  User: Convert to PNG in the shape viewer: SavePngAlpha keeps the transparency.

using System;
using System.IO;

namespace ORE.Imagery
{
    public sealed class RgbaImage
    {
        public readonly int Width, Height;
        public readonly byte[] Data; // RGBA, row-major, top row first
        public RgbaImage(int w, int h) { Width = w; Height = h; Data = new byte[w * h * 4]; }
        public RgbaImage(int w, int h, byte[] data) { Width = w; Height = h; Data = data; }

        /// <summary>Bilinear sample at pixel coordinates (pixel centres at i + 0.5); false outside or on transparent pixels.</summary>
        public bool Sample(double x, double y, out byte r, out byte g, out byte b)
        {
            r = g = b = 0;
            double fx = x - 0.5, fy = y - 0.5;
            if (fx < -0.5 || fy < -0.5 || fx > Width - 0.5 || fy > Height - 0.5) return false;
            int x0 = (int)Math.Floor(fx), y0 = (int)Math.Floor(fy);
            double tx = fx - x0, ty = fy - y0;
            double sr = 0, sg = 0, sb = 0, sw = 0;
            for (int j = 0; j < 2; j++)
                for (int i = 0; i < 2; i++)
                {
                    int xx = Math.Max(0, Math.Min(Width - 1, x0 + i)), yy = Math.Max(0, Math.Min(Height - 1, y0 + j));
                    int o = (yy * Width + xx) * 4;
                    if (Data[o + 3] < 128) continue;
                    double w = (i == 0 ? 1 - tx : tx) * (j == 0 ? 1 - ty : ty);
                    sr += w * Data[o]; sg += w * Data[o + 1]; sb += w * Data[o + 2]; sw += w;
                }
            if (sw < 1e-6) return false;
            r = (byte)Math.Round(sr / sw); g = (byte)Math.Round(sg / sw); b = (byte)Math.Round(sb / sw);
            return true;
        }
    }

    public static class ImageCodec
    {
        public const int MaxSide = 16384;

        public static RgbaImage Decode(byte[] bytes)
        {
            if (bytes == null || bytes.Length < 8) throw new InvalidDataException("empty image");
            if (bytes[0] == 'B' && bytes[1] == 'M') return DecodeBmp(bytes);
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("JPEG / PNG decoding needs Windows (GDI+)");
            return DecodeGdi(bytes);
        }

        /// <summary>True when the bytes look like an image (not an error page).</summary>
        public static bool LooksLikeImage(byte[] b) =>
            b != null && b.Length > 8 && ((b[0] == 0xFF && b[1] == 0xD8) || (b[0] == 0x89 && b[1] == 'P' && b[2] == 'N' && b[3] == 'G') || (b[0] == 'B' && b[1] == 'M') || (b[0] == 'G' && b[1] == 'I' && b[2] == 'F'));

        static RgbaImage DecodeGdi(byte[] bytes)
        {
#pragma warning disable CA1416
            using (var ms = new MemoryStream(bytes))
            using (var src = new System.Drawing.Bitmap(ms))
            {
                if (src.Width > MaxSide || src.Height > MaxSide) throw new InvalidDataException("image too large");
                using (var bmp = new System.Drawing.Bitmap(src.Width, src.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    using (var g = System.Drawing.Graphics.FromImage(bmp)) g.DrawImage(src, new System.Drawing.Rectangle(0, 0, src.Width, src.Height));
                    var rect = new System.Drawing.Rectangle(0, 0, bmp.Width, bmp.Height);
                    var bd = bmp.LockBits(rect, System.Drawing.Imaging.ImageLockMode.ReadOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                    var img = new RgbaImage(bmp.Width, bmp.Height);
                    var row = new byte[bmp.Width * 4];
                    for (int y = 0; y < bmp.Height; y++)
                    {
                        System.Runtime.InteropServices.Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, row.Length);
                        for (int x = 0; x < bmp.Width; x++)
                        {
                            int o = (y * bmp.Width + x) * 4;
                            img.Data[o] = row[x * 4 + 2]; img.Data[o + 1] = row[x * 4 + 1]; img.Data[o + 2] = row[x * 4]; img.Data[o + 3] = row[x * 4 + 3];
                        }
                    }
                    bmp.UnlockBits(bd);
                    return img;
                }
            }
#pragma warning restore CA1416
        }

        static RgbaImage DecodeBmp(byte[] b)
        {
            int off = BitConverter.ToInt32(b, 10), w = BitConverter.ToInt32(b, 18), h = BitConverter.ToInt32(b, 22);
            int bpp = BitConverter.ToInt16(b, 28), comp = BitConverter.ToInt32(b, 30);
            if ((bpp != 24 && bpp != 32) || (comp != 0 && comp != 3)) throw new InvalidDataException("only 24 / 32-bit BMP is read");
            bool bottomUp = h > 0; h = Math.Abs(h);
            if (w <= 0 || w > MaxSide || h > MaxSide) throw new InvalidDataException("bad BMP size");
            int stride = ((w * bpp / 8) + 3) & ~3;
            var img = new RgbaImage(w, h);
            for (int y = 0; y < h; y++)
            {
                int src = off + (bottomUp ? h - 1 - y : y) * stride;
                for (int x = 0; x < w; x++)
                {
                    int s = src + x * bpp / 8, o = (y * w + x) * 4;
                    img.Data[o] = b[s + 2]; img.Data[o + 1] = b[s + 1]; img.Data[o + 2] = b[s]; img.Data[o + 3] = bpp == 32 ? b[s + 3] : (byte)255;
                }
            }
            return img;
        }

        public static byte[] EncodeBmp(RgbaImage img)
        {
            int stride = (img.Width * 3 + 3) & ~3, size = 54 + stride * img.Height;
            var b = new byte[size];
            b[0] = (byte)'B'; b[1] = (byte)'M';
            BitConverter.GetBytes(size).CopyTo(b, 2); BitConverter.GetBytes(54).CopyTo(b, 10); BitConverter.GetBytes(40).CopyTo(b, 14);
            BitConverter.GetBytes(img.Width).CopyTo(b, 18); BitConverter.GetBytes(-img.Height).CopyTo(b, 22);
            BitConverter.GetBytes((short)1).CopyTo(b, 26); BitConverter.GetBytes((short)24).CopyTo(b, 28);
            for (int y = 0; y < img.Height; y++)
                for (int x = 0; x < img.Width; x++)
                {
                    int o = (y * img.Width + x) * 4, d = 54 + y * stride + x * 3;
                    b[d] = img.Data[o + 2]; b[d + 1] = img.Data[o + 1]; b[d + 2] = img.Data[o];
                }
            return b;
        }

        /// <summary>A PNG with 32 bits when any pixel is see-through, with 24 bits otherwise.</summary>
        public static void SavePngAlpha(RgbaImage img, string path)
        {
            var solid = true;
            for (var i = 3; solid && i < img.Data.Length; i += 4) solid = img.Data[i] == 255;
            if (solid) { SavePng(img, path); return; }
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("PNG writing needs Windows (GDI+)");
#pragma warning disable CA1416
            using (var bmp = new System.Drawing.Bitmap(img.Width, img.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            {
                var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, img.Width, img.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                var row = new byte[img.Width * 4];
                for (int y = 0; y < img.Height; y++)
                {
                    for (int x = 0, o = y * img.Width * 4; x < row.Length; x += 4, o += 4)
                    { row[x] = img.Data[o + 2]; row[x + 1] = img.Data[o + 1]; row[x + 2] = img.Data[o]; row[x + 3] = img.Data[o + 3]; }
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, row.Length);
                }
                bmp.UnlockBits(bd);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
#pragma warning restore CA1416
        }

        public static void SavePng(RgbaImage img, string path)
        {
            if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("PNG writing needs Windows (GDI+)");
#pragma warning disable CA1416
            using (var bmp = new System.Drawing.Bitmap(img.Width, img.Height, System.Drawing.Imaging.PixelFormat.Format24bppRgb))
            {
                var bd = bmp.LockBits(new System.Drawing.Rectangle(0, 0, img.Width, img.Height), System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
                var row = new byte[bd.Stride];
                for (int y = 0; y < img.Height; y++)
                {
                    for (int x = 0; x < img.Width; x++)
                    {
                        int o = (y * img.Width + x) * 4;
                        row[x * 3] = img.Data[o + 2]; row[x * 3 + 1] = img.Data[o + 1]; row[x * 3 + 2] = img.Data[o];
                    }
                    System.Runtime.InteropServices.Marshal.Copy(row, 0, bd.Scan0 + y * bd.Stride, bd.Stride);
                }
                bmp.UnlockBits(bd);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
#pragma warning restore CA1416
        }
    }
}
