using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace ScreenLingo {
    internal static class TextFilter {
        const RegexOptions Options = RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        const string Label = @"[a-z0-9_-]+";
        const string Dot = @"\s*[.．]\s*";
        const string Tld = @"(?:com|org|net|edu|gov|mil|int|cn|uk|co|de|jp|fr|io|ai|dev|app|info|biz|tv|me)";
        // The common suffixes may have OCR-inserted spaces. For unfamiliar suffixes
        // require tight dots so a full stop followed by prose remains a sentence.
        const string Host = @"(?:(?:" + Label + Dot + ")+" + Tld + @"\b|(?:" + Label + @"\.)+(?:[a-z]{2,63}|xn--[a-z0-9-]+)\b|" +
            Label + @"．[a-z][\p{L}\d|]{1,10}(?![\p{L}\d]))";
        const string Tail = @"(?:\s*:\s*[0-9]{1,5})?(?:(?:[/／?#]|\s+[/／?#]\s*)[^\s<>""，。；！？、]*)*";
        const string Scheme = @"(?:[a-z][a-z0-9+.-]{1,15}\s*[:：]\s*[/／\\]\s*[/／\\]?|https?\s*[/／]{2})\s*";
        const string Email = @"[a-z0-9._%+-]+\s*@\s*" + Host;
        const string Address = @"(?:" + Scheme + @"(?:" + Host + @"|[^\s<>""，。；！？、]+)|www" + Dot + Label +
            @"(?:" + Dot + Label + @")+|" + Host + @"|localhost(?=[:/])|(?:\d{1,3}\.){3}\d{1,3}|" + Tld + @"(?=\s*/))" + Tail;
        const string Fingerprint = @"(?:[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}|[0-9a-f]{24,})\b";
        const string Path = @"(?:[a-z]:\\[^\s<>""，。；！？、]+|/(?:[a-z0-9_%~.-]+/)+[a-z0-9_%~.-]+)";
        const string Keys = @"(?:(?:ctrl|control|alt|shift|win|cmd|command|option)\s*\+\s*)+(?:f(?:[1-9]|1\d|2[0-4])|[a-z0-9]|enter|return|space|tab|esc|backspace|delete|insert|home|end|pageup|pagedown|up|down|left|right)(?![a-z0-9_])";
        const string HardwareId = @"(?:[0-9a-f]{2}(?<sep>[:-])(?:[0-9a-f]{2}\k<sep>){4}[0-9a-f]{2}|0x[0-9a-f]+)(?![a-z0-9_])";
        const string Quantity = @"\d+(?:[.,]\d+)?\s*(?:[kmgt]i?b(?:/s)?|[kmg]?hz|fps|dpi|px|ms|°[cf])\b";
        const string Field = @"(?:\{\{\s*[\w.:-]+\s*\}\}|\$?\{(?:[a-z_][\w.]*|\d+)(?:,\s*-?\d+)?(?::[\w#.,%-]+)?\}|%(?:\d+\$)?[-+0#]*(?:\d+)?(?:\.\d+)?[sdifux](?!\w))";
        const string Variable = @"(?:%[a-z_][a-z_0-9]*%|\$(?:env:)?(?-i:[A-Z_][A-Z_0-9]*)(?!\w))";
        const string Markup = @"</?[a-z][a-z0-9:-]*(?:\s+[a-z_:][\w.:-]*(?:\s*=\s*(?:""[^""]*""|'[^']*'|[^\s<>]+))?)*\s*/?>";
        const string CodeToken = @"(?:--[a-z][a-z0-9-]*|#[0-9a-f]{8}|#[0-9a-f]{6}|#[0-9a-f]{3,4})(?![a-z0-9_])";
        static readonly Regex Protected = new Regex(@"(?<![a-z0-9_])(?:" + String.Join("|",new[]{
            Email,Address,Path,Fingerprint,Keys,HardwareId,Quantity,CodeToken}) + ")|" + Field + "|" + Variable + "|" + Markup, Options);
        static readonly Regex ProtocolsOnly = new Regex(@"^(?:[\s\p{P}\d]*(?:https?|ftp|www))+[\s\p{P}\d]*$",Options);
        static readonly Regex Version = new Regex(@"^v?\d+(?:\.\d+)+(?:[-+][a-z0-9.]+)?$",Options);
        static readonly Regex Repeat = new Regex(@"(.{1,48}?)\1{3,}",RegexOptions.Compiled);

        internal struct Span {
            public int Start, End;
            public bool Skip;
        }
        public static bool IsProtectedToken(string text) {
            var match = Protected.Match(text);
            return match.Success && match.Index == 0 && match.Length == text.Length;
        }
        public static IEnumerable<Span> Split(string text, TargetLanguage target = null) {
            foreach (var span in TechnicalSpans(text)) {
                if (target == null || span.Skip) yield return span;
                else foreach (var part in target.Split(text,span)) yield return part;
            }
        }
        static IEnumerable<Span> TechnicalSpans(string text) {
            int start = 0;
            foreach (Match match in Protected.Matches(text)) {
                if (start < match.Index) yield return Plain(text,start,match.Index);
                start = match.Index + match.Length;
                yield return new Span { Start = match.Index, End = start, Skip = true };
            }
            if (start < text.Length) yield return Plain(text,start,text.Length);
        }
        static Span Plain(string text, int start, int end) {
            string value = text.Substring(start,end-start).Trim();
            return new Span { Start = start, End = end, Skip = !value.Any(Char.IsLetter) ||
                ProtocolsOnly.IsMatch(value) || Version.IsMatch(value) };
        }
        public static bool CanDisplay(string source, string translated) {
            if (translated == source || String.IsNullOrWhiteSpace(translated)) return false;
            if (translated.Length > Math.Max(64, source.Length * 6 + 24)) return false;
            if (IsProtectedToken(translated) || ProtocolsOnly.IsMatch(translated)) return false;
            string compact = String.Concat(translated.Where(c => !Char.IsWhiteSpace(c))).ToLowerInvariant();
            foreach (Match loop in Repeat.Matches(compact)) {
                if (loop.Length >= 16 && source.IndexOf(loop.Value,StringComparison.OrdinalIgnoreCase) < 0) return false;
            }
            return true;
        }
    }
}
