using System;
using System.Net;
using System.Threading;
using System.Windows.Forms;

namespace ScreenLingo {
    internal static class Program {
        [STAThread]
        static void Main() {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            bool first;
            using (var single = new Mutex(true,@"Local\ScreenLingo.Desktop",out first)) {
                if (!first) {
                    var panel = Native.FindWindow(null,MainWindow.PanelTitle);
                    if (panel == IntPtr.Zero) panel=Native.FindWindow(null,MainWindow.EnglishTitle);
                    if (panel != IntPtr.Zero && MainWindow.OpenPanelMessage != 0) {
                        uint processId;
                        Native.GetWindowThreadProcessId(panel,out processId);
                        Native.AllowSetForegroundWindow(processId);
                        if (Native.PostMessage(panel,MainWindow.OpenPanelMessage,IntPtr.Zero,IntPtr.Zero)) return;
                    }
                    MessageBox.Show("屏译已在运行，可以从任务栏或通知区域打开。","屏译");
                    return;
                }
                try {
                    var config = Config.Load();
                    Ui.Configure(config);
                    config.StartAtLogin = Preferences.StartsAtLogin();
                    Application.Run(new MainWindow(config,true));
                }
                catch (Exception ex) { MessageBox.Show(ex.Message,"屏译 · 启动失败",MessageBoxButtons.OK,MessageBoxIcon.Error); }
            }
        }
    }
}
