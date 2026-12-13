using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ScreenLingo {
    internal partial class Settings {
        readonly Action beforeInstall;
        ComboBox closeAction, theme, language, minimize;
        CheckBox adaptive, keepHistory;
        CheckBox login, trayStart, autoStart, onTop, remember, pauseLock, battery, notify, failures, updates;
        internal Config Replacement { get; private set; }
        static string T(string zh,string en) { return Ui.T(zh,en); }
        static void Wide(TableLayoutPanel grid,Control c) {
            int row=grid.RowCount++;
            grid.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            grid.Controls.Add(c,0,row); grid.SetColumnSpan(c,2);
        }
        static void Section(TableLayoutPanel grid,string text) {
            var title=Ui.Label(text,10,Ui.Accent,true);
            title.Margin=new Padding(3,grid.RowCount==0?1:14,3,5);
            Wide(grid,title);
        }
        static CheckBox Option(TableLayoutPanel grid,string text,bool value) {
            var box=new CheckBox { Text=text, AutoSize=true, Checked=value, ForeColor=Ui.Ink, Margin=new Padding(4,4,0,4) };
            Wide(grid,box);
            return box;
        }
        static Button ActionButton(string text,EventHandler click) {
            var button=Ui.Button(text,false);
            button.AutoSize=true;
            button.Click+=click;
            return button;
        }
        void BuildGeneral(TabPage page) {
            var g=Grid(page);
            g.Dock=DockStyle.Top; g.AutoScroll=false; g.AutoSize=true; g.AutoSizeMode=AutoSizeMode.GrowAndShrink;
            g.ColumnStyles[0].Width=Ui.English ? 205 : 180;
            Section(g,T("启动与退出","Startup and exit"));
            login=Option(g,T("登录 Windows 时启动屏译","Run ScreenLingo when I sign in"),result.StartAtLogin);
            trayStart=Option(g,T("启动时收起到系统托盘","Start in the system tray"),result.StartInTray);
            autoStart=Option(g,T("启动后自动翻译上次的捕获范围","Start translating the last capture area on launch"),result.AutoTranslate);
            closeAction=Ui.Choices(new Dictionary<string,string>{
                {"exit",T("退出应用","Exit")},{"tray",T("最小化到系统托盘（后台运行）","Keep running in the tray")}
            },result.CloseToTray?"tray":"exit");
            Row(g,T("关闭主窗口时","On close"),closeAction);

            Section(g,T("窗口与外观","Window and appearance"));
            theme=Ui.Choices(new Dictionary<string,string>{{"system",T("跟随系统","System")},{"light",T("浅色","Light")},{"dark",T("深色","Dark")}},result.Theme);
            language=Ui.Choices(new Dictionary<string,string>{{"system",T("跟随系统","System")},{"zh","简体中文"},{"en","English"}},result.UiLanguage);
            Row(g,T("界面主题","Theme"),theme);
            Row(g,T("界面语言","Language"),language);
            onTop=Option(g,T("主窗口置顶","Keep the control panel on top"),result.AlwaysOnTop);
            remember=Option(g,T("记住主窗口位置","Remember window position"),result.RememberPosition);

            Section(g,T("翻译行为","Translation"));
            minimize=Ui.Choices(new Dictionary<string,string>{{"taskbar",T("最小化到任务栏","Minimize to taskbar")},{"tray-only",T("收起到系统托盘","Hide in system tray")}},result.TranslateInTray?"tray-only":"taskbar");
            Row(g,T("开始翻译后","When translating"),minimize);
            pauseLock=Option(g,T("锁屏时暂停，解锁后继续翻译","Pause on screen lock and resume on unlock"),result.PauseOnLock);
            battery=Option(g,T("电池供电时将采样间隔加倍","Double the capture interval on battery power"),result.BatterySaver);
            adaptive=Option(g,T("画面变化时加快采样，静止时降低频率","Sample faster after changes and slower when idle"),result.AdaptiveSampling);

            Section(g,T("通知","Notifications"));
            notify=Option(g,T("开始或暂停翻译时显示通知","Notify when translation starts or pauses"),result.NotifyToggle);
            failures=Option(g,T("翻译失败时弹窗提醒","Show a dialog when translation fails"),result.NotifyFailure);

            Section(g,T("数据管理","Data"));
            keepHistory=Option(g,T("仅在本次运行中保留翻译历史（关闭后清空）","Keep history for this run (turn off to clear)"),result.KeepHistory);
            var actions=new FlowLayoutPanel { AutoSize=true,Dock=DockStyle.Fill };
            actions.Controls.Add(ActionButton(T("导入配置…","Import…"),ImportSettings));
            actions.Controls.Add(ActionButton(T("导出配置…","Export…"),ExportSettings));
            actions.Controls.Add(ActionButton(T("模型管理…","Manage models…"),delegate {
                using (var manager=new ModelManager("opus",beforeInstall)) manager.ShowDialog(this);
            }));
            actions.Controls.Add(ActionButton(T("打开模型文件夹","Models folder"),delegate {
                try {
                    var folder=Directory.CreateDirectory(Path.Combine(Config.Root,"models"));
                    Process.Start(new ProcessStartInfo(folder.FullName) { UseShellExecute=true });
                } catch(Exception ex) { feedback.Text=ex.Message; }
            }));
            actions.Controls.Add(ActionButton(T("恢复默认设置","Reset defaults"),delegate {
                if (MessageBox.Show(this,T("恢复默认设置、删除应用配置并停用对照表？保留对照表和 API 连接信息。保存后生效。",
                    "Reset preferences, remove app profiles and disable the table? The table and API connections will be kept. Save to apply."),
                    Text,MessageBoxButtons.OKCancel,MessageBoxIcon.Question)!=DialogResult.OK) return;
                Replacement=Preferences.Reset(result); DialogResult=DialogResult.Retry;
            }));
            Wide(g,actions);
            Wide(g,Ui.Label(T("备份含对照表，不含密钥、接口地址、登录启动、自动翻译和窗口位置。",
                "Backups include the table but omit keys, URLs, automatic startup and window position."),9,Ui.Muted,false));

            Section(g,T("软件更新","Updates"));
            updates=Option(g,T("启动时从 GitHub 检查更新（含测试版）","Check GitHub on launch, including pre-releases"),result.CheckUpdates);
            Row(g,"v"+Updates.Current,ActionButton(T("检查更新","Check for updates"),CheckNow));
            g.Padding=new Padding(0,0,0,15);
        }
        void ReadGeneral() {
            result.StartAtLogin=login.Checked; result.StartInTray=trayStart.Checked; result.AutoTranslate=autoStart.Checked;
            result.CloseToTray=Ui.Value(closeAction)=="tray"; result.TranslateInTray=Ui.Value(minimize)=="tray-only";
            result.Theme=Ui.Value(theme); result.UiLanguage=Ui.Value(language);
            result.AlwaysOnTop=onTop.Checked; result.RememberPosition=remember.Checked;
            result.PauseOnLock=pauseLock.Checked; result.BatterySaver=battery.Checked;
            result.AdaptiveSampling=adaptive.Checked;
            result.KeepHistory=keepHistory.Checked;
            result.NotifyToggle=notify.Checked; result.NotifyFailure=failures.Checked; result.CheckUpdates=updates.Checked;
        }
        void ExportSettings(object sender,EventArgs args) {
            using (var file=new SaveFileDialog { FileName="ScreenLingo-backup.json",Filter="ScreenLingo (*.json)|*.json",RestoreDirectory=true }) {
                if (file.ShowDialog(this)!=DialogResult.OK) return;
                try {
                    if (String.Equals(file.FileName,Config.FilePath,StringComparison.OrdinalIgnoreCase))
                        throw new IOException(T("请选择其他文件，不能覆盖当前设置。","Choose a different file from the active settings."));
                    ReadControls();
                    File.WriteAllText(file.FileName,Preferences.Export(result),new UTF8Encoding(false));
                    feedback.Text=T("已导出配置。","Backup saved.");
                } catch(Exception ex) { feedback.Text=ex.Message; }
            }
        }
        void ImportSettings(object sender,EventArgs args) {
            using (var file=new OpenFileDialog { Filter="ScreenLingo (*.json)|*.json",RestoreDirectory=true }) {
                if (file.ShowDialog(this)!=DialogResult.OK) return;
                try {
                    if (new FileInfo(file.FileName).Length>16*1024*1024) throw new InvalidDataException(T("备份过大。","Backup is too large."));
                    Replacement=Preferences.Import(File.ReadAllText(file.FileName),result);
                    DialogResult=DialogResult.Retry;
                } catch(Exception ex) { feedback.Text=T("导入失败 · ","Import failed · ")+ex.Message; }
            }
        }
        async void CheckNow(object sender,EventArgs args) {
            var button=(Button)sender;
            button.Enabled=false; button.Text=T("正在检查…","Checking…");
            try {
                string tag=await Updates.Check();
                if (IsDisposed) return;
                if (tag==null) MessageBox.Show(this,T("已是最新版本。","ScreenLingo is up to date."),Text);
                else if (MessageBox.Show(this,T("发现新版本 ","New version ")+tag+T("，打开 GitHub 下载页？",". Open GitHub?"),
                    Text,MessageBoxButtons.YesNo)==DialogResult.Yes) Process.Start(Updates.Releases+"/tag/"+tag);
            } catch(Exception) {
                if (!IsDisposed) feedback.Text=T("检查失败，请检查网络或稍后重试。","Update check failed. Try again later.");
            } finally {
                if (!IsDisposed) { button.Enabled=true; button.Text=T("检查更新","Check for updates"); }
            }
        }
    }
}
