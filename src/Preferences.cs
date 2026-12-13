using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenLingo {
    internal static class Preferences {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string App = "ScreenLingo";
        static string Command { get { return "\"" + Application.ExecutablePath + "\""; } }

        public static bool StartsAtLogin() {
            using (var run = Registry.CurrentUser.OpenSubKey(RunKey))
                return run != null && String.Equals(run.GetValue(App) as string,Command,StringComparison.OrdinalIgnoreCase);
        }
        public static void SetLogin(bool enable) {
            using (var run = Registry.CurrentUser.CreateSubKey(RunKey)) {
                var value = run.GetValue(App);
                if (value != null && !String.Equals(value as string,Command,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(Ui.T("另一份屏译已注册登录启动，请先在原程序中关闭。","Another installation already starts at login."));
                if (enable) run.SetValue(App,Command);
                else run.DeleteValue(App,false);
            }
        }

        // Endpoints can also contain credentials. Never load them, API keys or
        // machine-specific startup permissions from somebody else's backup.
        public static string Export(Config current) {
            var omit = new[]{"DeepLSecret","ChatSecret","DeepLUrl","ChatUrl","StartAtLogin","AutoTranslate","WindowPosition","Profiles","KeepHistory"};
            var data = typeof(Config).GetProperties().Where(p=>!omit.Contains(p.Name))
                .ToDictionary(p=>p.Name,p=>p.GetValue(current,null));
            return Config.Serializer().Serialize(new { ScreenLingoBackup = 1, Settings = data });
        }
        internal class Backup {
            public int ScreenLingoBackup { get; set; }
            public Config Settings { get; set; }
        }
        public static Config Import(string text, Config current) {
            var file = Config.Serializer().Deserialize<Backup>(text);
            if (file == null || file.ScreenLingoBackup != 1 || file.Settings == null)
                throw new InvalidDataException(Ui.T("请选择屏译导出的配置文件。","Choose a ScreenLingo backup."));
            var c = file.Settings;
            if (!new[]{"local","deepl","chat"}.Contains(c.Provider) ||
                !new[]{"fast","balanced","quality"}.Contains(c.TranslationMode) ||
                !new[]{"system","dark","light"}.Contains(c.Theme) || !new[]{"system","zh","en"}.Contains(c.UiLanguage) ||
                String.IsNullOrWhiteSpace(c.Target) || c.Interval<250 || c.Interval>10000 ||
                (c.Area!=null && (c.Area.Length!=4 || c.Area[2]<1 || c.Area[3]<1)) ||
                (!c.FullScreen && c.Area==null) || (c.UseTranslationTable && c.Table==null))
                throw new InvalidDataException(Ui.T("备份中的设置无效。","Invalid settings in backup."));
            if (c.Table!=null) c.Table.Validate();
            c.StartAtLogin = current.StartAtLogin;
            c.AutoTranslate = current.AutoTranslate;
            c.Profiles = current.Profiles;
            c.KeepHistory = current.KeepHistory;
            c.WindowPosition = c.RememberPosition ? current.WindowPosition : null;
            KeepConnections(c,current);
            return c;
        }
        static void KeepConnections(Config next, Config old) {
            next.ChatUrl = old.ChatUrl; next.DeepLUrl = old.DeepLUrl;
            next.ChatSecret = old.ChatSecret; next.DeepLSecret = old.DeepLSecret;
        }
        public static Config Reset(Config current) {
            var fresh = new Config { Table=current.Table };
            KeepConnections(fresh,current);
            return fresh;
        }
    }
}
