using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo {
    // Shared only across pauses in the same window. Settings changes replace this object.
    internal sealed class TranslationCache {
        public readonly Dictionary<string,string> Entries = new Dictionary<string,string>();
        public readonly Queue<string> Order = new Queue<string>();
    }

    // UI-thread ownership of the latest OCR geometry and translation cache. A slow
    // response only fills the cache; drawing always consults the most recent frame.
    internal sealed class Session {
        readonly Config config;
        readonly Rectangle area;
        readonly Overlay overlay;
        readonly Action<string> status;
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Dictionary<string,string> cache;
        readonly Queue<string> order;
        readonly Translator translator;
        List<Line> latest = new List<Line>();
        Task translating = Task.FromResult(0);
        Task probing = Task.FromResult(0);
        readonly Dictionary<Tuple<string,Rectangle>,SourceFont> knownFonts = new Dictionary<Tuple<string,Rectangle>,SourceFont>();
        Exception translationFailure;
        bool capturing, deferredDraw, panelVisible;
        public Session(Config config, Rectangle area, Overlay overlay, Action<string> status, TranslationCache shared = null) {
            var memory = shared ?? new TranslationCache();
            cache = memory.Entries; order = memory.Order;
            this.config = config.Copy(); this.area = area; this.overlay = overlay; this.status = status;
            translator = new Translator(this.config);
        }
        public void Stop() { stop.Cancel(); overlay.Dismiss(); }
        public void SetPanelVisible(bool visible) {
            if (panelVisible == visible) return;
            panelVisible = visible;
            if (visible) overlay.Dismiss();
            else Render();
        }
        public async Task Run() {
            var token = stop.Token;
            Exception failure = null;
            var localOcr = config.UseLocalOcr ? new LocalOcr() : null;
            try {
                var engine = localOcr == null ? Recognition.Engine(config.OcrLanguage,config.SourceLanguage) : null;
                var hint = String.IsNullOrEmpty(config.SourceLanguage) && localOcr == null ? config.OcrLanguage : config.SourceLanguage;
                var target = config.SkipTargetLanguage ? new TargetLanguage(config.Target,hint) : null;
                var incremental = new IncrementalOcr();
                Func<Frame,Task<List<Line>>> recognize = frame => localOcr == null ?
                    Recognition.Read(engine,frame,config.MatchColor,target) :
                    Task.FromResult(localOcr.Read(frame,config.MatchColor,target,token));
                var clock = new System.Diagnostics.Stopwatch();
                while (!token.IsCancellationRequested) {
                    clock.Restart();
                    var mask = overlay.VisibleMask;
                    bool privateCapture = overlay.Displayed && overlay.CoversSource && config.CaptureSubtitles;
                    bool hidden = !privateCapture && overlay.Displayed && !overlay.CaptureExcluded && mask == null;
                    if (hidden) { overlay.Dismiss(); Native.DwmFlush(); }
                    if (mask != null) Native.DwmFlush();
                    capturing = true;
                    Frame current = privateCapture ? overlay.CaptureBehindCaptions(area,incremental.Spare) :
                        await Task.Run(() => Frame.Capture(area,mask,incremental.Spare),token);
                    capturing = false;
                    token.ThrowIfCancellationRequested();
                    if (hidden || deferredDraw) { deferredDraw = false; Render(); }
                    var found = await Task.Run(() => incremental.Read(current,recognize,token),token);
                    token.ThrowIfCancellationRequested();
                    if (found != null) {
                        if (config.TranslationSource()=="EN" || config.TranslationSource()=="") found = Paragraphs.Join(found);
                        if (!SameLines(found,latest)) { latest = found; Render(); }
                    }
                    if (translationFailure != null) throw translationFailure;
                    if (translating.IsCompleted) translating = FillCache(token);
                    if (config.MatchFont && probing.IsCompleted) probing = ProbeFonts(token);
                    // Measure start to start. A slow OCR pass never creates a backlog of stale frames.
                    int remaining = (int)Math.Max(0L,Math.Max(250,config.Interval)-clock.ElapsedMilliseconds);
                    if (remaining > 0) await Task.Delay(remaining,token);
                }
            } catch (Exception ex) { failure = ex; }
            finally { if (localOcr != null) localOcr.Dispose(); }
            stop.Cancel();
            try { await translating; } finally { translator.Dispose(); stop.Dispose(); }
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        static bool SameLines(IList<Line> a, IList<Line> b) {
            if (a.Count != b.Count) return false;
            for (int i=0;i<a.Count;i++)
                if (a[i].Text != b[i].Text || a[i].Bounds != b[i].Bounds || a[i].Color != b[i].Color || a[i].Paper != b[i].Paper ||
                    a[i].Paragraph != b[i].Paragraph || a[i].RowHeight != b[i].RowHeight ||
                    a[i].SkipTranslation != b[i].SkipTranslation) return false;
            return true;
        }
        async Task ProbeFonts(CancellationToken token) {
            var candidates = latest.Where(l => !l.SkipTranslation && !knownFonts.ContainsKey(Tuple.Create(l.Text,l.Bounds))).Take(12).ToArray();
            if (candidates.Length == 0) return;
            var found = await Task.Run(() => {
                var batch = new Dictionary<Tuple<string,Rectangle>,SourceFont>();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                foreach (var line in candidates) {
                    if (token.IsCancellationRequested || watch.ElapsedMilliseconds > 250) break;
                    batch[Tuple.Create(line.Text,line.Bounds)] = SourceFont.Read(line,area);
                }
                return batch;
            });
            if (token.IsCancellationRequested) return;
            if (knownFonts.Count > Math.Max(1024,latest.Count+12)) knownFonts.Clear();
            foreach (var entry in found) knownFonts[entry.Key] = entry.Value;
            if (found.Values.Any(f => f != null)) Render();
        }
        bool Eligible(string text) {
            if (config.Provider != "local" || config.TranslationSource() != "EN") return text.Any(Char.IsLetter);
            return text.Any(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'));
        }
        async Task FillCache(CancellationToken token) {
            try {
                int retries = 0;
                while (!token.IsCancellationRequested) {
                    var missing = latest.Where(l => !l.SkipTranslation).Select(l => l.Text)
                        .Where(t => Eligible(t) && !cache.ContainsKey(t)).Distinct().Take(12).ToArray();
                    if (missing.Length == 0) return;
                    status("正在翻译 · " + config.ProviderName());
                    string[] output = null;
                    TimeSpan delay = TimeSpan.Zero;
                    try {
                        output = await translator.TranslateLive(missing,token);
                        retries = 0;
                    } catch (TemporaryFailure ex) {
                        if (retries >= 3 || ex.Delay.TotalMinutes > 5)
                            throw new InvalidOperationException(ex.Message + "，请稍后重新开始。",ex);
                        delay = TimeSpan.FromSeconds(Math.Max(1 << retries++,Math.Ceiling(ex.Delay.TotalSeconds)));
                        status(ex.Message + " · " + delay.TotalSeconds + " 秒后重试");
                    }
                    if (delay > TimeSpan.Zero) {
                        await Task.Delay(delay,token);
                        continue; // Re-evaluate the newest screen instead of resending stale text.
                    }
                    token.ThrowIfCancellationRequested();
                    for (int i=0;i<missing.Length;i++) {
                        cache[missing[i]] = TextFilter.CanDisplay(missing[i],output[i]) ? output[i] : missing[i];
                        order.Enqueue(missing[i]);
                    }
                    while (order.Count > Math.Max(2048,latest.Count+12)) cache.Remove(order.Dequeue());
                    Render();
                }
            } catch (Exception ex) { if (!token.IsCancellationRequested) translationFailure = ex; }
        }
        void Render() {
            if (panelVisible) return;
            if (capturing && !overlay.CaptureExcluded) { deferredDraw = true; return; }
            if (config.MatchFont)
                foreach (var line in latest) knownFonts.TryGetValue(Tuple.Create(line.Text,line.Bounds),out line.SourceFont);
            overlay.DrawLines(area,latest,cache,config);
            int shown = latest.Count(l => !l.SkipTranslation && cache.ContainsKey(l.Text) && cache[l.Text] != l.Text);
            status(latest.Count == 0 ? "等待画面文字" : String.Format("已识别 {0} 段 · 显示 {1} 段译文",latest.Count,shown));
        }
    }
}
