using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;

namespace ScreenLingo {
    // Recover soft line breaks using the original OCR rows, before translation or caching.
    internal static class Paragraphs {
        public static List<Line> Join(List<Line> rows) {
            var ordered = rows.OrderBy(r=>r.Bounds.Top).ThenBy(r=>r.Bounds.Left).ToList();
            var consumed = new HashSet<Line>();
            var result = new List<Line>();
            for (int i=0;i<ordered.Count;i++) {
                var first = ordered[i];
                if (consumed.Contains(first)) continue;
                if (first.TableTranslation != null) { result.Add(first); continue; }
                var block = first;
                var last = first;
                var members = new HashSet<Line> { first };
                for (int j=i+1;j<ordered.Count;j++) {
                    var next = ordered[j];
                    if (next.Bounds.Top-last.Bounds.Bottom > last.Bounds.Height*0.65) break;
                    if (next.TableTranslation != null || consumed.Contains(next) || !CanWrap(last,next) || block.Text.Length+next.Text.Length > 600) continue;
                    var bounds = Rectangle.Union(block.Bounds,next.Bounds);
                    // A skipped token, button or neighboring column inside this union must stay independent.
                    if (rows.Any(r=>r!=next && !members.Contains(r) &&
                        Rectangle.Intersect(bounds,r.Bounds).Height > r.Bounds.Height/2 &&
                        Rectangle.Intersect(bounds,r.Bounds).Width > 2)) continue;
                    block = new Line { Bounds=bounds, RowHeight=first.RowHeight, Paragraph=true, Paper=first.Paper, Color=first.Color,
                        Text=block.Text + (block.Text.EndsWith("-") ? "" : " ") + next.Text };
                    last = next;
                    members.Add(next);
                    consumed.Add(next);
                }
                result.Add(block);
            }
            return result;
        }
        static bool CanWrap(Line before, Line after) {
            if (!before.WholeLine || !after.WholeLine || before.SkipTranslation || after.SkipTranslation) return false;
            var a=before.Bounds; var b=after.Bounds;
            if (b.Top-a.Top < a.Height*0.65 || Math.Abs(a.Left-b.Left) > Math.Max(6,a.Height*0.8) ||
                Math.Min(a.Height,b.Height) < Math.Max(a.Height,b.Height)*0.74) return false;
            if (Math.Abs(before.Paper.GetBrightness()-after.Paper.GetBrightness()) > 0.13 ||
                Math.Abs(before.Color.GetBrightness()-after.Color.GetBrightness()) > 0.20) return false;
            string text=before.Text.TrimEnd('"','\'','”','’',')');
            return text.Length>=24 && text.Count(c=>c==' ')>=3 && ".!?:;。！？：；".IndexOf(text[text.Length-1])<0 &&
                after.Text.Length>0 && after.Text[0]>='a' && after.Text[0]<='z';
        }
    }
}
