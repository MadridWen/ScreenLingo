using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace ScreenLingo {
    // Owned by the control panel. Never serialize screen text.
    internal sealed class TranslationHistory {
        internal readonly List<Tuple<string,string>> Items=new List<Tuple<string,string>>();
        HashSet<Tuple<string,string>> visible=new HashSet<Tuple<string,string>>();
        internal void Record(IEnumerable<Line> lines,IDictionary<string,string> cache) {
            var next=new HashSet<Tuple<string,string>>();
            foreach (var line in lines) {
                string caption=line.Caption(cache);
                if (String.IsNullOrWhiteSpace(caption)) continue;
                var pair=Tuple.Create(line.Text,caption);
                if (!next.Add(pair) || visible.Contains(pair)) continue;
                Items.Remove(pair); Items.Insert(0,pair);
                if (Items.Count>200) Items.RemoveAt(200);
            }
            visible=next;
        }
        internal void Clear() { Items.Clear(); visible.Clear(); }
    }

    internal sealed class HistoryDialog : Form {
        readonly ListView list=new ListView { Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,
            MultiSelect=false,HideSelection=false,HeaderStyle=ColumnHeaderStyle.Nonclickable };
        static string T(string zh,string en) { return Ui.T(zh,en); }
        public HistoryDialog(TranslationHistory history) {
            Text=T("翻译历史 · 仅本次运行，最多 200 条","History · up to 200 entries this run");
            Font=new Font("Microsoft YaHei UI",10); StartPosition=FormStartPosition.CenterParent;
            AutoScaleMode=AutoScaleMode.Dpi; AutoScaleDimensions=new SizeF(96,96);
            ClientSize=new Size(760,450); MinimumSize=new Size(550,300); Padding=new Padding(14);
            list.Columns.Add(T("原文","Source")); list.Columns.Add(T("译文","Translation"));
            list.Resize+=delegate { list.Columns[0].Width=list.Columns[1].Width=Math.Max(100,(list.ClientSize.Width-24)/2); };
            foreach (var pair in history.Items) list.Items.Add(new ListViewItem(new[]{pair.Item1,pair.Item2}));
            var actions=new FlowLayoutPanel { Dock=DockStyle.Bottom,Height=54,Padding=new Padding(0,8,0,0) };
            var copy=Ui.Button(T("复制译文","Copy translation"),true);
            var source=Ui.Button(T("复制原文","Copy source"),false);
            var clear=Ui.Button(T("清空历史","Clear history"),false);
            foreach (var button in new[]{copy,source,clear}) { button.Size=new Size(158,36); actions.Controls.Add(button); }
            copy.Click+=delegate { Copy(1); }; source.Click+=delegate { Copy(0); };
            list.DoubleClick+=delegate { Copy(1); };
            list.KeyDown+=delegate(object sender,KeyEventArgs e) {
                if (e.Control && e.KeyCode==Keys.C) { Copy(1); e.SuppressKeyPress=true; }
            };
            clear.Click+=delegate { history.Clear(); list.Items.Clear(); clear.Enabled=false; };
            list.SelectedIndexChanged+=delegate { source.Enabled=copy.Enabled=list.SelectedItems.Count>0; };
            clear.Enabled=list.Items.Count>0; source.Enabled=copy.Enabled=false;
            Controls.Add(list); Controls.Add(actions); Ui.Style(this);
            if (list.Items.Count>0) list.Items[0].Selected=true;
        }
        void Copy(int column) {
            if (list.SelectedItems.Count==0) return;
            try { Clipboard.SetText(list.SelectedItems[0].SubItems[column].Text); }
            catch (System.Runtime.InteropServices.ExternalException ex) { MessageBox.Show(this,ex.Message,Text); }
        }
    }
}
