using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace ScreenLingo {
    internal sealed class TranslationTablePanel : TableLayoutPanel {
        readonly Config draft;
        readonly CheckBox use = new CheckBox { Text=Ui.T("启用翻译对照表","Use translation table"), AutoSize=true, ForeColor=Ui.Ink };
        readonly Button remove = Ui.Button(Ui.T("移除","Remove"),false);
        readonly Label summary = new Label { Dock=DockStyle.Fill, AutoEllipsis=true, UseMnemonic=false,
            TextAlign=ContentAlignment.MiddleLeft, ForeColor=Ui.Accent };
        readonly ListView preview = new ListView { Dock=DockStyle.Fill, View=View.Details, FullRowSelect=true,
            HeaderStyle=ColumnHeaderStyle.Nonclickable, BorderStyle=BorderStyle.FixedSingle, ForeColor=Ui.Ink };

        public TranslationTablePanel(Config draft) {
            this.draft = draft;
            Dock=DockStyle.Fill; ColumnCount=1; RowCount=5;
            ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            RowStyles.Add(new RowStyle(SizeType.AutoSize));
            RowStyles.Add(new RowStyle(SizeType.Absolute,32));
            RowStyles.Add(new RowStyle(SizeType.Percent,100));
            use.CheckedChanged += delegate { draft.UseTranslationTable = use.Checked; };
            var options=new FlowLayoutPanel { Dock=DockStyle.Fill, AutoSize=true };
            var phrases=new CheckBox { Text=Ui.T("同时匹配句内词组（拆分送译）","Match phrases (splits sentences)"),
                AutoSize=true,ForeColor=Ui.Ink,Checked=draft.MatchPhrases,Enabled=draft.UseTranslationTable };
            phrases.CheckedChanged+=delegate { draft.MatchPhrases=phrases.Checked; };
            use.CheckedChanged+=delegate { phrases.Enabled=use.Checked; };
            options.Controls.AddRange(new Control[]{use,phrases});
            Controls.Add(options,0,0);
            var hint = Ui.Label(Ui.T("整段匹配，忽略大小写和多余空格。未命中时自动翻译。\r\n请用 UTF-8 保存。CSV、TSV 分两列，TXT 用原文=译文。","Match entire segments, ignoring case and extra spaces.\r\nUse UTF-8 CSV, TSV or TXT (source=translation)."),9,Ui.Muted,false);
            hint.Dock=DockStyle.Fill; hint.Margin=new Padding(3,4,3,9);
            Controls.Add(hint,0,1);
            var actions = new FlowLayoutPanel { AutoSize=true, Dock=DockStyle.Fill, Margin=Padding.Empty };
            var import = Ui.Button(Ui.T("导入文件…","Import…"),true);
            var template = Ui.Button(Ui.T("保存模板…","Template…"),false);
            import.AutoSize = template.AutoSize = remove.AutoSize = true;
            remove.Width=78;
            import.Click += delegate {
                using (var dialog = new OpenFileDialog { Title=Ui.T("导入翻译对照表","Import translation table"),
                    Filter=Ui.T("翻译对照表 (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt","Table (*.csv;*.tsv;*.txt)|*.csv;*.tsv;*.txt"), RestoreDirectory=true }) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    try { SetTable(TranslationTable.Import(dialog.FileName)); }
                    catch (Exception ex) { MessageBox.Show(this,ex.Message,Ui.T("导入失败","Import failed"),MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                }
            };
            template.Click += delegate {
                using (var dialog = new SaveFileDialog { Title=Ui.T("保存翻译对照表模板","Save template"), FileName=Ui.T("翻译对照表.csv","Table.csv"),
                    Filter=Ui.T("CSV 文件 (*.csv)|*.csv","CSV (*.csv)|*.csv"), RestoreDirectory=true }) {
                    if (dialog.ShowDialog(this) != DialogResult.OK) return;
                    try { File.WriteAllText(dialog.FileName,TranslationTable.Template,new UTF8Encoding(true)); }
                    catch (Exception ex) { MessageBox.Show(this,ex.Message,Ui.T("保存模板失败","Save failed"),MessageBoxButtons.OK,MessageBoxIcon.Warning); }
                }
            };
            remove.Click += delegate { SetTable(null); };
            actions.Controls.AddRange(new Control[]{import,template,remove});
            Controls.Add(actions,0,2);
            Controls.Add(summary,0,3);
            preview.Columns.Add(Ui.T("原文","Source")); preview.Columns.Add(Ui.T("译文","Translation"));
            preview.Resize += delegate {
                int width = Math.Max(40,(preview.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-2)/2);
                preview.Columns[0].Width = preview.Columns[1].Width = width;
            };
            Controls.Add(preview,0,4);
            RefreshPreview();
        }
        internal void SetTable(TranslationTable value) {
            draft.Table = value;
            draft.UseTranslationTable = value != null;
            RefreshPreview();
        }
        void RefreshPreview() {
            var table = draft.Table;
            use.Enabled = remove.Enabled = table != null;
            use.Checked = table != null && draft.UseTranslationTable;
            preview.Items.Clear();
            if (table == null) {
                summary.Text = Ui.T("尚未导入 · 下方为模板示例","No file imported · Sample rows below");
                table = TranslationTable.Parse("example.csv",TranslationTable.Template);
            } else {
                summary.Text = table.Rows.Length + Ui.T(" 条"," entries") + (table.Rows.Length > 50 ? Ui.T("（预览前 50 条）"," (first 50)") : "") + "  ·  " + table.Name;
            }
            for (int i=0; i<Math.Min(50,table.Rows.Length); i++)
                preview.Items.Add(new ListViewItem(table.Rows[i]));
        }
    }
}
