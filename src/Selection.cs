using System;
using System.Drawing;
using System.Windows.Forms;

namespace ScreenLingo {
    // This is the only interactive screen-sized window, and exists only while editing.
    internal sealed class Selection : Form {
        readonly Bitmap desktop;
        readonly Rectangle desktopArea;
        Rectangle box, initial, accept, cancel;
        Point start;
        int drag;
        const int LeftEdge = 1, RightEdge = 2, TopEdge = 4, BottomEdge = 8, MoveBox = 16, New = 32;
        const int MinSize = 12;
        public Rectangle SelectedArea { get { var r = box; r.Offset(desktopArea.Location); return r; } }
        public Selection(Rectangle previous) {
            desktopArea = SystemInformation.VirtualScreen;
            desktop = new Bitmap(desktopArea.Width,desktopArea.Height);
            using (var g = Graphics.FromImage(desktop)) g.CopyFromScreen(desktopArea.Location,Point.Empty,desktopArea.Size);
            FormBorderStyle = FormBorderStyle.None; TopMost = true; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            Bounds = desktopArea; DoubleBuffered = true; KeyPreview = true; Cursor = Cursors.Cross;
            box = Rectangle.Intersect(previous,desktopArea);
            if (!box.IsEmpty) box.Offset(-desktopArea.Left,-desktopArea.Top);
        }
        protected override void OnShown(EventArgs e) { base.OnShown(e); Bounds = desktopArea; Activate(); }
        protected override void Dispose(bool disposing) { if (disposing) desktop.Dispose(); base.Dispose(disposing); }
        protected override void OnPaint(PaintEventArgs e) {
            var g = e.Graphics;
            g.DrawImageUnscaled(desktop,0,0);
            using (var veil = new SolidBrush(Color.FromArgb(115,14,24,32))) g.FillRectangle(veil,ClientRectangle);
            if (Valid()) {
                g.DrawImage(desktop,box,box,GraphicsUnit.Pixel);
                using (var border = new Pen(Color.FromArgb(64,236,188),2)) g.DrawRectangle(border,box);
                foreach (int x in new[]{box.Left,box.Right}) foreach (int y in new[]{box.Top,box.Bottom})
                    g.FillRectangle(Brushes.White,x-3,y-3,7,7);
            }
            var screen = Screen.FromPoint(Valid() ? SelectedArea.Location : Cursor.Position).Bounds;
            var bar = new Rectangle(screen.Left-desktopArea.Left + Math.Max(0,(screen.Width-520)/2),screen.Top-desktopArea.Top+20,520,42);
            using (var brush = new SolidBrush(Color.FromArgb(247,26,38,51))) g.FillRectangle(brush,bar);
            accept = new Rectangle(bar.Right-136,bar.Y+6,62,30);
            cancel = new Rectangle(bar.Right-70,bar.Y+6,62,30);
            using (var mint = new SolidBrush(Color.FromArgb(30,121,103))) g.FillRectangle(mint,accept);
            TextRenderer.DrawText(g,Valid() ? String.Format(Ui.T("{0} × {1}   拖动内部移动，拖动边缘缩放","{0} × {1}   Drag to move or resize"),box.Width,box.Height) :
                Ui.T("拖动鼠标框选翻译区域","Drag to select a region"),Font,new Rectangle(bar.X+12,bar.Y,365,42),Color.White,TextFormatFlags.Left|TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g,Ui.T("确定 ↵","OK ↵"),Font,accept,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            TextRenderer.DrawText(g,Ui.T("取消","Cancel"),Font,cancel,Color.White,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
        }
        bool Valid() { return box.Width >= MinSize && box.Height >= MinSize; }
        int Hit(Point p) {
            var outer = box; outer.Inflate(7,7);
            if (!Valid() || !outer.Contains(p)) return New;
            int edge = Math.Abs(p.X-box.Left) < 7 ? LeftEdge : Math.Abs(p.X-box.Right) < 7 ? RightEdge : 0;
            edge |= Math.Abs(p.Y-box.Top) < 7 ? TopEdge : Math.Abs(p.Y-box.Bottom) < 7 ? BottomEdge : 0;
            return edge == 0 ? MoveBox : edge;
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            if (e.Button != MouseButtons.Left) return;
            if (cancel.Contains(e.Location)) { DialogResult = DialogResult.Cancel; return; }
            if (accept.Contains(e.Location)) { if (Valid()) DialogResult = DialogResult.OK; return; }
            drag = Hit(e.Location); start = e.Location; initial = box; Capture = true;
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            int x = Math.Max(0,Math.Min(ClientSize.Width,e.X)), y = Math.Max(0,Math.Min(ClientSize.Height,e.Y));
            if (drag == 0) {
                int h = Hit(e.Location);
                Cursor = h == MoveBox ? Cursors.SizeAll : h == New ? Cursors.Cross : h == 1 || h == 2 ? Cursors.SizeWE :
                    h == 4 || h == 8 ? Cursors.SizeNS : h == 5 || h == 10 ? Cursors.SizeNWSE : Cursors.SizeNESW;
                return;
            }
            if (drag == New) box = Rectangle.FromLTRB(Math.Min(start.X,x),Math.Min(start.Y,y),Math.Max(start.X,x),Math.Max(start.Y,y));
            else if (drag == MoveBox) box.Location = new Point(Math.Max(0,Math.Min(Width-box.Width,initial.X+x-start.X)),
                Math.Max(0,Math.Min(Height-box.Height,initial.Y+y-start.Y)));
            else box = Rectangle.FromLTRB((drag & LeftEdge) != 0 ? Math.Min(x,initial.Right-MinSize) : initial.Left,
                (drag & TopEdge) != 0 ? Math.Min(y,initial.Bottom-MinSize) : initial.Top,
                (drag & RightEdge) != 0 ? Math.Max(x,initial.Left+MinSize) : initial.Right,
                (drag & BottomEdge) != 0 ? Math.Max(y,initial.Top+MinSize) : initial.Bottom);
            Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e) { drag = 0; Capture = false; }
        protected override void OnMouseDoubleClick(MouseEventArgs e) { if (box.Contains(e.Location) && Valid()) DialogResult = DialogResult.OK; }
        protected override void OnKeyDown(KeyEventArgs e) {
            if (e.KeyCode == Keys.Escape) DialogResult = DialogResult.Cancel;
            if (e.KeyCode == Keys.Enter && Valid()) DialogResult = DialogResult.OK;
        }
    }
}
