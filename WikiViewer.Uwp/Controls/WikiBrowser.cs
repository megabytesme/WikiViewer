using System;
using System.Threading.Tasks;
using Windows.Storage;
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
        public bool IsReady { get; private set; }
        public event EventHandler<WikiNavigationStartingEventArgs> NavigationStarting;
        public event EventHandler<WikiNavigationCompletedEventArgs> NavigationCompleted;

        public Task EnsureInitializedAsync() => _initializing ?? (_initializing = InitializeAsync());

        private Task InitializeAsync()
        {
            var browser = new WebView();
            _browser = browser;
            Content = browser;
            _browser.NavigationStarting += (sender, args) =>
            {
                var navigation = new WikiNavigationStartingEventArgs { Uri = args.Uri };
                NavigationStarting?.Invoke(this, navigation);
                args.Cancel = navigation.Cancel;
            };
            _browser.NavigationCompleted += (sender, args) => NavigationCompleted?.Invoke(this,
                new WikiNavigationCompletedEventArgs { Uri = args.Uri, IsSuccess = args.IsSuccess });
            IsReady = true;
            return Task.CompletedTask;
        }

        public async Task NavigateAsync(Uri uri)
        {
            await EnsureInitializedAsync();
            if (!IsReady) return;
            _browser.Navigate(uri);
        }

        public async Task ShowHtmlAsync(string html)
        {
            await EnsureInitializedAsync();
            if (!IsReady) return;
            _browser.NavigateToString(html);
        }

        public async Task ShowArticleHtmlAsync(string html, string virtualHost)
        {
            await EnsureInitializedAsync();
            if (!IsReady) return;
            int generation = _generation;
            var file = await ApplicationData.Current.LocalFolder.CreateFileAsync("article.html", CreationCollisionOption.ReplaceExisting);
            await FileIO.WriteTextAsync(file, html);
            if (generation != _generation || !IsReady) return;
            _browser.Navigate(new Uri("ms-appdata:///local/article.html"));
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
            _browser.Stop();
        }

        public void Close()
        {
            _generation++;
            Stop();
            IsReady = false;
            _initializing = null;
            _browser = null;
            Content = null;
        }
    }
}
