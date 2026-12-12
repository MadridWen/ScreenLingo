using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenLingo {
    internal sealed class MainWindow : Form {
        internal const string PanelTitle = "屏译 · 实时屏幕翻译", EnglishTitle = "ScreenLingo · Live translation";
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
        bool busy, updating, closing, exitRequested, locked, resumeOnUnlock;
        readonly bool startup;
        readonly Action refreshLabels;
        string updateTag;
        static string T(string zh,string en) { return Ui.T(zh,en); }

        public MainWindow(Config c,bool startup=false) {
            this.startup=startup;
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
            refreshLabels = delegate {
                Text=T(PanelTitle,EnglishTitle);
                title.Text=T("屏译","ScreenLingo"); sub.Text=T("实时屏幕翻译","Live translation");
                sub.Visible=!Ui.English; sub.Left=title.Right+12; sub.Top=35;
                settings.Text=T("设置","Settings"); range.Text=T("捕获范围","Capture area");
                full.Width=110; full.Text=T("全屏","Screen"); custom.Text=T("框选区域","Region");
                detail.Text=T("翻译引擎","Engine");

                menu.Items[0].Text=T("打开控制台","Control panel");
                menu.Items[2].Text=T("框选 / 移动区域…","Select or move region…");
                menu.Items[3].Text=T("设置…","Settings…");
                if (updateTag!=null) menu.Items[4].Text=T("下载更新 ","Get update ")+updateTag;
                menu.Items[menu.Items.Count-1].Text=T("退出屏译","Quit ScreenLingo");
                settings.Width=Ui.English ? 106:76; settings.Left=header.ClientSize.Width-settings.Width-24;
                edit.Width=Ui.English ? 135:116; edit.Left=card.ClientSize.Width-edit.Width-9;
                region.Width=edit.Left-region.Left-4; region.AutoEllipsis=true;
                shortcut.AutoSize=false; shortcut.Size=new Size(514,34);
                for (int i=0;i<monitors.Items.Count && i<Screen.AllScreens.Length;i++) {
                    var bounds=Screen.AllScreens[i].Bounds;
                    monitors.Items[i]=String.Format(T("显示器 {0}    {1} × {2}{3}","{0}   {1} × {2}{3}"),
                        i+1,bounds.Width,bounds.Height,Screen.AllScreens[i].Primary ? T("    主屏幕","    Primary"):"");
                }
                TopMost=config.AlwaysOnTop;
                Ui.Style(this);
            };
            if (config.RememberPosition && config.WindowPosition!=null && config.WindowPosition.Length==2) {
                var point=new Point(config.WindowPosition[0],config.WindowPosition[1]);
                if (Screen.AllScreens.Any(s=>s.WorkingArea.Contains(new Rectangle(point,Size)))) {
                    StartPosition=FormStartPosition.Manual; Location=point;
                }
            }
            if (startup && (config.StartInTray || config.AutoTranslate)) WindowState=FormWindowState.Minimized;
            refreshLabels();
            Sync();
        }
        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            Native.SetWindowDisplayAffinity(Handle,0x11);
            keys = new Hotkeys(Handle);
            SystemEvents.SessionSwitch+=SessionChanged;
            SystemEvents.UserPreferenceChanged+=AppearanceChanged;
            SetStatus(T("就绪","Ready"));
            try { keys.Bind(config); } catch (Exception ex) { SetStatus(ex.Message); }
            if (!startup) return;
            if (config.CheckUpdates) CheckOnLaunch();
            if (config.StartInTray) Hide();
            if (config.AutoTranslate) Start(true);
        }
        async void CheckOnLaunch() {
            try {
                string tag=await Updates.Check();
                if (closing || IsDisposed || !config.CheckUpdates || tag==null) return;
                updateTag=tag;
                tray.ContextMenuStrip.Items.Insert(4,new ToolStripMenuItem(T("下载更新 ","Get update ")+tag,null,delegate {
                    try { System.Diagnostics.Process.Start(Updates.Releases+"/tag/"+updateTag); }
                    catch(Exception ex) { ShowError(ex); }
                }));
                Notify(T("发现新版本 ","Update available ")+tag+T("，可从托盘菜单下载。",". See the tray menu."));
            } catch(Exception) { /* An automatic check must not interrupt offline use. */ }
        }
        void AppearanceChanged(object sender,UserPreferenceChangedEventArgs e) {
            if (closing || config.Theme!="system") return;
            bool previous=Ui.Dark;
            Ui.Configure(config);
            if (previous!=Ui.Dark) Ui.Style(this);
        }
        void SessionChanged(object sender,SessionSwitchEventArgs e) {
            if (closing) return;
            if (e.Reason==SessionSwitchReason.SessionLock) ChangeLock(true);
            if (e.Reason==SessionSwitchReason.SessionUnlock) ChangeLock(false);
        }
        internal void ChangeLock(bool value) {
            locked=value;
            if (locked && config.PauseOnLock && session!=null) {
                resumeOnUnlock=true; Stop();
            } else if (!locked && resumeOnUnlock) {
                resumeOnUnlock=false; Start();
            }
        }
        void Notify(string message) {
            if (!closing) tray.ShowBalloonTip(2200,"ScreenLingo",message,ToolTipIcon.Info);
        }
        void Remember(Config next) {
            if (!next.RememberPosition) next.WindowPosition=null;
            else if (WindowState==FormWindowState.Normal) next.WindowPosition=new[]{Left,Top};
        }
        protected override void OnMove(EventArgs e) {
            base.OnMove(e);
            if (config!=null && Visible && !closing && WindowState==FormWindowState.Normal && Left>-30000)
                Remember(config);
        }
        void SetStatus(string s) {
            state.Text = s; if (!closing) tray.Text = T("屏译 · ","ScreenLingo · ") + s.Substring(0,Math.Min(47,s.Length));
        }
        void Sync() {
            updating = true;
            full.Checked = config.FullScreen; custom.Checked = !config.FullScreen;
            region.Text = config.Area == null || config.Area.Length != 4 ? T("尚未选择","Not set") : String.Format("{0} × {1}  ·  ({2}, {3})",config.Area[2],config.Area[3],config.Area[0],config.Area[1]);
            edit.Text = config.Area == null ? T("框选区域","Select") : T("调整选区","Adjust");
            string source = config.TranslationSource();
            string name;
            if (!Config.TranslationLanguages.TryGetValue(source,out name)) name = source.Length == 0 ? T("自动识别","Auto") : source;
            if (Ui.English && source.Length>0) name=source;
            engine.Text = config.ProviderName() + "   " + name + " → " + config.TargetName();
            shortcut.Text = String.IsNullOrEmpty(config.ToggleKey) ? T("从控制台或托盘菜单开始 / 暂停","Use the panel or tray menu to start or pause") :
                config.ToggleKey + T("  开始 / 暂停     ·     从托盘调整选区","  Start / pause  ·  Adjust area in tray");
            start.Text = trayToggle.Text = session == null ? T("开始翻译","Start") : T("暂停翻译","Pause");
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
        void ShowError(Exception ex,bool translation=false) {
            if (closing) return;
            SetStatus(T("需要处理 · ","Error · ") + ex.Message);
            if (!translation || config.NotifyFailure)
                MessageBox.Show(this,ex.Message,T("屏译","ScreenLingo"),MessageBoxButtons.OK,MessageBoxIcon.Information);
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
                var draft=config;
                while (!closing) {
                    using (var dialog = new Settings(draft,SaveSettings)) {
                        if (dialog.ShowDialog(this)!=DialogResult.Retry || dialog.Replacement==null) break;
                        draft=dialog.Replacement;
                    }
                }
            } catch (Exception ex) { ShowError(ex); }
            finally { busy = false; }
            if (closing) return;
            Sync(); if (resume) Start();
        }
        string SaveSettings(Config next) {
            bool changedLogin=false;
            try {
                keys.Bind(next);
                if (next.StartAtLogin!=config.StartAtLogin) {
                    Preferences.SetLogin(next.StartAtLogin);
                    changedLogin=true;
                }
                Remember(next);
                next.Save();
            }
            catch (Exception ex) {
                string error=ex.Message;
                if (changedLogin) try { Preferences.SetLogin(config.StartAtLogin); } catch (Exception old) { error+=" "+old.Message; }
                try { keys.Bind(config); } catch (Exception old) { error+=" "+old.Message; }
                return error;
            }
            config=next;
            monitors.SelectedIndex=Math.Max(0,Array.FindIndex(Screen.AllScreens,s=>s.DeviceName==config.Monitor));
            translations=new TranslationCache();
            Ui.Configure(config);
            refreshLabels();
            SetStatus(T("设置已保存","Settings saved"));
            return null;
        }
        void Toggle() {
            if (busy || closing) return;
            if (session == null) Start(true);
            else {
                Stop();
                if (config.NotifyToggle) Notify(T("翻译已暂停","Translation paused"));
            }
        }
        async void Start(bool notify=false) {
            if (session != null || closing) return;
            if (locked && config.PauseOnLock) { resumeOnUnlock=true; return; }
            var area = config.Region();
            if (area.Width < 12 || area.Height < 12) { OpenPanel(); EditArea(); return; }
            Session next = null;
            try {
                Translator.Validate(config);
                if (config.UseLocalOcr) LocalOcr.Validate();
                else Recognition.Engine(config.OcrLanguage,config.SourceLanguage);
                next = new Session(config,area,overlay,SetStatus,translations); session = next;
                SetStatus(T("等待画面文字","Waiting for text")); Sync();
                if (config.TranslateInTray) Hide();
                else { WindowState=FormWindowState.Minimized; Show(); }
                if (notify && config.NotifyToggle) Notify(T("已开始翻译","Translation started"));
                await next.Run();
            } catch (Exception ex) {
                if (closing || session != next) return;
                session = null; overlay.Dismiss();
                if (config.NotifyFailure || !Visible && !config.StartInTray) OpenPanel();
                Sync(); ShowError(ex,true);
            }
        }
        void Stop() {
            if (session == null) return;
            var old = session; session = null; old.Stop(); SetStatus(T("已暂停","Paused")); Sync();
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
            SystemEvents.SessionSwitch-=SessionChanged;
            SystemEvents.UserPreferenceChanged-=AppearanceChanged;
            if (startup && config.RememberPosition && config.WindowPosition!=null) {
                try { config.Save(); } catch(System.IO.IOException) {} catch(UnauthorizedAccessException) {}
            }
            tray.Visible = false; tray.Dispose(); overlay.Dispose(); base.OnFormClosing(e);
        }
    }
}
