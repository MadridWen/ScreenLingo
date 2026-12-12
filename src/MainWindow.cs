using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenLingo {
    internal sealed class MainWindow : Form {
        internal const string PanelTitle = "屏译 · 实时屏幕翻译";
        internal static readonly int OpenPanelMessage = Native.RegisterWindowMessage("ScreenLingo.Desktop.OpenPanel");
        Config config;
        readonly Overlay overlay = new Overlay();
        readonly NotifyIcon tray;
        readonly Label engine, region, state, shortcut;
        readonly Button start, edit;
        readonly ComboBox monitors;
        readonly RadioButton full, custom;
        readonly ToolStripMenuItem trayToggle;
        Hotkeys keys;
        Session session;
        TranslationCache translations = new TranslationCache();
        bool busy, updating, closing, exitRequested;

        public MainWindow(Config c) {
            config = c; Text = PanelTitle; Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Font = new Font("Microsoft YaHei UI",10); AutoScaleMode = AutoScaleMode.Dpi; AutoScaleDimensions = new SizeF(96,96);
            ClientSize = new Size(550,405); FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen; BackColor = Ui.Paper;
            var header = new Panel { BackColor = Ui.Navy, Bounds = new Rectangle(0,0,550,88), Anchor = AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Top };
            var logo = new PictureBox { Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Bounds = new Rectangle(22,22,43,43) };
            var title = Ui.Label("屏译",21,Color.White,true); title.Location = new Point(79,14);
            var sub = Ui.Label("实时屏幕翻译",9,Color.FromArgb(176,204,201),false); sub.Location = new Point(82,53);
            var settings = Ui.Button("设置",false); settings.Bounds = new Rectangle(449,26,76,36); settings.Click += delegate { OpenSettings(); };
            header.Controls.AddRange(new Control[]{logo,title,sub,settings}); Controls.Add(header);
            var range = Ui.Label("捕获范围",13,Ui.Ink,true); range.Location = new Point(23,106); Controls.Add(range);
            var card = new Panel { BackColor = Color.White, Bounds = new Rectangle(24,142,502,108) };
            full = new RadioButton { Text = "全屏", Bounds = new Rectangle(16,12,90,35), ForeColor = Ui.Ink };
            custom = new RadioButton { Text = "框选区域", Bounds = new Rectangle(16,60,108,34), ForeColor = Ui.Ink };
            monitors = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Bounds = new Rectangle(134,17,348,30) };
            foreach (var display in Screen.AllScreens) monitors.Items.Add(String.Format("显示器 {0}    {1} × {2}{3}",
                monitors.Items.Count+1,display.Bounds.Width,display.Bounds.Height,display.Primary ? "    主屏幕" : ""));
            monitors.SelectedIndex = Math.Max(0,Array.FindIndex(Screen.AllScreens,s => s.DeviceName == config.Monitor));
            edit = Ui.Button("调整选区",false); edit.Bounds = new Rectangle(377,62,106,33); edit.Click += delegate { EditArea(); };
            region = Ui.Label("",9,Ui.Muted,false); region.AutoSize = false; region.Bounds = new Rectangle(134,62,240,36); region.TextAlign = ContentAlignment.MiddleLeft;
            card.Controls.AddRange(new Control[]{full,custom,monitors,edit,region}); Controls.Add(card);
            var detail = Ui.Label("翻译引擎",9,Ui.Muted,false); detail.Location = new Point(24,270); Controls.Add(detail);
            engine = Ui.Label("",11,Ui.Ink,true); engine.Location = new Point(115,266); Controls.Add(engine);
            shortcut = Ui.Label("",9,Ui.Muted,false); shortcut.Location = new Point(24,304); Controls.Add(shortcut);
            var footer = new Panel { Bounds = new Rectangle(0,341,550,64), BackColor = Color.White };
            state = Ui.Label("就绪",10,Ui.Accent,false); state.AutoSize = false; state.Bounds = new Rectangle(24,8,340,49); state.TextAlign = ContentAlignment.MiddleLeft;
            start = Ui.Button("开始翻译",true); start.Bounds = new Rectangle(384,13,142,39); start.Click += delegate { Toggle(); };
            footer.Controls.AddRange(new Control[]{state,start}); Controls.Add(footer);
            var menu = new ContextMenuStrip();
            menu.Items.Add("打开控制台",null,delegate { OpenPanel(); });
            trayToggle = (ToolStripMenuItem)menu.Items.Add("开始翻译",null,delegate { Toggle(); });
            menu.Items.Add("框选 / 移动区域…",null,delegate { EditArea(); });
            menu.Items.Add("设置…",null,delegate { OpenSettings(); });
            menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("退出屏译",null,delegate { exitRequested = true; Close(); });
            tray = new NotifyIcon { Icon = Icon, Visible = true, Text = "屏译 · 就绪", ContextMenuStrip = menu };
            tray.DoubleClick += delegate { OpenPanel(); };
            full.CheckedChanged += delegate { if (full.Checked && !updating) ChangeScope(true); };
            custom.CheckedChanged += delegate { if (custom.Checked && !updating) ChangeScope(false); };
            monitors.SelectionChangeCommitted += delegate { ChangeScope(true); };
            Sync();
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            Native.SetWindowDisplayAffinity(Handle,0x11);
            keys = new Hotkeys(Handle);
            try { keys.Bind(config); } catch (Exception ex) { SetStatus(ex.Message); }
        }
        void SetStatus(string s) {
            state.Text = s; if (!closing) tray.Text = "屏译 · " + s.Substring(0,Math.Min(50,s.Length));
        }
        void Sync() {
            updating = true;
            full.Checked = config.FullScreen; custom.Checked = !config.FullScreen;
            region.Text = config.Area == null || config.Area.Length != 4 ? "尚未选择" : String.Format("{0} × {1}  ·  ({2}, {3})",config.Area[2],config.Area[3],config.Area[0],config.Area[1]);
            edit.Text = config.Area == null ? "框选区域" : "调整选区";
            string source = config.TranslationSource();
            string name;
            if (!Config.TranslationLanguages.TryGetValue(source,out name)) name = source.Length == 0 ? "自动识别" : source;
            engine.Text = config.ProviderName() + "   " + name + " → " + config.TargetName();
            shortcut.Text = String.IsNullOrEmpty(config.ToggleKey) ? "从任务栏控制台或托盘菜单开始 / 暂停" :
                config.ToggleKey + "  开始 / 暂停     ·     从任务栏调整选区";
            start.Text = trayToggle.Text = session == null ? "开始翻译" : "暂停翻译";
            updating = false;
        }
        void ChangeScope(bool useFull) {
            if (busy) return;
            if (!useFull && config.Area == null) { EditArea(); return; }
            var next = config.Copy(); next.FullScreen = useFull;
            var screens = Screen.AllScreens;
            if (monitors.SelectedIndex >= 0 && monitors.SelectedIndex < screens.Length) next.Monitor = screens[monitors.SelectedIndex].DeviceName;
            bool resume = session != null; Stop();
            try { next.Save(); config = next; } catch (Exception ex) { ShowError(ex); }
            Sync(); if (resume) Start();
        }
        void OpenPanel() {
            if (busy || closing) return;
            WindowState = FormWindowState.Normal; Show(); Activate();
        }
        void UpdateSubtitleVisibility() {
            if (session != null) session.SetPanelVisible(Visible && WindowState != FormWindowState.Minimized);
        }
        protected override void OnVisibleChanged(EventArgs e) {
            UpdateSubtitleVisibility();
            base.OnVisibleChanged(e);
        }
        protected override void OnResize(EventArgs e) {
            UpdateSubtitleVisibility();
            base.OnResize(e);
        }
        void ShowError(Exception ex) {
            if (closing) return;
            SetStatus("需要处理 · " + ex.Message);
            MessageBox.Show(this,ex.Message,"屏译",MessageBoxButtons.OK,MessageBoxIcon.Information);
        }
        async void EditArea() {
            if (busy || closing) return;
            busy = true; bool resume = session != null; Stop();
            try {
                WindowState = FormWindowState.Minimized;
                await Task.Delay(220); if (closing) return; Native.DwmFlush();
                var saved = config.Copy(); saved.FullScreen = false;
                using (var selector = new Selection(saved.Region())) {
                    if (selector.ShowDialog() == DialogResult.OK) {
                        var r = selector.SelectedArea;
                        saved.Area = new[]{r.X,r.Y,r.Width,r.Height}; saved.Save(); config = saved;
                    }
                }
            } catch (Exception ex) { ShowError(ex); }
            finally { busy = false; }
            if (closing) return;
            Sync(); if (resume) Start(); else OpenPanel();
        }
        void OpenSettings() {
            if (busy || closing) return;
            bool resume = session != null; Stop(); OpenPanel(); busy = true;
            try {
                using (var dialog = new Settings(config,SaveSettings)) dialog.ShowDialog(this);
            } catch (Exception ex) { ShowError(ex); }
            finally { busy = false; }
            if (closing) return;
            Sync(); if (resume) Start();
        }
        string SaveSettings(Config next) {
            try { keys.Bind(next); next.Save(); config = next; translations = new TranslationCache(); return null; }
            catch (Exception ex) {
                try { keys.Bind(config); } catch (Exception old) { return ex.Message + " " + old.Message; }
                return ex.Message;
            }
        }
        void Toggle() {
            if (busy || closing) return;
            if (session == null) Start(); else Stop();
        }
        async void Start() {
            if (session != null || closing) return;
            var area = config.Region();
            if (area.Width < 12 || area.Height < 12) { EditArea(); return; }
            Session next = null;
            try {
                Translator.Validate(config);
                if (config.UseLocalOcr) LocalOcr.Validate();
                else Recognition.Engine(config.OcrLanguage,config.SourceLanguage);
                next = new Session(config,area,overlay,SetStatus,translations); session = next;
                SetStatus("等待画面文字"); Sync(); WindowState = FormWindowState.Minimized;
                await next.Run();
            } catch (Exception ex) {
                if (closing || session != next) return;
                session = null; overlay.Dismiss(); OpenPanel(); Sync(); ShowError(ex);
            }
        }
        void Stop() {
            if (session == null) return;
            var old = session; session = null; old.Stop(); SetStatus("已暂停"); Sync();
        }
        protected override void WndProc(ref Message m) {
            if (OpenPanelMessage != 0 && m.Msg == OpenPanelMessage) {
                OpenPanel();
                return;
            }
            if (m.Msg == 0x0312) {
                if (m.WParam.ToInt32() == 1) Toggle();
                else if (m.WParam.ToInt32() == 2) OpenPanel();
                return;
            }
            base.WndProc(ref m);
        }
        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.UserClosing && config.CloseToTray && !exitRequested) {
                e.Cancel = true;
                Hide();
                base.OnFormClosing(e);
                return;
            }
            closing = true; Stop(); if (keys != null) keys.Clear();
            tray.Visible = false; tray.Dispose(); overlay.Dispose(); base.OnFormClosing(e);
        }
    }
}
