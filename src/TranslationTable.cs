using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.VisualBasic.FileIO;

namespace ScreenLingo {
    // The settings draft and the running session share a snapshot. Replace it on
    // import rather than modifying it, so cancelling a settings change is safe.
    internal sealed class TranslationTable {
        public string Name { get; set; }
        public string[][] Rows { get; set; }
        public const string Template = "原文,译文\r\nNew Game,新游戏\r\nContinue,继续游戏\r\n\"Hello, world!\",你好，世界！\r\n";
        static readonly Regex Spaces = new Regex(@"\s+");
        Dictionary<string,string> index;
        Dictionary<char,int[]> lengths;

        // Keep Latin words and identifiers intact, but allow adjacent CJK terms.
        static bool Word(char c) {
            return (Char.IsLetterOrDigit(c) || c=='_') && !(c>=0x3040 && c<=0x9fff) && !(c>=0xac00 && c<=0xd7af);
        }
        internal sealed class Part {
            internal string Literal, Source;
        }
        internal List<Part> Split(string text,Func<string,bool> eligible) {
            if (lengths==null) {
                Lookup(text);
                lengths=index.Keys.GroupBy(k=>Char.ToUpperInvariant(k[0]))
                    .ToDictionary(g=>g.Key,g=>g.Select(k=>k.Length).Distinct().OrderByDescending(n=>n).ToArray());
            }
            text=Key(text);
            var parts=new List<Part>();
            int start=0;
            for (int i=0;i<text.Length;i++) {
                if (i>0 && Word(text[i-1]) && Word(text[i])) continue;
                int[] sizes;
                if (!lengths.TryGetValue(Char.ToUpperInvariant(text[i]),out sizes)) continue;
                foreach (int size in sizes) {
                    int end=i+size;
                    if (end>text.Length || (end<text.Length && Word(text[end-1]) && Word(text[end]))) continue;
                    string translation;
                    if (!index.TryGetValue(text.Substring(i,size),out translation)) continue;
                    AddGap(parts,text.Substring(start,i-start),eligible);
                    parts.Add(new Part { Literal=translation });
                    start=end; i=end-1; break;
                }
            }
            if (parts.Count==0) return null;
            AddGap(parts,text.Substring(start),eligible);
            return parts;
        }
        static void AddGap(List<Part> parts,string text,Func<string,bool> eligible) {
            if (text.Length==0) return;
            string source=text.Trim();
            if (!eligible(source)) { parts.Add(new Part { Literal=text }); return; }
            if (text.StartsWith(" ")) parts.Add(new Part { Literal=" " });
            parts.Add(new Part { Source=source });
            if (text.EndsWith(" ")) parts.Add(new Part { Literal=" " });
        }

        static string Key(string value) { return Spaces.Replace(value.Trim()," "); }
        internal void Validate() {
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (String.IsNullOrWhiteSpace(Name) || Rows == null || Rows.Length == 0 || Rows.Length > 20000)
                throw new InvalidDataException(Ui.T("备份中的翻译对照表无效。","Invalid translation table in backup."));
            foreach (var pair in Rows) {
                if (pair==null || pair.Length!=2 || Array.Exists(pair,s=>String.IsNullOrWhiteSpace(s) ||
                    s.Length>1024 || s.IndexOfAny(new[]{'\n','\r','\0'})>=0) || !keys.Add(Key(pair[0])))
                    throw new InvalidDataException(Ui.T("备份中的对照条目无效。","Invalid translation entry in backup."));
            }
        }
        public static TranslationTable Import(string path) {
            using (var file = File.OpenRead(path)) {
                if (file.Length > 2*1024*1024) throw new InvalidDataException(Ui.T("文件超过 2 MiB，请拆分后导入。","Split files larger than 2 MiB before importing."));
                using (var reader = new StreamReader(file,new UTF8Encoding(true,true),false)) {
                    try { return Parse(Path.GetFileName(path),reader.ReadToEnd()); }
                    catch (DecoderFallbackException) { throw new InvalidDataException(Ui.T("无法读取文字，请将文件另存为 UTF-8 编码。","Save the file as UTF-8.")); }
                }
            }
        }
        static InvalidDataException InvalidRow(long number, string reason) {
            return new InvalidDataException(Ui.T("第 ","Line ") + number + Ui.T(" 行"," ") + reason);
        }
        internal static TranslationTable Parse(string name, string text) {
            var rows = new List<string[]>();
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string ext = Path.GetExtension(name).ToLowerInvariant();
            if (ext != ".txt" && ext != ".tsv" && ext != ".csv")
                throw new InvalidDataException(Ui.T("请选择 CSV、TSV 或 TXT 文件。","Choose a CSV, TSV or TXT file."));
            using (var input = new StringReader(text))
            using (var csv = new TextFieldParser(input)) {
                csv.SetDelimiters(ext == ".csv" ? "," : "\t");
                csv.HasFieldsEnclosedInQuotes = ext != ".txt";
                bool first = true;
                while (!csv.EndOfData) {
                    long number = csv.LineNumber;
                    string[] fields;
                    try { fields = csv.ReadFields(); }
                    catch (MalformedLineException) { throw InvalidRow(csv.ErrorLineNumber,Ui.T("的引号格式有误。","has invalid quoting.")); }
                    if (ext == ".txt" && fields.Length == 1) fields = fields[0].Split(new[]{'='},2);
                    if (fields.Length != 2) throw InvalidRow(number,Ui.T("需要原文、译文两列，请检查分隔符。","requires two columns."));
                    string source = fields[0].Trim(), target = fields[1].Trim();
                    if (first) {
                        first = false;
                        if ((source == "原文" && target == "译文") ||
                            (source.Equals("source",StringComparison.OrdinalIgnoreCase) &&
                             target.Equals("target",StringComparison.OrdinalIgnoreCase))) continue;
                    }
                    if (source.Length == 0 || target.Length == 0) throw InvalidRow(number,Ui.T("的原文和译文都不能为空。","requires both source and translation."));
                    if (source.Length > 1024 || target.Length > 1024) throw InvalidRow(number,Ui.T("每列最多 1024 个字符。","exceeds 1,024 characters per column."));
                    if ((source+target).IndexOfAny(new[]{'\r','\n','\0'}) >= 0) throw InvalidRow(number,Ui.T("请勿在单元格内换行或使用空字符。","contains a newline or null character."));
                    if (!keys.Add(Key(source))) throw InvalidRow(number,Ui.T("的原文与前面条目重复。","repeats a previous entry."));
                    if (rows.Count >= 20000) throw new InvalidDataException(Ui.T("对照表最多支持 20,000 条，请拆分后导入。","The table can contain up to 20,000 entries."));
                    rows.Add(new[]{source,target});
                }
            }
            if (rows.Count == 0) throw new InvalidDataException(Ui.T("未找到对照条目，请在表头下填写原文和译文。","No translation pairs found."));
            return new TranslationTable { Name=name, Rows=rows.ToArray() };
        }
        public string Lookup(string text) {
            if (index == null) {
                index = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pair in Rows) index[Key(pair[0])] = pair[1];
            }
            string value;
            return index.TryGetValue(Key(text),out value) ? value : null;
        }
    }
}
