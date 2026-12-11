using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace ScreenLingo {
    // One instance per session. Classification stays on this computer, before
    // the provider queue, and its cache is bounded even on changing video frames.
    internal sealed class TargetLanguage {
        readonly string target, sourceHint;
        readonly Dictionary<string,bool> decisions = new Dictionary<string,bool>(StringComparer.Ordinal);
        static readonly Regex Words = new Regex(@"[\p{L}\p{M}]+",RegexOptions.Compiled);
        static readonly Dictionary<string,string> uiWords = BuildWords();
        static Dictionary<string,string> BuildWords() {
            // ELS often returns no candidate for isolated menu labels. Use only
            // distinctive words here; ambiguous labels stay eligible for translation.
            var vocabulary = new Dictionary<string,string> {
                {"en","hello welcome settings save cancel close search open download downloads continue password username thanks please"},
                {"de","hallo willkommen einstellungen speichern abbrechen schließen öffnen suchen dankeschön"},
                {"fr","bonjour bienvenue paramètres enregistrer annuler fermer ouvrir rechercher télécharger merci"},
                {"es","hola bienvenido ajustes guardar cerrar buscar descargar gracias contraseña"},
                {"it","ciao benvenuto impostazioni salva annulla chiudi cerca grazie"},
                {"pt","olá configurações salvar fechar pesquisar obrigado obrigada"},
                {"nl","hallo instellingen opslaan annuleren sluiten zoeken bedankt"},
                {"pl","cześć ustawienia zapisz anuluj zamknij wyszukaj dziękuję"},
                {"id","pengaturan simpan batal tutup unduh terima"},
                {"tr","merhaba ayarlar kaydet kapat teşekkür"},
                {"ru","здравствуйте настройки сохранить отменить закрыть спасибо"},
                {"uk","вітаю налаштування зберегти скасувати закрити дякую"}
            };
            var result = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var language in vocabulary) foreach (var word in language.Value.Split(' '))
                result[word] = result.ContainsKey(word) ? "" : language.Key;
            return result;
        }
        public TargetLanguage(string target, string sourceHint = null) {
            this.target = Code(target); this.sourceHint = Code(sourceHint);
        }
        static string Code(string name) {
            if (String.IsNullOrWhiteSpace(name)) return "";
            name = name.Trim();
            if (name == "中文" || name == "汉语" || name == "漢語" ||
                name.Equals("Simplified Chinese",StringComparison.OrdinalIgnoreCase) ||
                name.Equals("Traditional Chinese",StringComparison.OrdinalIgnoreCase)) return "zh";
            if (name == "英文" || name == "英语") return "en";
            foreach (var language in Config.Languages)
                if (String.Equals(language.Value,name,StringComparison.OrdinalIgnoreCase)) { name = language.Key; break; }
            if (Regex.IsMatch(name,@"^[a-zA-Z]{2,3}([-_][a-zA-Z0-9]{2,8})*$"))
                return name.Split('-','_')[0].ToLowerInvariant();
            foreach (var culture in CultureInfo.GetCultures(CultureTypes.AllCultures)) {
                if (new[]{culture.EnglishName,culture.NativeName,culture.DisplayName}.Contains(name,StringComparer.OrdinalIgnoreCase))
                    return culture.TwoLetterISOLanguageName;
            }
            return "";
        }
        enum Script { Neutral, EastAsian, Latin, Cyrillic, Other }
        static bool Kana(int c) { return c >= 0x3040 && c <= 0x30ff || c >= 0x31f0 && c <= 0x31ff || c >= 0xff66 && c <= 0xff9f; }
        static bool Hangul(int c) { return c >= 0xac00 && c <= 0xd7af || c >= 0x1100 && c <= 0x11ff || c >= 0x3130 && c <= 0x318f; }
        static Script WritingSystem(string text, int i) {
            int c = Char.IsSurrogatePair(text,i) ? Char.ConvertToUtf32(text,i) : text[i];
            if (Kana(c) || Hangul(c) || c >= 0x3400 && c <= 0x9fff || c >= 0xf900 && c <= 0xfaff ||
                c >= 0x20000 && c <= 0x323af) return Script.EastAsian;
            if (!Char.IsLetter(text,i)) return Script.Neutral;
            if (c <= 0x024f || c >= 0x1e00 && c <= 0x1eff || c >= 0xff21 && c <= 0xff5a) return Script.Latin;
            if (c >= 0x0400 && c <= 0x052f) return Script.Cyrillic;
            return Script.Other;
        }
        public IEnumerable<TextFilter.Span> Split(string text, TextFilter.Span span) {
            if (target.Length == 0) { yield return span; yield break; }
            int start = span.Start;
            var script = Script.Neutral;
            // Keep adjacent foreign runs together so the translator retains context.
            TextFilter.Span? pending = null;
            bool boundary = false;
            for (int i=span.Start;i<=span.End;i++) {
                bool last = i == span.End;
                var next = last ? Script.Neutral : WritingSystem(text,i);
                if (!last && next == Script.Neutral) {
                    if ("|｜;；。！？!?\n".IndexOf(text[i]) >= 0 ||
                        (text[i]=='/' && i>start && Char.IsWhiteSpace(text[i-1]))) boundary = true;
                    continue;
                }
                if (last || script != Script.Neutral && (script != next || boundary)) {
                    string part = text.Substring(start,i-start).Trim();
                    bool skip = script == Script.Neutral || Matches(part,script);
                    if (pending.HasValue && pending.Value.Skip != skip) { yield return pending.Value; pending = null; }
                    pending = new TextFilter.Span { Start = pending.HasValue ? pending.Value.Start : start, End = i, Skip = skip };
                    start = i;
                }
                script = next; boundary = false;
                if (!last && Char.IsSurrogatePair(text,i)) i++;
            }
            if (pending.HasValue) yield return pending.Value;
        }
        bool Matches(string part, Script script) {
            if (script == Script.EastAsian) {
                bool kana = part.Any(c => Kana(c)), hangul = part.Any(c => Hangul(c));
                if (kana || hangul) return kana != hangul && target == (kana ? "ja" : "ko");
                // Han-only strings can also be Japanese/Korean. Respect an explicit
                // source hint for those scripts instead of dropping their translation.
                return target == (sourceHint == "ja" || sourceHint == "ko" ? sourceHint : "zh");
            }
            if (target == "zh" || target == "ja" || target == "ko") return false;
            bool skip;
            if (decisions.TryGetValue(part,out skip)) return skip;
            string hint = null;
            var words = Words.Matches(part);
            int matches = 0;
            foreach (Match word in words) {
                string language;
                if (!uiWords.TryGetValue(word.Value,out language) || language.Length == 0) continue;
                if (hint != null && hint != language) { hint = ""; break; }
                hint = language; matches++;
            }
            if (hint == "") skip = false;
            else if (matches > 0 && matches == words.Count) skip = hint == target;
            else {
                string first;
                bool leadingHint = matches > 0 && words.Count <= 3 && uiWords.TryGetValue(words[0].Value,out first) && first == hint;
                string detected = ElsLanguage.Detect(part,leadingHint ? hint : null);
                if (detected.Length > 0) skip = detected == target && (hint == null || hint == target);
                else {
                    // Without a statistical result, a leading distinctive word can
                    // identify a short label. One borrowed word in prose cannot.
                    skip = leadingHint && hint == target;
                }
            }
            if (decisions.Count >= 2048) decisions.Clear();
            decisions[part] = skip;
            return skip;
        }
    }
}
