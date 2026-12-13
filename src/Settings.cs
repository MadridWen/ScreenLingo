using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Windows.Forms;
using Windows.Media.Ocr;

namespace ScreenLingo {
    internal static partial class Ui {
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
            foreach (var pair in values) {
                string caption=pair.Value;
                if (English && (pair.Key=="ZH-HANS" || pair.Key=="ZH-HANT"))
                    caption=pair.Key=="ZH-HANS" ? "Simplified Chinese" : "Traditional Chinese";
                else if (English && (values==Config.TranslationLanguages || values==Config.Languages ||
                         (pair.Key.Length==2 && Config.TranslationLanguages.ContainsKey(pair.Key))))
                    caption=System.Globalization.CultureInfo.GetCultureInfo(pair.Key).EnglishName;
                else if (English && pair.Key==Config.Opus) caption="OPUS-MT · INT8";
                c.Items.Add(new KeyValuePair<string,string>(pair.Key,caption));
            }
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
    internal partial class Settings : Form {
        readonly Config result;
        readonly Func<Config,string> apply;
        readonly ComboBox provider, localModel, source, target, ocrEngine, ocr, placement, font;
        readonly ComboBox translationMode;
        string languageMode, preferredSource, preferredTarget, shownSource, shownTarget;
        readonly TextBox deepUrl, deepKey, chatUrl, chatKey, chatModel, toggleKey, panelKey;
        readonly NumericUpDown interval, px, dx, dy;
        readonly CheckBox color, matchFont, captureSubtitles, skipTarget;
        readonly ComboBox background;
        readonly CheckBox hover;
        readonly Panel engines = new Panel();
        readonly Label feedback;
        readonly TableLayoutPanel localForm, deepForm, chatForm;
        readonly Panel connectionRow = new Panel { Dock = DockStyle.Bottom, Height = 50, Padding = new Padding(3,5,3,5) };
        readonly Button testConnection = Ui.Button(Ui.T("测试连接","Test"),false);
        readonly Label connectionStatus = new Label { Dock = DockStyle.Fill, Padding = new Padding(10,0,0,0), TextAlign = ContentAlignment.MiddleLeft };
        CancellationTokenSource pendingTest;
        readonly bool editingProfile;
        public Settings(Config original, Func<Config,string> save,string application=null,Action beforeInstall=null) {
            this.beforeInstall=beforeInstall;
            editingProfile=application!=null;
            result = original.Copy(); apply = save; Text = Ui.T("屏译 · 设置","ScreenLingo · Settings");
            Font = new Font("Microsoft YaHei UI",10); AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96,96); ClientSize = new Size(690,600); MinimumSize = new Size(570,450);
            StartPosition = FormStartPosition.CenterParent; MinimizeBox = false; MaximizeBox = false; ShowInTaskbar = false;
            BackColor = Ui.Paper; Padding = new Padding(16);
            var tabs = new TabControl { Dock = DockStyle.Fill };
            var generalPage=Page(tabs,Ui.T("常规","General"));
            BuildGeneral(generalPage);
            var enginePage = Page(tabs,Ui.T("翻译引擎","Translation"));
            var tablePage=Page(tabs,Ui.T("翻译对照表","Table"));
            tablePage.Controls.Add(new TranslationTablePanel(result));
            var stylePage = Page(tabs,Ui.T("字幕与识别","OCR / captions")); var keyPage = Page(tabs,Ui.T("快捷键","Shortcuts"));
            var table = Grid(enginePage);
            provider = Ui.Choices(new Dictionary<string,string> {{"local",Ui.T("本地模型 · 离线","Local model · Offline")},{"deepl","DeepL 翻译 API"},{"chat",Ui.T("大模型 API · OpenAI 兼容","Chat API · OpenAI compatible")}},original.Provider);
            Row(table,Ui.T("翻译方式","Provider"),provider);
            preferredSource = original.SourceLanguage;
            preferredTarget = original.Target ?? "ZH-HANS";
            source = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList };
            target = new ComboBox();
            Row(table,Ui.T("原文语言","Source"),source);
            Row(table,Ui.T("目标语言","Target"),target);
            skipTarget = new CheckBox { Text = Ui.T("跳过已是目标语言的文字","Skip text in the target language"), Checked = original.SkipTargetLanguage, AutoSize = true };
            Row(table,Ui.T("翻译过滤","Filter"),skipTarget);
            engines.Dock = DockStyle.Fill; table.RowStyles.Add(new RowStyle(SizeType.Percent,100)); table.Controls.Add(engines,0,table.RowCount++); table.SetColumnSpan(engines,2);
            localForm = Grid(engines);
            localModel = Ui.Choices(Config.LocalModels,original.LocalModel);
            Row(localForm,Ui.T("本地模型","Local model"),localModel);
            translationMode=Ui.Choices(new Dictionary<string,string> {
                {"balanced",T("均衡（默认）","Balanced (default)")},
                {"fast",T("极速 · 优先降低延迟","Fast · lower latency")},
                {"quality",T("精细 · 比较更多候选译文","Thorough · more candidates")}
            },original.TranslationMode);
            Row(localForm,T("翻译模式","Decoding"),translationMode);
            Row(localForm,T("模型文件","Model files"),ActionButton(T("安装或校验模型…","Install or verify…"),delegate {
                using (var manager=new ModelManager(Ui.Value(localModel)==Config.Opus ? "opus" : "m2m100",beforeInstall))
                    manager.ShowDialog(this);
            }));
            deepForm = Grid(engines); chatForm = Grid(engines);
            deepUrl = Field(deepForm,Ui.T("接口地址","Endpoint"),original.DeepLUrl,false);
            deepKey = Field(deepForm,Ui.T("API 密钥","API key"),Config.Unseal(original.DeepLSecret),true);
            chatUrl = Field(chatForm,Ui.T("接口地址","Endpoint"),original.ChatUrl,false);
            chatModel = Field(chatForm,Ui.T("模型名","Model"),original.ChatModel,false);
            chatKey = Field(chatForm,Ui.T("API 密钥","API key"),Config.Unseal(original.ChatSecret),true);
            testConnection.Dock = DockStyle.Left;
            testConnection.Click += TestConnection;
            connectionRow.Controls.Add(connectionStatus); connectionRow.Controls.Add(testConnection);
            enginePage.Controls.Add(connectionRow);
            foreach (Control field in new Control[]{source,target,deepUrl,deepKey,chatUrl,chatKey,chatModel})
                field.TextChanged += delegate { ResetConnectionTest(); };
            provider.SelectedIndexChanged += delegate { ShowProvider(); };
            localModel.SelectedIndexChanged += delegate { ShowProvider(); };
            var style = Grid(stylePage);
            captureSubtitles = new CheckBox { Text = Ui.T("截图和录屏包含译文","Include captions in recordings"), Checked = original.CaptureSubtitles, AutoSize = true };
            Row(style,Ui.T("屏幕捕获","Capture"),captureSubtitles);
            ocrEngine = Ui.Choices(new Dictionary<string,string> {
                {"windows","Windows OCR"}, {"local",Ui.T("PP-OCRv5 mobile · 本地模型（中 / 日 / 英）","PP-OCRv5 mobile · ZH / JA / EN")}
            },original.UseLocalOcr ? "local" : "windows");
            Row(style,Ui.T("OCR 引擎","OCR engine"),ocrEngine);
            var langs = new Dictionary<string,string> {{"",Ui.T("自动（译为中文时兼顾中英混排）","Auto (mixed EN/ZH for Chinese targets)")}};
            foreach (var l in OcrEngine.AvailableRecognizerLanguages) langs[l.LanguageTag] = l.NativeName + " · " + l.LanguageTag;
            ocr = Ui.Choices(langs,original.OcrLanguage); Row(style,Ui.T("原文 OCR","OCR language"),ocr);
            ocr.Enabled = !original.UseLocalOcr;
            ocrEngine.SelectedIndexChanged += delegate { ocr.Enabled = Ui.Value(ocrEngine) == "windows"; };
            interval = Number(style,Ui.T("采样间隔（毫秒）","Interval (ms)"),250,10000,original.Interval);
            placement = Ui.Choices(new Dictionary<string,string>{{"auto",Ui.T("自动 · 拥挤时原位显示","Auto · inline if crowded")},{"inline",Ui.T("原位显示（适合网页）","Inline (web pages)")},{"game",T("游戏字幕 · 底部居中","Game dialogue · bottom center")},{"below",Ui.T("原文下方","Below")},{"above",Ui.T("原文上方","Above")},{"right",Ui.T("原文右侧","Right")}},original.Placement);
            Row(style,Ui.T("译文位置","Position"),placement);
            var gameHint=Ui.Label(T("高度 ≥ 400 像素时只识别底部 40%，显示至多三段对白。",
                "At 400 px or taller, scan the bottom 40%. Up to 3 captions."),9,Ui.Muted,false);
            Wide(style,gameHint);
            background=Ui.Choices(new Dictionary<string,string>{
                {"auto",T("自动 · 低对比度时添加底色","Auto · add a panel for low contrast")},
                {"panel",T("始终使用半透明底色","Translucent panel")},
                {"outline",T("仅描边","Outline only")}},original.CaptionBackground);
            Row(style,T("浮动字幕背景","Background"),background);
            hover=new CheckBox { Text=T("悬停时暂时隐藏该条字幕","Hide caption while hovering"),Checked=original.HoverOriginal,AutoSize=true };
            Row(style,T("查看原文","Reveal source"),hover);
            dx = Number(style,Ui.T("水平偏移（像素）","X offset (px)"),-2000,2000,original.OffsetX);
            dy = Number(style,Ui.T("垂直偏移（像素）","Y offset (px)"),-2000,2000,original.OffsetY);
            font = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown };
            using (var families = new System.Drawing.Text.InstalledFontCollection())
                foreach (var f in families.Families) font.Items.Add(f.Name);
            matchFont = new CheckBox { Text = Ui.T("优先使用原控件字体和字形","Match the original font"), Checked = original.MatchFont, AutoSize = true };
            Row(style,Ui.T("字体匹配","Font matching"),matchFont);
            font.Text = original.Typeface; Row(style,Ui.T("默认译文字体","Caption font"),font);
            px = Number(style,Ui.T("字号（0 为跟随原文）","Size (0 = auto)"),0,96,original.FontPixels);
            color = new CheckBox { Text = Ui.T("采样原文字色","Match text color"), Checked = original.MatchColor, AutoSize = true };
            Row(style,Ui.T("文字颜色","Color"),color);
            Action layout=delegate {
                bool game=Ui.Value(placement)=="game", inline=Ui.Value(placement)=="inline";
                dx.Enabled=dy.Enabled=!inline;
                background.Enabled=!game && !inline;
                color.Enabled=matchFont.Enabled=!game;
                gameHint.Visible=game;
            };
            placement.SelectedIndexChanged+=delegate { layout(); };
            layout();
            var keys = Grid(keyPage);
            toggleKey = Field(keys,Ui.T("开始 / 暂停","Start / pause"),original.ToggleKey,false);
            panelKey = Field(keys,Ui.T("打开控制台","Open panel"),original.PanelKey,false);
            var keyHelp = Ui.Label(Ui.T("例如 Ctrl+Alt+T、Shift+F8。留空可禁用。","Try Ctrl+Alt+T or Shift+F8. Leave blank to disable."),9,Ui.Muted,false);
            keys.Controls.Add(keyHelp); keys.SetColumnSpan(keyHelp,2);
            var footer = new Panel { Dock = DockStyle.Bottom, Height = 60 };
            feedback = new Label { Location = new Point(0,8), Size = new Size(340,48), ForeColor = Color.Firebrick, Anchor = AnchorStyles.Left|AnchorStyles.Right|AnchorStyles.Bottom };
            var ok = Ui.Button(Ui.T("保存","Save"),true); var cancel = Ui.Button(Ui.T("取消","Cancel"),false); cancel.DialogResult = DialogResult.Cancel;
            footer.Resize += delegate { ok.Location = new Point(footer.Width-100,16); cancel.Location = new Point(footer.Width-206,16); feedback.Width = Math.Max(50,footer.Width-214); };
            ok.Width = cancel.Width = 98; ok.Click += delegate { Commit(); };
            footer.Controls.AddRange(new Control[]{feedback,cancel,ok});
            CancelButton = cancel; Controls.Add(tabs); Controls.Add(footer);
            foreach (var form in new[]{localForm,deepForm,chatForm,style,keys}) {
                form.RowStyles.Add(new RowStyle(SizeType.Percent,100));
                form.RowCount++;
            }
            ShowProvider();
            if (editingProfile) {
                Text=T("应用配置 · ","App profile · ")+application;
                foreach (var page in new[]{generalPage,tablePage,keyPage}) {
                    tabs.TabPages.Remove(page); page.Dispose();
                }
                tabs.SelectedTab=enginePage;
                provider.Enabled=captureSubtitles.Enabled=false;
                deepForm.Enabled=chatForm.Enabled=false;
                connectionRow.Visible=false;
                var reset=ActionButton(T("移除本应用配置，使用全局设置","Remove profile and use global settings"),delegate {
                    DialogResult=DialogResult.Retry;
                });
                reset.Dock=DockStyle.Bottom; enginePage.Controls.Add(reset);
            }
            Ui.Style(this);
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
            if (online) sources.Add("",Ui.T("自动识别","Auto"));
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
            settings.TranslationMode = Ui.Value(translationMode);
            settings.SourceLanguage = Ui.Value(source);
            settings.Target = TargetValue();
            if (settings.Target.Length == 0) throw new InvalidOperationException(Ui.T("请输入目标语言或语言代码。","Enter a target language or code."));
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
                connectionStatus.Text = Ui.T("正在测试连接…","Testing…");
                bool success = false;
                string message;
                try {
                    var draft = result.Copy();
                    ReadEngineSettings(draft);
                    Translator.Validate(draft);
                    using (var translator = new Translator(draft))
                        await translator.Translate(new[]{"Hello"},request.Token);
                    success = true;
                    message = Ui.T("连接成功，已收到测试译文。","Connected. Test translation received.");
                } catch (OperationCanceledException) {
                    message = Ui.T("连接超时，请稍后重试。","Timed out. Try again later.");
                } catch (TemporaryFailure ex) {
                    message = ex.Message + Ui.T("，请稍后重试。",". Try again later.");
                } catch (HttpRequestException) {
                    message = Ui.T("连接失败，请检查网络和接口地址。","Check the connection and endpoint.");
                } catch (InvalidOperationException ex) {
                    message = ex.Message;
                } catch (System.IO.InvalidDataException ex) {
                    message = ex.Message;
                } catch (Exception) {
                    message = Ui.T("测试失败，请检查 API 配置和服务响应格式。","Check the API settings and response format.");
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
        void ReadControls() {
            ReadEngineSettings(result);
            result.OcrLanguage = Ui.Value(ocr); result.Interval = (int)interval.Value;
            result.UseLocalOcr = Ui.Value(ocrEngine) == "local";
            result.Placement = Ui.Value(placement); result.OffsetX = (int)dx.Value; result.OffsetY = (int)dy.Value;
            result.CaptionBackground=Ui.Value(background); result.HoverOriginal=hover.Checked;
            result.FontPixels = (int)px.Value; result.MatchColor = color.Checked; result.Typeface = font.Text.Trim();
            result.MatchFont = matchFont.Checked;
            result.CaptureSubtitles = captureSubtitles.Checked;
            result.SkipTargetLanguage = skipTarget.Checked;
            if (String.IsNullOrEmpty(result.Typeface)) result.Typeface = "Microsoft YaHei UI";
            if (!editingProfile) {
                result.ToggleKey = toggleKey.Text.Trim(); result.PanelKey = panelKey.Text.Trim();
                ReadGeneral();
            }
        }
        void Commit() {
            try {
                ReadControls();
                if (result.UseLocalOcr) LocalOcr.Validate();
                Translator.Validate(result);
                string error = apply(result);
                if (error != null) throw new ArgumentException(error);
                DialogResult = DialogResult.OK;
            } catch (Exception ex) { feedback.Text = ex.Message; }
        }
    }
}
