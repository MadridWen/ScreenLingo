using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows.Forms;
using Windows.Media.Ocr;

namespace ScreenLingo {
    internal static class Ui {
        public static readonly Color Navy = Color.FromArgb(30,47,60), Ink = Color.FromArgb(28,48,59),
            Muted = Color.FromArgb(84,103,112), Accent = Color.FromArgb(11,112,95), Paper = Color.FromArgb(246,248,247);
        public static Label Label(string text, int size, Color color, bool bold) {
            return new Label { Text = text, AutoSize = true, ForeColor = color, BackColor = Color.Transparent,
                Font = new Font("Microsoft YaHei UI", size, bold ? FontStyle.Bold : FontStyle.Regular) };
        }
        public static Button Button(string text, bool primary) {
            var b = new Button { Text = text, Height = 37, Width = 116, FlatStyle = FlatStyle.Flat,
                ForeColor = primary ? Color.White : Ink, BackColor = primary ? Accent : Color.White,
                Cursor = Cursors.Hand, UseVisualStyleBackColor = false };
            b.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(204,214,215);
            return b;
        }
        public static ComboBox Choices(Dictionary<string,string> values, string current) {
            var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, IntegralHeight = false, MaxDropDownItems = 12 };
            FillChoices(c,values,current);
            return c;
        }
        public static void FillChoices(ComboBox c, Dictionary<string,string> values, string current) {
            c.Items.Clear();
            c.DisplayMember = "Value";
            foreach (var pair in values) c.Items.Add(pair);
            Select(c,current);
            if (c.SelectedIndex < 0) {
                if (c.DropDownStyle == ComboBoxStyle.DropDown && !String.IsNullOrEmpty(current)) c.Text = current;
                else c.SelectedIndex = 0;
            }
        }
        public static string Value(ComboBox c) { return ((KeyValuePair<string,string>)c.SelectedItem).Key; }
        public static void Select(ComboBox c, string key) {
            for (int i = 0; i < c.Items.Count; i++) if (((KeyValuePair<string,string>)c.Items[i]).Key == key) { c.SelectedIndex = i; return; }
        }
    }
    internal class Settings : Form {
        readonly Config result;
        readonly Func<Config,string> apply;
        readonly ComboBox provider, localModel, source, target, ocrEngine, ocr, placement, font, closeAction;
        string languageMode, preferredSource, preferredTarget, shownSource, shownTarget;
        readonly TextBox deepUrl, deepKey, chatUrl, chatKey, chatModel, toggleKey, panelKey;
        readonly NumericUpDown interval, px, dx, dy;
        readonly CheckBox color, matchFont, captureSubtitles, skipTarget;
        readonly Panel engines = new Panel();
        readonly Label feedback;
        readonly TableLayoutPanel localForm, deepForm, chatForm;
        readonly Panel connectionRow = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(3,5,3,5) };
        readonly Button testConnection = Ui.Button("测试连接",false);
        readonly Label connectionStatus = new Label { Dock = DockStyle.Fill, Padding = new Padding(10,0,0,0), TextAlign = ContentAlignment.MiddleLeft };
        CancellationTokenSource pendingTest;
        public Settings(Config original, Func<Config,string> save) {
            result = original.Copy(); apply = save; Text = "屏译 · 设置";
            Font = new Font("Microsoft YaHei UI",10); AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96,96); ClientSize = new Size(590,475); MinimumSize = new Size(530,450);
            StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            BackColor = Ui.Paper; Padding = new Padding(16);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var enginePage = Page(tabs,"翻译引擎"); var stylePage = Page(tabs,"字幕与识别"); var keyPage = Page(tabs,"快捷键");
            var general = Grid(Page(tabs,"常规"));
            closeAction = Ui.Choices(new Dictionary<string,string> {
                {"exit","退出应用"}, {"tray","最小化到系统托盘（后台运行）"}
            },original.CloseToTray ? "tray" : "exit");
            Row(general,"关闭主窗口时",closeAction);
            var table = Grid(enginePage);
            provider = Ui.Choices(new Dictionary<string,string> {{"local","本地模型 · 离线"},{"deepl","DeepL 翻译 API"},{"chat","大模型 API · OpenAI 兼容"}},original.Provider);
            Row(table,"翻译方式",provider);
            preferredSource = original.SourceLanguage;
            preferredTarget = original.Target ?? "ZH-HANS";
            source = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            target = new ComboBox();
            Row(table,"原文语言",source);
            Row(table,"目标语言",target);
            skipTarget = new CheckBox { Text = "跳过已是目标语言的文字", Checked = original.SkipTargetLanguage, AutoSize = true };
            Row(table,"翻译过滤",skipTarget);
            engines.Dock = DockStyle.Fill; table.RowStyles.Add(new RowStyle(SizeType.Percent,100)); table.Controls.Add(engines,0,table.RowCount++); table.SetColumnSpan(engines,2);
            localForm = Grid(engines);
            localModel = Ui.Choices(Config.LocalModels,original.LocalModel);
            Row(localForm,"本地模型",localModel);
            deepForm = Grid(engines); chatForm = Grid(engines);
            deepUrl = Field(deepForm,"接口地址",original.DeepLUrl,false);
            deepKey = Field(deepForm,"API 密钥",Config.Unseal(original.DeepLSecret),true);
            chatUrl = Field(chatForm,"接口地址",original.ChatUrl,false);
            chatModel = Field(chatForm,"模型名",original.ChatModel,false);
            chatKey = Field(chatForm,"API 密钥",Config.Unseal(original.ChatSecret),true);
            testConnection.Dock = DockStyle.Left;
            testConnection.Click += TestConnection;
            connectionRow.Controls.Add(connectionStatus); connectionRow.Controls.Add(testConnection);
            enginePage.Controls.Add(connectionRow);
            foreach (Control field in new Control[]{source,target,deepUrl,deepKey,chatUrl,chatKey,chatModel})
                field.TextChanged += delegate { ResetConnectionTest(); };
            provider.SelectedIndexChanged += delegate { ShowProvider(); };
            localModel.SelectedIndexChanged += delegate { ShowProvider(); };
            var style = Grid(stylePage);
            captureSubtitles = new CheckBox { Text = "截图和录屏包含译文", Checked = original.CaptureSubtitles, AutoSize = true };
            Row(style,"屏幕捕获",captureSubtitles);
            ocrEngine = Ui.Choices(new Dictionary<string,string> {
                {"windows","Windows OCR"}, {"local","PP-OCRv5 mobile · 本地模型（中 / 日 / 英）"}
            },original.UseLocalOcr ? "local" : "windows");
            Row(style,"OCR 引擎",ocrEngine);
            var langs = new Dictionary<string,string> {{"","跟随原文语言（默认优先英语）"}};
            foreach (var l in OcrEngine.AvailableRecognizerLanguages) langs[l.LanguageTag] = l.NativeName + " · " + l.LanguageTag;
            ocr = Ui.Choices(langs,original.OcrLanguage); Row(style,"原文 OCR",ocr);
            ocr.Enabled = !original.UseLocalOcr;
            ocrEngine.SelectedIndexChanged += delegate { ocr.Enabled = Ui.Value(ocrEngine) == "windows"; };
            interval = Number(style,"采样间隔（毫秒）",250,10000,original.Interval);
            placement = Ui.Choices(new Dictionary<string,string>{{"auto","自动 · 拥挤时原位显示"},{"inline","原位显示（适合网页）"},{"below","原文下方"},{"above","原文上方"},{"right","原文右侧"}},original.Placement);
            Row(style,"译文位置",placement);
            dx = Number(style,"水平偏移（像素）",-2000,2000,original.OffsetX);
            dy = Number(style,"垂直偏移（像素）",-2000,2000,original.OffsetY);
            dx.Enabled = dy.Enabled = Ui.Value(placement)!="inline";
            placement.SelectedIndexChanged += delegate { dx.Enabled = dy.Enabled = Ui.Value(placement)!="inline"; };
            font = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            using (var families = new System.Drawing.Text.InstalledFontCollection())
                foreach (var f in families.Families) font.Items.Add(f.Name);
            matchFont = new CheckBox { Text = "优先使用原控件字体和字形", Checked = original.MatchFont, AutoSize = true };
            Row(style,"字体匹配",matchFont);
            font.Text = original.Typeface; Row(style,"默认译文字体",font);
            px = Number(style,"字号（0 为跟随原文）",0,96,original.FontPixels);
            color = new CheckBox { Text = "采样原文字色", Checked = original.MatchColor, AutoSize = true };
            Row(style,"文字颜色",color);
            var keys = Grid(keyPage);
            toggleKey = Field(keys,"开始 / 暂停",original.ToggleKey,false);
            panelKey = Field(keys,"打开控制台",original.PanelKey,false);
            var keyHelp = Ui.Label("例如 Ctrl+Alt+T、Shift+F8。留空可禁用。",9,Ui.Muted,false);
            keys.Controls.Add(keyHelp); keys.SetColumnSpan(keyHelp,2);
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 60 };
            feedback = new Label { Location = new Point(0,8), Size = new Size(340,48), ForeColor = Color.Firebrick, Anchor = AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom };
            var ok = Ui.Button("保存",true); var cancel = Ui.Button("取消",false); cancel.DialogResult = DialogResult.Cancel;
            footer.Resize += delegate { ok.Location = new Point(footer.Width-100,16); cancel.Location = new Point(footer.Width-206,16); feedback.Width = Math.Max(50,footer.Width-214); };
            ok.Width = cancel.Width = 98; ok.Click += delegate { Commit(); };
            footer.Controls.AddRange(new Control[]{feedback,cancel,ok});
            CancelButton = cancel; Controls.Add(tabs); Controls.Add(footer);
            ShowProvider();
        }
        static TabPage Page(TabControl tabs, string title) {
            var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(14), AutoScroll = true }; tabs.TabPages.Add(page); return page;
        }
        static TableLayoutPanel Grid(Control parent) {
            var t = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 0, AutoScroll = true, BackColor = Color.White };
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,160)); t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            parent.Controls.Add(t); return t;
        }
        static void Row(TableLayoutPanel table, string label, Control control) {
            int row = table.RowCount++; table.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
            var l = Ui.Label(label,10,Ui.Ink,false); l.Anchor = AnchorStyles.Left; table.Controls.Add(l,0,row);
            control.Anchor = AnchorStyles.Left|AnchorStyles.Right; table.Controls.Add(control,1,row);
        }
        static TextBox Field(TableLayoutPanel t,string label,string value,bool secret) {
            var b = new TextBox { Text = value, UseSystemPasswordChar = secret }; Row(t,label,b); return b;
        }
        static NumericUpDown Number(TableLayoutPanel t,string label,int lo,int hi,int value) {
            var n = new NumericUpDown { Minimum = lo, Maximum = hi, Value = Math.Max(lo,Math.Min(hi,value)) }; Row(t,label,n); return n;
        }
        void ShowProvider() {
            string mode = Ui.Value(provider);
            ResetConnectionTest();
            connectionRow.Visible = mode != "local";
            localForm.Visible = mode == "local"; deepForm.Visible = mode == "deepl"; chatForm.Visible = mode == "chat";
            SetLanguageMode(mode == "local" ? Ui.Value(localModel) : "online");
        }
        string TargetValue() {
            return target.SelectedItem != null && target.Text == ((KeyValuePair<string,string>)target.SelectedItem).Value ?
                Ui.Value(target) : target.Text.Trim();
        }
        void SetLanguageMode(string mode) {
            if (languageMode == mode) return;
            if (languageMode != null && languageMode != Config.Opus) {
                if (Ui.Value(source) != shownSource) preferredSource = Ui.Value(source);
                if (TargetValue() != shownTarget) preferredTarget = TargetValue();
            }
            languageMode = mode;
            bool online = mode == "online", fixedPair = mode == Config.Opus;
            var sources = new Dictionary<string,string>();
            if (online) sources.Add("","自动识别");
            foreach (var language in Config.TranslationLanguages) sources.Add(language.Key,language.Value);
            Ui.FillChoices(source,sources,fixedPair ? "EN" : preferredSource ?? "");
            target.DropDownStyle = online ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
            string code = preferredTarget;
            if (!online && !Config.TranslationLanguages.ContainsKey(code)) {
                code = code.Split('-')[0].ToUpperInvariant();
                if (!Config.TranslationLanguages.ContainsKey(code)) code = "ZH-HANS";
            }
            Ui.FillChoices(target,online ? Config.Languages : Config.TranslationLanguages,fixedPair ? "ZH-HANS" : code);
            shownSource = Ui.Value(source); shownTarget = TargetValue();
            source.Enabled = target.Enabled = !fixedPair;
        }
        void ReadEngineSettings(Config settings) {
            settings.Provider = Ui.Value(provider);
            settings.LocalModel = Ui.Value(localModel);
            settings.SourceLanguage = Ui.Value(source);
            settings.Target = TargetValue();
            if (settings.Target.Length == 0) throw new InvalidOperationException("请输入目标语言或语言代码。");
            settings.DeepLUrl = deepUrl.Text.Trim(); settings.DeepLSecret = Config.Seal(deepKey.Text.Trim());
            settings.ChatUrl = chatUrl.Text.Trim(); settings.ChatSecret = Config.Seal(chatKey.Text.Trim()); settings.ChatModel = chatModel.Text.Trim();
        }
        void ResetConnectionTest() {
            var previous = pendingTest;
            pendingTest = null;
            if (previous != null) previous.Cancel();
            connectionStatus.Text = "";
            testConnection.Enabled = true;
        }
        async void TestConnection(object sender, EventArgs e) {
            if (pendingTest != null || Ui.Value(provider) == "local") return;
            using (var request = new CancellationTokenSource()) {
                pendingTest = request;
                testConnection.Enabled = false;
                connectionStatus.ForeColor = Ui.Muted;
                connectionStatus.Text = "正在测试连接…";
                bool success = false;
                string message;
                try {
                    var draft = result.Copy();
                    ReadEngineSettings(draft);
                    Translator.Validate(draft);
                    using (var translator = new Translator(draft))
                        await translator.Translate(new[]{"Hello"},request.Token);
                    success = true;
                    message = "连接成功，已收到测试译文。";
                } catch (OperationCanceledException) {
                    message = "连接超时，请稍后重试。";
                } catch (TemporaryFailure ex) {
                    message = ex.Message + "，请稍后重试。";
                } catch (HttpRequestException) {
                    message = "连接失败，请检查网络和接口地址。";
                } catch (InvalidOperationException ex) {
                    message = ex.Message;
                } catch (System.IO.InvalidDataException ex) {
                    message = ex.Message;
                } catch (Exception) {
                    message = "测试失败，请检查 API 配置和服务响应格式。";
                }
                if (pendingTest != request) return;
                pendingTest = null;
                connectionStatus.Text = message;
                connectionStatus.ForeColor = success ? Ui.Accent : Color.Firebrick;
                testConnection.Enabled = true;
            }
        }
        protected override void Dispose(bool disposing) {
            if (disposing && pendingTest != null) ResetConnectionTest();
            base.Dispose(disposing);
        }
        void Commit() {
            try {
                ReadEngineSettings(result);
                result.OcrLanguage = Ui.Value(ocr); result.Interval = (int)interval.Value;
                result.UseLocalOcr = Ui.Value(ocrEngine) == "local";
                if (result.UseLocalOcr) LocalOcr.Validate();
                result.Placement = Ui.Value(placement); result.OffsetX = (int)dx.Value; result.OffsetY = (int)dy.Value;
                result.FontPixels = (int)px.Value; result.MatchColor = color.Checked; result.Typeface = font.Text.Trim();
                result.MatchFont = matchFont.Checked;
                result.CaptureSubtitles = captureSubtitles.Checked;
                result.SkipTargetLanguage = skipTarget.Checked;
                if (String.IsNullOrEmpty(result.Typeface)) result.Typeface = "Microsoft YaHei UI";
                result.ToggleKey = toggleKey.Text.Trim(); result.PanelKey = panelKey.Text.Trim();
                result.CloseToTray = Ui.Value(closeAction) == "tray";
                Translator.Validate(result);
                string error = apply(result);
                if (error != null) throw new ArgumentException(error);
                DialogResult = DialogResult.OK;
            } catch (Exception ex) { feedback.Text = ex.Message; }
        }
    }
}
