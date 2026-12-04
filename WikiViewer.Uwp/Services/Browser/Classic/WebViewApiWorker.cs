using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using WikiViewer.Core.Interfaces;
using WikiViewer.Core.Models;
using WikiViewer.Core.Services;
using WikiViewer.Uwp.Services;
using Windows.ApplicationModel.Core;
using Windows.Foundation;
using Windows.UI.Core;
using Windows.UI.Xaml.Controls;
using Windows.Web;
using Windows.Web.Http;
using Windows.Web.Http.Filters;

namespace WikiViewer.Uwp.Services
{
    public class WebViewApiWorker : IApiWorker
    {
        public WebView WebView { get; private set; }
        public bool IsInitialized { get; private set; }
        public WikiInstance WikiContext { get; set; }

        private Task _initializationTask;
        private static Task<string> ExecuteScriptAsync(WebView view, string script)
            => NetworkOperationTimeout.RunAsync(async () => await view.InvokeScriptAsync("eval", new[] { script }), TimeSpan.FromSeconds(10), "WebView stopped responding while reading the page. Try another connection method.");
        private readonly SemaphoreSlim _initSemaphore = new SemaphoreSlim(1, 1);

        public async Task InitializeAsync(string baseUrl)
        {
            if (IsInitialized)
                return;

            await _initSemaphore.WaitAsync();
            try
            {
                if (IsInitialized)
                    return;
                if (_initializationTask == null)
                {
                    _initializationTask = InitializeInternalAsync(baseUrl);
                }
            }
            finally
            {
                _initSemaphore.Release();
            }

            await _initializationTask;
        }

        private async Task InitializeInternalAsync(string baseUrl)
        {
            if (string.IsNullOrEmpty(baseUrl))
                throw new ArgumentNullException(
                    nameof(baseUrl),
                    "Base URL cannot be null for WebView initialization."
                );

            var tcs = new TaskCompletionSource<bool>();
            await CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(
                CoreDispatcherPriority.Normal,
                () =>
                {
                    try
                    {
                        if (WikiViewer.Uwp.App.UIHost == null)
                            throw new InvalidOperationException(
                                "App.UIHost is not available for WebView worker."
                            );

                        WebView = new WebView();
                        WikiViewer.Uwp.App.UIHost.Children.Add(WebView);

                        TypedEventHandler<WebView, WebViewNavigationCompletedEventArgs> navHandler =
                            null;
                        navHandler = async (s, e) =>
                        {
                            s.NavigationCompleted -= navHandler;
                            if (tcs.Task.IsCompleted) return;
                            if (!e.IsSuccess && e.WebErrorStatus == Windows.Web.WebErrorStatus.Forbidden)
                            {
                                tcs.TrySetException(new NeedsUserVerificationException("Cloudflare or security check required (403 Forbidden).", baseUrl));
                                return;
                            }
                            try
                            {
                                string html = await s.InvokeScriptAsync("eval", new[] { "document.documentElement ? document.documentElement.outerHTML : ''" });
                                if (CloudflareDetector.IsCloudflareChallenge(html))
                                {
                                    tcs.TrySetException(new NeedsUserVerificationException("Cloudflare challenge detected.", baseUrl));
                                    return;
                                }
                            }
                            catch { }
                            tcs.TrySetResult(e.IsSuccess);
                        };
                        WebView.NavigationCompleted += navHandler;

                        var urlToNavigate = new Uri(baseUrl);
                        WebView.Navigate(urlToNavigate);
                    }
                    catch (Exception ex)
                    {
                        if (!tcs.Task.IsCompleted)
                            tcs.SetException(ex);
                    }
                }
            );

            bool success = await NetworkOperationTimeout.RunAsync(() => tcs.Task, TimeSpan.FromSeconds(30), "WebView initialization timed out. Try another connection method.");
            if (success)
            {
                IsInitialized = true;
            }
            else
            {
                throw new Exception("WebView navigation failed during initialization.");
            }
        }

        private async Task CheckInitializedAsync()
        {
            await _initSemaphore.WaitAsync();
            try
            {
                if (_initializationTask != null)
                {
                    await _initializationTask;
                }
                if (!IsInitialized)
                {
                    throw new InvalidOperationException(
                        "Worker initialization was attempted but failed or never started."
                    );
                }
            }
            finally
            {
                _initSemaphore.Release();
            }
        }

        public async Task<string> GetJsonFromApiAsync(string url)
        {
            return await GetContentFromUrlCore(
                url,
                (fullHtml) =>
                {
                    var doc = new HtmlAgilityPack.HtmlDocument();
                    doc.LoadHtml(fullHtml);
                    string json = doc.DocumentNode.SelectSingleNode("//body/pre")?.InnerText;
                    if (string.IsNullOrWhiteSpace(json))
                        json = doc.DocumentNode.SelectSingleNode("//body")?.InnerText;
                    if (!string.IsNullOrWhiteSpace(json))
                    {
                        string decodedJson = System.Net.WebUtility.HtmlDecode(json);
                        if (
                            decodedJson.Trim().StartsWith("{") || decodedJson.Trim().StartsWith("[")
                        )
                            return decodedJson.Trim();
                    }
                    return null;
                }
            );
        }

