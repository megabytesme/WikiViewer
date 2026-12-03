using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using HtmlAgilityPack;
using WikiViewer.Core.Interfaces;
using WikiViewer.Core.Models;
using Newtonsoft.Json.Linq;

namespace WikiViewer.Core.Services
{
    public sealed class WikiAccessBlockedException : InvalidOperationException
    {
        public WikiAccessBlockedException(string message) : base(message) { }
    }

    public class WikiPaths
    {
        public string ScriptPath { get; set; }
        public string ArticlePath { get; set; }
        public bool ApiValidated { get; set; }
        public bool WasDetectedSuccessfully => ScriptPath != null && ArticlePath != null;
    }

    public static class WikiPathDetectorService
    {
        public const string IpBlockedMessage = "This wiki is blocking requests from your current IP address. Try a different network or use a configured resolver with an allowed IP.";

        public static bool IsIpBlockedResponse(string responseText)
            => !string.IsNullOrEmpty(responseText) &&
                (responseText.IndexOf("Requests from your IP have been blocked", StringComparison.OrdinalIgnoreCase) >= 0 ||
                 responseText.IndexOf("Scripted requests from your IP have been blocked", StringComparison.OrdinalIgnoreCase) >= 0);

        public static async Task<WikiPaths> DetectPathsAsync(string baseUrl, IApiWorker worker)
        {
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
            {
                return new WikiPaths();
            }

            try
            {
                // Siteinfo describes the actual paths and avoids rendering a challenge-protected
                // homepage just to discover its API. Nonstandard installs retain HTML discovery.
                foreach (string path in new[] { "api.php", "w/api.php" })
                {
                    try
                    {
                        string json = await worker.GetJsonFromApiAsync(new Uri(baseUri, path).AbsoluteUri + "?action=query&meta=siteinfo&format=json");
                        if (string.IsNullOrWhiteSpace(json)) continue;
                        var general = JObject.Parse(json)["query"]?["general"];
                        string apiScriptPath = (string)general?["scriptpath"], apiArticlePath = (string)general?["articlepath"];
                        if (apiScriptPath == null || apiArticlePath == null || !apiArticlePath.EndsWith("$1", StringComparison.Ordinal) ||
                            apiArticlePath.IndexOf('?') >= 0 || !apiArticlePath.StartsWith("/", StringComparison.Ordinal)) continue;
                        return new WikiPaths { ScriptPath = apiScriptPath.Trim('/'), ArticlePath = apiArticlePath.Substring(0, apiArticlePath.Length - 2).Trim('/'), ApiValidated = true };
                    }
                    catch (WikiAccessBlockedException) { throw; }
                    catch (Exception) { /* Keep bounded HTML discovery for other MediaWiki installations. */ }
                }
                string mainPageHtml = await worker.GetRawHtmlFromUrlAsync(baseUrl);

                if (string.IsNullOrEmpty(mainPageHtml))
                {
                    Debug.WriteLine($"[PathDetector] Fetched empty HTML for {baseUrl}.");
                    return new WikiPaths();
                }

                if (CloudflareDetector.IsCloudflareChallenge(mainPageHtml))
                {
                    Debug.WriteLine($"[PathDetector] Cloudflare challenge detected for {baseUrl}.");
                    throw new NeedsUserVerificationException(
                        "Cloudflare challenge detected.",
                        baseUrl
                    );
                }

                if (IsIpBlockedResponse(mainPageHtml))
                    throw new WikiAccessBlockedException(IpBlockedMessage);

                var doc = new HtmlDocument();
                doc.LoadHtml(mainPageHtml);

                string scriptPath = DetectScriptPath(doc, baseUri);
                string articlePath = DetectArticlePath(doc, baseUri);

                return new WikiPaths { ScriptPath = scriptPath, ArticlePath = articlePath };
            }
            catch (NeedsUserVerificationException)
            {
                throw;
            }
            catch (WikiAccessBlockedException)
            {
                throw;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"[PathDetector] Failed to detect paths for {baseUrl}: {ex.Message}"
                );
                return new WikiPaths();
            }
        }

