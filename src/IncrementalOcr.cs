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

        const int TileWidth=128, MaxRegions=3;
        byte[] cropPixels;
        public int PartialRegions { get; private set; }
        public bool FellBack { get; private set; }
        public long ProcessedPixels { get; private set; }

        // Null means full frame, an empty list means unchanged. Skip clean bands
        // with one comparison before inspecting individual tiles in a dirty band.
        List<Rectangle> ChangedRegions(Frame frame) {
            if (previous==null || frame.Width!=previous.Width || frame.Height!=previous.Height ||
                frame.ScaleX!=previous.ScaleX || frame.ScaleY!=previous.ScaleY) return null;
            if (sincePartial>0 && ++sincePartial>=Refresh) return null;
            var regions=new List<Rectangle>();
            if (frame.Height<192 || frame.ScaleX!=1 || frame.ScaleY!=1)
                return frame.SameImage(previous) ? regions : null;

            var full=new Rectangle(0,0,frame.Width,frame.Height);
            int stride=frame.Width*4;
            var left=GCHandle.Alloc(previous.Pixels,GCHandleType.Pinned);
            try {
                var right=GCHandle.Alloc(frame.Pixels,GCHandleType.Pinned);
                try {
                    IntPtr a=left.AddrOfPinnedObject(), b=right.AddrOfPinnedObject();
                    for (int y=0;y<frame.Height;y+=Block) {
                        if (EqualBlock(a,b,stride,y,frame.Height)) continue;
                        int bottom=Math.Min(y+Block,frame.Height);
                        for (int x=0;x<frame.Width;x+=TileWidth) {
                            int width=Math.Min(TileWidth,frame.Width-x);
                            for (int row=y;row<bottom;row++) {
                                int offset=row*stride+x*4;
                                if (Compare(IntPtr.Add(a,offset),IntPtr.Add(b,offset),(UIntPtr)(width*4))==0) continue;
                                var tile=new Rectangle(x,y,width,bottom-y);
                                tile.Inflate(64,Margin);
                                Merge(regions,Rectangle.Intersect(tile,full));
                                if (regions.Count>MaxRegions || TooLarge(regions,full)) return null;
                                break;
                            }
                        }
                    }
                } finally { right.Free(); }
            } finally { left.Free(); }

            // A region growing to contain an old line can reach another line
            // or another region. Repeat until no existing line is cut in two.
            bool expanded;
            do {
                expanded=false;
                foreach (var line in rows) {
                    var box=line.Bounds;
                    if (!regions.Any(r=>r.IntersectsWith(box) && !r.Contains(box))) continue;
                    box.Inflate(8,4);
                    var clipped=Rectangle.Intersect(full,box);
                    if (clipped.IsEmpty || regions.Any(r=>r.Contains(clipped))) continue;
                    Merge(regions,clipped);
                    expanded=true;
                    if (TooLarge(regions,full)) return null;
                }
            } while (expanded);
            return regions;
        }
        static bool TooLarge(List<Rectangle> regions,Rectangle full) {
            long pixels=0;
            foreach (var region in regions) pixels+=(long)region.Width*region.Height;
            return pixels*2>=(long)full.Width*full.Height;
        }
        static void Merge(List<Rectangle> regions,Rectangle next) {
            for (int i=regions.Count-1;i>=0;i--) {
                if (!next.IntersectsWith(regions[i])) continue;
                next=Rectangle.Union(next,regions[i]);
                regions.RemoveAt(i);
                i=regions.Count;
            }
            regions.Add(next);
        }
        Frame Crop(Frame frame,Rectangle region) {
            int stride=region.Width*4, length=stride*region.Height;
            if (cropPixels==null || cropPixels.Length!=length) cropPixels=new byte[length];
            for (int y=0;y<region.Height;y++)
                Buffer.BlockCopy(frame.Pixels,((region.Y+y)*frame.Width+region.X)*4,cropPixels,y*stride,stride);
            return new Frame { Width=region.Width,Height=region.Height,ScaleX=1,ScaleY=1,Pixels=cropPixels };
        }
        static bool AtEdge(Rectangle box,Rectangle region,Frame frame) {
            return (region.Left>0 && box.Left<=2) || (region.Top>0 && box.Top<=2) ||
                (region.Right<frame.Width && box.Right>=region.Width-2) ||
                (region.Bottom<frame.Height && box.Bottom>=region.Height-2);
        }
        public async Task<List<Line>> Read(Frame frame, Func<Frame,Task<List<Line>>> recognize, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            PartialRegions=0; FellBack=false; ProcessedPixels=0;
            var regions=ChangedRegions(frame);
            if (regions!=null && regions.Count==0) {
                Spare=frame.Pixels;
                return null;
            }
            List<Line> result=null;
            if (regions!=null) {
                var updated=rows.Where(l=>!regions.Any(r=>r.IntersectsWith(l.Bounds))).ToList();
                foreach (var region in regions) {
                    token.ThrowIfCancellationRequested();
                    var crop=Crop(frame,region);
                    ProcessedPixels+=crop.Pixels.Length/4;
                    var local=await recognize(crop).ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (local.Any(l=>AtEdge(l.Bounds,region,frame))) {
                        FellBack=true;
                        break;
                    }
                    foreach (var line in local) line.Bounds.Offset(region.Location);
                    updated.AddRange(local);
                }
                if (!FellBack) {
                    PartialRegions=regions.Count;
                    result=updated.OrderBy(l=>l.Bounds.Top).ThenBy(l=>l.Bounds.Left).ToList();
                    if (sincePartial==0) sincePartial=1;
                }
            }
            if (result==null) {
                ProcessedPixels+=frame.Pixels.Length/4;
                result=await recognize(frame).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
                sincePartial=0;
            }
            Spare=previous==null ? null : previous.Pixels;
            previous=frame;
            rows=result;
            return result;
        }
    }
}
