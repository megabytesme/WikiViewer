using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json;
using WikiViewer.Core.Interfaces;
using WikiViewer.Core.Models;
using Windows.Foundation.Collections;

namespace WikiViewer.Uwp.Services.Browser
{
    public sealed class ExternalWebView2ApiWorker : IApiWorker
    {
        private readonly string _sessionId = Guid.NewGuid().ToString("N");
        private bool _disposed;

        public bool IsInitialized { get; private set; }
        public WikiInstance WikiContext { get; set; }

        public async Task InitializeAsync(string baseUrl)
        {
            if (IsInitialized) return;

            var created = await WebView2HostBridge.SendAsync(new ValueSet
            {
                { "cmd", "createSession" },
                { "sessionId", _sessionId }
            });
            if (created == null || !(created.TryGetValue("ok", out var ok) && ok is bool b && b))
                throw new InvalidOperationException("External WebView2 host session could not be created.");

            var nav = await WebView2HostBridge.SendAsync(new ValueSet
            {
                { "cmd", "navigate" },
                { "sessionId", _sessionId },
                { "url", baseUrl }
            });
            if (nav == null || !(nav.TryGetValue("ok", out var navOk) && navOk is bool nb && nb))
                throw new InvalidOperationException($"WebView2 host failed to navigate to {baseUrl}.");

            IsInitialized = true;
        }

        public async Task<string> GetJsonFromApiAsync(string url)
        {
            string script =
                $"(async () => {{ const r = await fetch({JsonConvert.SerializeObject(url)}, {{ credentials: 'include' }}); return await r.text(); }})()";
            return await EvalStringAsync(script);
        }

        public async Task<string> PostAndGetJsonFromApiAsync(string url, Dictionary<string, string> postData)
        {
            var bodyParts = new List<string>();
            if (postData != null)
            {
                foreach (var kvp in postData)
                {
                    bodyParts.Add($"{Uri.EscapeDataString(kvp.Key ?? string.Empty)}={Uri.EscapeDataString(kvp.Value ?? string.Empty)}");
                }
            }
            string formBody = string.Join("&", bodyParts);
            string script =
                $"(async () => {{ const r = await fetch({JsonConvert.SerializeObject(url)}, {{ method: 'POST', credentials: 'include', headers: {{ 'Content-Type': 'application/x-www-form-urlencoded' }}, body: {JsonConvert.SerializeObject(formBody)} }}); return await r.text(); }})()";
            return await EvalStringAsync(script);
        }

        public async Task<string> GetRawHtmlFromUrlAsync(string url)
        {
            var nav = await WebView2HostBridge.SendAsync(new ValueSet
            {
                { "cmd", "navigate" },
                { "sessionId", _sessionId },
                { "url", url }
            });
            if (nav != null && nav.TryGetValue("htmlJson", out var htmlJsonObj) && htmlJsonObj is string htmlJson)
            {
                try { return JsonConvert.DeserializeObject<string>(htmlJson); }
                catch { return htmlJson; }
            }
            return string.Empty;
        }

        public async Task<byte[]> GetRawBytesFromUrlAsync(string url)
        {
            string script =
                $"(async () => {{ const r = await fetch({JsonConvert.SerializeObject(url)}, {{ credentials: 'include' }}); const buf = await r.arrayBuffer(); let bin = ''; const bytes = new Uint8Array(buf); for (let i = 0; i < bytes.length; i++) bin += String.fromCharCode(bytes[i]); return btoa(bin); }})()";
            string base64 = await EvalStringAsync(script);
            return string.IsNullOrEmpty(base64) ? Array.Empty<byte>() : Convert.FromBase64String(base64);
        }

        public Task CopyApiCookiesFromAsync(IApiWorker source) => Task.CompletedTask;

        private async Task<string> EvalStringAsync(string script)
        {
            var res = await WebView2HostBridge.SendAsync(new ValueSet
            {
                { "cmd", "eval" },
                { "sessionId", _sessionId },
                { "script", script }
            });
            if (res != null && res.TryGetValue("resultJson", out var jsonObj) && jsonObj is string json)
            {
                try { return JsonConvert.DeserializeObject<string>(json); }
                catch { return json; }
            }
            return string.Empty;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _ = WebView2HostBridge.SendAsync(new ValueSet
            {
                { "cmd", "closeSession" },
                { "sessionId", _sessionId }
            });
        }
    }
}