        private static string DetectScriptPath(HtmlDocument doc, Uri baseUri)
        {
            var editUriNode = doc.DocumentNode.SelectSingleNode("//link[@rel='EditURI']");
            if (editUriNode != null)
            {
                var href = editUriNode.GetAttributeValue("href", "");
                if (!string.IsNullOrEmpty(href))
                {
                    var fullApiUri = new Uri(baseUri, href);
                    var apiPath = fullApiUri.AbsolutePath;

                    int apiIndex = apiPath.LastIndexOf(
                        "/api.php",
                        StringComparison.OrdinalIgnoreCase
                    );
                    if (apiIndex != -1)
                    {
                        string path = apiPath.Substring(0, apiIndex).TrimStart('/');
                        return string.IsNullOrEmpty(path) ? "" : path + "/";
                    }
                }
            }
            Debug.WriteLine(
                "[PathDetector] Could not find EditURI link. Script path detection failed."
            );
            return null;
        }

        private static string DetectArticlePath(HtmlDocument doc, Uri baseUri)
        {
            var xpathsToTry = new[]
            {
                "//li[@id='n-randompage']/a",
                "//a[contains(@href, 'Special:RandomRootpage')]",
                "//a[contains(@href, 'Special:Random')]",
            };

            foreach (var xpath in xpathsToTry)
            {
                var linkNode = doc.DocumentNode.SelectSingleNode(xpath);
                if (linkNode != null)
                {
                    var href = linkNode.GetAttributeValue("href", "");
                    if (!string.IsNullOrEmpty(href))
                    {
                        try
                        {
                            var fullUri = new Uri(baseUri, href);
                            var absolutePath = fullUri.AbsolutePath;

                            int specialIndex = absolutePath.IndexOf(
                                "Special:",
                                StringComparison.OrdinalIgnoreCase
                            );
                            if (specialIndex > 0)
                            {
                                string articlePath = absolutePath.Substring(0, specialIndex);
                                Debug.WriteLine(
                                    $"[PathDetector] Found article path '{articlePath.TrimEnd('/')}' via XPath '{xpath}'."
                                );
                                return articlePath.TrimEnd('/');
                            }
                        }
                        catch (UriFormatException ex)
                        {
                            Debug.WriteLine(
                                $"[PathDetector] Failed to parse href '{href}' with XPath '{xpath}': {ex.Message}"
                            );
                        }
                    }
                }
            }

            Debug.WriteLine(
                "[PathDetector] All 'Special:Random' link detection methods failed. Falling back to canonical."
            );

            var canonicalNode = doc.DocumentNode.SelectSingleNode("//link[@rel='canonical']");
            if (canonicalNode != null)
            {
                var href = canonicalNode.GetAttributeValue("href", "");
                if (!string.IsNullOrEmpty(href))
                {
                    try
                    {
                        var canonicalUri = new Uri(href);
                        string canonicalPath = canonicalUri.AbsolutePath.Trim('/');
                        string pageTitle = canonicalUri.Segments.LastOrDefault()?.Trim('/');

                        if (string.IsNullOrEmpty(pageTitle) || canonicalPath == pageTitle)
                        {
                            Debug.WriteLine(
                                "[PathDetector] Canonical link points to root, inconclusive. Proceeding to final fallback."
                            );
                        }
                        else
                        {
                            int pageTitleIndex = canonicalPath.LastIndexOf(pageTitle);
                            if (pageTitleIndex > 0)
                            {
                                string articlePath = canonicalPath.Substring(0, pageTitleIndex);
                                Debug.WriteLine(
                                    $"[PathDetector] Found article path '{articlePath.TrimEnd('/')}' via canonical link."
                                );
                                return articlePath.TrimEnd('/');
                            }
                        }
                    }
                    catch (UriFormatException ex)
                    {
                        Debug.WriteLine(
                            $"[PathDetector] Failed to parse canonical href '{href}': {ex.Message}"
                        );
                    }
                }
            }

            Debug.WriteLine(
                "[PathDetector] All methods failed. Assuming empty article path as final resort."
            );
            return "";
        }
    }
}
