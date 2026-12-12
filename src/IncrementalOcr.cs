using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo {
    // Keep unjoined OCR rows. Paragraphs can start outside a changed strip.
    internal sealed class IncrementalOcr {
        Frame previous;
        // The capture loop is serial. Only return a buffer no longer needed for comparison.
        public byte[] Spare { get; private set; }
        List<Line> rows;
        int sincePartial;
        const int Block = 32, Margin = 32, Refresh = 10;

        [DllImport("msvcrt.dll", CallingConvention=CallingConvention.Cdecl, EntryPoint="memcmp")]
        static extern int Compare(IntPtr a, IntPtr b, UIntPtr size);

        static bool EqualBlock(IntPtr a, IntPtr b, int stride, int y, int height) {
            return Compare(IntPtr.Add(a,y*stride),IntPtr.Add(b,y*stride),
                (UIntPtr)(Math.Min(Block,height-y)*stride)) == 0;
        }

        Rectangle ChangedStrip(Frame frame) {
            var full = new Rectangle(0,0,frame.Width,frame.Height);
            if (previous == null || frame.Width != previous.Width || frame.Height != previous.Height ||
                frame.ScaleX != previous.ScaleX || frame.ScaleY != previous.ScaleY) return full;
            if (sincePartial > 0 && ++sincePartial >= Refresh) return full;
            if (frame.Height < 192 || frame.ScaleX != 1 || frame.ScaleY != 1)
                return frame.SameImage(previous) ? Rectangle.Empty : full;

            int stride = frame.Width*4, top = 0, bottom = (frame.Height-1)/Block*Block;
            var left = GCHandle.Alloc(previous.Pixels,GCHandleType.Pinned);
            try {
                var right = GCHandle.Alloc(frame.Pixels,GCHandleType.Pinned);
                try {
                    IntPtr a = left.AddrOfPinnedObject(), b = right.AddrOfPinnedObject();
                    while (top <= bottom && EqualBlock(a,b,stride,top,frame.Height)) top += Block;
                    if (top > bottom) return Rectangle.Empty;
                    while (bottom > top && EqualBlock(a,b,stride,bottom,frame.Height)) bottom -= Block;
                } finally { right.Free(); }
            } finally { left.Free(); }
            // Full width keeps sentences intact. Never split an existing line at the crop edge.
            top = Math.Max(0,top-Margin);
            bottom = Math.Min(frame.Height,bottom+Block+Margin);
            bool expanded;
            do {
                expanded = false;
                foreach (var row in rows) {
                    var box = row.Bounds;
                    if (box.Bottom <= top || box.Top >= bottom) continue;
                    if (top > 0 && box.Top < top) { top = Math.Max(0,box.Top-4); expanded = true; }
                    if (bottom < frame.Height && box.Bottom > bottom) {
                        bottom = Math.Min(frame.Height,box.Bottom+4); expanded = true;
                    }
                }
            } while (expanded);
            if ((bottom-top)*2 >= frame.Height) return full;
            return Rectangle.FromLTRB(0,top,frame.Width,bottom);
        }

        public async Task<List<Line>> Read(Frame frame, Func<Frame,Task<List<Line>>> recognize, CancellationToken token) {
            var strip = ChangedStrip(frame);
            if (strip.IsEmpty) {
                Spare = frame.Pixels;
                return null;
            }
            List<Line> result = null;
            if (strip.Height < frame.Height) {
                var crop = new Frame { Width = frame.Width, Height = strip.Height, ScaleX = 1, ScaleY = 1,
                    Pixels = new byte[frame.Width*strip.Height*4] };
                Buffer.BlockCopy(frame.Pixels,strip.Top*frame.Width*4,crop.Pixels,0,crop.Pixels.Length);
                var local = await recognize(crop).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                if (!local.Any(l => (strip.Top > 0 && l.Bounds.Top <= 2) ||
                    (strip.Bottom < frame.Height && l.Bounds.Bottom >= strip.Height-2))) {
                    foreach (var line in local) line.Bounds.Offset(0,strip.Top);
                    result = rows.Where(l => !strip.IntersectsWith(l.Bounds)).Concat(local)
                        .OrderBy(l => l.Bounds.Top).ThenBy(l => l.Bounds.Left).ToList();
                    if (sincePartial == 0) sincePartial = 1;
                }
            }
            if (result == null) {
                result = await recognize(frame).ConfigureAwait(false);
                sincePartial = 0;
            }
            Spare = previous == null ? null : previous.Pixels;
            previous = frame;
            rows = result;
            return result;
        }
    }
}
