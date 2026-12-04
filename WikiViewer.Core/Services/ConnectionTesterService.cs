using System;
using System.Diagnostics;
using System.Threading.Tasks;
using WikiViewer.Core.Enums;
using WikiViewer.Core.Interfaces;
using WikiViewer.Core.Models;

namespace WikiViewer.Core.Services
{
    public class ConnectionTestResult
    {
        public bool IsSuccess { get; set; }
        public ConnectionMethod Method { get; set; }
        public WikiPaths Paths { get; set; }
        public string ErrorMessage { get; set; }
        public bool IsIpBlocked { get; set; }
        public bool RequiresVerification { get; set; }
    }

    public static class ConnectionTesterService
    {
        private static readonly TimeSpan DetectionTimeout = TimeSpan.FromSeconds(45);
        private static readonly TimeSpan MethodTimeout = TimeSpan.FromSeconds(20);

        public static async Task<ConnectionTestResult> FindWorkingMethodAndPathsAsync(
            string baseUrl,
            IApiWorkerFactory factory
        )
        {
            var methodsToTest = new[]
            {
                ConnectionMethod.HttpClient,
                ConnectionMethod.WebView,
                ConnectionMethod.HttpClientProxy,
            };
            var stopwatch = Stopwatch.StartNew();
            bool timedOut = false;
            bool requiresVerification = false;
            string blockedMessage = null;

            foreach (var method in methodsToTest)
            {
                var remaining = DetectionTimeout - stopwatch.Elapsed;
                if (remaining <= TimeSpan.Zero) { timedOut = true; break; }
                if (blockedMessage != null && method == ConnectionMethod.WebView) continue;

                if (method == ConnectionMethod.HttpClientProxy)
                {
                    try { if (ResolverConfigurationService.Current?.Load() == null) continue; }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"[ConnectionTester] Resolver configuration unavailable: {ex.Message}");
                        continue;
                    }
                }

                Debug.WriteLine($"[ConnectionTester] Starting test for: {method}");
                try
                {
                    using (var worker = factory.CreateApiWorker(
                        new Models.WikiInstance { PreferredConnectionMethod = method }))
                    {
                        var timeout = remaining < MethodTimeout ? remaining : MethodTimeout;
                        var result = await NetworkOperationTimeout.RunAsync(async () =>
                        {
                            await worker.InitializeAsync(baseUrl);
                            var paths = await WikiPathDetectorService.DetectPathsAsync(baseUrl, worker);
                            if (!paths.WasDetectedSuccessfully)
                            {
                                Debug.WriteLine($"[ConnectionTester] FAILED (Path Detection): {method}");
                                return null;
                            }

                            if (!paths.ApiValidated)
                            {
                                var tempWikiForApiTest = new Models.WikiInstance
                                {
                                    BaseUrl = baseUrl,
                                    ScriptPath = paths.ScriptPath,
                                };
                                string testApiUrl =
                                    $"{tempWikiForApiTest.ApiEndpoint}?action=query&meta=siteinfo&format=json";

                                Debug.WriteLine(
                                    $"[ConnectionTester] Performing API validation call for {method} to {testApiUrl}"
                                );
                                string jsonResult = await worker.GetJsonFromApiAsync(testApiUrl);

                                if (string.IsNullOrEmpty(jsonResult))
                                {
                                    Debug.WriteLine($"[ConnectionTester] FAILED (API Call returned no JSON): {method}");
                                    return null;
                                }
                            }

                            Debug.WriteLine($"[ConnectionTester] SUCCESS for: {method}");
                            return new ConnectionTestResult { IsSuccess = true, Method = method, Paths = paths };
                        }, timeout, $"The {method} connection test timed out.");

                        if (result != null) return result;
                    }
                }
                catch (TimeoutException ex)
                {
                    timedOut = true;
                    Debug.WriteLine($"[ConnectionTester] Timed out testing {method}: {ex.Message}");
                }
                catch (WikiAccessBlockedException ex)
                {
                    blockedMessage = ex.Message;
                    Debug.WriteLine($"[ConnectionTester] {method} reported an IP block: {ex.Message}");
                }
                catch (NeedsUserVerificationException ex)
                {
                    requiresVerification = true;
                    Debug.WriteLine($"[ConnectionTester] {method} requires user verification: {ex.Message}");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[ConnectionTester] FAILED (Exception) for {method}: {ex.Message}");
                }
            }

            return new ConnectionTestResult
            {
                IsSuccess = false,
                IsIpBlocked = blockedMessage != null,
                RequiresVerification = requiresVerification,
                ErrorMessage = blockedMessage ?? (requiresVerification
                    ? "This site uses Cloudflare or a browser security check. Choose WebView to verify interactively, or configure WikiFlareResolver in Settings."
                    : timedOut
                        ? "Connection detection timed out. Check the wiki URL or choose a connection method manually."
                        : null),
            };
        }
    }
}
