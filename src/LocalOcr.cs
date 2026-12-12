using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace ScreenLingo {
    internal sealed class LocalOcr : IDisposable {
        static readonly string Python = Path.Combine(Config.Root,".venv","Scripts","python.exe");
        readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 16*1024*1024 };
        Process worker;

        public static void Validate() {
            var model = Path.Combine(Config.Root,"models","pp-ocrv5-mobile");
            if (!File.Exists(Python) || !File.Exists(Path.Combine(Config.Root,"local","ocr.py")) ||
                !File.Exists(Path.Combine(model,"ch_PP-OCRv5_det_mobile.onnx")) ||
                !File.Exists(Path.Combine(model,"ch_PP-OCRv5_rec_mobile.onnx")))
                throw new InvalidOperationException(Ui.T("请在屏译目录运行 .\\setup-local.ps1 -Model ocr 安装本地 OCR。","Run setup-local.ps1 -Model ocr to install local OCR."));
        }
        public List<Line> Read(Frame frame, bool color, TargetLanguage target, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if (worker == null) {
                var start = new ProcessStartInfo(Python,"-u local/ocr.py --worker") {
                    WorkingDirectory = Config.Root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                worker = Process.Start(start);
                worker.BeginErrorReadLine();
            }
            string line;
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(90));
                using (timeout.Token.Register(StopWorker)) {
                    try {
                        var pipe = worker.StandardInput.BaseStream;
                        pipe.Write(BitConverter.GetBytes(frame.Width),0,4);
                        pipe.Write(BitConverter.GetBytes(frame.Height),0,4);
                        pipe.Write(frame.Pixels,0,frame.Pixels.Length);
                        pipe.Flush();
                        line = worker.StandardOutput.ReadLine();
                    } finally {
                        token.ThrowIfCancellationRequested();
                        if (timeout.IsCancellationRequested) throw new TimeoutException(Ui.T("本地 OCR 识别超时。","Local OCR timed out."));
                    }
                }
            }
            if (line == null) throw new IOException(Ui.T("本地 OCR 进程已退出，请检查推理环境。","Local OCR exited. Check the runtime."));
            var reply = json.Deserialize<Reply>(line);
            if (reply != null && !String.IsNullOrEmpty(reply.error))
                throw new InvalidOperationException(Ui.T("本地 OCR：","Local OCR: ") + reply.error);
            if (reply == null || reply.lines == null) throw new InvalidDataException(Ui.T("本地 OCR 返回格式无效。","Invalid response from local OCR."));
            var lines = new List<Line>();
            foreach (var region in reply.lines) Recognition.AddLocalLine(lines,region,frame,color,target);
            return lines;
        }
        void StopWorker() {
            try { if (worker != null && !worker.HasExited) worker.Kill(); }
            catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
        }
        public void Dispose() {
            StopWorker();
            if (worker != null) worker.Dispose();
        }
        internal class Box {
            public string text {get;set;}
            public int[] bounds {get;set;}
            public System.Drawing.Rectangle Rectangle() {
                return System.Drawing.Rectangle.FromLTRB(bounds[0],bounds[1],bounds[2],bounds[3]);
            }
        }
        internal class Region : Box { public Box[] parts {get;set;} }
        class Reply { public string error {get;set;} public Region[] lines {get;set;} }
    }
}
