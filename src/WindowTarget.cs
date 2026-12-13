using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace ScreenLingo {
    // A session-only reference. Never persist HWNDs or window titles in settings.
    internal sealed class WindowTarget {
        delegate bool Visit(IntPtr handle, IntPtr data);
        [DllImport("user32.dll")] static extern bool EnumWindows(Visit visit, IntPtr data);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr h,StringBuilder title,int count);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h,out Native.Edges rect);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h,ref Point point);
        readonly IntPtr handle;
        readonly uint pid;
        readonly string title;
        internal WindowTarget(IntPtr handle,string title) {
            this.handle=handle; this.title=title;
            Native.GetWindowThreadProcessId(handle,out pid);
        }
        public override string ToString() { return title; }
        public string ApplicationPath() {
            if (Closed) return null;
            try {
                using (var p=System.Diagnostics.Process.GetProcessById((int)pid)) return p.MainModule.FileName;
            } catch (System.ComponentModel.Win32Exception) { return null; }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
        }
        public bool Same(WindowTarget other) { return other!=null && handle==other.handle && pid==other.pid; }
        public static List<WindowTarget> List() {
            var results=new List<WindowTarget>();
            int self;
            using (var process=System.Diagnostics.Process.GetCurrentProcess()) self=process.Id;
            EnumWindows(delegate(IntPtr h, IntPtr data) {
                if (!Native.IsWindowVisible(h)) return true;
                var text=new StringBuilder(512);
                if (GetWindowText(h,text,text.Capacity)>0) {
                    var target=new WindowTarget(h,text.ToString());
                    if (target.pid!=0 && target.pid!=self) results.Add(target);
                }
                return true;
            },IntPtr.Zero);
            return results;
        }
        public bool Closed {
            get {
                uint current;
                return Native.GetWindowThreadProcessId(handle,out current)==0 || current!=pid;
            }
        }
        public Rectangle Area() {
            Native.Edges r;
            var origin=Point.Empty;
            if (Closed || GetForegroundWindow()!=handle || !Native.IsWindowVisible(handle) ||
                IsIconic(handle) || !GetClientRect(handle,out r) || !ClientToScreen(handle,ref origin))
                return Rectangle.Empty;
            var rect=Rectangle.Intersect(SystemInformation.VirtualScreen,new Rectangle(origin.X,origin.Y,r.Right,r.Bottom));
            return rect.Width<12 || rect.Height<12 ? Rectangle.Empty : rect;
        }
    }
}
