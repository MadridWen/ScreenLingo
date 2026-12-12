using System;
using System.Drawing;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;

namespace ScreenLingo {
    internal static partial class Ui {
        public static bool English { get; private set; }
        public static bool Dark { get; private set; }
        public static string T(string zh,string en) { return English ? en : zh; }
        public static void Configure(Config c) {
            English = c.UiLanguage=="en" || (c.UiLanguage=="system" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName!="zh");
            Dark = c.Theme=="dark";
            if (c.Theme=="system") {
                try {
                    Dark = Object.Equals(Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                        "AppsUseLightTheme",1),0);
                } catch (UnauthorizedAccessException) { Dark=false; }
            }
        }
        static readonly Color Surface=Color.FromArgb(37,44,50), Canvas=Color.FromArgb(23,29,34),
            LightText=Color.FromArgb(232,239,242), Highlight=Color.FromArgb(99,220,192);
        class Colors {
            public Color Back,Fore;
            public Colors(Control c) { Back=c.BackColor; Fore=c.ForeColor; }
        }
        static readonly ConditionalWeakTable<Control,Colors> original = new ConditionalWeakTable<Control,Colors>();
        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        public static void Style(Form form) {
            // Snapshot inherited colors before changing the parent controls.
            RememberColors(form);
            PaintControls(form);
            int dark=Dark?1:0;
            DwmSetWindowAttribute(form.Handle,20,ref dark,4);
        }
        static void RememberColors(Control c) {
            original.GetValue(c,key=>new Colors(key));
            foreach (Control child in c.Controls) RememberColors(child);
        }
        static void DrawChoice(object sender,DrawItemEventArgs e) {
            var combo=(ComboBox)sender;
            if (e.Index<0 || e.Index>=combo.Items.Count) return;
            bool selected=(e.State & DrawItemState.Selected)!=0;
            using (var brush=new SolidBrush(selected?Accent:Surface)) e.Graphics.FillRectangle(brush,e.Bounds);
            TextRenderer.DrawText(e.Graphics,combo.GetItemText(combo.Items[e.Index]),e.Font,e.Bounds,LightText,
                TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        static void PaintControls(Control c) {
            var colors=original.GetValue(c,key=>new Colors(key));
            bool primary=colors.Back==Accent || colors.Back==Navy;
            if (!(c is TabControl)) {
                c.BackColor = !Dark || primary || colors.Back==Color.Transparent ? colors.Back :
                    c is Form || colors.Back==Paper ? Canvas : Surface;
                c.ForeColor = !Dark || primary ? colors.Fore :
                    colors.Fore==Accent ? Highlight : colors.Fore==Color.Firebrick ? Color.Salmon : LightText;
            }
            if (c is ComboBox) {
                var combo=(ComboBox)c;
                combo.FlatStyle=Dark ? FlatStyle.Flat : FlatStyle.Standard;
                combo.DrawItem-=DrawChoice;
                combo.DrawMode=Dark ? DrawMode.OwnerDrawFixed : DrawMode.Normal;
                if (Dark) {
                    combo.ItemHeight=combo.Font.Height+2;
                    combo.DrawItem+=DrawChoice;
                }
            }
            if (c is Button && !primary) ((Button)c).FlatAppearance.BorderColor=Dark ? Color.SlateGray : Color.FromArgb(204,214,215);
            if (c is TabControl && Dark) {
                var tabs=(TabControl)c;
                tabs.DrawMode=TabDrawMode.OwnerDrawFixed;
                tabs.DrawItem+=delegate(object sender,DrawItemEventArgs e) {
                    bool selected=tabs.SelectedIndex==e.Index;
                    using(var fill=new SolidBrush(selected?Surface:Canvas)) e.Graphics.FillRectangle(fill,e.Bounds);
                    TextRenderer.DrawText(e.Graphics,tabs.TabPages[e.Index].Text,tabs.Font,e.Bounds,selected?Highlight:LightText,
                        TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
                };
            }
            if (c is ComboBox || c is NumericUpDown || c is ListView || c is TextBox) return;
            foreach (Control child in c.Controls) PaintControls(child);
        }
    }
}
