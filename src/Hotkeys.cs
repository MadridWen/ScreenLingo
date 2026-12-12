using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace ScreenLingo {
    internal sealed class Hotkeys {
        readonly IntPtr window;
        public Hotkeys(IntPtr window) { this.window = window; }
        static void Parse(string binding,out uint mods,out uint vk) {
            mods = 0; vk = 0;
            foreach (var part in binding.Split('+')) {
                string key = part.Trim().ToUpperInvariant();
                switch (key) {
                    case "CTRL": case "CONTROL": mods |= 2; break;
                    case "ALT": mods |= 1; break;
                    case "SHIFT": mods |= 4; break;
                    case "WIN": mods |= 8; break;
                    default:
                        Keys value;
                        if (vk != 0 || !Enum.TryParse<Keys>(key.Length == 1 && Char.IsDigit(key[0]) ? "D"+key : key,true,out value) ||
                            !Enum.IsDefined(typeof(Keys),value) || (int)value <= 0 || (int)value > 254)
                            throw new ArgumentException(Ui.T("无法识别快捷键 ","Invalid shortcut ") + binding);
                        vk = (uint)value; break;
                }
            }
            if (vk == 0 || (mods == 0 && (vk < (uint)Keys.F1 || vk > (uint)Keys.F24)))
                throw new ArgumentException(Ui.T("请使用组合键，或单独使用 F1 至 F24。","Use a key combination or F1 through F24."));
        }
        public void Clear() { Native.UnregisterHotKey(window,1); Native.UnregisterHotKey(window,2); }
        public void Bind(Config config) {
            Clear();
            try { Register(1,config.ToggleKey); Register(2,config.PanelKey); }
            catch { Clear(); throw; }
        }
        void Register(int id,string key) {
            if (String.IsNullOrWhiteSpace(key)) return;
            uint mods,vk; Parse(key,out mods,out vk);
            if (!Native.RegisterHotKey(window,id,mods|0x4000,vk))
                throw new ArgumentException(Ui.T("快捷键 ","Shortcut ") + key + Ui.T(" 已被占用，请更换。"," is already in use."));
        }
    }
}
