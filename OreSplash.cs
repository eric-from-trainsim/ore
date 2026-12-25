// ORE - Other Route Editor
// File: OreSplash.cs
// Licensed under the GNU General Public License v3 or later, in line with Open Rails.
//
// Change history:
//   2026-12-20 15:03 UTC  Created (user): splash page while a route loads. The round ORE icon
//                         (Resources\ORE_Splash.png, from ORE_Icon_Circle_1024x1024.png) in a borderless layered
//                         window with true transparency, on its own thread so it keeps painting while the loader works,
//                         with the current loading step (OreLog.Step) on a band underneath. Shown by OreViewport.Run,
//                         closed on the editor's first frame (or when the viewport closes).
//   2026-12-23 22:36 UTC  User: libraries in a subfolder; program files are looked for there (ProgramFolders).

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace ORE
{
    /// <summary>The loading splash: Show() before loading, Status() for each step, Close() on the first frame.</summary>
    public static class OreSplash
    {
        const int ImageSize = 384;
        const int BandHeight = 34;
        const int BandGap = 8;

        static SplashForm Form;
        static Thread UiThread;
        static readonly object Sync = new object();

        /// <summary>Show the splash (no-op when the image is missing or it is already showing).</summary>
        public static void Show()
        {
            lock (Sync)
            {
                if (UiThread != null) return;
                var path = Path.Combine(ProgramFolders.Libraries, "Resources", "ORE_Splash.png");
                if (!File.Exists(path)) return;
                Image image;
                try { image = Image.FromFile(path); }
                catch (Exception) { return; }
                var ready = new ManualResetEvent(false);
                UiThread = new Thread(() =>
                {
                    try
                    {
                        Form = new SplashForm(image);
                        Form.Shown += (s, e) => ready.Set();
                        Application.Run(Form);
                    }
                    catch (Exception error)
                    {
                        System.Diagnostics.Trace.TraceWarning("ORE splash: {0}", error.Message);
                    }
                    finally
                    {
                        ready.Set();
                        image.Dispose();
                    }
                }) { IsBackground = true, Name = "ORE splash" };
                UiThread.SetApartmentState(ApartmentState.STA);
                UiThread.Start();
                ready.WaitOne(3000);
            }
        }

        /// <summary>Show a loading step under the image (any thread).</summary>
        public static void Status(string text)
        {
            var form = Form;
            if (form == null || form.IsDisposed) return;
            try { form.BeginInvoke((Action)(() => form.SetStatus(text))); }
            catch (Exception) { }
        }

        /// <summary>Close the splash (any thread).</summary>
        public static void Close()
        {
            SplashForm form;
            lock (Sync)
            {
                form = Form;
                Form = null;
                UiThread = null;
            }
            if (form == null || form.IsDisposed) return;
            try { form.BeginInvoke((Action)(() => form.Close())); }
            catch (Exception) { }
        }

        sealed class SplashForm : System.Windows.Forms.Form
        {
            readonly Image Picture;
            string StatusText = "Loading...";

            public SplashForm(Image picture)
            {
                Picture = picture;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = true;
                TopMost = true;
                StartPosition = FormStartPosition.CenterScreen;
                Text = "Other Route Editor - loading";
                try { Icon = Icon.ExtractAssociatedIcon(System.Environment.ProcessPath); } catch (Exception) { }
                Size = new Size(ImageSize, ImageSize + BandGap + BandHeight);
            }

            protected override CreateParams CreateParams
            {
                get
                {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x00080000; // WS_EX_LAYERED
                    return cp;
                }
            }

            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                Redraw();
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                Redraw(); // now at its centred place
            }

            public void SetStatus(string text)
            {
                if (string.IsNullOrWhiteSpace(text)) return;
                // OreLog steps start with a time stamp: show only the words.
                var t = text.Trim();
                if (t.Length > 14 && char.IsDigit(t[0]) && t[2] == ':') t = t.Substring(14).Trim();
                if (t.StartsWith("Loading: ", StringComparison.Ordinal)) t = t.Substring(9);
                StatusText = t;
                Redraw();
            }

            /// <summary>Paint the image and the status band into a premultiplied bitmap and hand it to the layered window.</summary>
            void Redraw()
            {
                if (!IsHandleCreated) return;
                using (var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb))
                {
                    using (var g = Graphics.FromImage(bitmap))
                    {
                        g.Clear(Color.Transparent);
                        g.SmoothingMode = SmoothingMode.AntiAlias;
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                        g.DrawImage(Picture, new Rectangle(0, 0, ImageSize, ImageSize));
                        var band = new Rectangle(8, ImageSize + BandGap, ImageSize - 16, BandHeight);
                        using (var path = Rounded(band, 10))
                        using (var fill = new SolidBrush(Color.FromArgb(220, 30, 34, 40)))
                            g.FillPath(fill, path);
                        using (var font = new Font("Segoe UI", 9.5f))
                        using (var brush = new SolidBrush(Color.White))
                        using (var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center, Trimming = StringTrimming.EllipsisCharacter, FormatFlags = StringFormatFlags.NoWrap })
                            g.DrawString(StatusText, font, brush, new RectangleF(band.X + 10, band.Y, band.Width - 20, band.Height), format);
                    }
                    SetBitmap(bitmap);
                }
            }

            static GraphicsPath Rounded(Rectangle r, int radius)
            {
                var path = new GraphicsPath();
                var d = radius * 2;
                path.AddArc(r.X, r.Y, d, d, 180, 90);
                path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
                path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
                path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
                path.CloseFigure();
                return path;
            }

            void SetBitmap(Bitmap bitmap)
            {
                var screenDc = GetDC(IntPtr.Zero);
                var memDc = CreateCompatibleDC(screenDc);
                var hBitmap = IntPtr.Zero;
                var old = IntPtr.Zero;
                try
                {
                    hBitmap = bitmap.GetHbitmap(Color.FromArgb(0));
                    old = SelectObject(memDc, hBitmap);
                    var size = new SIZE { cx = bitmap.Width, cy = bitmap.Height };
                    var source = new POINT { x = 0, y = 0 };
                    var top = new POINT { x = Left, y = Top };
                    var blend = new BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
                    UpdateLayeredWindow(Handle, screenDc, ref top, ref size, memDc, ref source, 0, ref blend, 2 /* ULW_ALPHA */);
                }
                finally
                {
                    ReleaseDC(IntPtr.Zero, screenDc);
                    if (hBitmap != IntPtr.Zero)
                    {
                        SelectObject(memDc, old);
                        DeleteObject(hBitmap);
                    }
                    DeleteDC(memDc);
                }
            }

            [StructLayout(LayoutKind.Sequential)] struct POINT { public int x, y; }
            [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }
            [StructLayout(LayoutKind.Sequential, Pack = 1)] struct BLENDFUNCTION { public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat; }

            [DllImport("user32.dll", SetLastError = true)]
            static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize, IntPtr hdcSrc, ref POINT pprSrc, int crKey, ref BLENDFUNCTION pblend, int dwFlags);
            [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
            [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
            [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
            [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
            [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hDC, IntPtr hObject);
            [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
        }
    }
}
