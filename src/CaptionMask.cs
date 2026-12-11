using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace ScreenLingo {
    // In capture-visible mode the actual window stays on screen. Only the OCR
    // bitmap is retouched, using the alpha coverage of the last presented glyphs.
    internal sealed class CaptionMask {
        readonly List<Rectangle> runs = new List<Rectangle>();
        readonly Rectangle bounds;
        public CaptionMask(Bitmap subtitles, Point location) {
            bounds = new Rectangle(location,subtitles.Size);
            var data = subtitles.LockBits(new Rectangle(Point.Empty,subtitles.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppPArgb);
            try {
                var row = new byte[subtitles.Width*4];
                for (int y=0;y<subtitles.Height;y++) {
                    Marshal.Copy(IntPtr.Add(data.Scan0,y*data.Stride),row,0,row.Length);
                    int x = 0;
                    while (x < subtitles.Width) {
                        while (x < subtitles.Width && row[4*x+3] == 0) x++;
                        int first = x;
                        while (x < subtitles.Width && row[4*x+3] != 0) x++;
                        if (x > first) runs.Add(new Rectangle(location.X+first,location.Y+y,x-first,1));
                    }
                }
            } finally { subtitles.UnlockBits(data); }
        }
        public void RemoveFrom(Bitmap frame, Rectangle area) {
            if (!bounds.IntersectsWith(area)) return;
            var data = frame.LockBits(new Rectangle(Point.Empty,frame.Size),ImageLockMode.ReadWrite,PixelFormat.Format32bppArgb);
            try {
                var row = new byte[frame.Width*4];
                int previousY = -1;
                IntPtr rowAddress = IntPtr.Zero;
                foreach (var run in runs) {
                    var hit = Rectangle.Intersect(run,area);
                    if (hit.Width == 0 || hit.Height == 0) continue;
                    int y = hit.Y-area.Top;
                    if (y != previousY) {
                        if (previousY >= 0) Marshal.Copy(row,0,rowAddress,row.Length);
                        rowAddress = IntPtr.Add(data.Scan0,y*data.Stride);
                        Marshal.Copy(rowAddress,row,0,row.Length);
                        previousY = y;
                    }
                    int start = hit.Left-area.Left, end = hit.Right-area.Left;
                    int left = start > 0 ? start-1 : Math.Min(end,frame.Width-1);
                    int right = end < frame.Width ? end : left;
                    for (int x=start;x<end;x++) {
                        for (int channel=0;channel<3;channel++)
                            row[x*4+channel] = (byte)((row[left*4+channel]*(end-x) + row[right*4+channel]*(x-start+1))/(end-start+1));
                    }
                }
                if (previousY >= 0) Marshal.Copy(row,0,rowAddress,row.Length);
            } finally { frame.UnlockBits(data); }
        }
    }
}
