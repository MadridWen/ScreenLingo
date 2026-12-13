using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace ScreenLingo {
    // Deliberate allowlist: profiles cannot change provider, credentials, capture
    // permissions, startup behaviour or the global translation table.
    internal sealed class AppProfile {
        public string Source { get; set; }
        public string Target { get; set; }
        public string Model { get; set; }
        public string Mode { get; set; }
        public bool SkipTarget { get; set; }
        public bool LocalOcr { get; set; }
        public string OcrLanguage { get; set; }
        public int Interval { get; set; }
        public string Placement { get; set; }
        public string Background { get; set; }
        public bool? HoverOriginal { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public string Font { get; set; }
        public int Size { get; set; }
        public bool MatchFont { get; set; }
        public bool MatchColor { get; set; }

        internal static string Key(string path,string provider) {
            using (var sha=SHA256.Create())
                return provider+"-"+BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(path.ToUpperInvariant()))).Replace("-","");
        }
        internal static Config Update(Config global,string key,Config value) {
            var next=global.Copy();
            next.Profiles=global.Profiles==null ? new Dictionary<string,AppProfile>() :
                new Dictionary<string,AppProfile>(global.Profiles);
            if (value==null) next.Profiles.Remove(key);
            else next.Profiles[key]=new AppProfile {
                Source=value.SourceLanguage,Target=value.Target,Model=value.LocalModel,Mode=value.TranslationMode,
                SkipTarget=value.SkipTargetLanguage,LocalOcr=value.UseLocalOcr,OcrLanguage=value.OcrLanguage,
                Interval=value.Interval,Placement=value.Placement,X=value.OffsetX,Y=value.OffsetY,
                Background=value.CaptionBackground,HoverOriginal=value.HoverOriginal,
                Font=value.Typeface,Size=value.FontPixels,MatchFont=value.MatchFont,MatchColor=value.MatchColor
            };
            return next;
        }
        internal static Config Resolve(Config global,string key) {
            AppProfile p;
            if (key==null || global.Profiles==null || !global.Profiles.TryGetValue(key,out p) || p==null) return global;
            var c=global.Copy();
            c.SourceLanguage=p.Source; c.Target=p.Target; c.LocalModel=p.Model; c.TranslationMode=p.Mode;
            c.SkipTargetLanguage=p.SkipTarget; c.UseLocalOcr=p.LocalOcr; c.OcrLanguage=p.OcrLanguage;
            c.Interval=p.Interval; c.Placement=p.Placement; c.OffsetX=p.X; c.OffsetY=p.Y;
            c.CaptionBackground=p.Background ?? global.CaptionBackground;
            c.HoverOriginal=p.HoverOriginal ?? global.HoverOriginal;
            c.Typeface=p.Font; c.FontPixels=p.Size; c.MatchFont=p.MatchFont; c.MatchColor=p.MatchColor;
            return c;
        }
    }
}
