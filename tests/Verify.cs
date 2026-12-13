using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ScreenLingo {
    internal static class Verify {
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        static void Check(bool ok, string what) { if (!ok) throw new Exception(what); Console.WriteLine("PASS " + what); }
        [STAThread]
        static int Main(string[] args) {
            Console.OutputEncoding = new UTF8Encoding(false);
            try {
                if (args.Contains("--offline")) Offline().GetAwaiter().GetResult();
                else if (args.Contains("--settings")) SettingsChecks();
                else if (args.Contains("--local-ocr")) LocalOcrChecks();
                else if (args.Contains("--desktop")) Desktop();
                else Core().GetAwaiter().GetResult();
                return 0;
            } catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }
        static Frame Sample(int change) {
            var frame = new Frame { Width = 240, Height = 480, ScaleX = 1, ScaleY = 1, Pixels = new byte[240*480*4] };
            frame.Pixels[240*4*210] = (byte)change;
            return frame;
        }
        static async Task Offline() {
            LiveChecks();
            CaptionChecks();
            WorkflowChecks();
            await RegionChecks();
            GeneralChecks();
            ParagraphChecks();
            TableChecks();
            var reader = new IncrementalOcr();
            int calls = 0;
            Func<Frame,Task<List<Line>>> read = frame => {
                calls++;
                var lines = new List<Line>();
                if (frame.Height == 480) lines.Add(WebRow("unchanged",10,30,100));
                int pixel = Array.FindIndex(frame.Pixels,b => b != 0);
                if (pixel >= 0) lines.Add(WebRow("value " + frame.Pixels[pixel],10,pixel/(frame.Width*4),120));
                return Task.FromResult(lines);
            };
            var token = CancellationToken.None;
            var first = Sample(1);
            var initial = await reader.Read(first,read,token);
            Check(initial.Count == 2 && calls == 1,"first frame uses full OCR");
            var duplicate = Sample(1);
            var same = await reader.Read(duplicate,read,token);
            Check(same == null && calls == 1,"identical pixels avoid OCR");
            Check(reader.Spare == duplicate.Pixels,"recycle the duplicate without overwriting the comparison frame");
            duplicate.Pixels[240*4*210] = 2;
            var moved = await reader.Read(duplicate,read,token);
            Check(reader.Spare == first.Pixels,"rotate buffers after a changed frame");
            Check(calls == 2 && moved.Count == 2 && moved[0] == initial[0] &&
                moved[1].Bounds.Top == 210 && moved[1].Text == "value 2","partial OCR keeps unaffected rows and offsets changed rows");
            var cleared = await reader.Read(Sample(0),read,token);
            Check(cleared.Count == 1 && cleared[0] == initial[0],"deleted text is removed from a changed strip");
            for (int i=0;i<10;i++) await reader.Read(Sample(0),read,token);
            Check(calls == 4,"partial update converges to full verification on a static screen");
            var edge = await reader.Read(Sample(3),frame => frame.Height == 480 ? read(frame) :
                Task.FromResult(new List<Line>{WebRow("cut off",0,1,90)}),token);
            Check(edge.Count == 2 && edge[1].Text == "value 3","crop edge triggers full OCR");
            var scaled = Sample(4);
            scaled.ScaleY = 2;
            var full = await reader.Read(scaled,read,token);
            Check(full.Count == 2 && full[0] != edge[0],"scaled input always uses whole-frame coordinates");
            using (var reply = new System.Net.Http.HttpResponseMessage((HttpStatusCode)429)) {
                reply.Headers.RetryAfter = new System.Net.Http.Headers.RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
                Check(Translator.RetryDelay(reply).TotalSeconds == 7,"respect server retry delay");
            }
            await MockService(true);
            await MockService(false);
        }
        static Frame Markers(params Point[] marks) {
            var f=new Frame { Width=1024,Height=640,ScaleX=1,ScaleY=1,Pixels=new byte[1024*640*4] };
            foreach (var p in marks) f.Pixels[4*(p.Y*f.Width+p.X)]=1;
            return f;
        }
        static async Task RegionChecks() {
            var token=CancellationToken.None;
            var reader=new IncrementalOcr();
            var first=new Point(180,87); var last=new Point(900,530); var middle=new Point(490,260);
            Func<Frame,Task<List<Line>>> read=f=>{
                var found=new List<Line>();
                for (int i=0;i<f.Pixels.Length;i+=4)
                    if (f.Pixels[i]!=0) found.Add(WebRow("marker",i/4%f.Width,i/4/f.Width,25));
                return Task.FromResult(found);
            };
            var original=await reader.Read(Markers(middle),read,token);
            var updated=await reader.Read(Markers(first,middle,last),read,token);
            Check(reader.PartialRegions==2 && updated.Count==3 && updated[0].Bounds.Location==first &&
                updated[1]==original[0] && updated[2].Bounds.Location==last,"two distant crops restore both axes and keep unchanged text");
            Check(reader.ProcessedPixels<1024*640/10,"sparse changes process under 10 percent of this frame");
            var cleared=await reader.Read(Markers(middle),read,token);
            Check(cleared.Count==1 && cleared[0]==original[0],"two separated deletions clear stale captions");
            int calls=0;
            var retry=await reader.Read(Markers(first,middle,last),f=>{
                if (++calls==2) return Task.FromResult(new List<Line>{WebRow("cut",1,20,20)});
                return read(f);
            },token);
            Check(reader.FellBack && calls==3 && retry.Count==3 && reader.ProcessedPixels>1024*640,
                "horizontal crop edge discards all tentative results and retries once");
            var dense=Markers();
            for (int y=0;y<640;y+=32)
                for (int x=0;x<1024;x+=128) dense.Pixels[(y*1024+x)*4]=1;
            await reader.Read(dense,read,token);
            Check(reader.PartialRegions==0 && reader.ProcessedPixels==1024*640,"large changes use a single full pass");
            reader=new IncrementalOcr();
            await reader.Read(Markers(),f=>Task.FromResult(new List<Line>{WebRow("wide",40,83,680)}),token);
            int width=0;
            await reader.Read(Markers(first),f=>{ width=f.Width; return read(f); },token);
            Check(width>=680 && width<1024,"extend a crop to include a whole previous line");
        }
        static Bitmap Fixture(string first = "Open settings", string second = "Save changes") {
            var b = new Bitmap(540,170);
            using (var g = Graphics.FromImage(b))
            using (var font = new Font("Segoe UI",26,GraphicsUnit.Pixel))
            using (var brush = new SolidBrush(Color.FromArgb(30,100,150))) {
                g.Clear(Color.White);
                g.DrawString(first,font,brush,18,18);
                g.DrawString(second,font,brush,18,94);
            }
            return b;
        }
        static void LiveChecks() {
            var cfg=new Config { Interval=900 };
            var installed=new[]{"en-GB","zh-Hant-TW","zh-Hans-CN"};
            Check(Recognition.MixedLanguage(cfg,installed)=="zh-Hans-CN" &&
                Recognition.MixedLanguage(cfg,new[]{"en-GB"})==null,"prefer matching Chinese OCR when installed");
            Check(Recognition.MixedLanguage(new Config { OcrLanguage="en-GB" },installed)==null &&
                Recognition.MixedLanguage(new Config { SourceLanguage="JA" },installed)==null,"keep explicit OCR and non-English source choices");
            Check(cfg.SampleInterval(false)==450 && cfg.SampleInterval(false,5000)==1500 &&
                cfg.SampleInterval(false,30000)==2500,"adaptive sampling ramps down when idle");
            cfg.AdaptiveSampling=false;
            Check(cfg.SampleInterval(false,60000)==900,"manual sampling remains fixed");
            var cache=new TranslationCache();
            cache.Put("a","1",2); cache.Put("b","2",2); cache.Touch("a"); cache.Put("c","3",2);
            Check(cache.Entries.ContainsKey("a") && !cache.Entries.ContainsKey("b"),"evict least recently used translation");
            var edited=cfg.Copy(); edited.Theme="dark";
            Check(TranslationCache.Compatible(cfg,edited),"appearance edits preserve translations");
            edited.TranslationMode="fast";
            Check(!TranslationCache.Compatible(cfg,edited),"decoding change invalidates local model and translations");
            edited.TranslationMode=cfg.TranslationMode;
            edited.Target="JA";
            Check(!TranslationCache.Compatible(cfg,edited),"new language resets translation memory");
            var first=new[]{WebRow("Price 10",10,30,100)};
            Check(Session.SameLines(first,new[]{WebRow("Price 10",12,31,100)}) &&
                !Session.SameLines(first,new[]{WebRow("Price 11",12,31,100)}) &&
                !Session.SameLines(first,new[]{WebRow("Price 10",13,31,100)}),"ignore small jitter but keep number and position changes");
            var remote=new Config { Provider="chat", ChatModel="demo", ChatUrl="http://example.org/api" };
            bool blocked=false;
            try { Translator.Validate(remote); } catch (InvalidOperationException) { blocked=true; }
            Check(blocked,"remote HTTP is rejected");
            remote.ChatUrl="http://localhost:8000/api";
            Translator.Validate(remote);
        }
        static void LocalOcrChecks() {
            LocalOcr.Validate();
            using (var worker = new LocalOcr())
            using (var image = new Bitmap(640,180))
            using (var g = Graphics.FromImage(image))
            using (var font = new Font("Yu Gothic UI",28,GraphicsUnit.Pixel)) {
                g.Clear(Color.White);
                TextRenderer.DrawText(g,"切符はもう買いました。",font,new Point(16,12),Color.Black);
                TextRenderer.DrawText(g,"Resume game",font,new Point(16,90),Color.Black);
                var frame = Frame.FromBitmap(image);
                var lines = worker.Read(frame,true,new TargetLanguage("ZH-HANS","JA"),CancellationToken.None);
                Check(lines.Where(l=>!l.SkipTranslation).Select(l=>l.Text).SequenceEqual(new[]{"切符はもう買いました。","Resume game"}),
                    "PP-OCRv5 reads Japanese and English in the same frame");
                Check(lines[0].Bounds.Top < lines[1].Bounds.Top && lines.All(l => l.Bounds.Width > 60),"local OCR caption coordinates");
                var cfg = new Config { UseTranslationTable=true, SourceLanguage="JA",
                    Table=TranslationTable.Parse("game.txt","Resume game=返回游戏") };
                var prepared=Session.PrepareLines(lines,cfg);
                var cache=new Dictionary<string,string>();
                Check(prepared[1].Caption(cache)=="返回游戏" &&
                    Session.Missing(prepared,cfg,cache).SequenceEqual(new[]{"切符はもう買いました。"}),
                    "real OCR uses the custom caption and only queues the unmatched sentence");
                g.Clear(Color.White);
                Check(worker.Read(Frame.FromBitmap(image),false,null,CancellationToken.None).Count==0,"blank frame clears local OCR results");
                RealRegionChecks(f=>Task.FromResult(worker.Read(f,false,null,CancellationToken.None)),"PP-OCRv5").GetAwaiter().GetResult();
            }
        }
        static Frame PageFrame(bool changed) {
            using (var image=new Bitmap(1600,900))
            using (var g=Graphics.FromImage(image))
            using (var font=new Font("Segoe UI",26,GraphicsUnit.Pixel)) {
                g.Clear(Color.White);
                g.DrawString(changed ? "Open settings" : "Save changes",font,Brushes.Black,90,100);
                g.DrawString("Recent files",font,Brushes.Black,640,420);
                g.DrawString(changed ? "Save changes" : "Open settings",font,Brushes.Black,1280,740);
                return Frame.FromBitmap(image);
            }
        }
        static async Task RealRegionChecks(Func<Frame,Task<List<Line>>> recognize,string name) {
            var reader=new IncrementalOcr();
            var a=PageFrame(false); var b=PageFrame(true);
            await reader.Read(a,recognize,CancellationToken.None);
            var watch=System.Diagnostics.Stopwatch.StartNew();
            var result=await reader.Read(b,recognize,CancellationToken.None);
            var partial=watch.ElapsedMilliseconds;
            watch.Restart();
            var baseline=await recognize(b);
            Console.WriteLine("{0} 1600x900: partial {1} ms, full {2} ms, {3} pixels",name,partial,watch.ElapsedMilliseconds,reader.ProcessedPixels);
            Check(reader.PartialRegions==2 && result.Count==3 && result.Select(l=>l.Text).SequenceEqual(baseline.Select(l=>l.Text)),
                "two real crops agree with full "+name);
            Check(result.Zip(baseline,(l,r)=>Math.Abs(l.Bounds.Left-r.Bounds.Left)<=5 && Math.Abs(l.Bounds.Top-r.Bounds.Top)<=5).All(x=>x),
                "real partial OCR restores desktop-relative text positions");
        }
        static async Task Core() {
            var config = new Config();
            var engine = Recognition.Engine("");
            Console.WriteLine("OCR " + engine.RecognizerLanguage.LanguageTag);
            await RealRegionChecks(f=>Recognition.Read(engine,f,false),"Windows OCR");
            FilterChecks();
            ParagraphChecks();
            if (!Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Any(l=>l.LanguageTag.StartsWith("zh-",StringComparison.OrdinalIgnoreCase)))
                Console.WriteLine("SKIP bilingual Windows OCR fixture (Chinese OCR not installed)");
            else using (var bilingual = Fixture("已经是中文","Open settings")) {
                var reader = new TargetLanguage("ZH-HANS");
                var mixed = Recognition.Engine(config);
                var parts = await Recognition.Read(mixed,Frame.FromBitmap(bilingual),false,reader);
                Check(parts.Any(l => l.SkipTranslation && l.Text.Any(c => c >= 0x4e00 && c <= 0x9fff)) &&
                    parts.Where(l => !l.SkipTranslation).Select(l => l.Text).SequenceEqual(new[]{"Open settings"}),
                    "shared OCR pipeline sends only English content for a Chinese target");
            }
            foreach (var technical in new[]{"https://edition.cnn.com/shows/newsroom", "http", "http http http",
                    "0 https: / / edition . cnn . com / shows / newsroom", "com/shows/newsroom", "www.example.org",
                    "reader@example.com", "192.168.1.7:8080/docs", "/shows/newsroom", @"C:\Apps\Reader.exe", "v2.0.1", "01:27",
                    "341c60f6-aac2-4591-a10f-1700a19f27da"}) {
                Check(TextFilter.Split(technical).All(s => s.Skip),"skip " + technical);
            }
            string sentence = "See https://edition.cnn.com/shows/newsroom for updates";
            var prose = TextFilter.Split(sentence).Where(s => !s.Skip).Select(s => sentence.Substring(s.Start,s.End-s.Start).Trim());
            Check(prose.SequenceEqual(new[]{"See","for updates"}),"keep prose on both sides of a URL");
            sentence = "Visit https://example.org/ for updates";
            Check(TextFilter.Split(sentence).Where(s => !s.Skip).Select(s => sentence.Substring(s.Start,s.End-s.Start).Trim())
                .SequenceEqual(new[]{"Visit","for updates"}),"trailing URL slash keeps following prose");
            Check(TextFilter.Split("How does HTTP work?").All(s => !s.Skip),"keep ordinary discussion of HTTP");
            Check(!TextFilter.CanDisplay("Newsroom",String.Concat(Enumerable.Repeat("http ",12))) &&
                !TextFilter.CanDisplay("Newsroom",new string('x',250)) && TextFilter.CanDisplay("Newsroom","新闻编辑室"),
                "suppress looping and overlong translations");
            using (var addresses = Fixture("https://edition.cnn.com/shows/newsroom","Read more at cnn.com")) {
                var recognized = await Recognition.Read(engine,Frame.FromBitmap(addresses),false);
                var eligible = recognized.Where(l => !l.SkipTranslation).ToList();
                Console.WriteLine("URL fixture prose: " + String.Join(" | ",eligible.Select(l => l.Text)));
                Check(eligible.Count==1 && eligible[0].Text.StartsWith("Read") && eligible[0].Text.EndsWith("at") &&
                    recognized.Count(l => l.SkipTranslation)>=2,"OCR route removes URLs before all providers");
            }
            using (var sample = Fixture()) {
                var lines = await Recognition.Read(engine,Frame.FromBitmap(sample),true);
                Console.WriteLine("OCR lines: " + String.Join(" | ",lines.Select(x => x.Text)));
                Check(lines.Count == 2 && lines[0].Text == "Open settings" && lines[1].Text == "Save changes","English OCR and line order");
                Check(lines[0].Color.B > lines[0].Color.R + 50 && lines[0].Bounds.Top < 40,"foreground sampling and physical coordinates");
                using (var translator = new Translator(config)) {
                    var result = await translator.Translate(lines.Select(l => l.Text).ToArray(),CancellationToken.None);
                    Console.WriteLine(String.Join(" | ",result));
                    Check(result[0].Contains("设置") && result[1].Contains("保存"),"real INT8 model via persistent subprocess");
                    var again = await translator.Translate(new[]{"Start game"},CancellationToken.None);
                    Check(again[0].Contains("游戏"),"second local request");
                    using (var countries = Fixture("united kingdom","India")) {
                        var labels = await Recognition.Read(engine,Frame.FromBitmap(countries),false);
                        Console.WriteLine("Country OCR: " + String.Join(" | ",labels.Select(l => l.Text)));
                        Check(labels.Count==2 && labels[0].Text=="united kingdom" && (labels[1].Text=="India" || labels[1].Text=="lndia"),
                            "country label OCR including ambiguous I/l glyph");
                        var translated = await translator.Translate(labels.Select(l => l.Text).ToArray(),CancellationToken.None);
                        Check(translated.SequenceEqual(new[]{"英国","印度"}),"country captions match their source lines");
                        var top = Overlay.Place(labels[0].Bounds,new Size(66,28),new Rectangle(0,0,540,170),
                            labels.Select(l => l.Bounds).ToList(),config);
                        Check(top.Top >= labels[0].Bounds.Bottom && top.Bottom <= labels[1].Bounds.Top,"UK caption fits below UK and above India");
                    }
                    var mixed = await translator.Translate(new[]{" UNITED  KINGDOM ","Open settings","Japan","U.K.","India",
                        "I live in the United Kingdom.","united kingdom","lndia","UnitedKingdom"},CancellationToken.None);
                    Check(mixed[0]=="英国" && mixed[1]==result[0] && mixed[2]=="日本" && mixed[3]=="英国" &&
                        mixed[4]=="印度" && mixed[5].Contains("我住在英国") && mixed[6]=="英国" && mixed[7]=="印度" &&
                        mixed[8]=="英国","mixed labels and model outputs retain order and sentence context");
                    var menu = await translator.Translate(new[]{"WORLD√","SCIENCE V","U.S.v","Sign in","NEWSLETTERS",
                        "QUIZZES","BBC","I Reject All (except Strictly Necessary)"},CancellationToken.None);
                    Check(menu.SequenceEqual(new[]{"国际","科学","美国","登录","新闻简报","测验","BBC","仅允许必要项"}),
                        "news navigation, brand names and privacy controls");
                    var sentences = new[]{"The report comes from the U.S. government.","About 1.5 million people live here."};
                    var report = await translator.Translate(new[]{String.Join(" ",sentences),sentences[0],sentences[1]},CancellationToken.None);
                    Check(report[0]==report[1]+report[2] && report[1].Contains("美国") && report[2].Any(Char.IsDigit),
                        "wrapped news paragraph preserves sentence order, abbreviations and numeric content");
                }
                var occupied = lines.Select(l => l.Bounds).ToList();
                var pos = Overlay.Place(lines[0].Bounds,new Size(90,22),new Rectangle(0,0,540,170),occupied,config);
                Check(pos.Top >= lines[0].Bounds.Bottom && !pos.IntersectsWith(lines[1].Bounds),"subtitle below source in free space");
            }
            await MockService(true);
            await MockService(false);
            using (var light = new Translator(new Config { LocalModel=Config.Opus })) {
                var translated = await light.Translate(new[]{"Start game"},CancellationToken.None);
                Check(translated[0].Contains("游戏"),"selectable lightweight local model");
            }
            using (var japanese = new Translator(new Config { LocalModel=Config.M2M,SourceLanguage="JA",Target="ZH-HANS" })) {
                var translated = await japanese.Translate(new[]{"設定を保存しますか？"},CancellationToken.None);
                Check(translated.Single().Contains("设置"),"Japanese to simplified Chinese through the local worker");
            }
            using (var english = new Translator(new Config { LocalModel=Config.M2M,SourceLanguage="JA",Target="EN" })) {
                var translated = await english.Translate(new[]{"こんにちは。"},CancellationToken.None);
                Check(translated.Single().Any(c => c >= 'a' && c <= 'z'),"selected non-Chinese local target");
            }
        }
        static Line WebRow(string text,int left,int top,int width) {
            return new Line { Text=text,Bounds=new Rectangle(left,top,width,15),RowHeight=15,WholeLine=true,
                Color=Color.Black,Paper=Color.White };
        }
        static void ParagraphChecks() {
            var first=WebRow("We and selected third parties use tracking technologies to",10,8,365);
            var second=WebRow("collect information about you and your device.",10,27,300);
            var next=WebRow("Manage your privacy choices",10,47,210);
            var sidebar=WebRow("Latest news",410,14,104);
            var joined=Paragraphs.Join(new List<Line>{sidebar,next,second,first});
            Check(joined.Count==3 && joined[0].Text==first.Text+" "+second.Text && joined[0].Paragraph &&
                joined[0].Bounds==Rectangle.Union(first.Bounds,second.Bounds) && joined.Contains(sidebar) && joined.Contains(next),
                "join soft-wrapped English only inside its column");
            var button=WebRow("OK",333,26,28);
            Check(Paragraphs.Join(new List<Line>{first,second,button}).Count==3,"neighboring control prevents paragraph overwrite");
            second.WholeLine=false;
            Check(Paragraphs.Join(new List<Line>{first,second}).Count==2,"keep fragments around a protected token separate");
        }
        static void GeneralChecks() {
            var old=Config.Serializer().Deserialize<Config>("{\"Interval\":900}");
            Check(old.Theme=="system" && old.UiLanguage=="system" && old.NotifyToggle && old.NotifyFailure &&
                old.RememberPosition && old.CheckUpdates && old.PauseOnLock && !old.StartAtLogin && !old.AutoTranslate,
                "existing configs acquire safe startup and notification defaults");
            var source=new Config { AutoTranslate=true,StartAtLogin=true,StartInTray=true,TranslateInTray=true,
                Theme="dark",UiLanguage="en",AlwaysOnTop=true,BatterySaver=true,CheckUpdates=false,
                DeepLSecret="private-1",ChatSecret="private-2",ChatUrl="https://example.org/private-3",
                Table=TranslationTable.Parse("custom.txt","hello=你好"),UseTranslationTable=true };
            Check(source.SampleInterval(true,2000)==1800 && source.SampleInterval(false,2000)==900 && old.SampleInterval(true,2000)==900,
                "power saving halves capture rate only on battery");
            string encoded=Preferences.Export(source);
            Check(!encoded.Contains("private-") && !encoded.Contains("Secret") && !encoded.Contains("StartAtLogin") &&
                !encoded.Contains("AutoTranslate") && source.ChatSecret=="private-2","backup omits credentials and startup permissions");
            old.ChatSecret="keep";
            var copy=Preferences.Import(encoded,old);
            Check(copy.Theme=="dark" && copy.UiLanguage=="en" && copy.AlwaysOnTop && copy.StartInTray && copy.TranslateInTray &&
                copy.BatterySaver && !copy.CheckUpdates && !copy.AutoTranslate && !copy.StartAtLogin &&
                copy.ChatSecret=="keep" && copy.UseTranslationTable && copy.Table.Lookup("hello")=="你好",
                "backup restores preferences and table without replacing local secrets");
            bool invalid=false;
            try { Preferences.Import("{}",old); } catch(InvalidDataException) { invalid=true; }
            Check(invalid,"reject unrelated JSON");
            var reset=Preferences.Reset(copy);
            Check(!reset.AlwaysOnTop && reset.Theme=="system" && !reset.UseTranslationTable && reset.Table!=null &&
                reset.ChatSecret=="keep" && copy.UseTranslationTable,"reset keeps connections and table without mutating settings");
            string tags="[{\"tag_name\":\"v0.1.0-alpha.10\"},{\"tag_name\":\"v0.1.0-alpha.3\"},"+
                "{\"tag_name\":\"v1.0.0\",\"draft\":true},{\"tag_name\":\"bad\"}]";
            Check(Updates.Newer("0.1.0-alpha.2",tags)=="v0.1.0-alpha.10" && Updates.Newer("0.1.0",tags)==null &&
                Updates.Newer("0.1.0-beta.1",tags)==null,"update checks compare numeric pre-release versions and ignore drafts");
        }
        static void CaptionChecks() {
            var defaults=Config.Serializer().Deserialize<Config>("{}");
            Check(defaults.CaptionBackground=="auto" && defaults.HoverOriginal,"old settings acquire caption defaults");
            foreach (var paper in new[]{Color.White,Color.Black,Color.Gray,Color.Yellow,Color.DarkSlateBlue}) {
                var ink=CaptionLayout.Readable(paper,paper);
                Check(CaptionLayout.Contrast(ink,paper)>=4.5,"readable text against "+paper.Name);
            }
            Check(CaptionLayout.Readable(Color.DarkBlue,Color.White)==Color.DarkBlue,"keep high-contrast source color");
            var sample=new Frame { Width=64,Height=32,ScaleX=2,ScaleY=2,Pixels=new byte[64*32*4] };
            var region=new Rectangle(-100,30,128,64);
            Check(CaptionLayout.NeedsPanel(sample,region,region,Color.Black,Color.White) &&
                !CaptionLayout.NeedsPanel(sample,region,region,Color.White,Color.White),
                "scaled destination pixels override the source background");
            Check(!CaptionLayout.NeedsPanel(sample,region,new Rectangle(80,40,10,10),Color.Black,Color.White),
                "outside the selected area use only source colors");
            var screen=new Rectangle(-900,50,900,600);
            var src=new Rectangle(-520,250,120,24);
            var obstacles=new List<Rectangle>{src,new Rectangle(-530,210,155,38),new Rectangle(-530,276,155,38)};
            var box=Overlay.Place(src,new Size(140,30),screen,obstacles,defaults);
            Check(screen.Contains(box) && !obstacles.Any(r=>r.IntersectsWith(box)) && box.Left>=src.Right,
                "use free space beside text when both vertical positions are blocked");
            obstacles.Add(box);
            var other=Overlay.Place(src,new Size(140,30),screen,obstacles,defaults);
            Check(other.Right<=src.Left && !obstacles.Any(r=>r.IntersectsWith(other)),"avoid reserved caption bounds on negative-coordinate screens");
            var area=CaptionLayout.CaptureArea(screen,true);
            Check(area==new Rectangle(-900,410,900,240) && CaptionLayout.CaptureArea(area,true)==area &&
                CaptionLayout.CaptureArea(screen,false)==screen,"game capture uses bottom band and preserves a manual short region");
            var small=new Size(300,45);
            var centered=CaptionLayout.GameBox(area,small,defaults);
            Check(area.Contains(centered) && centered.Left==area.Left+300 && centered.Bottom<area.Bottom,"center game dialogue above bottom edge");
            var cfg=defaults.Copy(); cfg.OffsetX=-2000; cfg.OffsetY=2000;
            Check(area.Contains(CaptionLayout.GameBox(area,small,cfg)),"game offsets stay within capture area");
            var dialogue=CaptionLayout.Dialogue(new[]{WebRow("Corner",0,220,40),WebRow("one",330,145,210),
                WebRow("two",330,172,210),WebRow("three",330,200,210),WebRow("Menu",330,12,210)},area.Width);
            Check(dialogue.Select(l=>l.Text).SequenceEqual(new[]{"one","two","three"}),"game dialogue skips corner UI and limits the group");
            using (var b=new Bitmap(1,1))
            using (var g=Graphics.FromImage(b))
            using (var font=new Font("Segoe UI",38,GraphicsUnit.Pixel))
            using (var fmt=new StringFormat { Trimming=StringTrimming.EllipsisCharacter }) {
                float px;
                const string text="Read all the instructions before you continue to the next chapter.";
                var size=CaptionLayout.Wrap(g,font,text,new Size(250,86),fmt,out px);
                Check(px>=10 && px<38 && size.Height<=86 && size.Width<=250,"reduce font size and wrap long subtitles");
                using (var fitted=new Font(font.FontFamily,px,font.Style,GraphicsUnit.Pixel)) {
                    int chars,rows;
                    g.MeasureString(text,fitted,new SizeF(size.Width,size.Height),fmt,out chars,out rows);
                    Check(rows>1 && chars==text.Length,"wrapped subtitle keeps all characters");
                }
            }
        }
        static void WorkflowChecks() {
            var cfg=new Config { UseTranslationTable=true,MatchPhrases=true,
                Table=TranslationTable.Parse("names.txt","New=新\nNew Game=新游戏\nSave=保存\n背包=Inventory") };
            var lines=new List<Line> {WebRow("Open NEW   Game and Save!",0,0,400)};
            var prepared=Session.PrepareLines(lines,cfg);
            var cache=new Dictionary<string,string>();
            Check(Session.Missing(prepared,cfg,cache).SequenceEqual(new[]{"Open","and"}) && prepared[0].Caption(cache)==null,
                "send only untranslated gaps and wait for a complete caption");
            cache["Open"]="打开"; cache["and"]="并";
            Check(prepared[0].Caption(cache)=="打开 新游戏 并 保存!","longest phrase wins with punctuation intact");
            Check(cfg.Table.Split("Saved Newbie",s=>true)==null && cfg.Table.Split("打开背包",s=>true).Last().Literal=="Inventory",
                "phrase matching respects Latin boundaries and adjacent CJK text");
            cfg.MatchPhrases=false;
            Check(Session.PrepareLines(lines,cfg)[0].Parts==null,"turn off phrase splitting without stale overrides");
            var key=AppProfile.Key(@"C:\Demo\Reader.exe","local");
            var app=cfg.Copy(); app.Interval=300; app.TranslationMode="fast"; app.Target="JA"; app.ChatSecret="never-copy";
            app.Placement="game"; app.CaptionBackground="panel"; app.HoverOriginal=false;
            var saved=AppProfile.Update(cfg,key,app);
            var json=Config.Serializer().Serialize(saved);
            var loaded=Config.Serializer().Deserialize<Config>(json);
            var active=AppProfile.Resolve(loaded,key);
            Check(active.Placement=="game" && active.CaptionBackground=="panel" && !active.HoverOriginal && cfg.HoverOriginal,
                "caption styles round trip per application");
            Check(active.SampleInterval(false,60000)==250 && active.SampleInterval(false,0)==250,
                "game mode keeps polling after gaps between dialogue");
            Check(active.Interval==300 && active.TranslationMode=="fast" && active.Target=="JA" && cfg.Profiles==null &&
                !json.Contains("Reader.exe") && !json.Contains("never-copy"),"persist per-app preferences without paths or keys");
            Check(AppProfile.Resolve(loaded,AppProfile.Key(@"C:\Demo\Reader.exe","chat"))==loaded &&
                AppProfile.Update(loaded,key,null).Profiles.Count==0 && loaded.Profiles.Count==1,
                "profiles are scoped by provider and can be removed independently");
            Check(!Preferences.Export(saved).Contains(key) && Preferences.Import(Preferences.Export(cfg),saved).Profiles.ContainsKey(key),
                "backup import preserves machine-local profiles");
            saved.KeepHistory=false;
            Check(!Preferences.Export(cfg).Contains("KeepHistory") && !Preferences.Import(Preferences.Export(cfg),saved).KeepHistory,
                "import cannot re-enable history");
            var history=new TranslationHistory();
            for (int i=0;i<202;i++) {
                var line=WebRow("source "+i,0,0,80); line.TableTranslation="target "+i;
                history.Record(new[]{line,line},cache);
            }
            Check(history.Items.Count==200 && history.Items[0].Item2=="target 201" && history.Items.Last().Item1=="source 2",
                "bounded history keeps newest unique captions");
            history.Clear();
            Check(history.Items.Count==0,"clear in-memory history");
            foreach (string id in new[]{"opus","m2m100","ocr"}) {
                var command=ModelManager.Command(id,true);
                Check(command.Arguments.Contains("--verify-only") && !command.Arguments.Contains("setup-local") &&
                    ModelManager.Command(id,false).Arguments.EndsWith("-Model "+id),"separate verification and installation for "+id);
            }
        }
        static void SettingsChecks() {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            foreach (var lang in new[]{"zh","en"}) {
                var cfg=new Config { UiLanguage=lang,Theme=lang=="en"?"dark":"light",Provider="chat",ChatModel="test" };
                Ui.Configure(cfg);
                Config saved=null;
                using (var form=new Settings(cfg,c=>{saved=c;return null;})) {
                    form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-10000,-10000);
                    form.Show(); Application.DoEvents();
                    var tabs=Descendants(form).OfType<TabControl>().Single();
                    var general=tabs.TabPages[0];
                    Check(tabs.SelectedTab==general && general.Text==Ui.T("常规","General") &&
                        Ui.Dark==(lang=="en") && Ui.English==(lang=="en"),"initial page, theme and language "+lang);
                    foreach (TabPage page in tabs.TabPages) { tabs.SelectedTab=page; Application.DoEvents(); }
                    tabs.SelectedTab=general;
                    foreach(var box in Descendants(general).OfType<CheckBox>()) box.Checked=!box.Checked;
                    foreach(var combo in Descendants(general).OfType<ComboBox>()) {
                        if (combo.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Key=="tray")) Ui.Select(combo,"tray");
                        if (combo.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Key=="tray-only")) Ui.Select(combo,"tray-only");
                    }
                    Descendants(form).OfType<Button>().Single(b=>b.Text==Ui.T("保存","Save")).PerformClick();
                    Check(saved!=null && saved.StartAtLogin && saved.StartInTray && saved.AutoTranslate && saved.CloseToTray &&
                        saved.TranslateInTray && saved.AlwaysOnTop && !saved.RememberPosition && !saved.PauseOnLock &&
                        saved.BatterySaver && !saved.NotifyToggle && !saved.NotifyFailure && !saved.CheckUpdates && !saved.KeepHistory &&
                        !cfg.StartAtLogin && !cfg.AutoTranslate,"general settings save to draft only "+lang);
                }
                saved=null;
                using (var form=new Settings(cfg,c=>{saved=c;return null;},"Reader.exe")) {
                    form.StartPosition=FormStartPosition.Manual; form.Location=new Point(-10000,-10000);
                    form.Show(); Application.DoEvents();
                    Check(Descendants(form).OfType<TabControl>().Single().TabPages.Count==2,"profile editor only shows translation and OCR "+lang);
                    Descendants(form).OfType<Button>().Single(b=>b.Text==Ui.T("保存","Save")).PerformClick();
                    Check(saved!=null && saved.Provider=="chat","profile settings save "+lang);
                }
                var history=new TranslationHistory();
                history.Items.Add(Tuple.Create("sample","示例"));
                using (var dialog=new HistoryDialog(history)) {
                    dialog.StartPosition=FormStartPosition.Manual; dialog.Location=new Point(-10000,-10000);
                    dialog.Show(); Application.DoEvents();
                    Check(Descendants(dialog).OfType<Button>().Single(b=>b.Text==Ui.T("复制译文","Copy translation")).Enabled,
                        "history selects first caption "+lang);
                    Descendants(dialog).OfType<Button>().Single(b=>b.Text==Ui.T("清空历史","Clear history")).PerformClick();
                    Check(history.Items.Count==0,"history dialog clears entries "+lang);
                }
            }
        }
        static void TableChecks() {
            var table = TranslationTable.Parse("test.csv","原文,译文\r\n\"Hello, \"\"Sam\"\"\",你好\r\nNew Game,开新档\r\nBBC,BBC");
            Check(table.Rows.Length==3 && table.Lookup("hello, \"Sam\"")=="你好","CSV header, quoted commas and escaped quotes");
            Check(table.Lookup(" NEW   game ")=="开新档" && table.Lookup("New Game Plus")==null,"whole segments with case and whitespace normalization");
            Check(TranslationTable.Parse("labels.txt","Continue=继续=游戏").Lookup("continue")=="继续=游戏","TXT splits at first equals sign");
            Check(TranslationTable.Parse("labels.tsv","source\ttarget\nSave\t存档").Lookup("Save")=="存档","TSV and English header");
            foreach (string bad in new[]{"原文,译文","Missing","Open,","Open,1\n OPEN ,2","A,B,C","\"Open,1"}) {
                bool rejected = false;
                try { TranslationTable.Parse("bad.csv",bad); } catch (InvalidDataException) { rejected=true; }
                Check(rejected,"reject invalid or ambiguous table input");
            }
            var path = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString()+".csv");
            try {
                File.WriteAllText(path,TranslationTable.Template,new UTF8Encoding(true));
                Check(TranslationTable.Import(path).Lookup("Continue")=="继续游戏","UTF-8 BOM template round trip");
                File.WriteAllBytes(path,new byte[]{255,255,44,65});
                bool rejected = false;
                try { TranslationTable.Import(path); } catch (InvalidDataException) { rejected=true; }
                Check(rejected,"reject invalid UTF-8");
            } finally { File.Delete(path); }
            var json = new System.Web.Script.Serialization.JavaScriptSerializer();
            var cfg = json.Deserialize<Config>(json.Serialize(new Config { UseTranslationTable=true, Table=table }));
            var draft = cfg.Copy(); draft.Table=null;
            Check(cfg.UseTranslationTable && cfg.Table.Lookup("New Game")=="开新档","saved snapshot survives restart and cancelled draft");
            var cache = new Dictionary<string,string>{{"New Game","旧译文"}};
            var rows = new List<Line>{WebRow("New Game",0,0,80),WebRow("BBC",0,50,40),WebRow("Save",0,100,60),
                new Line { Text="New Game", SkipTranslation=true, Bounds=new Rectangle(0,150,80,15) }};
            foreach (string provider in new[]{"local","chat","deepl"}) {
                cfg.Provider=provider;
                var ready=Session.PrepareLines(rows,cfg);
                Check(ready[0].Caption(cache)=="开新档" && ready[1].Caption(cache)==null && ready[3].Caption(cache)==null &&
                    Session.Missing(ready,cfg,new Dictionary<string,string>()).SequenceEqual(new[]{"Save"}),
                    provider+" bypasses provider and cache for hits, preserves protected spans");
            }
            cfg.UseTranslationTable=false;
            Check(Session.Missing(Session.PrepareLines(rows,cfg),cfg,new Dictionary<string,string>()).Length==3,"disabled table restores engine translation");
            var wrapped = new List<Line>{WebRow("This is a long wrapped line",0,0,250),WebRow("and its continuation",0,18,200)};
            cfg.Provider="local"; cfg.UseTranslationTable=true;
            cfg.Table=TranslationTable.Parse("test.txt",wrapped[0].Text+"=首行");
            Check(Session.PrepareLines(wrapped,cfg).Count==2,"matched rows stay separate from adjacent text");
            cfg.Table=TranslationTable.Parse("test.txt",wrapped[0].Text+" "+wrapped[1].Text+"=整段");
            Check(Session.PrepareLines(wrapped,cfg).Single().Caption(cache)=="整段","joined paragraphs also match the table");
        }
        static string[] PendingText(string text, TargetLanguage target) {
            return TextFilter.Split(text,target).Where(s => !s.Skip).Select(s => text.Substring(s.Start,s.End-s.Start).Trim()).ToArray();
        }
        static void FilterChecks() {
            foreach (var token in new[]{"Ctrl+Shift+S","Alt + F4","%TEMP%","$HOME","$env:PATH","{0:N2}","{{user.name}}",
                "%1$s","$"+"{count}","--dry-run","0xFF00","#14B8A6","60 FPS","256 MiB","00:11:22:AB:CD:EF","<br/>"})
                Check(PendingText(token,null).Length==0,"protected token " + token);
            Check(PendingText("Press Ctrl+S to save",null).SequenceEqual(new[]{"Press","to save"}),"key chord keeps surrounding instructions");
            Check(PendingText("<b>Open settings</b>",null).SequenceEqual(new[]{"Open settings"}),"markup keeps human-readable contents");
            var zh = new TargetLanguage("ZH-HANS");
            Check(PendingText("设置 Settings 下载",zh).SequenceEqual(new[]{"Settings"}),"Chinese target keeps only the English label");
            Check(PendingText("設置與選項",new TargetLanguage("繁體中文")).Length==0 &&
                PendingText("已经是中文",new TargetLanguage("中文")).Length==0,"Chinese codes and target names");
            Check(PendingText("設定を変更します",zh).SequenceEqual(new[]{"設定を変更します"}) &&
                PendingText("설정 변경",zh).Length==1,"Chinese target preserves Japanese and Korean");
            Check(PendingText("設定を変更します",new TargetLanguage("ja")).Length==0 &&
                PendingText("설정 변경",new TargetLanguage("ko")).Length==0,"Japanese and Korean targets");
            Check(PendingText("設定",new TargetLanguage("zh","ja")).Length==1,"ambiguous Japanese kanji with explicit OCR hint");
            var en = new TargetLanguage("EN-US");
            Check(PendingText("Open settings 打开设置",en).SequenceEqual(new[]{"打开设置"}) &&
                PendingText("This is an English sentence.",en).Length==0,"English target and mixed scripts");
            Check(PendingText("Bonjour le monde",new TargetLanguage("fr")).Length==0 &&
                PendingText("Bonjour le monde",en).Length==1,"Latin-script languages are distinguished");
            Check(PendingText("Cliquez sur Save pour continuer.",en).Length==1,"one English label does not suppress a French instruction");
            Check(PendingText("Esta es una prueba en español.",new TargetLanguage("es")).Length==0,"offline Windows language detection");
            Check(PendingText("设置",null).Length==1 && PendingText("Open settings",new TargetLanguage("unrecognized target")).Length==1,
                "disabled filter and unrecognized targets preserve input");
            var old = new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Config>("{\"Provider\":\"local\"}");
            Check(!old.CaptureSubtitles && old.SkipTargetLanguage && !old.CloseToTray,"defaults for existing settings files");
            Check(old.TranslationSource()=="EN","older local settings keep English as their source");
            old.Provider = "chat";
            Check(old.TranslationSource()=="","older online settings keep automatic source detection");
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            old.CloseToTray = true;
            Check(serializer.Deserialize<Config>(serializer.Serialize(old)).CloseToTray,"tray preference survives a settings round trip");
        }
        // A loopback server exercises the actual HTTP transport and JSON contracts.
        static async Task MockService(bool deepl, Func<Config,Task> testButton = null, bool rejectKey = false) {
            var listener = new TcpListener(IPAddress.Loopback,0); listener.Start();
            try {
                string url = "http://127.0.0.1:" + ((IPEndPoint)listener.LocalEndpoint).Port + (deepl ? "/v2/translate" : "/v1/chat/completions");
                var config = new Config { Provider = deepl ? "deepl" : "chat", DeepLUrl = url, ChatUrl = url,
                    DeepLSecret = Config.Seal("test-only"), ChatSecret = Config.Seal("test-only"), ChatModel = "test-model",
                    SourceLanguage = testButton == null ? "JA" : "" };
                var serve = Task.Run(async () => {
                    using (var client = await listener.AcceptTcpClientAsync())
                    using (var stream = client.GetStream()) {
                        var headerBytes = new List<byte>();
                        while (headerBytes.Count < 10000) {
                            int b = stream.ReadByte(); if (b < 0) throw new EndOfStreamException();
                            headerBytes.Add((byte)b);
                            if (headerBytes.Count >= 4 && headerBytes.Skip(headerBytes.Count-4).SequenceEqual(new byte[]{13,10,13,10})) break;
                        }
                        string headers = Encoding.ASCII.GetString(headerBytes.ToArray());
                        if (headers.IndexOf("Expect: 100-continue",StringComparison.OrdinalIgnoreCase) >= 0) {
                            var ack = Encoding.ASCII.GetBytes("HTTP/1.1 100 Continue\r\n\r\n"); stream.Write(ack,0,ack.Length);
                        }
                        string field = headers.Split('\n').First(s => s.StartsWith("Content-Length:",StringComparison.OrdinalIgnoreCase));
                        int size = Int32.Parse(field.Substring(field.IndexOf(':')+1).Trim());
                        var body = new byte[size]; int offset = 0;
                        while (offset < size) { int read = stream.Read(body,offset,size-offset); if (read == 0) throw new EndOfStreamException(); offset += read; }
                        string data = Encoding.UTF8.GetString(body);
                        Check(headers.Contains(deepl ? "DeepL-Auth-Key test-only" : "Bearer test-only") &&
                            data.Contains(testButton == null ? "こんにちは" : "Hello") && data.Contains(deepl ? "ZH-HANS" : "test-model"),"request for " + config.Provider);
                        if (testButton == null) Check(data.Contains(deepl ? "\"source_lang\":\"JA\"" : "from JA into"),"send selected source language to " + config.Provider);
                        string response = deepl ? "{\"translations\":[{\"text\":\"设置\"}]}" :
                            "{\"choices\":[{\"message\":{\"content\":\"[\\\"设置\\\"]\"}}]}";
                        var bytes = Encoding.UTF8.GetBytes(response);
                        var status = rejectKey ? "401 Unauthorized" : "200 OK";
                        var head = Encoding.ASCII.GetBytes("HTTP/1.1 " + status + "\r\nContent-Type: application/json\r\nContent-Length: " + bytes.Length + "\r\nConnection: close\r\n\r\n");
                        stream.Write(head,0,head.Length); stream.Write(bytes,0,bytes.Length);
                    }
                });
                if (testButton != null) await testButton(config);
                else using (var translator = new Translator(config)) {
                    var result = await translator.Translate(new[]{"こんにちは"},CancellationToken.None);
                    Check(result.Single() == "设置","response for " + config.Provider);
                }
                await serve;
            } finally { listener.Stop(); }
        }
        static async Task CheckConnectionButton(Settings settings,bool deep,bool rejectKey = false) {
            var button = Descendants(settings).OfType<Button>().Single(b => b.Text=="测试连接");
            Check(button.Visible && button.Enabled,"connection test is available for the selected API");
            await MockService(deep,async config => {
                var fields = Descendants(settings).OfType<TextBox>().Where(t => t.Visible).ToList();
                var endpoint = fields.Single(t => t.Text.StartsWith("http"));
                var key = fields.Single(t => t.UseSystemPasswordChar);
                endpoint.Text = deep ? config.DeepLUrl : config.ChatUrl;
                key.Text = "test-only";
                if (!deep) fields.Single(t => t != endpoint && t != key).Text = config.ChatModel;
                button.PerformClick();
                Check(!button.Enabled,"in-flight test prevents duplicate clicks");
                await WaitFor(() => button.Enabled && Descendants(settings).OfType<Label>().Any(l => l.Visible &&
                    l.Text.Contains(rejectKey ? "HTTP 401" : "连接成功")),"test button reports " + (rejectKey ? "authentication failure" : "valid translation"));
                key.Text = "";
                Check(!Descendants(settings).OfType<Label>().Any(l => l.Visible && (l.Text.Contains("HTTP 401") || l.Text.Contains("连接成功"))),
                    "editing the draft clears the old connection result");
            },rejectKey);
        }
        static void Desktop() {
            Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
            Exception failure = null;
            using (var form = new Form { ClientSize = new Size(540,170), Text = "屏译 · 测试画面", TopMost = true,
                    StartPosition = FormStartPosition.Manual, Location = Point.Add(Screen.PrimaryScreen.WorkingArea.Location,new Size(32,48)),
                    BackgroundImageLayout = ImageLayout.None })
            using (var bitmap = Fixture())
            using (var overlay = new Overlay()) {
                form.BackgroundImage = bitmap;
                form.Shown += async delegate {
                    try {
                        await Task.Delay(1700); form.BringToFront(); form.Activate(); form.Refresh(); Native.DwmFlush();
                        var area = form.RectangleToScreen(new Rectangle(0,0,540,170));
                        var tracked=new WindowTarget(form.Handle,form.Text);
                        Check(!tracked.Closed && tracked.Area()==area,"track foreground client bounds");
                        form.Left+=12;
                        Check(tracked.Area().Left==area.Left+12,"follow moved client");
                        form.Left-=12;
                        form.ClientSize=new Size(550,180);
                        Check(tracked.Area().Size==form.ClientSize,"follow resized client");
                        form.ClientSize=area.Size; form.Refresh(); Native.DwmFlush();
                        Frame frame = null;
                        List<Line> lines = null;
                        var engine = Recognition.Engine("");
                        // Wait for the fixture to reach the desktop compositor before
                        // recording a baseline for the inclusion/exclusion comparison.
                        for (int attempt=0;attempt<12;attempt++) {
                            frame = Frame.Capture(area);
                            lines = await Recognition.Read(engine,frame,true);
                            if (lines.Select(l=>l.Text).SequenceEqual(new[]{"Open settings","Save changes"})) break;
                            await Task.Delay(150);
                        }
                        Check(lines.Select(l=>l.Text).SequenceEqual(new[]{"Open settings","Save changes"}),"live capture → OCR");
                        var before = GetForegroundWindow(); var cfg = new Config();
                        overlay.DrawLines(area,lines,new Dictionary<string,string>{{lines[0].Text,"打开设置"}},cfg);
                        await Task.Delay(150); Native.DwmFlush();
                        Check(overlay.Displayed && overlay.Bounds.Top >= area.Top + lines[0].Bounds.Bottom,"layered subtitle below live text");
                        Point inside = new Point(overlay.Bounds.Left + overlay.Bounds.Width/2,overlay.Bounds.Top + overlay.Bounds.Height/2);
                        Check(WindowFromPoint(inside) == form.Handle && GetForegroundWindow() == before,"mouse hit-test passes through and keyboard focus stays");
                        if (overlay.CaptureExcluded) Check(frame.SameImage(Frame.Capture(area)),"subtitle excluded from next capture");
                        cfg.CaptureSubtitles = true;
                        var sampleTranslations = new Dictionary<string,string>{{lines[0].Text,"打开设置"}};
                        overlay.DrawLines(area,lines,sampleTranslations,cfg); Native.DwmFlush(); await Task.Delay(100);
                        Check(overlay.Displayed && !overlay.CaptureExcluded && overlay.VisibleMask != null,"shared subtitles stay visible");
                        var shared = Frame.Capture(area);
                        var subtitle = Rectangle.Intersect(area,overlay.Bounds);
                        Check(ChangedPixels(frame,shared,area,subtitle)>40,"desktop capture includes visible subtitle strokes when enabled");
                        var clean = Frame.Capture(area,overlay.VisibleMask);
                        var cleanLines = await Recognition.Read(Recognition.Engine(""),clean,false);
                        if (!cleanLines.Select(l=>l.Text).SequenceEqual(lines.Select(l=>l.Text))) {
                            int residual = ChangedPixels(frame,clean,area,subtitle);
                            Console.WriteLine("OCR differences in subtitle area={0}, outside={1}, fixture foreground={2}, glyph mask present={3}",
                                residual,ChangedPixels(frame,clean,area,area)-residual,GetForegroundWindow()==form.Handle,overlay.VisibleMask!=null);
                        }
                        Check(cleanLines.Select(l=>l.Text).SequenceEqual(lines.Select(l=>l.Text)) && overlay.Displayed,
                            "private OCR frame contains only original text while subtitle stays visible");
                        cfg.Placement="inline";
                        overlay.DrawLines(area,lines,sampleTranslations,cfg); Native.DwmFlush();
                        var originalBounds = lines[0].Bounds; originalBounds.Offset(area.Location);
                        Check(overlay.Bounds==originalBounds && overlay.CoversSource &&
                            ChangedPixels(frame,Frame.Capture(area),area,originalBounds)>40,"inline caption stays inside original text");
                        Check(frame.SameImage(overlay.CaptureBehindCaptions(area)),"private capture reads through an opaque inline caption");
                        var hoverAt=new Point(originalBounds.Left+3,originalBounds.Top+3);
                        Check(!overlay.UpdateHover(hoverAt),"passing pointer does not hide a caption instantly");
                        await Task.Delay(300);
                        Check(overlay.UpdateHover(hoverAt),"hover dwell triggers a redraw");
                        overlay.DrawLines(area,lines,sampleTranslations,cfg); Native.DwmFlush();
                        Check(!overlay.Displayed && frame.SameImage(Frame.Capture(area)),"hover reveals the underlying original");
                        Check(overlay.UpdateHover(new Point(area.Right,area.Bottom)),"leaving a hidden caption restores it");
                        overlay.DrawLines(area,lines,sampleTranslations,cfg); Native.DwmFlush();
                        Check(overlay.Displayed && overlay.Bounds==originalBounds,"hover restore keeps original placement");
                        form.BackgroundImage=null; form.Refresh(); Native.DwmFlush();
                        Check(!frame.SameImage(overlay.CaptureBehindCaptions(area)),"private capture sees changes behind the inline caption");
                        form.BackgroundImage=bitmap; form.Refresh(); Native.DwmFlush();
                        cfg.Placement="game";
                        overlay.DrawLines(area,lines,sampleTranslations,cfg); Native.DwmFlush();
                        var gameBox=overlay.Bounds;
                        Check(overlay.Displayed && overlay.CoversSource && area.Contains(gameBox) &&
                            Math.Abs(gameBox.Left+gameBox.Right-area.Left-area.Right)<=1 &&
                            ChangedPixels(frame,Frame.Capture(area),area,gameBox)>100,"game dialogue is centered and visible in shared captures");
                        Check(frame.SameImage(overlay.CaptureBehindCaptions(area)),"game panel excluded from private OCR");
                        cfg.Placement="below"; cfg.CaptionBackground="panel";
                        overlay.DrawLines(area,lines,sampleTranslations,cfg); Native.DwmFlush();
                        Check(overlay.CoversSource && overlay.VisibleMask==null && frame.SameImage(overlay.CaptureBehindCaptions(area)),
                            "floating background uses private capture");
                        cfg.CaptionBackground="auto";
                        var dark=new Frame { Width=area.Width,Height=area.Height,ScaleX=1,ScaleY=1,Pixels=new byte[area.Width*area.Height*4] };
                        var light=new Frame { Width=area.Width,Height=area.Height,ScaleX=1,ScaleY=1,
                            Pixels=Enumerable.Repeat((byte)255,dark.Pixels.Length).ToArray() };
                        var single=new[]{WebRow("Sample",30,25,120)};
                        var translated=new Dictionary<string,string> {{"Sample","测试"}};
                        overlay.DrawLines(area,single,translated,cfg,dark);
                        Check(overlay.CoversSource && !overlay.BackgroundChanged(dark,area) && overlay.BackgroundChanged(light,area),
                            "switch background when only destination contrast changes");
                        var stable=overlay.Bounds;
                        overlay.DrawLines(area,single,translated,cfg,light);
                        Check(!overlay.CoversSource && overlay.Bounds==stable,"removing a panel does not shift the caption");
                        cfg.Placement="auto";
                        cfg.CaptureSubtitles = false;
                        overlay.DrawLines(area,lines,sampleTranslations,cfg); Native.DwmFlush(); await Task.Delay(100);
                        Check(overlay.VisibleMask==null && overlay.CaptureExcluded,"switching off reapplies Windows capture exclusion");
                        Check(ChangedPixels(frame,Frame.Capture(area),area,subtitle)==0,"capture excludes the subtitle strokes again");
                        cfg.CaptureSubtitles = true;
                        overlay.Dismiss();
                        form.Activate(); form.Refresh(); Native.DwmFlush();
                        await WaitFor(()=>!tracked.Area().IsEmpty,"target ready for live capture");
                        var session = new Session(cfg,area,overlay,delegate {},null,null,tracked);
                        var run = session.Run();
                        for (int i = 0; i < 100 && !overlay.Displayed && !run.IsCompleted; i++) await Task.Delay(100);
                        bool visible = overlay.Displayed;
                        if (run.IsFaulted) await run;
                        Check(visible,"first live caption, "+session.Stats.Frames+" frames, foreground="+!tracked.Area().IsEmpty);
                        form.BackgroundImage = null; form.BackColor = Color.White; form.Refresh();
                        for (int i = 0; i < 50 && overlay.Displayed && !run.IsCompleted; i++) await Task.Delay(100);
                        Check(visible && !overlay.Displayed,"stale subtitles clear when source text disappears");
                        form.BackgroundImage = bitmap; form.Refresh();
                        for (int i = 0; i < 50 && !overlay.Displayed && !run.IsCompleted; i++) await Task.Delay(100);
                        Check(overlay.Displayed,"cached translation reappears with source text");
                        using (var other=new Form { Text="Focus test",TopMost=true }) {
                            other.Show(); other.Activate();
                            var otherTarget=new WindowTarget(other.Handle,other.Text);
                            await WaitFor(()=>tracked.Area().IsEmpty && !overlay.Displayed,"focus loss suspends window capture");
                            other.Close();
                            Check(otherTarget.Closed,"destroyed target is detected");
                        }
                        form.Activate();
                        await WaitFor(()=>overlay.Displayed,"foreground window resumes with cached captions");
                        form.WindowState=FormWindowState.Minimized;
                        await WaitFor(()=>tracked.Area().IsEmpty && !overlay.Displayed,"minimized target hides captions");
                        form.WindowState=FormWindowState.Normal; form.Activate();
                        await WaitFor(()=>overlay.Displayed,"restoring target resumes captions");
                        var warm=session.TakeIdle();
                        session.Stop();
                        try { await run; } catch (OperationCanceledException) {}
                        Check(visible && !overlay.Displayed,"live local session starts, renders and pauses");
                        using (warm) {
                            Check(warm!=null && session.Stats.Frames>0 && session.Stats.Recognized>0,"pause retains idle worker and frame metrics");
                            Check((await warm.Translate(new[]{"Read this message"},CancellationToken.None)).Length==1,"retained model translates after pause");
                        }
                        using (var manager=new ModelManager(cfg.LocalModel==Config.Opus ? "opus" : "m2m100")) {
                            manager.Show(form); await Task.Delay(100);
                            var verify=Descendants(manager).OfType<Button>().Single(b=>b.Text==Ui.T("仅校验","Verify only"));
                            verify.PerformClick();
                            await WaitFor(()=>verify.Enabled && Descendants(manager).OfType<Label>().Any(l=>l.Text==Ui.T("校验通过","Verification passed")),
                                "model manager verifies installed files offline");
                            manager.Close();
                        }
                        using (var serif = new SourceFont { Family = "Times New Roman", Style = FontStyle.Bold }.ForText("Hello","Microsoft YaHei UI",18))
                            Check(serif.Name == "Times New Roman" && serif.Bold,"supported source font and weight");
                        using (var cjk = new SourceFont { Family = "Consolas", Style = FontStyle.Bold }.ForText("翻译","Microsoft YaHei UI",18))
                            Check(cjk.Name != "Consolas" && cjk.Bold,"missing glyphs fall back to Chinese font");
                        using (var selection = new Selection(area)) {
                            selection.Show(form); await Task.Delay(80);
                            var insideBox = selection.PointToClient(new Point(area.X+50,area.Y+50));
                            Drag(selection,insideBox,new Point(insideBox.X+30,insideBox.Y+20));
                            var moved = selection.SelectedArea;
                            Check(moved.X == area.X+30 && moved.Y == area.Y+20 && moved.Size==area.Size,"move saved selection in desktop coordinates");
                            var corner = selection.PointToClient(new Point(moved.Right,moved.Bottom));
                            Drag(selection,corner,new Point(corner.X-20,corner.Y-10));
                            Check(selection.SelectedArea.Size == new Size(area.Width-20,area.Height-10),"resize saved selection by its corner");
                            selection.Close();
                        }
                        Config chosen = null;
                        using (var settings = new Settings(cfg,updated => { chosen = updated; return null; })) {
                            settings.Show(form); await Task.Delay(100);
                            var tabs = Descendants(settings).OfType<TabControl>().Single();
                            Check(tabs.SelectedIndex == 0 && tabs.SelectedTab.Text == "常规","settings open on General as the first tab");
                            var tablePanel = Descendants(settings).OfType<TranslationTablePanel>().Single();
                            tabs.SelectedTab = (TabPage)tablePanel.Parent;
                            tablePanel.SetTable(TranslationTable.Parse("game.csv",TranslationTable.Template));
                            Check(Descendants(tablePanel).OfType<ListView>().Single().Items.Count==3 && cfg.Table==null,
                                "preview table without changing active settings");
                            tabs.SelectedTab = tabs.TabPages.Cast<TabPage>().Single(p=>p.Text=="翻译引擎");
                            var selects = Descendants(settings).OfType<ComboBox>().ToList();
                            var provider = selects.Single(c => c.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Key=="deepl"));
                            var ocrEngine = selects.Single(c => c.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Key=="windows"));
                            var ocrLanguage = selects.Single(c => c.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Value.Contains("中英混排")));
                            Ui.Select(ocrEngine,"local");
                            Check(!ocrLanguage.Enabled,"local OCR uses its own multilingual recognizer");
                            Ui.Select(ocrEngine,"windows");
                            Check(ocrLanguage.Enabled,"Windows OCR language selector restored");
                            var closeAction = selects.Single(c => c.Items.OfType<KeyValuePair<string,string>>().Any(p => p.Key=="tray"));
                            Check(Ui.Value(closeAction)=="exit","settings show the default close action");
                            Ui.Select(closeAction,"tray");
                            var models = selects.Single(c => c.Items.OfType<KeyValuePair<string,string>>().Any(p => p.Key==Config.M2M));
                            var grid = (TableLayoutPanel)provider.Parent;
                            var source = (ComboBox)grid.GetControlFromPosition(1,1);
                            var target = (ComboBox)grid.GetControlFromPosition(1,2);
                            Check(models.Visible && Ui.Value(models)==cfg.LocalModel,"selected local model shown in settings");
                            var mode=selects.Single(c=>c.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Key=="balanced"));
                            Check(mode.Visible && Ui.Value(mode)=="balanced","default local decoding mode");
                            Ui.Select(mode,"fast");
                            Check(!Descendants(settings).OfType<Button>().Single(b => b.Text=="测试连接").Visible,"offline settings hide the API test");
                            var boxes = Descendants(settings).OfType<CheckBox>().ToList();
                            var capture = boxes.Single(b => b.Text=="截图和录屏包含译文");
                            var place=selects.Single(c=>c.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Key=="game"));
                            var background=selects.Single(c=>c.Items.OfType<KeyValuePair<string,string>>().Any(p=>p.Key=="outline"));
                            var reveal=boxes.Single(b=>b.Text.Contains("悬停"));
                            Ui.Select(background,"panel"); Ui.Select(place,"game");
                            Check(reveal.Checked && !background.Enabled,"game style takes precedence over floating backgrounds");
                            reveal.Checked=false;
                            var skip = boxes.Single(b => b.Text=="跳过已是目标语言的文字");
                            Check(capture.Checked==cfg.CaptureSubtitles && skip.Checked==cfg.SkipTargetLanguage,"switches show current values");
                            capture.Checked = !cfg.CaptureSubtitles; skip.Checked = !cfg.SkipTargetLanguage;
                            Ui.Select(models,Config.Opus);
                            Ui.Select(provider,"chat");
                            Check(Descendants(settings).OfType<TextBox>().Any(t => t.Visible && t.Text.Contains("/v1/chat/completions")),"model API settings are reachable");
                            await CheckConnectionButton(settings,false);
                            Ui.Select(provider,"deepl");
                            Check(Descendants(settings).OfType<TextBox>().Any(t => t.Visible && t.Text.Contains("/v2/translate")),"DeepL settings are reachable");
                            await CheckConnectionButton(settings,true);
                            await CheckConnectionButton(settings,true,true);
                            Check(chosen == null && cfg.Provider=="local","testing draft credentials does not apply settings");
                            Ui.Select(provider,"local");
                            Check(!source.Enabled && !target.Enabled && Ui.Value(source)=="EN" && Ui.Value(target)=="ZH-HANS",
                                "OPUS shows its fixed language pair");
                            Ui.Select(models,Config.M2M); Ui.Select(source,"JA"); Ui.Select(target,"EN");
                            Ui.Select(models,Config.Opus); Ui.Select(models,Config.M2M);
                            Check(source.Enabled && target.Enabled && Ui.Value(source)=="JA" && Ui.Value(target)=="EN",
                                "M2M restores the chosen languages after browsing OPUS");
                            bool localOcrInstalled = File.Exists(Path.Combine(Config.Root,"models","pp-ocrv5-mobile","ch_PP-OCRv5_rec_mobile.onnx")) &&
                                File.Exists(Path.Combine(Config.Root,"models","pp-ocrv5-mobile","ch_PP-OCRv5_det_mobile.onnx"));
                            if (localOcrInstalled) Ui.Select(ocrEngine,"local");
                            Descendants(settings).OfType<Button>().Single(b => b.Text=="保存").PerformClick();
                            Check(chosen != null && chosen.LocalModel==Config.M2M && chosen.SourceLanguage=="JA" && chosen.Target=="EN",
                                "settings save both translation languages and the selected model");
                            Check(chosen.UseLocalOcr==localOcrInstalled,"save the selected OCR engine");
                            Check(chosen.TranslationMode=="fast" && cfg.TranslationMode=="balanced","save mode without mutating prior settings");
                            Check(chosen.Placement=="game" && chosen.CaptionBackground=="panel" && !chosen.HoverOriginal,
                                "save game, floating background and hover preferences");
                            Check(chosen.UseTranslationTable && chosen.Table.Lookup("Continue")=="继续游戏","save the imported table");
                            Check(chosen.CloseToTray && !cfg.CloseToTray,"saving applies the selected close action to the new configuration");
                            Check(chosen.CaptureSubtitles!=cfg.CaptureSubtitles && chosen.SkipTargetLanguage!=cfg.SkipTargetLanguage,
                                "saved capture and language preferences");
                        }
                        var hotkeys = new Hotkeys(form.Handle);
                        try {
                            var hotConfig = new Config { ToggleKey="Ctrl+Alt+F9",PanelKey="Ctrl+Alt+F10" };
                            hotkeys.Bind(hotConfig);
                            Check(!Native.RegisterHotKey(form.Handle,12,0x4003,(uint)Keys.F9),"global hotkey conflict detected by Windows");
                            hotkeys.Bind(new Config { ToggleKey="",PanelKey="" });
                            Check(Native.RegisterHotKey(form.Handle,12,0x4003,(uint)Keys.F9),"reconfigured hotkey released");
                        } finally { Native.UnregisterHotKey(form.Handle,12); hotkeys.Clear(); }
                        using (var main = new MainWindow(new Config { ToggleKey="",PanelKey="",FullScreen=false,
                                Interval=250,LocalModel=Config.Opus,CloseToTray=true,
                                Area=new[]{area.X,area.Y,area.Width,area.Height} })) {
                            main.Show(); await Task.Delay(100);
                            var fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                            var subtitles = (Overlay)typeof(MainWindow).GetField("overlay",fields).GetValue(main);
                            var tray = (NotifyIcon)typeof(MainWindow).GetField("tray",fields).GetValue(main);
                            var toggle = Descendants(main).OfType<Button>().Single(b => b.Visible && b.Text=="开始翻译");
                            Check(main.ShowInTaskbar,"taskbar control panel starts");
                            toggle.PerformClick();
                            await WaitFor(() => subtitles.Displayed,"translations appear before restoring the control panel");
                            Check(main.WindowState == FormWindowState.Minimized && toggle.Text=="暂停翻译","normal start button activates background translation");
                            main.WindowState = FormWindowState.Normal;
                            Check(!subtitles.Displayed,"restoring from the taskbar immediately hides existing subtitles");
                            form.BackgroundImage = null; form.Refresh(); await Task.Delay(800);
                            form.BackgroundImage = bitmap; form.Refresh(); await Task.Delay(1200);
                            Check(!subtitles.Displayed && toggle.Text=="暂停翻译","later OCR and cached results stay hidden under the control panel");
                            main.Close();
                            Check(!main.IsDisposed && !main.Visible && tray.Visible,"close to tray keeps the application running");
                            await WaitFor(() => subtitles.Displayed,"ongoing translations resume in the tray");
                            Native.PostMessage(main.Handle,MainWindow.OpenPanelMessage,IntPtr.Zero,IntPtr.Zero);
                            await WaitFor(() => main.Visible && !subtitles.Displayed,"reopening the running app restores a clean control panel");
                            main.WindowState = FormWindowState.Minimized;
                            await WaitFor(() => subtitles.Displayed,"minimizing restores cached subtitles on the same frame");
                            main.BeginInvoke(new Action(() => tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(i => i.Text=="设置…").PerformClick()));
                            await WaitFor(() => Application.OpenForms.OfType<Settings>().Any(),"settings open from the tray during translation");
                            Check(!subtitles.Displayed,"settings hide active subtitles");
                            Application.OpenForms.OfType<Settings>().Single().Close();
                            await WaitFor(() => subtitles.Displayed,"translation resumes after closing settings");
                            main.WindowState = FormWindowState.Normal; toggle.PerformClick();
                            Check(toggle.Text=="开始翻译","taskbar control panel pauses translation");
                            main.Close();
                            tray.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(i => i.Text=="退出屏译").PerformClick();
                            Check(main.IsDisposed && !subtitles.Displayed,"explicit tray exit closes the hidden application");
                        }
                        using (var main = new MainWindow(new Config { ToggleKey="",PanelKey="" })) {
                            main.Show(); main.Close();
                            Check(main.IsDisposed,"default close action exits the application");
                        }
                    } catch (Exception ex) { failure = ex; }
                    finally { form.Close(); }
                };
                Application.Run(form);
            }
            if (failure != null) throw failure;
        }
        static IEnumerable<Control> Descendants(Control c) {
            foreach (Control child in c.Controls) { yield return child; foreach (var next in Descendants(child)) yield return next; }
        }
        static async Task WaitFor(Func<bool> condition,string what) {
            for (int i=0;i<200 && !condition();i++) await Task.Delay(100);
            Check(condition(),what);
        }
        static int ChangedPixels(Frame first,Frame second,Rectangle area,Rectangle region) {
            int count = 0;
            for (int y=region.Top;y<region.Bottom;y++) for (int x=region.Left;x<region.Right;x++) {
                int p = 4*((y-area.Top)*first.Width+x-area.Left);
                if (Math.Abs(second.Pixels[p]-first.Pixels[p])>20 || Math.Abs(second.Pixels[p+1]-first.Pixels[p+1])>20 ||
                    Math.Abs(second.Pixels[p+2]-first.Pixels[p+2])>20) count++;
            }
            return count;
        }
        static void Drag(Selection editor,Point from,Point to) {
            var flags = System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
            foreach (string name in new[]{"OnMouseDown","OnMouseMove","OnMouseUp"}) {
                var point = name == "OnMouseDown" ? from : to;
                typeof(Selection).GetMethod(name,flags).Invoke(editor,new object[]{
                    new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)});
            }
        }
    }
}