        public async Task<string> PostAndGetJsonFromApiAsync(
            string url,
            Dictionary<string, string> postData
        )
        {
            await CheckInitializedAsync();
            return await DispatcherTaskExtensions.RunTaskAsync(
                CoreApplication.MainView.CoreWindow.Dispatcher,
                async () =>
                {
                    var encodedItems = postData.Select(kvp =>
                        System.Net.WebUtility.UrlEncode(kvp.Key) + "=" + System.Net.WebUtility.UrlEncode(kvp.Value)
                    );
                    var encodedContent = string.Join("&", encodedItems);

                    var httpRequest = new Windows.Web.Http.HttpRequestMessage(
                        Windows.Web.Http.HttpMethod.Post,
                        new Uri(url)
                    )
                    {
                        Content = new Windows.Web.Http.HttpStringContent(encodedContent)
                    };
                    httpRequest.Content.Headers.ContentType = new Windows.Web.Http.Headers.HttpMediaTypeHeaderValue("application/x-www-form-urlencoded");

                    var navTcs = new TaskCompletionSource<bool>();
                    TypedEventHandler<WebView, WebViewNavigationCompletedEventArgs> navHandler = null;
                    navHandler = (s, e) =>
                    {
                        s.NavigationCompleted -= navHandler;
                        navTcs.TrySetResult(e.IsSuccess);
                    };
                    this.WebView.NavigationCompleted += navHandler;
                    try
                    {
                        this.WebView.NavigateWithHttpRequestMessage(httpRequest);
                        await NetworkOperationTimeout.RunAsync(() => navTcs.Task, TimeSpan.FromSeconds(30), "WebView navigation timed out. Configure a resolver in Settings > Connection or try another method.");

                        await Task.Delay(250);
                        string fullHtml = await ExecuteScriptAsync(this.WebView, "document.documentElement.outerHTML");

                        if (string.IsNullOrEmpty(fullHtml))
                            throw new Exception("POST operation resulted in a blank page.");

                        if (CloudflareDetector.IsCloudflareChallenge(fullHtml))
                            throw new NeedsUserVerificationException("Cloudflare challenge detected.", url);

                        var doc = new HtmlAgilityPack.HtmlDocument();
                        doc.LoadHtml(fullHtml);
                        string json = doc.DocumentNode.SelectSingleNode("//body/pre")?.InnerText;
                        if (string.IsNullOrWhiteSpace(json))
                            json = doc.DocumentNode.SelectSingleNode("//body")?.InnerText;

                        if (!string.IsNullOrWhiteSpace(json))
                        {
                            string decodedJson = System.Net.WebUtility.HtmlDecode(json);
                            if (decodedJson.Trim().StartsWith("{") || decodedJson.Trim().StartsWith("["))
                                return decodedJson.Trim();
                        }
                        throw new Exception("Could not extract valid JSON from the POST response page.");
                    }
                    finally
                    {
                        this.WebView.NavigationCompleted -= navHandler;
                        httpRequest.Dispose();
                        if (!navTcs.Task.IsCompleted) this.WebView.Stop();
                    }
                }
            );
        }

        public async Task<string> GetRawHtmlFromUrlAsync(string url)
        {
            return await GetContentFromUrlCore(
                url,
                (fullHtml) => !string.IsNullOrEmpty(fullHtml) ? fullHtml : null
            );
        }

        private async Task<string> GetContentFromUrlCore(
            string url,
            Func<string, string> validationLogic
        )
        {
            await CheckInitializedAsync();
            return await DispatcherTaskExtensions.RunTaskAsync(
                CoreApplication.MainView.CoreWindow.Dispatcher,
                async () =>
                {
                    if (url == null)
                        throw new ArgumentNullException(
                            nameof(url),
                            "URL cannot be null for WebView navigation."
                        );

                    if (WebView == null)
                        throw new InvalidOperationException("WebView is not initialized.");

                    var navTcs =
                        new TaskCompletionSource<(bool IsSuccess, WebErrorStatus Status)>();
                    TypedEventHandler<WebView, WebViewNavigationCompletedEventArgs> navHandler =
                        null;
                    navHandler = (s, e) =>
                    {
                        s.NavigationCompleted -= navHandler;
                        navTcs.TrySetResult((e.IsSuccess, e.WebErrorStatus));
                    };
                    WebView.NavigationCompleted += navHandler;
                    WebView.Navigate(new Uri(url));

                    var (isSuccess, status) = await NetworkOperationTimeout.RunAsync(() => navTcs.Task, TimeSpan.FromSeconds(30), "WebView navigation timed out. Configure a resolver in Settings > Connection or try another method.");
                    if (!isSuccess && status == WebErrorStatus.Forbidden)
                        throw new NeedsUserVerificationException(
                            "Navigation was forbidden by the server.",
                            url
                        );

                    string fullHtml = await ExecuteScriptAsync(WebView, "document.documentElement.outerHTML");

                    if (CloudflareDetector.IsCloudflareChallenge(fullHtml))
                        throw new NeedsUserVerificationException(
                            "Cloudflare challenge detected.",
                            url
                        );

                    if (string.IsNullOrEmpty(fullHtml))
                        throw new Exception(
                            $"Failed to retrieve any HTML content for GET URL: {url}"
                        );

                    string extractedContent = validationLogic(fullHtml);
                    if (extractedContent != null)
                        return extractedContent;

                    throw new Exception($"Content validation failed for GET URL: {url}");
                }
            );
        }

