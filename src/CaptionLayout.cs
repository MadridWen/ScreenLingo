using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ScreenLingo {
    internal static class CaptionLayout {
        static double Linear(byte component) {
            double n=component/255.0;
            return n<=0.04045 ? n/12.92 : Math.Pow((n+0.055)/1.055,2.4);
        }
        static double Luminance(Color c) {
            return 0.2126*Linear(c.R)+0.7152*Linear(c.G)+0.0722*Linear(c.B);
        }
        public static double Contrast(Color a,Color b) {
            double x=Luminance(a),y=Luminance(b);
            return (Math.Max(x,y)+0.05)/(Math.Min(x,y)+0.05);
        }
        public static Color Opposite(Color color) {
            return Contrast(color,Color.Black)>=Contrast(color,Color.White) ? Color.Black : Color.White;
        }
        public static Color Readable(Color ink,Color paper) {
            return Contrast(ink,paper)>=4.5 ? ink : Opposite(paper);
        }
        // Sample the destination from the clean OCR image. Never capture outside the user's area.
        internal static bool NeedsPanel(Frame frame,Rectangle area,Rectangle box,Color ink,Color fallback) {
            if (frame==null || !area.Contains(box)) return Contrast(ink,fallback)<4.5;
            int poor=0;
            for (int row=0;row<3;row++) {
                int y=(int)((box.Top-area.Top+box.Height*(row+0.5)/3)/frame.ScaleY);
                for (int col=0;col<5;col++) {
                    int x=(int)((box.Left-area.Left+box.Width*(col+0.5)/5)/frame.ScaleX);
                    int i=4*(Math.Min(y,frame.Height-1)*frame.Width+Math.Min(x,frame.Width-1));
                    var paper=Color.FromArgb(frame.Pixels[i+2],frame.Pixels[i+1],frame.Pixels[i]);
                    if (Contrast(ink,paper)<4.5 && ++poor>=5) return true;
                }
            }
            return false;
        }
        public static Rectangle CaptureArea(Rectangle bounds,bool game) {
            if (!game || bounds.Height<400) return bounds;
            int height=bounds.Height*2/5;
            return new Rectangle(bounds.Left,bounds.Bottom-height,bounds.Width,height);
        }
        public static List<Line> Dialogue(IEnumerable<Line> lines,int width) {
            // Keep the lowest central block; corner counters and sidebars rarely contain dialogue.
            var selected=new List<Line>();
            foreach (var line in lines.Where(l=>!l.SkipTranslation && (l.TableTranslation!=null || l.Text.Any(Char.IsLetter)))
                .OrderByDescending(l=>l.Bounds.Bottom).ThenByDescending(l=>l.Bounds.Left)) {
                var box=line.Bounds;
                int center=box.Left+box.Width/2;
                if (center<width/10 || center>width-width/10) continue;
                if (selected.Count>0) {
                    var last=selected[selected.Count-1].Bounds;
                    if (last.Top-box.Bottom>Math.Max(24,Math.Max(last.Height,box.Height)*2)) break;
                }
                selected.Add(line);
                if (selected.Count==3) break;
            }
            return selected.OrderBy(l=>l.Bounds.Top).ThenBy(l=>l.Bounds.Left).ToList();
        }
        public static Rectangle GameBox(Rectangle area,Size size,Config config) {
            int x=area.Left+(area.Width-size.Width)/2+config.OffsetX;
            int y=area.Bottom-size.Height-Math.Max(6,area.Height/9)+config.OffsetY;
            return new Rectangle(Math.Max(area.Left,Math.Min(x,area.Right-size.Width)),
                Math.Max(area.Top,Math.Min(y,area.Bottom-size.Height)),size.Width,size.Height);
        }

        // Measure without trimming. Otherwise an ellipsis can make a clipped line look as if it fits.
        public static float Fit(Graphics g,Font font,string text,Size limit,StringFormat format,float minimum) {
            using (var check=(StringFormat)format.Clone()) {
                check.Trimming=StringTrimming.None;
                float low=Math.Min(minimum,font.Size),high=font.Size,px=high;
                for (int i=0;i<9;i++) {
                    using (var trial=new Font(font.FontFamily,px,font.Style,GraphicsUnit.Pixel)) {
                        var measured=g.MeasureString(text,trial,Math.Max(1,limit.Width),check);
                        if (measured.Width<=limit.Width && measured.Height<=limit.Height) low=px;
                        else high=px;
                    }
                    if (high-low<0.5f) break;
                    px=(low+high)/2;
                }
                return low;
            }
        }
        public static Size Wrap(Graphics g,Font font,string text,Size limit,StringFormat format,out float pixels) {
            int width=Math.Max(1,limit.Width),height=Math.Max(1,limit.Height);
            pixels=Fit(g,font,text,new Size(width,height),format,10);
            using (var trial=new Font(font.FontFamily,pixels,font.Style,GraphicsUnit.Pixel)) {
                var natural=g.MeasureString(text,trial,width,format);
                // Keep the measured wrap width for multiline text, including explicit newlines.
                int w=natural.Height>trial.GetHeight(g)*1.5f ? width : Math.Min(width,(int)Math.Ceiling(natural.Width)+2);
                return new Size(w,Math.Min(height,(int)Math.Ceiling(natural.Height)+2));
            }
        }
    }
}
