namespace ScreenLingo {
    internal sealed class SessionStats {
        public long Frames, Recognized, Hits, Misses, CaptureMs, OcrMs, TranslationMs, DrawMs;
        public int Interval;
        public long PartialFrames, Regions, Fallbacks, OcrPixels, FramePixels;
        public void RecordOcr(IncrementalOcr reader,Frame frame,long elapsed) {
            Recognized++; OcrMs=elapsed;
            if (reader.PartialRegions>0) PartialFrames++;
            if (reader.FellBack) Fallbacks++;
            Regions+=reader.PartialRegions;
            OcrPixels+=reader.ProcessedPixels;
            FramePixels+=frame.Pixels.Length/4;
        }
        public override string ToString() {
            return string.Format(Ui.T(
                "采样 {0} 帧，识别 {1} 帧，间隔 {2} ms\n缓存命中 {3} 段，未命中 {4} 段\n\n最近一次耗时（毫秒）\n截图  {5}     OCR（含比对）  {6}\n翻译批次  {7}     绘制  {8}",
                "{0} frames, {1} recognized, interval {2} ms\nCache hits {3}, misses {4}\n\nLatest timings (ms)\nCapture  {5}     OCR incl. diff  {6}\nTranslation batch  {7}     Draw  {8}"),
                Frames,Recognized,Interval,Hits,Misses,CaptureMs,OcrMs,TranslationMs,DrawMs)
                + string.Format(Ui.T(
                    "\n\n局部识别 {0} 帧，共 {1} 块，边缘回退 {2} 次\n送入 OCR 的像素量占整帧识别的 {3:0.#}%",
                    "\n\nPartial OCR on {0} frames ({1} regions), {2} edge retries\nOCR pixels vs. full frames: {3:0.#}%"),
                    PartialFrames,Regions,Fallbacks,FramePixels==0 ? 0 : 100.0*OcrPixels/FramePixels);
        }
    }
}