        public async Task<byte[]> GetRawBytesFromUrlAsync(string url)
        {
            await CheckInitializedAsync();
            return await DispatcherTaskExtensions.RunTaskAsync(
                CoreApplication.MainView.CoreWindow.Dispatcher,
                async () =>
                {
                    var tcs = new TaskCompletionSource<byte[]>();
                    NotifyEventHandler scriptNotifyHandler = null;
                    try
                    {
                        scriptNotifyHandler = (object sender, NotifyEventArgs args) =>
                        {
                            this.WebView.ScriptNotify -= scriptNotifyHandler;
                            string notification = args.Value;
                            if (notification.StartsWith("DOWNLOAD_SUCCESS:"))
                            {
                                string base64Data = notification.Substring(
                                    "DOWNLOAD_SUCCESS:".Length
                                );
                                try
                                {
                                    var bytes = Convert.FromBase64String(base64Data);
                                    tcs.TrySetResult(bytes);
                                }
                                catch (FormatException ex)
                                {
                                    tcs.TrySetException(ex);
                                }
                            }
                            else if (notification.StartsWith("DOWNLOAD_ERROR:"))
                            {
                                string errorMessage = notification.Substring(
                                    "DOWNLOAD_ERROR:".Length
                                );
                                tcs.TrySetException(new Exception(errorMessage));
                            }
                        };
                        this.WebView.ScriptNotify += scriptNotifyHandler;

                        string jsScript =
                            $@"(async function() {{ try {{ const response = await fetch('{url}'); if (!response.ok) {{ window.external.notify('DOWNLOAD_ERROR: ' + response.status + ' ' + response.statusText); return; }} const blob = await response.blob(); const reader = new FileReader(); reader.onloadend = function() {{ const base64String = reader.result.split(',')[1]; window.external.notify('DOWNLOAD_SUCCESS:' + base64String); }}; reader.onerror = function() {{ window.external.notify('DOWNLOAD_ERROR: FileReader error.'); }}; reader.readAsDataURL(blob); }} catch (e) {{ window.external.notify('DOWNLOAD_ERROR: ' + e.message); }} }})();";

                        var navTcs = new TaskCompletionSource<bool>();
                        TypedEventHandler<WebView, WebViewNavigationCompletedEventArgs> navHandler =
                            null;
                        navHandler = (s, e) =>
                        {
                            s.NavigationCompleted -= navHandler;
                            navTcs.TrySetResult(e.IsSuccess);
                        };
                        this.WebView.NavigationCompleted += navHandler;
                        this.WebView.NavigateToString(
                            "<html><head><title>Downloader</title></head><body></body></html>"
                        );

                        if (!await NetworkOperationTimeout.RunAsync(() => navTcs.Task, TimeSpan.FromSeconds(30), "WebView download navigation timed out."))
                            throw new Exception("Navigation to downloader page failed.");

                        await ExecuteScriptAsync(this.WebView, jsScript);

                        var timeoutTask = Task.Delay(TimeSpan.FromSeconds(30));
                        var completedTask = await Task.WhenAny(tcs.Task, timeoutTask);

                        if (completedTask == timeoutTask)
                            throw new TimeoutException($"Download timed out for {url}");

                        return await tcs.Task;
                    }
                    catch (Exception ex)
                    {
                        tcs.TrySetException(ex);
                        return null;
                    }
                    finally
                    {
                        if (scriptNotifyHandler != null)
                            this.WebView.ScriptNotify -= scriptNotifyHandler;
                    }
                }
            );
        }

        public Task CopyApiCookiesFromAsync(IApiWorker source)
        {
            if (!(source is WebViewApiWorker sourceWorker))
                return Task.CompletedTask;

            var filter = new HttpBaseProtocolFilter();
            var cookieManager = filter.CookieManager;

            if (this.WikiContext == null)
                return Task.CompletedTask;
            var sourceCookies = cookieManager.GetCookies(new Uri(this.WikiContext.BaseUrl));
            if (sourceCookies == null || !sourceCookies.Any())
                return Task.CompletedTask;

            return Task.CompletedTask;
        }

        public void Dispose()
        {
            _ = CoreApplication.MainView.CoreWindow.Dispatcher.RunAsync(
                CoreDispatcherPriority.Normal,
                () =>
                {
                    if (WebView != null)
                    {
                        WikiViewer.Uwp.App.UIHost?.Children.Remove(WebView);
                        WebView.Stop();
                        WebView = null;
                    }
                }
            );
        }
    }
}
