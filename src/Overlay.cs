using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Windows.Forms;

namespace ScreenLingo {
    internal sealed class Overlay : NativeWindow, IDisposable {
        public bool CaptureExcluded { get; private set; }
        bool captureSubtitles;
        public CaptionMask VisibleMask { get; private set; }
        public bool Displayed { get { return Handle != IntPtr.Zero && Native.IsWindowVisible(Handle); } }
        public Rectangle Bounds { get {
            Native.Edges r; Native.GetWindowRect(Handle,out r); return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        } }
        public void Dismiss() { if (Displayed) Native.ShowWindow(Handle,0); VisibleMask = null; }
        void SetCaptureMode(bool include) {
            if (include == captureSubtitles) return;
            captureSubtitles = include;
            VisibleMask = null;
            if (Handle == IntPtr.Zero) return;
            bool applied = Native.SetWindowDisplayAffinity(Handle,include ? 0U : 0x11U);
            CaptureExcluded = !include && applied;
            if (include && !applied) { Dismiss(); DestroyHandle(); }
        }
        void EnsureWindow() {
            if (Handle != IntPtr.Zero) return;
            // A native popup has no WinForms activation or focus-management handlers.
            CreateHandle(new CreateParams { Caption = "屏译字幕", Style = unchecked((int)0x80000000),
                ExStyle = 0x80000 | 0x20 | 0x80 | 0x08000000 | 0x8 });
            CaptureExcluded = !captureSubtitles && Native.SetWindowDisplayAffinity(Handle, 0x11);
        }
        public void Dispose() { if (Handle != IntPtr.Zero) DestroyHandle(); }
        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; }
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }
            base.WndProc(ref m);
        }
        internal static Rectangle Place(Rectangle src, Size size, Rectangle screen, List<Rectangle> occupied, Config c) {
            const int gap = 3;
            var below = new Point(src.Left, src.Bottom + gap);
            var above = new Point(src.Left, src.Top - size.Height - gap);
            var right = new Point(src.Right + gap, src.Top);
            var left = new Point(src.Left - size.Width - gap, src.Top);
            var points = new List<Point> { below, above, right, left };
            if (c.Placement == "auto") {
                // Nearby line boundaries provide more candidates for densely packed subtitles.
                for (int i = 1; i <= 3; i++) {
                    points.Add(new Point(below.X, below.Y + i * size.Height));
                    points.Add(new Point(above.X, above.Y - i * size.Height));
                }
            } else points = new List<Point> { c.Placement == "above" ? above : c.Placement == "right" ? right : below };
            Rectangle best = Rectangle.Empty;
            long score = Int64.MaxValue;
            foreach (var p in points) {
                int x = Math.Max(screen.Left, Math.Min(screen.Right - size.Width, p.X + c.OffsetX));
                int y = Math.Max(screen.Top, Math.Min(screen.Bottom - size.Height, p.Y + c.OffsetY));
                var box = new Rectangle(x, y, size.Width, size.Height);
                long overlap = 0;
                foreach (var o in occupied) { var hit = Rectangle.Intersect(box,o); overlap += (long)hit.Width*hit.Height; }
                long cost = overlap * 10000L + Math.Abs(x - below.X) + Math.Abs(y - below.Y);
                if (cost < score) { score = cost; best = box; }
            }
            return best;
        }
        sealed class Caption {
            public Rectangle Box; public string Text; public float Pixels; public Color Ink; public string Family; public FontStyle Style;
        }
        public void DrawLines(Rectangle area, IList<Line> lines, IDictionary<string,string> translations, Config config) {
            SetCaptureMode(config.CaptureSubtitles);
            var occupied = lines.Select(line => { var r = line.Bounds; r.Offset(area.Location); return r; }).ToList();
            var captions = new List<Caption>();
            using (var measure = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(measure))
            using (var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter }) {
                for (int i = 0; i < lines.Count; i++) {
                    string text;
                    if (lines[i].SkipTranslation || !translations.TryGetValue(lines[i].Text, out text) || text == lines[i].Text) continue;
                    var src = occupied[i];
                    var monitor = Screen.FromPoint(new Point(src.Left + src.Width/2, src.Top + src.Height/2)).Bounds;
                    float px = config.FontPixels > 0 ? config.FontPixels : Math.Max(12, Math.Min(48, src.Height * 0.95f));
                    var source = lines[i].SourceFont;
                    using (var type = source == null ? new Font(config.Typeface,px,FontStyle.Regular,GraphicsUnit.Pixel) :
                            source.ForText(text,config.Typeface,px)) {
                        int wrapWidth = Math.Max(1, Math.Min(monitor.Width - 8, Math.Max(250, src.Width + 48)));
                        var measured = g.MeasureString(text, type, wrapWidth, format);
                        var size = new Size(Math.Min(wrapWidth + 6, (int)Math.Ceiling(measured.Width) + 8),
                            Math.Min(monitor.Height, (int)Math.Ceiling(measured.Height) + 6));
                        var box = Place(src, size, monitor, occupied, config);
                        occupied.Add(box);
                        captions.Add(new Caption { Box = box, Text = text, Pixels = px, Ink = lines[i].Color,
                            Family = type.Name, Style = type.Style });
                    }
                }
                if (captions.Count == 0) { Dismiss(); return; }
                Rectangle total = captions.Select(c => c.Box).Aggregate(Rectangle.Union);
                using (var image = new Bitmap(total.Width, total.Height, PixelFormat.Format32bppPArgb))
                using (var painter = Graphics.FromImage(image)) {
                    painter.SmoothingMode = SmoothingMode.AntiAlias;
                    foreach (var cap in captions) {
                        var rect = cap.Box; rect.Offset(-total.X, -total.Y);
                        rect.Inflate(-2,-2);
                        using (var path = new GraphicsPath())
                        using (var family = new FontFamily(cap.Family))
                        using (var fill = new SolidBrush(cap.Ink))
                        using (var outline = new Pen(cap.Ink.GetBrightness() > 0.48 ? Color.FromArgb(225,18,23,28) :
                            Color.FromArgb(235,252,252,249), Math.Max(2f,cap.Pixels/7f))) {
                            outline.LineJoin = LineJoin.Round;
                            path.AddString(cap.Text, family, (int)cap.Style, cap.Pixels, rect, format);
                            painter.DrawPath(outline,path); painter.FillPath(fill,path);
                        }
                    }
                    var mask = captureSubtitles ? new CaptionMask(image,total.Location) : null;
                    Present(total,image);
                    VisibleMask = mask;
                }
            }
        }
        void Present(Rectangle bounds, Bitmap image) {
            EnsureWindow();
            IntPtr screen = Native.GetDC(IntPtr.Zero), memory = Native.CreateCompatibleDC(screen);
            IntPtr bitmap = image.GetHbitmap(Color.FromArgb(0)), old = Native.SelectObject(memory,bitmap);
            try {
                Point dest = bounds.Location, origin = Point.Empty; Size size = bounds.Size;
                var blend = new Native.Blend { Alpha = 255, Format = 1 };
                if (!Native.UpdateLayeredWindow(Handle,screen,ref dest,ref size,memory,ref origin,0,ref blend,2))
                    throw new Win32Exception();
                // Form.Show can activate the form on its first display even when
                // ShowWithoutActivation is set. SWP_NOACTIVATE also covers first show.
                if (!Displayed && !Native.SetWindowPos(Handle,new IntPtr(-1),0,0,0,0,0x53))
                    throw new Win32Exception();
            } finally {
                Native.SelectObject(memory,old); Native.DeleteObject(bitmap); Native.DeleteDC(memory); Native.ReleaseDC(IntPtr.Zero,screen);
            }
        }
    }
}
