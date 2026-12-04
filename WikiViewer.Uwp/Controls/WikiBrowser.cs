using System;
using System.IO;
using System.Threading.Tasks;
using WikiViewer.Core;
using Windows.Storage;
using Windows.UI;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace WikiViewer.Uwp.Controls
{
    public sealed class WikiNavigationStartingEventArgs : EventArgs
    {
        public Uri Uri { get; set; }
        public bool Cancel { get; set; }
    }

    public sealed class WikiNavigationCompletedEventArgs : EventArgs
    {
        public Uri Uri { get; set; }
        public bool IsSuccess { get; set; }
    }

    /// <summary>One browser surface for the reader/editor using the built-in UWP WebView.</summary>
    public sealed class WikiBrowser : UserControl
    {
        private WebView _browser;
        private Task _initializing;
        private int _generation;
        private string _lastHtml;
        private bool _fallbackToStringAttempted;
        public bool IsReady { get; private set; }
        public event EventHandler<WikiNavigationStartingEventArgs> NavigationStarting;
        public event EventHandler<WikiNavigationCompletedEventArgs> NavigationCompleted;

        public Task EnsureInitializedAsync() => _initializing ?? (_initializing = InitializeAsync());

        private async Task InitializeAsync()
        {
            var browser = new WebView();
            browser.DefaultBackgroundColor = AppSettings.ViewerMode != ViewerMode.WebViewClassic
                ? Colors.Transparent
                : Colors.White;
            _browser = browser;
            var loadedTcs = new TaskCompletionSource<bool>();
            RoutedEventHandler onLoaded = null;
            onLoaded = (s, e) =>
            {
                browser.Loaded -= onLoaded;
                loadedTcs.TrySetResult(true);
            };
            browser.Loaded += onLoaded;
            Content = browser;
            _browser.NavigationStarting += (sender, args) =>
            {
                Log($"NavigationStarting: {args.Uri?.AbsoluteUri ?? "(null)"}");
                if (args.Uri == null)
                {
                    return;
                }
                var navigation = new WikiNavigationStartingEventArgs { Uri = args.Uri };
                NavigationStarting?.Invoke(this, navigation);
                args.Cancel = navigation.Cancel;
            };
            _browser.NavigationCompleted += (sender, args) =>
            {
                Log($"NavigationCompleted: {args.Uri?.AbsoluteUri ?? "(null)"} IsSuccess={args.IsSuccess} Err={args.WebErrorStatus}");
                if (!args.IsSuccess && !_fallbackToStringAttempted && !string.IsNullOrEmpty(_lastHtml))
                {
                    _fallbackToStringAttempted = true;
                    Log("Falling back to NavigateToString after NavigationCompleted failure.");
                    _browser?.NavigateToString(_lastHtml);
                    return;
                }
                NavigationCompleted?.Invoke(this,
                    new WikiNavigationCompletedEventArgs { Uri = args.Uri, IsSuccess = args.IsSuccess });
            };
            _browser.NavigationFailed += (sender, args) =>
            {
                Log($"NavigationFailed: {args.Uri?.AbsoluteUri ?? "(null)"} Err={args.WebErrorStatus}");
                if (!_fallbackToStringAttempted && !string.IsNullOrEmpty(_lastHtml))
                {
                    _fallbackToStringAttempted = true;
                    Log("Falling back to NavigateToString after NavigationFailed.");
                    _browser?.NavigateToString(_lastHtml);
                }
            };
            await Task.WhenAny(loadedTcs.Task, Task.Delay(3000));
            Log($"InitializeAsync ready (loaded={loadedTcs.Task.IsCompleted})");
            IsReady = true;
        }

        public void UpdateBackgroundColor(bool transparent)
        {
            if (_browser != null)
            {
                _browser.DefaultBackgroundColor = transparent ? Colors.Transparent : Colors.White;
            }
        }

        public async Task NavigateAsync(Uri uri)
        {
            await EnsureInitializedAsync();
            if (!IsReady) return;
            _lastHtml = null;
            _fallbackToStringAttempted = false;
            _browser.Navigate(uri);
        }

        public async Task ShowHtmlAsync(string html)
        {
            await EnsureInitializedAsync();
            if (!IsReady) return;
            _lastHtml = html;
            _fallbackToStringAttempted = true;
            _browser.NavigateToString(html);
        }

        public async Task ShowArticleHtmlAsync(string html, string virtualHost)
        {
            await EnsureInitializedAsync();
            if (!IsReady) return;
            _lastHtml = html;
            _fallbackToStringAttempted = true;
            Log($"ShowArticleHtmlAsync: NavigateToString ({html?.Length ?? 0} chars)");
            _browser.NavigateToString(html ?? string.Empty);
        }

        public static string LocalAssetUrl(string virtualHost, string localPath)
        {
            return "ms-appdata:///local" + localPath.Replace('\\', '/');
        }

        public async Task<string> ExecuteScriptAsync(string script)
        {
            if (!IsReady) return null;
            return await _browser.InvokeScriptAsync("eval", new[] { script });
        }

        public void Stop()
        {
            if (!IsReady) return;
            try
            {
                _browser?.Stop();
            }
            catch { }
        }

        public void Close()
        {
            _generation++;
            Stop();
            IsReady = false;
            _initializing = null;
            _browser = null;
            _lastHtml = null;
            Content = null;
        }

        private static void Log(string message)
        {
            try
            {
                string path = Path.Combine(ApplicationData.Current.LocalFolder.Path, "browser-diagnostic.log");
                File.AppendAllText(path, DateTime.UtcNow.ToString("O") + " " + message + Environment.NewLine);
            }
            catch { }
        }
    }
}
