using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ScreenLingo {
    // UI-thread only. Table overrides never enter the engine cache.
    internal sealed class TranslationCache {
        public readonly Dictionary<string,string> Entries = new Dictionary<string,string>();
        readonly LinkedList<string> order = new LinkedList<string>();
        readonly Dictionary<string,LinkedListNode<string>> nodes = new Dictionary<string,LinkedListNode<string>>();
        public bool Touch(string key) {
            LinkedListNode<string> node;
            if (!nodes.TryGetValue(key,out node)) return false;
            order.Remove(node); order.AddLast(node); return true;
        }
        public void Put(string key,string value,int limit) {
            Entries[key]=value;
            if (!Touch(key)) nodes[key]=order.AddLast(key);
            while (order.Count>limit) {
                string oldest=order.First.Value;
                order.RemoveFirst(); nodes.Remove(oldest); Entries.Remove(oldest);
            }
        }
        public static bool Compatible(Config a, Config b) {
            if (a.Provider!=b.Provider || a.Target!=b.Target || a.TranslationSource()!=b.TranslationSource()) return false;
            if (a.Provider=="local") return a.LocalModel==b.LocalModel && a.TranslationMode==b.TranslationMode;
            if (a.Provider=="deepl") return a.DeepLUrl==b.DeepLUrl;
            return a.ChatUrl==b.ChatUrl && a.ChatModel==b.ChatModel;
        }
    }

    // UI-thread ownership of the latest OCR geometry and translation cache. A slow
    // response only fills the cache; drawing always consults the most recent frame.
    internal sealed class Session {
        readonly Config config;
        Rectangle area;
        Frame backdrop;
        Rectangle CaptureArea { get { return CaptionLayout.CaptureArea(area,config.Placement=="game"); } }
        readonly WindowTarget window;
        public readonly SessionStats Stats = new SessionStats();
        public TranslationHistory History;
        readonly Overlay overlay;
        readonly Action<string> status;
        readonly CancellationTokenSource stop = new CancellationTokenSource();
        readonly Dictionary<string,string> cache;
        readonly TranslationCache memory;
        int cacheLimit=2048;
        Translator translator;
        List<Line> latest = new List<Line>();
        Task translating = Task.FromResult(0);
        Task probing = Task.FromResult(0);
        readonly Dictionary<Tuple<string,Rectangle>,SourceFont> knownFonts = new Dictionary<Tuple<string,Rectangle>,SourceFont>();
        Exception translationFailure;
        bool capturing, deferredDraw, panelVisible, invalidated;
        public Session(Config config, Rectangle area, Overlay overlay, Action<string> status, TranslationCache shared = null,
                Translator warm = null, WindowTarget window = null) {
            memory = shared ?? new TranslationCache();
            cache = memory.Entries; this.window=window;
            this.config = config.Copy(); this.area = area; this.overlay = overlay; this.status = status;
            translator = warm ?? new Translator(this.config);
        }
        // Only transfer ownership at a request boundary. Cancellation kills an in-flight worker.
        public Translator TakeIdle() {
            if (config.Provider!="local" || !translating.IsCompleted || translationFailure!=null) return null;
            var result=translator; translator=null; return result;
        }
        bool Current() {
            return !panelVisible && !invalidated && !stop.IsCancellationRequested &&
                (window==null || (!area.IsEmpty && area==window.Area()));
        }
        public void Stop() { stop.Cancel(); overlay.Dismiss(); }
        public void SetPanelVisible(bool visible) {
            if (panelVisible == visible) return;
            panelVisible = visible;
            if (visible) InvalidateFrame();
        }
        void InvalidateFrame() {
            invalidated=true;
            backdrop=null;
            overlay.Dismiss();
            latest=new List<Line>();
        }
        public async Task Run() {
            var token = stop.Token;
            Exception failure = null;
            var localOcr = config.UseLocalOcr ? new LocalOcr() : null;
            var guard = window==null && !config.HoverOriginal ? null : new System.Windows.Forms.Timer { Interval=100 };
            try {
                if (guard!=null) {
                    guard.Tick+=delegate {
                        if (token.IsCancellationRequested || invalidated || panelVisible || area.IsEmpty) return;
                        if (window!=null && window.Area()!=area) { InvalidateFrame(); return; }
                        if (config.HoverOriginal && !capturing && overlay.UpdateHover(System.Windows.Forms.Cursor.Position))
                            Render();
                    };
                    guard.Start();
                }
                var engine = localOcr == null ? Recognition.Engine(config) : null;
                var hint = String.IsNullOrEmpty(config.SourceLanguage) && localOcr == null ? config.OcrLanguage : config.SourceLanguage;
                var target = config.SkipTargetLanguage ? new TargetLanguage(config.Target,hint) : null;
                var incremental = new IncrementalOcr();
                Func<Frame,Task<List<Line>>> recognize = frame => localOcr == null ?
                    Recognition.Read(engine,frame,config.MatchColor,target) :
                    Task.FromResult(localOcr.Read(frame,config.MatchColor,target,token));
                var clock = new System.Diagnostics.Stopwatch();
                var idle = System.Diagnostics.Stopwatch.StartNew();
                bool suspended=false;
                while (!token.IsCancellationRequested) {
                    if (window!=null && window.Closed) break;
                    var nextArea=window==null ? area : window.Area();
                    if (suspended && (panelVisible || nextArea.IsEmpty)) {
                        await Task.Delay(150,token);
                        continue;
                    }
                    if (panelVisible || nextArea.IsEmpty || nextArea!=area || suspended || invalidated) {
                        overlay.Dismiss();
                        backdrop=null;
                        latest=new List<Line>();
                        incremental=new IncrementalOcr();
                        knownFonts.Clear();
                        area=nextArea;
                        idle.Restart();
                        if (panelVisible || area.IsEmpty) {
                            if (!suspended) status(Ui.T("等待返回翻译画面","Waiting for capture area"));
                            suspended=true;
                            await Task.Delay(150,token);
                            continue;
                        }
                        suspended=false;
                        invalidated=false;
                        status(Ui.T("等待画面文字","Waiting for text"));
                    }
                    clock.Restart();
                    var mask = overlay.VisibleMask;
                    bool privateCapture = overlay.Displayed && overlay.CoversSource && config.CaptureSubtitles;
                    bool hidden = !privateCapture && overlay.Displayed && !overlay.CaptureExcluded && mask == null;
                    if (hidden) { overlay.Dismiss(); Native.DwmFlush(); }
                    if (mask != null) Native.DwmFlush();
                    capturing = true;
                    var captureArea=CaptureArea;
                    Frame current = privateCapture ? overlay.CaptureBehindCaptions(captureArea,incremental.Spare) :
                        await Task.Run(() => Frame.Capture(captureArea,mask,incremental.Spare),token);
                    capturing = false;
                    token.ThrowIfCancellationRequested();
                    Stats.CaptureMs=clock.ElapsedMilliseconds; Stats.Frames++;
                    if (!Current()) { InvalidateFrame(); continue; }
                    if (hidden || deferredDraw) { deferredDraw = false; Render(); }
                    var ocrClock=System.Diagnostics.Stopwatch.StartNew();
                    var found = await Task.Run(() => incremental.Read(current,recognize,token),token);
                    token.ThrowIfCancellationRequested();
                    if (!Current()) { InvalidateFrame(); continue; }
                    if (found != null) {
                        // IncrementalOcr keeps this comparison buffer until the next changed frame.
                        backdrop=current;
                        Stats.RecordOcr(incremental,current,ocrClock.ElapsedMilliseconds);
                        idle.Restart();
                        found = PrepareLines(found,config);
                        if (config.Placement=="game") found=CaptionLayout.Dialogue(found,captureArea.Width);
                        if (!SameLines(found,latest)) {
                            latest = found;
                            var sources=latest.SelectMany(l=>l.Sources()).Where(t=>Eligible(t,config)).ToArray();
                            cacheLimit=Math.Max(2048,sources.Length+12);
                            foreach (var source in sources) {
                                if (memory.Touch(source)) Stats.Hits++; else Stats.Misses++;
                            }
                            Render();
                        } else if (overlay.BackgroundChanged(current,captureArea)) Render();
                    }
                    if (translationFailure != null) throw translationFailure;
                    if (translating.IsCompleted) translating = FillCache(token);
                    if (config.Placement!="game" && config.MatchFont && probing.IsCompleted) probing = ProbeFonts(token);
                    // Measure start to start. A slow OCR pass never creates a backlog of stale frames.
                    bool onBattery = config.BatterySaver && System.Windows.Forms.SystemInformation.PowerStatus.PowerLineStatus ==
                        System.Windows.Forms.PowerLineStatus.Offline;
                    Stats.Interval=config.SampleInterval(onBattery,idle.ElapsedMilliseconds);
                    while (Current()) {
                        int remaining=Stats.Interval-(int)clock.ElapsedMilliseconds;
                        if (remaining<=0) break;
                        await Task.Delay(Math.Min(window==null ? 300 : 120,remaining),token);
                    }
                }
            } catch (Exception ex) { failure = ex; }
            finally {
                if (guard!=null) guard.Dispose();
                if (localOcr != null) localOcr.Dispose();
            }
            stop.Cancel();
            try { await translating; } finally { if (translator!=null) translator.Dispose(); stop.Dispose(); }
            if (failure != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
        internal static List<Line> PrepareLines(List<Line> rows, Config config) {
            // Keep matching rows independent, then also try complete wrapped paragraphs.
            var table = config.UseTranslationTable ? config.Table : null;
            foreach (var row in rows)
                row.TableTranslation = table == null || row.SkipTranslation ? null : table.Lookup(row.Text);
            if (config.TranslationSource()=="EN" || config.TranslationSource()=="") {
                rows = Paragraphs.Join(rows);
                if (table != null)
                    foreach (var block in rows.Where(r=>r.Paragraph)) block.TableTranslation = table.Lookup(block.Text);
            }
            foreach (var line in rows)
                line.Parts=table!=null && config.MatchPhrases && !line.SkipTranslation && line.TableTranslation==null
                    ? table.Split(line.Text,t=>Eligible(t,config)) : null;
            return rows;
        }
        internal static bool SameLines(IList<Line> a, IList<Line> b) {
            if (a.Count != b.Count) return false;
            for (int i=0;i<a.Count;i++)
                if (a[i].Text != b[i].Text || !Near(a[i].Bounds,b[i].Bounds) || a[i].Color != b[i].Color || a[i].Paper != b[i].Paper ||
                    a[i].Paragraph != b[i].Paragraph || Math.Abs(a[i].RowHeight-b[i].RowHeight)>2 ||
                    a[i].SkipTranslation != b[i].SkipTranslation) return false;
            return true;
        }
        static bool Near(Rectangle a,Rectangle b) {
            return Math.Abs(a.Left-b.Left)<=2 && Math.Abs(a.Top-b.Top)<=2 &&
                Math.Abs(a.Right-b.Right)<=2 && Math.Abs(a.Bottom-b.Bottom)<=2;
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
        static bool Eligible(string text, Config config) {
            if (config.Provider != "local" || config.TranslationSource() != "EN") return text.Any(Char.IsLetter);
            return text.Any(c => (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'));
        }
        internal static string[] Missing(IEnumerable<Line> lines, Config config, Dictionary<string,string> cache) {
            return lines.SelectMany(l=>l.Sources())
                .Where(t => Eligible(t,config) && !cache.ContainsKey(t)).Distinct().Take(12).ToArray();
        }
        async Task FillCache(CancellationToken token) {
            try {
                int retries = 0;
                while (Current()) {
                    var missing = Missing(latest,config,cache);
                    if (missing.Length == 0) return;
                    status(Ui.T("正在翻译 · ","Translating · ") + config.ProviderName());
                    string[] output = null;
                    TimeSpan delay = TimeSpan.Zero;
                    try {
                        var timer=System.Diagnostics.Stopwatch.StartNew();
                        output = await translator.TranslateLive(missing,token);
                        Stats.TranslationMs=timer.ElapsedMilliseconds;
                        retries = 0;
                    } catch (TemporaryFailure ex) {
                        if (retries >= 3 || ex.Delay.TotalMinutes > 5)
                            throw new InvalidOperationException(ex.Message + Ui.T("，请稍后重新开始。",". Try again later."),ex);
                        delay = TimeSpan.FromSeconds(Math.Max(1 << retries++,Math.Ceiling(ex.Delay.TotalSeconds)));
                        status(ex.Message + " · " + delay.TotalSeconds + Ui.T(" 秒后重试"," s until retry"));
                    }
                    if (delay > TimeSpan.Zero) {
                        await Task.Delay(delay,token);
                        continue; // Re-evaluate the newest screen instead of resending stale text.
                    }
                    token.ThrowIfCancellationRequested();
                    for (int i=0;i<missing.Length;i++) {
                        memory.Put(missing[i],TextFilter.CanDisplay(missing[i],output[i]) ? output[i] : missing[i],
                            cacheLimit);
                    }
                    Render();
                }
            } catch (Exception ex) { if (!token.IsCancellationRequested) translationFailure = ex; }
        }
        void Render() {
            if (!Current()) return;
            if (capturing && !overlay.CaptureExcluded) { deferredDraw = true; return; }
            if (config.MatchFont)
                foreach (var line in latest) knownFonts.TryGetValue(Tuple.Create(line.Text,line.Bounds),out line.SourceFont);
            var timer=System.Diagnostics.Stopwatch.StartNew();
            overlay.DrawLines(CaptureArea,latest,cache,config,backdrop);
            Stats.DrawMs=timer.ElapsedMilliseconds;
            if (History!=null) History.Record(latest,cache);
            int shown = latest.Count(l => l.Caption(cache) != null);
            status(latest.Count == 0 ? Ui.T("等待画面文字","Waiting for text") : String.Format(Ui.T("已识别 {0} 段 · 显示 {1} 段译文","{0} detected · {1} shown"),latest.Count,shown));
        }
    }
}
