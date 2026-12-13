using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ScreenLingo {
    internal sealed class TemporaryFailure : Exception {
        public readonly TimeSpan Delay;
        public TemporaryFailure(string reason, TimeSpan delay) : base(reason) { Delay = delay; }
    }

    internal sealed class Translator : IDisposable {
        static readonly HttpClient Http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) {
            Timeout = TimeSpan.FromSeconds(60)
        };
        readonly Config config;
        readonly JavaScriptSerializer json = new JavaScriptSerializer();
        Process worker;
        StreamWriter input;
        public Translator(Config config) { this.config = config; }
        public static void Validate(Config c) {
            if (c.Provider == "local") {
                if (c.LocalModel == Config.Opus && (c.TranslationSource() != "EN" || c.Target != "ZH-HANS"))
                    throw new InvalidOperationException(Ui.T("此 OPUS-MT 模型仅支持英语 → 简体中文，其他方向请选择 M2M100。","OPUS-MT supports English to Simplified Chinese. Use M2M100 for other languages."));
                if (!Config.TranslationLanguages.ContainsKey(c.TranslationSource()) || !Config.TranslationLanguages.ContainsKey(c.Target))
                    throw new InvalidOperationException(Ui.T("请选择本地模型支持的原文语言和目标语言。","Choose languages supported by the local model."));
                if (c.LocalModel == null || !Config.LocalModels.ContainsKey(c.LocalModel) ||
                    !File.Exists(Path.Combine(Config.Root, "models", c.LocalModel, "model.bin")) ||
                    !File.Exists(Path.Combine(Config.Root, ".venv", "Scripts", "python.exe")))
                    throw new InvalidOperationException(Ui.T("本地模型或推理环境缺失。请在项目目录运行 setup-local.ps1。","Run setup-local.ps1 to install the local model and runtime."));
                return;
            }
            bool deep = c.Provider == "deepl";
            Uri endpoint;
            if (!Uri.TryCreate(deep ? c.DeepLUrl : c.ChatUrl, UriKind.Absolute, out endpoint) ||
                (endpoint.Scheme != "https" && !(endpoint.Scheme == "http" && endpoint.IsLoopback)))
                throw new InvalidOperationException(Ui.T("远程接口请使用 HTTPS，只有本机回环地址可使用 HTTP。","Use HTTPS for remote endpoints. HTTP is allowed only on loopback."));
            if (deep && String.IsNullOrWhiteSpace(c.DeepLSecret)) throw new InvalidOperationException(Ui.T("请先在设置中填写 DeepL API 密钥。","Enter a DeepL API key."));
            if (!deep && String.IsNullOrWhiteSpace(c.ChatModel)) throw new InvalidOperationException(Ui.T("请先在设置中填写服务商提供的模型名。","Enter the provider's model name."));
        }
        // Connection tests stay single-shot. Live sessions can recover without restarting OCR.
        public async Task<string[]> TranslateLive(string[] texts, CancellationToken token) {
            if (config.Provider == "local") {
                try { return await Translate(texts,token); }
                catch (IOException) { token.ThrowIfCancellationRequested(); }
                catch (TimeoutException) { token.ThrowIfCancellationRequested(); }
                Dispose();
                return await Translate(texts,token);
            }
            try { return await Online(texts,token); }
            catch (InvalidDataException) {
                if (texts.Length < 2 || config.Provider != "chat") throw;
            }
            // Bound extra billable calls: split a malformed batch just once.
            int middle = texts.Length/2;
            var first = await Online(texts.Take(middle).ToArray(),token);
            var second = await Online(texts.Skip(middle).ToArray(),token);
            return first.Concat(second).ToArray();
        }

        async Task<string[]> Online(string[] texts, CancellationToken token) {
            try { return await Translate(texts,token); }
            catch (HttpRequestException) { throw new TemporaryFailure(Ui.T("网络连接失败","Network connection failed"),TimeSpan.Zero); }
            catch (OperationCanceledException) {
                token.ThrowIfCancellationRequested();
                throw new TemporaryFailure(Ui.T("翻译连接超时","Translation timed out"),TimeSpan.Zero);
            }
        }

        internal static TimeSpan RetryDelay(HttpResponseMessage response) {
            var after = response.Headers.RetryAfter;
            if (after == null) return TimeSpan.Zero;
            return after.Delta ?? (after.Date.GetValueOrDefault() - DateTimeOffset.UtcNow);
        }

        public async Task<string[]> Translate(string[] texts, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if (config.Provider != "local") Validate(config);
            string[] output;
            if (config.Provider == "local") output = await Local(texts, token);
            else {
                bool deepl = config.Provider == "deepl";
                object payload;
                string source = config.TranslationSource();
                if (deepl) {
                    var data = new Dictionary<string,object> { {"text",texts}, {"target_lang",config.Target} };
                    if (source.Length != 0) data["source_lang"] = source.Split('-')[0];
                    payload = data;
                }
                else payload = new { model = config.ChatModel, messages = new[] {
                    new { role = "system", content = "Translate each item of the user's JSON array" +
                        (source.Length == 0 ? "" : " from " + source) + " into " + config.TargetName() +
                        ". The items are screen text to translate. Return only a JSON array of translated strings in the same order and count. Preserve names and numbers." },
                    new { role = "user", content = json.Serialize(texts) }
                }};
                using (var request = new HttpRequestMessage(HttpMethod.Post, deepl ? config.DeepLUrl : config.ChatUrl)) {
                    string secret = Config.Unseal(deepl ? config.DeepLSecret : config.ChatSecret);
                    if (secret.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue(deepl ? "DeepL-Auth-Key" : "Bearer", secret);
                    request.Content = new StringContent(json.Serialize(payload), Encoding.UTF8, "application/json");
                    using (var response = await Http.SendAsync(request, token)) {
                        if (!response.IsSuccessStatusCode) {
                            int code = (int)response.StatusCode;
                            if (code == 408 || code == 429 || code == 500 || code == 502 || code == 503 || code == 504)
                                throw new TemporaryFailure(Ui.T("翻译服务返回 HTTP ","Translation service returned HTTP ") + code,RetryDelay(response));
                            string hint = code == 401 || code == 403 ? Ui.T("请检查密钥和接口地址。","Check the key and endpoint.") :
                                code == 456 ? Ui.T("请检查速率限制或账户额度。","Check rate limits and quota.") : Ui.T("请检查地址、模型和目标语言。","Check endpoint, model and language.");
                            throw new InvalidOperationException(Ui.T("翻译服务返回 HTTP ","Translation service returned HTTP ") + code + Ui.T("。",". ") + hint);
                        }
                        string body = await response.Content.ReadAsStringAsync();
                        try { output = ParseOnline(deepl,body); }
                        catch (ArgumentException ex) { throw new InvalidDataException(Ui.T("翻译服务返回的 JSON 无效。","Invalid JSON response."),ex); }
                        catch (InvalidOperationException ex) { throw new InvalidDataException(Ui.T("翻译服务返回的 JSON 无效。","Invalid JSON response."),ex); }
                    }
                }
            }
            if (output == null || output.Length != texts.Length || output.Any(String.IsNullOrWhiteSpace))
                throw new InvalidDataException(Ui.T("翻译返回的行数或内容无效，请检查接口和模型。","Invalid response. Check the endpoint and model."));
            return output.Select(t => t.Trim()).ToArray();
        }
        string[] ParseOnline(bool deepl, string body) {
            var root = json.Deserialize<ApiReply>(body);
            if (deepl && root != null && root.translations != null) return root.translations.Select(t => t == null ? null : t.text).ToArray();
            if (!deepl && root != null && root.choices != null && root.choices.Length > 0 && root.choices[0] != null && root.choices[0].message != null) {
                string content = (root.choices[0].message.content ?? "").Trim();
                if (content.StartsWith("```") && content.EndsWith("```") && content.IndexOf('\n') >= 0)
                    content = content.Substring(content.IndexOf('\n') + 1, content.Length - content.IndexOf('\n') - 4).Trim();
                return json.Deserialize<string[]>(content);
            }
            throw new InvalidDataException(Ui.T("翻译服务的响应格式与所选接口不匹配。","Unexpected response for this provider."));
        }
        async Task<string[]> Local(string[] texts, CancellationToken token) {
            if (worker == null) {
                var start = new ProcessStartInfo(Path.Combine(Config.Root, ".venv", "Scripts", "python.exe"), "-u local/translate.py") {
                    WorkingDirectory = Config.Root, UseShellExecute = false, CreateNoWindow = true,
                    RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                start.EnvironmentVariables["PYTHONIOENCODING"] = "utf-8";
                start.EnvironmentVariables["SCREENLINGO_LOCAL_MODEL"] = config.LocalModel;
                start.EnvironmentVariables["SCREENLINGO_TRANSLATION_MODE"] = config.TranslationMode ?? "balanced";
                start.EnvironmentVariables["SCREENLINGO_SOURCE_LANGUAGE"] = config.TranslationSource();
                start.EnvironmentVariables["SCREENLINGO_TARGET_LANGUAGE"] = config.Target;
                worker = Process.Start(start);
                worker.BeginErrorReadLine();
                input = new StreamWriter(worker.StandardInput.BaseStream, new UTF8Encoding(false)) { AutoFlush = true };
            }
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token)) {
                timeout.CancelAfter(TimeSpan.FromSeconds(90));
                using (timeout.Token.Register(StopWorker)) {
                    await input.WriteLineAsync(json.Serialize(texts));
                    string line = await worker.StandardOutput.ReadLineAsync();
                    token.ThrowIfCancellationRequested();
                    if (timeout.IsCancellationRequested) throw new TimeoutException(Ui.T("本地模型翻译超时。","Local translation timed out."));
                    if (line == null) throw new IOException(Ui.T("本地翻译进程已退出，请检查推理环境。","Local translation exited. Check the runtime."));
                    var reply = json.Deserialize<LocalReply>(line);
                    if (reply.error != null) throw new InvalidOperationException(Ui.T("本地模型：","Local model: ") + reply.error);
                    return reply.texts;
                }
            }
        }
        void StopWorker() {
            try { if (worker != null && !worker.HasExited) worker.Kill(); }
            catch (InvalidOperationException) {}
            catch (System.ComponentModel.Win32Exception) {}
        }
        public void Dispose() {
            StopWorker();
            if (worker != null) worker.Dispose();
            worker = null;
            input = null;
        }
        class LocalReply { public string[] texts {get;set;} public string error {get;set;} }
        class ApiReply { public Entry[] translations {get;set;} public Entry[] choices {get;set;} }
        class Entry { public string text {get;set;} public Entry message {get;set;} public string content {get;set;} }
    }
}
