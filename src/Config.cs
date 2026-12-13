using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ScreenLingo {
    internal class Config {
        public string Provider { get; set; }
        public string LocalModel { get; set; }
        public string TranslationMode { get; set; }
        public const string M2M = "m2m100-418m-int8", Opus = "opus-mt-en-zh-int8";
        public static readonly Dictionary<string,string> LocalModels = new Dictionary<string,string> {
            {M2M,"M2M100 · 418M · INT8"}, {Opus,"OPUS-MT · 轻量 · INT8"}
        };
        public string Target { get; set; }
        public string SourceLanguage { get; set; }
        public string OcrLanguage { get; set; }
        public bool UseLocalOcr { get; set; }
        public string DeepLUrl { get; set; }
        public string DeepLSecret { get; set; }
        public string ChatUrl { get; set; }
        public string ChatSecret { get; set; }
        public string ChatModel { get; set; }
        public string Placement { get; set; }
        public string CaptionBackground { get; set; }
        public bool HoverOriginal { get; set; }
        public bool MatchColor { get; set; }
        public bool MatchFont { get; set; }
        public bool CaptureSubtitles { get; set; }
        public bool SkipTargetLanguage { get; set; }
        public bool UseTranslationTable { get; set; }
        public bool MatchPhrases { get; set; }
        public bool KeepHistory { get; set; }
        public TranslationTable Table { get; set; }
        public string Typeface { get; set; }
        public int FontPixels { get; set; }
        public int OffsetX { get; set; }
        public int OffsetY { get; set; }
        public int Interval { get; set; }
        public string ToggleKey { get; set; }
        public string PanelKey { get; set; }
        public bool CloseToTray { get; set; }
        public bool StartAtLogin { get; set; }
        public bool StartInTray { get; set; }
        public bool AutoTranslate { get; set; }
        public bool TranslateInTray { get; set; }
        public string Theme { get; set; }
        public string UiLanguage { get; set; }
        public bool AlwaysOnTop { get; set; }
        public bool RememberPosition { get; set; }
        public int[] WindowPosition { get; set; }
        public bool PauseOnLock { get; set; }
        public bool BatterySaver { get; set; }
        public bool AdaptiveSampling { get; set; }
        public bool NotifyToggle { get; set; }
        public bool NotifyFailure { get; set; }
        public bool CheckUpdates { get; set; }
        public bool FullScreen { get; set; }
        public bool WindowMode { get; set; }
        public Dictionary<string,AppProfile> Profiles { get; set; }
        public int[] Area { get; set; }
        public string Monitor { get; set; }

        public Config() {
            AdaptiveSampling = true;
            CaptionBackground="auto"; HoverOriginal=true;
            KeepHistory = true;
            TranslationMode = "balanced";
            Theme = UiLanguage = "system";
            RememberPosition = PauseOnLock = NotifyToggle = NotifyFailure = CheckUpdates = true;
            Provider = "local"; Target = "ZH-HANS"; OcrLanguage = "";
            SkipTargetLanguage = true;
            LocalModel = File.Exists(Path.Combine(Root,"models",Opus,"model.bin")) &&
                !File.Exists(Path.Combine(Root,"models",M2M,"model.bin")) ? Opus : M2M;
            DeepLUrl = "https://api-free.deepl.com/v2/translate"; DeepLSecret = "";
            ChatUrl = "https://api.openai.com/v1/chat/completions"; ChatSecret = "";
            ChatModel = ""; Placement = "auto"; MatchColor = true; MatchFont = true;
            Typeface = "Microsoft YaHei UI"; Interval = 900;
            ToggleKey = "Ctrl+Alt+T"; PanelKey = "Ctrl+Alt+O"; FullScreen = true;
        }
        public static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string FilePath = Path.Combine(Root, "settings.json");
        public Config Copy() { return (Config)MemberwiseClone(); }
        // A 2 MiB imported table can grow when escaped as JSON.
        internal static JavaScriptSerializer Serializer() {
            return new JavaScriptSerializer { MaxJsonLength = 16*1024*1024 };
        }
        public static Config Load() {
            if (!File.Exists(FilePath)) return new Config();
            return Serializer().Deserialize<Config>(File.ReadAllText(FilePath)) ?? new Config();
        }
        public void Save() {
            string temp = FilePath + ".tmp";
            File.WriteAllText(temp, Serializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(FilePath)) File.Replace(temp, FilePath, null);
            else File.Move(temp, FilePath);
        }
        public int SampleInterval(bool onBattery, long idleMs = 0) {
            int interval = Math.Max(250, Math.Min(10000,Interval));
            if (AdaptiveSampling && Placement=="game") {
                interval=Math.Max(250,Math.Min(500,interval/2));
            } else if (AdaptiveSampling) {
                if (idleMs >= 30000) interval = Math.Max(interval,2500);
                else if (idleMs >= 5000) interval = Math.Max(interval,1500);
                else if (idleMs < 1500) interval = Math.Max(250,interval/2);
            }
            return BatterySaver && onBattery ? interval * 2 : interval;
        }
        public static string Seal(string value) {
            if (String.IsNullOrEmpty(value)) return "";
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(value), null, DataProtectionScope.CurrentUser));
        }
        public static string Unseal(string value) {
            if (String.IsNullOrEmpty(value)) return "";
            return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(value), null, DataProtectionScope.CurrentUser));
        }
        public Rectangle Region() {
            if (FullScreen) {
                var display = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == Monitor) ?? Screen.PrimaryScreen;
                return display.Bounds;
            }
            if (Area == null || Area.Length != 4) return Rectangle.Empty;
            return Rectangle.Intersect(SystemInformation.VirtualScreen, new Rectangle(Area[0], Area[1], Area[2], Area[3]));
        }
        public static readonly Dictionary<string,string> Languages = new Dictionary<string,string> {
            {"ZH-HANS","简体中文"}, {"ZH-HANT","繁體中文"}, {"EN-US","English (US)"}, {"EN-GB","English (UK)"},
            {"JA","日本語"}, {"KO","한국어"}, {"FR","Français"}, {"DE","Deutsch"}, {"ES","Español"},
            {"IT","Italiano"}, {"PT-BR","Português (BR)"}, {"RU","Русский"}, {"AR","العربية"},
            {"NL","Nederlands"}, {"PL","Polski"}, {"ID","Bahasa Indonesia"}, {"TR","Türkçe"}, {"UK","Українська"}
        };
        public static readonly Dictionary<string,string> TranslationLanguages = new Dictionary<string,string> {
            {"EN","英语"}, {"JA","日语"}, {"ZH-HANS","简体中文"}, {"ZH-HANT","繁体中文"}, {"KO","韩语"},
            {"FR","法语"}, {"DE","德语"}, {"ES","西班牙语"}, {"IT","意大利语"}, {"PT","葡萄牙语"}, {"RU","俄语"},
            {"AR","阿拉伯语"}, {"NL","荷兰语"}, {"PL","波兰语"}, {"ID","印度尼西亚语"}, {"TR","土耳其语"}, {"UK","乌克兰语"}
        };
        public string TranslationSource() {
            return String.IsNullOrEmpty(SourceLanguage) && Provider == "local" ? "EN" : SourceLanguage ?? "";
        }
        public string TargetName() {
            if (Ui.English) return Target;
            if (Provider == "local" && TranslationLanguages.ContainsKey(Target)) return TranslationLanguages[Target];
            return Languages.ContainsKey(Target) ? Languages[Target] : Target;
        }
        public string ProviderName() {
            if (Provider == "local") return (LocalModel == Opus ? "OPUS-MT" : "M2M100")+Ui.T(" · 本地"," · Local");
            return Provider == "deepl" ? Ui.T("DeepL 翻译 API","DeepL") : Ui.T("大模型 API","Chat API");
        }
    }
}
