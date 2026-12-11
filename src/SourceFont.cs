using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Automation;
using System.Windows.Automation.Text;

namespace ScreenLingo {
    // Bitmap-only text has no font metadata. Text controls can expose their actual
    // typeface through UI Automation without taking focus or changing the selection.
    internal sealed class SourceFont {
        public string Family;
        public FontStyle Style;
        public static SourceFont Read(Line line, Rectangle area) {
            var rect = line.Bounds;
            var point = new System.Windows.Point(area.Left + rect.Left + rect.Width/2,area.Top + rect.Top + rect.Height/2);
            try {
                var element = AutomationElement.FromPoint(point);
                object pattern;
                if (element == null || !element.TryGetCurrentPattern(TextPattern.Pattern,out pattern)) return null;
                var range = ((TextPattern)pattern).RangeFromPoint(point);
                range.ExpandToEnclosingUnit(TextUnit.Word);
                string word = range.GetText(128).Trim();
                if (word.Length == 0 || line.Text.IndexOf(word,StringComparison.OrdinalIgnoreCase) < 0 ||
                    !range.GetBoundingRectangles().Any(r => r.Contains(point))) return null;
                string name = range.GetAttributeValue(TextPattern.FontNameAttribute) as string;
                if (String.IsNullOrWhiteSpace(name)) return null;
                object weight = range.GetAttributeValue(TextPattern.FontWeightAttribute);
                object italic = range.GetAttributeValue(TextPattern.IsItalicAttribute);
                return new SourceFont { Family = name,
                    Style = (weight is int && (int)weight >= 600 ? FontStyle.Bold : FontStyle.Regular) |
                            (italic is bool && (bool)italic ? FontStyle.Italic : FontStyle.Regular) };
            } catch (Exception e) {
                if (e is ElementNotAvailableException || e is InvalidOperationException || e is NotSupportedException ||
                    e is ArgumentException || e is UnauthorizedAccessException || e is COMException || e is TimeoutException) return null;
                throw;
            }
        }
        public Font ForText(string text, string fallback, float size) {
            Font type;
            try { type = new Font(Family,size,Style,GraphicsUnit.Pixel); }
            catch (ArgumentException) { return new Font(fallback,size,GraphicsUnit.Pixel); }
            IntPtr dc = Native.CreateCompatibleDC(IntPtr.Zero);
            IntPtr font = type.ToHfont(), old = Native.SelectObject(dc,font);
            try {
                var glyphs = new ushort[text.Length];
                if (GetGlyphIndices(dc,text,text.Length,glyphs,1) != UInt32.MaxValue && !glyphs.Contains(UInt16.MaxValue)) return type;
            } finally { Native.SelectObject(dc,old); Native.DeleteObject(font); Native.DeleteDC(dc); }
            type.Dispose(); return new Font(fallback,size,Style,GraphicsUnit.Pixel);
        }
        [DllImport("gdi32.dll",EntryPoint="GetGlyphIndicesW",CharSet=CharSet.Unicode)]
        static extern uint GetGlyphIndices(IntPtr dc,string text,int length,[Out] ushort[] glyphs,uint flags);
    }
}
