// Draws the WinTab Widget logo and saves:
//   assets\logo.ico   every size Windows uses (16–256 px), for the exe, tray and windows
//   assets\logo.png   512 px, for the README / GitHub
// Run tools\make-logo.ps1 to rebuild them.
//
// The design: a rounded square in a purple-to-blue gradient with two stacked windows (the switcher)
// and a Tab arrow ⇥ on the front one. Small sizes drop the arrow so they stay readable.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

static class MakeLogo
{
    static readonly Color Top = Color.FromArgb(139, 108, 255);    // purple
    static readonly Color Bottom = Color.FromArgb(61, 123, 255);  // blue
    static readonly Color Ink = Color.FromArgb(84, 96, 255);      // arrow colour

    static void Main(string[] args)
    {
        string outDir = args.Length > 0 ? args[0] : "assets";
        Directory.CreateDirectory(outDir);
        int[] sizes = { 16, 20, 24, 32, 40, 48, 64, 256 };
        var frames = new List<Bitmap>();
        foreach (int s in sizes) frames.Add(Draw(s));
        SaveIco(Path.Combine(outDir, "logo.ico"), frames);
        using (var big = Draw(512)) big.Save(Path.Combine(outDir, "logo.png"), ImageFormat.Png);
        Console.WriteLine("Saved logo.ico and logo.png in " + Path.GetFullPath(outDir));
    }

    static GraphicsPath Rounded(RectangleF r, float radius)
    {
        float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // Everything is designed on a 256 grid and scaled. Tiny sizes get chunkier shapes.
    static Bitmap Draw(int size)
    {
        var bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.Clear(Color.Transparent);
            float k = size / 256f;
            g.ScaleTransform(k, k);
            bool tiny = size <= 24;

            // Background tile
            var tile = tiny ? new RectangleF(4, 4, 248, 248) : new RectangleF(12, 12, 232, 232);
            using (var path = Rounded(tile, tiny ? 48 : 56))
            using (var grad = new LinearGradientBrush(new PointF(tile.Left, tile.Top), new PointF(tile.Right, tile.Bottom), Top, Bottom))
                g.FillPath(grad, path);

            // Back window (see-through white)
            var back = tiny ? new RectangleF(40, 44, 132, 104) : new RectangleF(52, 58, 124, 96);
            using (var path = Rounded(back, tiny ? 22 : 18))
            using (var b = new SolidBrush(Color.FromArgb(tiny ? 140 : 115, 255, 255, 255)))
                g.FillPath(b, path);

            // Front window
            var front = tiny ? new RectangleF(84, 100, 132, 112) : new RectangleF(80, 92, 128, 100);
            using (var path = Rounded(front, tiny ? 22 : 18))
            using (var b = new SolidBrush(Color.White))
                g.FillPath(b, path);

            if (!tiny)
            {
                // Title bar line on the front window
                using (var b = new SolidBrush(Color.FromArgb(225, 222, 255)))
                using (var path = Rounded(new RectangleF(front.X + 14, front.Y + 12, front.Width - 28, 10), 5))
                    g.FillPath(b, path);

                // Tab arrow ⇥ : a line with an arrowhead, then a bar
                float cy = front.Y + 62, x1 = front.X + 26, x2 = front.Right - 40, bar = front.Right - 26;
                using (var pen = new Pen(Ink, 11) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                {
                    g.DrawLine(pen, x1, cy, x2, cy);
                    g.DrawLines(pen, new[] { new PointF(x2 - 18, cy - 18), new PointF(x2, cy), new PointF(x2 - 18, cy + 18) });
                    g.DrawLine(pen, bar, cy - 20, bar, cy + 20);
                }
            }
        }
        return bmp;
    }

    // An .ico file: a header, a directory entry per size, then each image.
    // 256 px is stored as PNG (smaller); the rest as plain bitmaps, which every program can read.
    static void SaveIco(string file, List<Bitmap> frames)
    {
        var images = new List<byte[]>();
        foreach (var f in frames) images.Add(f.Width >= 256 ? Png(f) : Dib(f));
        using (var w = new BinaryWriter(File.Create(file)))
        {
            w.Write((short)0); w.Write((short)1); w.Write((short)frames.Count);
            int offset = 6 + 16 * frames.Count;
            for (int i = 0; i < frames.Count; i++)
            {
                int s = frames[i].Width;
                w.Write((byte)(s >= 256 ? 0 : s)); w.Write((byte)(s >= 256 ? 0 : s));
                w.Write((byte)0); w.Write((byte)0);
                w.Write((short)1); w.Write((short)32);
                w.Write(images[i].Length); w.Write(offset);
                offset += images[i].Length;
            }
            foreach (var img in images) w.Write(img);
        }
    }

    static byte[] Png(Bitmap b)
    {
        using (var ms = new MemoryStream()) { b.Save(ms, ImageFormat.Png); return ms.ToArray(); }
    }

    // 32-bit bitmap with alpha, bottom-up, followed by the (unused but required) 1-bit mask.
    static byte[] Dib(Bitmap b)
    {
        int s = b.Width;
        int maskStride = ((s + 31) / 32) * 4;
        using (var ms = new MemoryStream())
        using (var w = new BinaryWriter(ms))
        {
            w.Write(40); w.Write(s); w.Write(s * 2); w.Write((short)1); w.Write((short)32);
            w.Write(0); w.Write(s * s * 4 + maskStride * s); w.Write(0); w.Write(0); w.Write(0); w.Write(0);
            for (int y = s - 1; y >= 0; y--)
                for (int x = 0; x < s; x++)
                {
                    var c = b.GetPixel(x, y);
                    w.Write(c.B); w.Write(c.G); w.Write(c.R); w.Write(c.A);
                }
            for (int y = s - 1; y >= 0; y--)
                for (int x = 0; x < maskStride; x++)
                {
                    byte bits = 0;
                    for (int bit = 0; bit < 8; bit++)
                    {
                        int px = x * 8 + bit;
                        if (px < s && b.GetPixel(px, y).A == 0) bits |= (byte)(0x80 >> bit);
                    }
                    w.Write(bits);
                }
            return ms.ToArray();
        }
    }
}
