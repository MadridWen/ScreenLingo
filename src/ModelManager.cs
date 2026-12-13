using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenLingo {
    internal sealed class ModelManager : Form {
        readonly string[] ids={"opus","m2m100","ocr"};
        readonly ComboBox models=new ComboBox { DropDownStyle=ComboBoxStyle.DropDownList };
        readonly Label status=new Label { AutoEllipsis=true, UseMnemonic=false };
        readonly TextBox log=new TextBox { Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Both,WordWrap=false };
        readonly Button install=Ui.Button(Ui.T("安装或修复","Install / repair"),true);
        readonly Button verify=Ui.Button(Ui.T("仅校验","Verify only"),false);
        bool running;
        readonly Action beforeInstall;
        static string T(string zh,string en) { return Ui.T(zh,en); }
        public ModelManager(string id="opus",Action beforeInstall=null) {
            this.beforeInstall=beforeInstall;
            Text=T("模型管理","Manage models"); StartPosition=FormStartPosition.CenterParent;
            AutoScaleMode=AutoScaleMode.Dpi; AutoScaleDimensions=new SizeF(96,96);
            Font=new Font("Microsoft YaHei UI",10); ClientSize=new Size(600,410);
            FormBorderStyle=FormBorderStyle.FixedDialog; MaximizeBox=MinimizeBox=false;
            models.Bounds=new Rectangle(20,18,560,32);
            models.Items.AddRange(new object[]{"OPUS-MT  ·  EN → ZH  ·  80 MiB","M2M100  ·  473 MiB","PP-OCRv5 mobile  ·  OCR  ·  20 MiB"});
            var hint=new Label { Bounds=new Rectangle(20,60,560,55),Text=T(
                "安装需 Python 3.12 和联网，会立即写入程序目录。仅校验在本地核对 SHA-256，不下载或修改模型。",
                "Installation needs Python 3.12 and internet access. It changes files immediately. Verification checks SHA-256 offline.") };
            status.Bounds=new Rectangle(20,118,560,30);
            log.Bounds=new Rectangle(20,151,560,185);
            install.Bounds=new Rectangle(415,351,165,40); verify.Bounds=new Rectangle(245,351,155,40);
            Controls.AddRange(new Control[]{models,hint,status,log,install,verify});
            models.SelectedIndexChanged+=delegate {
                log.Clear();
                string[] files={ Config.Opus+"/model.bin",Config.M2M+"/model.bin","pp-ocrv5-mobile/ch_PP-OCRv5_rec_mobile.onnx" };
                status.Text=File.Exists(Path.Combine(Config.Root,"models",files[models.SelectedIndex])) ?
                    T("发现模型文件，尚未校验","Model found, not verified") : T("未找到模型文件","Model not found");
            };
            models.SelectedIndex=Array.IndexOf(ids,id);
            install.Click+=delegate { Run(false); }; verify.Click+=delegate { Run(true); };
            FormClosing+=delegate(object sender,FormClosingEventArgs e) {
                if (running && e.CloseReason==CloseReason.UserClosing) {
                    e.Cancel=true; status.Text=T("正在处理，请等待完成后关闭。","Wait for the operation to finish before closing.");
                }
            };
            Ui.Style(this);
        }
        internal static ProcessStartInfo Command(string id,bool check) {
            if (id!="opus" && id!="m2m100" && id!="ocr") throw new ArgumentException("Unknown model");
            var python=Path.Combine(Config.Root,".venv","Scripts","python.exe");
            var ps=Path.Combine(Environment.SystemDirectory,@"WindowsPowerShell\v1.0\powershell.exe");
            var command=check ? new ProcessStartInfo(python,"-B "+(id=="ocr" ? "local/install_ocr.py" : "local/install_model.py --model "+id)+" --verify-only")
                : new ProcessStartInfo(ps,"-NoProfile -NonInteractive -ExecutionPolicy Bypass -File .\\setup-local.ps1 -Model "+id);
            command.WorkingDirectory=Config.Root; command.UseShellExecute=false; command.CreateNoWindow=true;
            command.RedirectStandardOutput=command.RedirectStandardError=true;
            command.EnvironmentVariables["PIP_NO_INPUT"]="1";
            if (check) {
                command.EnvironmentVariables["PYTHONIOENCODING"]="utf-8";
                command.StandardOutputEncoding=command.StandardErrorEncoding=Encoding.UTF8;
            }
            return command;
        }
        async void Run(bool check) {
            if (running) return;
            var command=Command(ids[models.SelectedIndex],check);
            if (!check && beforeInstall!=null) beforeInstall();
            if (check && !File.Exists(command.FileName)) {
                status.Text=T("缺少本地 Python 环境，请先安装模型。","Install a model first to create the Python environment.");
                return;
            }
            running=true; models.Enabled=verify.Enabled=install.Enabled=false; log.Clear();
            status.Text=check ? T("正在校验…","Verifying…") : T("正在安装并校验…","Installing and verifying…");
            IProgress<string> lines=new Progress<string>(line=>{
                if (IsDisposed || line==null) return;
                if (log.TextLength>64000) log.Clear();
                log.AppendText(line+Environment.NewLine);
            });
            try {
                int code=await Task.Run(()=>{
                    using (var p=new Process { StartInfo=command }) {
                        p.OutputDataReceived+=delegate(object s,DataReceivedEventArgs e){ lines.Report(e.Data); };
                        p.ErrorDataReceived+=delegate(object s,DataReceivedEventArgs e){ lines.Report(e.Data); };
                        p.Start(); p.BeginOutputReadLine(); p.BeginErrorReadLine(); p.WaitForExit();
                        return p.ExitCode;
                    }
                });
                if (!IsDisposed) status.Text=code==0 ? T("校验通过","Verification passed") :
                    T("未通过，请查看下方信息后重试。","Failed. Check the log below and retry.");
            } catch(Exception ex) { if (!IsDisposed) status.Text=ex.Message; }
            finally { running=false; if (!IsDisposed) models.Enabled=verify.Enabled=install.Enabled=true; }
        }
    }
}
