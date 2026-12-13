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
        public bool CoversSource { get; private set; }
        public Rectangle Bounds { get {
            Native.Edges r; Native.GetWindowRect(Handle,out r); return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);
        } }
        readonly List<Rectangle> hits=new List<Rectangle>();
        struct BackgroundSample {
            public Rectangle Box;
            public Color Ink,Paper;
            public bool Panel;
        }
        readonly List<BackgroundSample> samples=new List<BackgroundSample>();
        public bool BackgroundChanged(Frame frame,Rectangle area) {
            foreach (var sample in samples)
                if (sample.Panel!=CaptionLayout.NeedsPanel(frame,area,sample.Box,sample.Ink,sample.Paper)) return true;
            return false;
        }
        readonly System.Diagnostics.Stopwatch dwell=new System.Diagnostics.Stopwatch();
        Rectangle candidate,hidden;
        public void Dismiss() {
            hits.Clear(); samples.Clear(); hidden=candidate=Rectangle.Empty; dwell.Reset();
            HideSurface();
        }
        void HideSurface() { if (Displayed) Native.ShowWindow(Handle,0); VisibleMask = null; CoversSource = false; }
        internal bool UpdateHover(Point cursor) {
            var hit=Rectangle.Empty;
            for (int i=hits.Count-1;i>=0;i--) {
                if (hits[i].Contains(cursor)) { hit=hits[i]; break; }
            }
            if (hit!=candidate) { candidate=hit; dwell.Restart(); }
            var next=dwell.ElapsedMilliseconds>=250 ? candidate : Rectangle.Empty;
            if (next==hidden) return false;
            hidden=next; return true;
        }
        public Frame CaptureBehindCaptions(Rectangle area, byte[] reuse = null) {
            // An opaque paragraph covers the original pixels. Capture the underlying window directly.
            bool excluded = Native.SetWindowDisplayAffinity(Handle,0x11);
            if (!excluded) Native.ShowWindow(Handle,0);
            try {
                Native.DwmFlush();
                return Frame.Capture(area,null,reuse);
            } finally {
                if (excluded) CaptureExcluded = !Native.SetWindowDisplayAffinity(Handle,0U);
                else Native.ShowWindow(Handle,4); // SW_SHOWNOACTIVATE
                Native.DwmFlush();
            }
        }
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
            var left = new Point(src.Left-size.Width-gap,src.Top);
            // A taller translation can clip the lip of the row underneath.
            // Allow a small sideways nudge without drifting into another column.
            if (c.Placement=="auto") {
                int limit=Math.Max(32,src.Height*2);
                foreach (var r in occupied) {
                    if (r.Bottom<=src.Top || r.Top>=src.Top+size.Height) continue;
                    if (r.Right>src.Right && r.Right<=src.Right+limit)
                        right.X=Math.Max(right.X,r.Right+gap);
                    if (r.Left<src.Left && r.Left>=src.Left-limit)
                        left.X=Math.Min(left.X,r.Left-size.Width-gap);
                }
            }
            var points = c.Placement=="auto" ? new[] { below, above, right, left,
                new Point(src.Right-size.Width,below.Y), new Point(src.Right-size.Width,above.Y),
                new Point(src.Left+(src.Width-size.Width)/2,below.Y), new Point(src.Left+(src.Width-size.Width)/2,above.Y) } :
                new[] { c.Placement=="above" ? above : c.Placement=="right" ? right : below };
            Rectangle best = Rectangle.Empty;
            long score = Int64.MaxValue;
            foreach (var p in points) {
                int x = Math.Max(screen.Left, Math.Min(screen.Right - size.Width, p.X + c.OffsetX));
                int y = Math.Max(screen.Top, Math.Min(screen.Bottom - size.Height, p.Y + c.OffsetY));
                var box = new Rectangle(x, y, size.Width, size.Height);
                long overlap = 0;
                foreach (var o in occupied) { var hit = Rectangle.Intersect(box,o); overlap += (long)hit.Width*hit.Height; }
                long cost = overlap * 100000L + Math.Abs(x - below.X-c.OffsetX) + Math.Abs(y - below.Y-c.OffsetY);
                if (cost < score) { score = cost; best = box; }
                if (cost==0) break;
            }
            return best;
        }
        sealed class Caption {
            public Rectangle Box; public string Text; public float Pixels; public Color Ink; public string Family; public FontStyle Style;
            public bool Inline; public Color Paper;
            public bool Panel;
            public int Padding;
        }
        static bool HasRowNeighbor(Rectangle src, Rectangle other) {
            int overlap = Math.Min(src.Bottom,other.Bottom)-Math.Max(src.Top,other.Top);
            int gap = Math.Max(src.Left-other.Right,other.Left-src.Right);
            return gap>=0 && gap<=src.Height*2 && overlap>Math.Min(src.Height,other.Height)*0.65;
        }
        static Caption GameCaption(Graphics g,Rectangle area,IList<Line> lines,IDictionary<string,string> translations,
                Config config,StringFormat format) {
            var text=String.Join("\n",lines.Select(l=>l.Caption(translations)).Where(t=>!String.IsNullOrEmpty(t)));
            if (text.Length==0 || area.Width<32 || area.Height<24) return null;
            int pad=Math.Min(12,Math.Max(3,area.Height/20));
            int width=Math.Min(1400,area.Width*9/10)-2*pad;
            int height=Math.Min(area.Height-2*pad,Math.Max(48,area.Height*2/3));
            float px=config.FontPixels>0 ? config.FontPixels : Math.Max(16,Math.Min(42,area.Width/58f));
            using (var font=new Font(config.Typeface,px,FontStyle.Regular,GraphicsUnit.Pixel)) {
                var size=CaptionLayout.Wrap(g,font,text,new Size(width,height),format,out px);
                size.Width+=2*pad; size.Height+=2*pad;
                return new Caption { Panel=true, Text=text, Pixels=px, Padding=pad,
                    Box=CaptionLayout.GameBox(area,size,config),Family=font.Name,Style=font.Style,
                    Ink=Color.White,Paper=Color.FromArgb(222,13,17,24) };
            }
        }
        static void PaintPanel(Graphics g,Rectangle rect,Color color) {
            int d=Math.Min(14,Math.Min(rect.Width,rect.Height));
            using (var path=new GraphicsPath())
            using (var brush=new SolidBrush(color)) {
                path.AddArc(rect.Left,rect.Top,d,d,180,90);
                path.AddArc(rect.Right-d,rect.Top,d,d,270,90);
                path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);
                path.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);
                path.CloseFigure(); g.FillPath(brush,path);
            }
        }
        public void DrawLines(Rectangle area, IList<Line> lines, IDictionary<string,string> translations, Config config,Frame frame=null) {
            SetCaptureMode(config.CaptureSubtitles);
            samples.Clear();
            var occupied = lines.Select(line => { var r = line.Bounds; r.Offset(area.Location); return r; }).ToList();
            var captions = new List<Caption>();
            using (var measure = new Bitmap(1, 1))
            using (var g = Graphics.FromImage(measure))
            using (var inlineFormat = (StringFormat)StringFormat.GenericTypographic.Clone())
            using (var format = new StringFormat { Trimming = StringTrimming.EllipsisCharacter }) {
                inlineFormat.LineAlignment = StringAlignment.Center;
                inlineFormat.FormatFlags &= ~StringFormatFlags.NoClip;
                inlineFormat.Trimming = StringTrimming.EllipsisCharacter;
                if (config.Placement=="game") {
                    format.Alignment=format.LineAlignment=StringAlignment.Center;
                    var screen=Screen.FromRectangle(area).Bounds;
                    var game=GameCaption(g,Rectangle.Intersect(area,screen),lines,translations,config,format);
                    if (game!=null) captions.Add(game);
                } else for (int i = 0; i < lines.Count; i++) {
                    string text = lines[i].Caption(translations);
                    if (text == null) continue;
                    var src = occupied[i];
                    var monitor = Screen.FromPoint(new Point(src.Left + src.Width/2, src.Top + src.Height/2)).Bounds;
                    float px = config.FontPixels > 0 ? config.FontPixels :
                        Math.Max(10, Math.Min(36, (lines[i].RowHeight>0 ? lines[i].RowHeight : src.Height)*0.82f));
                    var source = lines[i].SourceFont;
                    using (var type = source == null ? new Font(config.Typeface,px,FontStyle.Regular,GraphicsUnit.Pixel) :
                            source.ForText(text,config.Typeface,px)) {
                        var ink = lines[i].Color.IsEmpty ? Color.White : lines[i].Color;
                        var paper = lines[i].Paper.IsEmpty ? Color.White : lines[i].Paper;
                        bool panel=config.CaptionBackground=="panel";
                        int pad=Math.Max(config.CaptionBackground=="outline" ? 3 : 6,(int)Math.Ceiling(px/12f)+1);
                        int preferred=Math.Max(src.Width+48,(int)(Math.Sqrt(text.Length)*px*2.4));
                        int width=Math.Min(monitor.Width-2*pad,Math.Max(250,Math.Min(monitor.Width*2/3,preferred)));
                        var size=CaptionLayout.Wrap(g,type,text,new Size(width,monitor.Height/3),format,out px);
                        size.Width+=2*pad; size.Height+=2*pad;
                        var box = Place(src, size, monitor, occupied, config);
                        bool inline=config.Placement=="inline";
                        bool auto=config.Placement=="auto" && config.OffsetX==0 && config.OffsetY==0;
                        bool blocked=auto && occupied.Any(r=>box.IntersectsWith(r));
                        if (inline || auto && (lines[i].Paragraph || blocked || occupied.Any(r=>HasRowNeighbor(src,r)))) {
                            var original=Rectangle.Intersect(src,monitor);
                            if (original.Width<3 || original.Height<2) continue;
                            float fit=CaptionLayout.Fit(g,type,text,new Size(original.Width-2,original.Height),inlineFormat,7);
                            if (inline || blocked || fit>=Math.Min(12,type.Size*0.8f)) {
                                inline=true; box=original; px=fit; panel=false;
                                ink=CaptionLayout.Readable(ink,paper);
                            }
                        }
                        if (!inline && config.CaptionBackground=="auto") {
                            panel=CaptionLayout.NeedsPanel(frame,area,box,ink,paper);
                            samples.Add(new BackgroundSample { Box=box,Ink=ink,Paper=paper,Panel=panel });
                        }
                        if (panel) {
                            var opposite=CaptionLayout.Opposite(ink);
                            paper=Color.FromArgb(232,opposite);
                            ink=CaptionLayout.Readable(ink,opposite==Color.Black ? Color.FromArgb(23,23,23) : Color.FromArgb(232,232,232));
                        }
                        occupied.Add(box);
                        captions.Add(new Caption { Box = box, Text = text, Pixels = px, Ink = ink, Inline=inline, Paper=paper,
                            Panel=panel,Padding=pad,Family = type.Name, Style = type.Style });
                    }
                }
                if (captions.Count == 0) { Dismiss(); return; }
                hits.Clear();
                if (config.HoverOriginal) hits.AddRange(captions.Select(c=>c.Box));
                if (!hits.Contains(candidate)) { candidate=hidden=Rectangle.Empty; dwell.Reset(); }
                if (!hidden.IsEmpty) captions.RemoveAll(c=>c.Box==hidden);
                if (captions.Count==0) { HideSurface(); return; }
                Rectangle total = captions.Select(c => c.Box).Aggregate(Rectangle.Union);
                using (var image = new Bitmap(total.Width, total.Height, PixelFormat.Format32bppPArgb))
                using (var painter = Graphics.FromImage(image)) {
                    painter.SmoothingMode = SmoothingMode.AntiAlias;
                    foreach (var cap in captions) {
                        var rect = cap.Box; rect.Offset(-total.X, -total.Y);
                        if (cap.Inline) {
                            using (var paper = new SolidBrush(cap.Paper))
                            using (var ink = new SolidBrush(cap.Ink))
                            using (var font = new Font(cap.Family,cap.Pixels,cap.Style,GraphicsUnit.Pixel)) {
                                painter.FillRectangle(paper,rect);
                                var state = painter.Save();
                                painter.SetClip(rect);
                                painter.DrawString(cap.Text,font,ink,new RectangleF(rect.X+1,rect.Y,rect.Width-2,rect.Height),inlineFormat);
                                painter.Restore(state);
                            }
                            continue;
                        }
                        if (cap.Panel) {
                            PaintPanel(painter,rect,cap.Paper);
                            rect.Inflate(-cap.Padding,-cap.Padding);
                            using (var ink=new SolidBrush(cap.Ink))
                            using (var font=new Font(cap.Family,cap.Pixels,cap.Style,GraphicsUnit.Pixel))
                                painter.DrawString(cap.Text,font,ink,rect,format);
                            continue;
                        }
                        rect.Inflate(-cap.Padding,-cap.Padding);
                        using (var path = new GraphicsPath())
                        using (var family = new FontFamily(cap.Family))
                        using (var fill = new SolidBrush(cap.Ink))
                        using (var outline = new Pen(Color.FromArgb(242,CaptionLayout.Opposite(cap.Ink)),Math.Max(2f,cap.Pixels/7f))) {
                            outline.LineJoin = LineJoin.Round;
                            path.AddString(cap.Text, family, (int)cap.Style, cap.Pixels, rect, format);
                            painter.DrawPath(outline,path); painter.FillPath(fill,path);
                        }
                    }
                    CoversSource = captions.Any(c=>c.Inline || c.Panel);
                    var mask = captureSubtitles && !CoversSource ? new CaptionMask(image,total.Location) : null;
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
