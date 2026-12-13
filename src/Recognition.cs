using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace ScreenLingo {
    internal sealed class Line {
        public string Text;
        public Rectangle Bounds;
        public Color Color;
        public Color Paper;
        public bool WholeLine;
        public int RowHeight;
        public bool Paragraph;
        public bool SkipTranslation;
        public string TableTranslation;
        public List<TranslationTable.Part> Parts;
        public IEnumerable<string> Sources() {
            if (SkipTranslation || TableTranslation!=null) yield break;
            if (Parts==null) yield return Text;
            else foreach (var part in Parts) if (part.Source!=null) yield return part.Source;
        }
        public string Caption(IDictionary<string,string> translations) {
            if (SkipTranslation) return null;
            string value = TableTranslation;
            if (value==null && Parts!=null) {
                var caption=new StringBuilder();
                foreach (var part in Parts) {
                    string fragment=part.Literal;
                    if (part.Source!=null && !translations.TryGetValue(part.Source,out fragment)) return null;
                    caption.Append(fragment);
                }
                value=caption.ToString();
            }
            if (value == null) translations.TryGetValue(Text,out value);
            return value == Text ? null : value;
        }
        public SourceFont SourceFont;
    }
    internal sealed class Frame {
        public byte[] Pixels;
        public int Width, Height;
        public float ScaleX, ScaleY;

        public static Frame Capture(Rectangle area, CaptionMask subtitles = null, byte[] reuse = null) {
            using (var shot = new Bitmap(area.Width, area.Height, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(shot))
                    g.CopyFromScreen(area.Location, Point.Empty, area.Size, CopyPixelOperation.SourceCopy);
                if (subtitles != null) subtitles.RemoveFrom(shot,area);
                return FromBitmap(shot,reuse);
            }
        }
        public static Frame FromBitmap(Bitmap shot, byte[] reuse = null) {
            double scale = Math.Min(1, OcrEngine.MaxImageDimension / (double)Math.Max(shot.Width, shot.Height));
            int w = Math.Max(1, (int)(shot.Width * scale)), h = Math.Max(1, (int)(shot.Height * scale));
            if (w == shot.Width && h == shot.Height) return ReadPixels(shot, 1, 1, reuse);
            using (var smaller = new Bitmap(w, h, PixelFormat.Format32bppArgb)) {
                using (var g = Graphics.FromImage(smaller)) {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(shot, 0, 0, w, h);
                }
                return ReadPixels(smaller, shot.Width / (float)w, shot.Height / (float)h, reuse);
            }
        }
        static Frame ReadPixels(Bitmap image, float sx, float sy, byte[] reuse) {
            int length = image.Width * image.Height * 4;
            var frame = new Frame { Width = image.Width, Height = image.Height, ScaleX = sx, ScaleY = sy,
                Pixels = reuse != null && reuse.Length == length ? reuse : new byte[length] };
            var data = image.LockBits(new Rectangle(Point.Empty, image.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            try { Marshal.Copy(data.Scan0, frame.Pixels, 0, frame.Pixels.Length); }
            finally { image.UnlockBits(data); }
            return frame;
        }
        public bool SameImage(Frame other) {
            if (other == null || Width != other.Width || Height != other.Height) return false;
            return Native.memcmp(Pixels, other.Pixels, (UIntPtr)Pixels.Length) == 0;
        }
        // Estimate ink from a quantized histogram over actual OCR words, so inter-word
        // artwork and large empty spaces do not dominate the foreground estimate.
        public Color Ink(IEnumerable<Rectangle> words, out Color paper) {
            var bins = new Dictionary<int,int>();
            foreach (var word in words) {
                var box = Rectangle.Intersect(new Rectangle(0,0,Width,Height), word);
                int step = Math.Max(1, (int)Math.Sqrt(box.Width * (double)box.Height / 700));
                for (int y = box.Top; y < box.Bottom; y += step)
                    for (int x = box.Left; x < box.Right; x += step) {
                        int i = (y * Width + x) * 4;
                        int key = (Pixels[i+2] >> 4) << 8 | (Pixels[i+1] >> 4) << 4 | Pixels[i] >> 4;
                        int n; bins.TryGetValue(key, out n); bins[key] = n + 1;
                    }
            }
            paper = Color.White;
            if (bins.Count == 0) return Color.Black;
            int background = bins.OrderByDescending(b => b.Value).First().Key;
            paper = Color.FromArgb(((background >> 8) & 15)*17, ((background >> 4)&15)*17, (background&15)*17);
            if (bins.Count == 1) return Color.White;
            int foreground = bins.OrderByDescending(b => Math.Sqrt(b.Value) * Distance(b.Key, background)).First().Key;
            return Color.FromArgb(((foreground >> 8) & 15)*17, ((foreground >> 4)&15)*17, (foreground&15)*17);
        }
        static int Distance(int a, int b) {
            int r = (a >> 8) - (b >> 8), g = (a >> 4 & 15) - (b >> 4 & 15), blue = (a & 15) - (b & 15);
            return 2*r*r + 3*g*g + blue*blue;
        }
    }
    internal static class Recognition {
        internal static string MixedLanguage(Config config,IEnumerable<string> tags) {
            if (!String.IsNullOrEmpty(config.OcrLanguage) ||
                (!String.IsNullOrEmpty(config.SourceLanguage) && config.SourceLanguage!="EN") ||
                (config.Target!="ZH-HANS" && config.Target!="ZH-HANT")) return null;
            return tags.FirstOrDefault(t => t.StartsWith(config.Target,StringComparison.OrdinalIgnoreCase))
                ?? tags.FirstOrDefault(t => t.StartsWith("zh-",StringComparison.OrdinalIgnoreCase));
        }
        public static OcrEngine Engine(Config config) {
            // The English recognizer can silently drop entire Chinese lines.
            var mixed=MixedLanguage(config,OcrEngine.AvailableRecognizerLanguages.Select(l=>l.LanguageTag));
            if (mixed!=null) {
                var engine=OcrEngine.TryCreateFromLanguage(new Language(mixed));
                if (engine!=null) return engine;
            }
            return Engine(config.OcrLanguage,config.SourceLanguage);
        }
        public static OcrEngine Engine(string tag, string sourceLanguage = null) {
            var installed = OcrEngine.AvailableRecognizerLanguages;
            if (String.IsNullOrEmpty(tag) && !String.IsNullOrEmpty(sourceLanguage)) {
                var requested = OcrEngine.TryCreateFromLanguage(new Language(sourceLanguage));
                if (requested != null) return requested;
                // The existing recognizer fallback can also read Latin English text.
                if (sourceLanguage != "EN")
                    throw new InvalidOperationException(Ui.T("请在 Windows 语言设置中安装 " + sourceLanguage +
                        " 的 OCR 组件，或在「字幕与识别 → 原文 OCR」选择已安装的识别器。",
                        "Install Windows OCR for " + sourceLanguage + " or select another installed OCR language."));
            }
            Language lang = String.IsNullOrEmpty(tag) ?
                installed.FirstOrDefault(l => l.LanguageTag.StartsWith("en", StringComparison.OrdinalIgnoreCase)) ??
                installed.FirstOrDefault() : new Language(tag);
            var engine = lang == null ? null : OcrEngine.TryCreateFromLanguage(lang);
            if (engine == null) throw new InvalidOperationException(Ui.T("请在 Windows 的“语言和区域”中安装原文语言的光学字符识别组件，然后重启屏译。",
                "Install the OCR language pack in Windows and restart ScreenLingo."));
            return engine;
        }
        public static async Task<List<Line>> Read(OcrEngine engine, Frame frame, bool sampleColor, TargetLanguage target = null) {
            using (var bitmap = SoftwareBitmap.CreateCopyFromBuffer(CryptographicBuffer.CreateFromByteArray(frame.Pixels), BitmapPixelFormat.Bgra8,
                    frame.Width, frame.Height, BitmapAlphaMode.Ignore)) {
                var operation = engine.RecognizeAsync(bitmap);
                var ready = new TaskCompletionSource<OcrResult>();
                operation.Completed = (op, status) => {
                    try { ready.TrySetResult(op.GetResults()); }
                    catch (Exception ex) { ready.TrySetException(ex); }
                };
                var result = await ready.Task.ConfigureAwait(false);
                var lines = new List<Line>();
                foreach (var line in result.Lines) {
                    AddSegments(lines,line,frame,sampleColor,target);
                }
                return lines;
            }
        }
        struct WordBox {
            public string Text;
            public int Start, End;
            public Rectangle Bounds;
        }
        static IEnumerable<WordBox> ReadTokens(OcrLine line) {
            var words = line.Words.Select(w => {
                var r = w.BoundingRect;
                return new WordBox { Text = w.Text.Trim(), Bounds = Rectangle.FromLTRB((int)r.X,(int)r.Y,
                    (int)Math.Ceiling(r.Right),(int)Math.Ceiling(r.Bottom)) };
            }).Where(w => w.Text.Length > 0).ToList();
            for (int first = 0; first < words.Count;) {
                int end = first + 1;
                while (end < words.Count) {
                    var before = words[end-1].Bounds; var after = words[end].Bounds;
                    int gap = after.Left - before.Right;
                    if (after.Left < before.Left || gap > Math.Max(before.Height,after.Height) / 3.0) break;
                    end++;
                }
                // The Chinese OCR engine can return letters of one domain as
                // separate words. Join only visually contiguous address tokens.
                if (end-first > 1) {
                    var group = words.GetRange(first,end-first);
                    string compact = String.Concat(group.Select(w => w.Text));
                    if (TextFilter.IsProtectedToken(compact)) {
                        yield return new WordBox { Text = compact, Bounds = group.Select(w => w.Bounds).Aggregate(Rectangle.Union) };
                        first = end; continue;
                    }
                }
                for (;first < end;first++) yield return words[first];
            }
        }
        static void AddSegments(List<Line> lines, OcrLine line, Frame frame, bool sampleColor, TargetLanguage target) {
            var text = new StringBuilder();
            var words = new List<WordBox>();
            foreach (var word in ReadTokens(line)) {
                string s = word.Text;
                if (text.Length > 0 && !IsCjk(text[text.Length-1]) && !IsCjk(s[0]) &&
                    ".,!?;:%)]}".IndexOf(s[0]) < 0 && "([{".IndexOf(text[text.Length-1]) < 0) text.Append(' ');
                words.Add(new WordBox { Start = text.Length, End = text.Length+s.Length, Bounds = word.Bounds });
                text.Append(s);
            }
            AddSegments(lines,text.ToString(),words,frame,sampleColor,target);
        }
        public static void AddLocalLine(List<Line> lines, LocalOcr.Region region, Frame frame, bool color, TargetLanguage target) {
            var words = new List<WordBox>();
            int offset = 0;
            foreach (var part in region.parts) {
                int start = region.text.IndexOf(part.text,offset,StringComparison.Ordinal);
                if (start < 0 || !String.IsNullOrWhiteSpace(region.text.Substring(offset,start-offset))) break;
                offset = start + part.text.Length;
                words.Add(new WordBox { Start = start, End = offset, Bounds = part.Rectangle() });
            }
            if (words.Count == 0 || !String.IsNullOrWhiteSpace(region.text.Substring(offset))) {
                words.Clear();
                words.Add(new WordBox { Start = 0, End = region.text.Length, Bounds = region.Rectangle() });
            }
            AddSegments(lines,region.text,words,frame,color,target,region.Rectangle());
        }
        static void AddSegments(List<Line> lines, string whole, List<WordBox> words, Frame frame, bool sampleColor, TargetLanguage target,
                Rectangle? detectedBounds = null) {
            foreach (var span in TextFilter.Split(whole,target)) {
                string part = whole.Substring(span.Start,span.End-span.Start).Trim();
                if (part.Length == 0) continue;
                var boxes = words.Where(w => w.End > span.Start && w.Start < span.End).Select(w => w.Bounds).ToList();
                var rect = boxes.Aggregate(Rectangle.Union);
                bool wholeLine = span.Start==0 && span.End==whole.Length;
                if (wholeLine && detectedBounds.HasValue) rect = Rectangle.Union(rect,detectedBounds.Value);
                Color paper = Color.White;
                var ink = span.Skip ? Color.White : frame.Ink(boxes,out paper);
                lines.Add(new Line { Text = part, SkipTranslation = span.Skip, Paper = paper,
                    RowHeight = (int)Math.Ceiling(rect.Height*frame.ScaleY), WholeLine = wholeLine,
                    Bounds = Rectangle.FromLTRB((int)(rect.Left*frame.ScaleX),(int)(rect.Top*frame.ScaleY),
                        (int)Math.Ceiling(rect.Right*frame.ScaleX),(int)Math.Ceiling(rect.Bottom*frame.ScaleY)),
                    Color = sampleColor ? ink : Color.White });
            }
        }
        static bool IsCjk(char c) {
            return (c >= 0x3000 && c <= 0x9fff) || (c >= 0xff00 && c <= 0xffef);
        }
    }
}
