using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ScreenLingo {
    internal static class Updates {
        public const string Releases = "https://github.com/MadridWen/ScreenLingo/releases";
        public static readonly string Current = Application.ProductVersion;
        static readonly HttpClient Client = new HttpClient { Timeout=TimeSpan.FromSeconds(12), MaxResponseContentBufferSize=2*1024*1024 };
        internal class Release {
            public string tag_name { get; set; }
            public bool draft { get; set; }
        }

        // This repository publishes pre-releases, which /releases/latest omits.
        static Version Parse(string value) {
            var m = Regex.Match(value ?? "",@"^v?(\d{1,6})\.(\d{1,6})\.(\d{1,6})(?:-(alpha|beta|rc)\.(\d{1,6}))?$");
            if (!m.Success) return null;
            int stage = Array.IndexOf(new[]{"alpha","beta","rc",""},m.Groups[4].Value);
            return new Version(Int32.Parse(m.Groups[1].Value),Int32.Parse(m.Groups[2].Value),Int32.Parse(m.Groups[3].Value),
                stage*1000000 + (m.Groups[5].Success ? Int32.Parse(m.Groups[5].Value) : 0));
        }
        internal static string Newer(string current, string json) {
            var releases = new JavaScriptSerializer().Deserialize<Release[]>(json);
            var baseline = Parse(current);
            if (baseline == null || releases == null) throw new FormatException();
            return releases.Where(r=>r!=null && !r.draft)
                .Select(r=>new { tag=r.tag_name, version=Parse(r.tag_name) })
                .Where(r=>r.version!=null && r.version>baseline)
                .OrderByDescending(r=>r.version).Select(r=>r.tag).FirstOrDefault();
        }
        public static async Task<string> Check() {
            using (var request = new HttpRequestMessage(HttpMethod.Get,
                    "https://api.github.com/repos/MadridWen/ScreenLingo/releases?per_page=20")) {
                request.Headers.UserAgent.ParseAdd("ScreenLingo/"+Current);
                using (var response = await Client.SendAsync(request)) {
                    response.EnsureSuccessStatusCode();
                    return Newer(Current,await response.Content.ReadAsStringAsync());
                }
            }
        }
    }
}
