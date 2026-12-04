using System;
using System.Threading.Tasks;
using WikiViewer.Uwp.Controls;
using Newtonsoft.Json;
using WikiViewer.Core;
using WikiViewer.Core.Models;
using WikiViewer.Core.Services;
using WikiViewer.Uwp.Pages;
using WikiViewer.Uwp.Services;
using Windows.Foundation;
using Windows.Storage;
using Windows.UI.Xaml.Controls;

namespace WikiViewer.Uwp.Pages
{
    public sealed partial class ArticleViewerPage
    {
        private bool _webHandlersAttached;
        private bool _platformActive;
        private ViewerMode _viewerMode;
        private Windows.UI.Xaml.DispatcherTimer _webScrollSyncTimer;
        private bool _updatingScrollBar;
        protected override bool UsesNativeReader => _viewerMode == ViewerMode.WikiText;
        protected override Task<bool> TryUpdateNativeStylesAsync(ArticleContent content)
            => UsesNativeReader ? NativeReader.TryUpdateStylesAsync(content) : Task.FromResult(false);

        public ArticleViewerPage()
        {
            this.InitializeComponent();
            _viewerMode = AppSettings.ViewerMode;
            NativeReader.ScrollMetricsChanged += (s, e) => UpdateScrollBarFromNative();
            _webScrollSyncTimer = new Windows.UI.Xaml.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _webScrollSyncTimer.Tick += async (s, e) => await UpdateScrollBarFromWebViewAsync();
            UpdateReaderVisibility();
        }

        private void UpdateScrollBarFromNative()
        {
            if (!UsesNativeReader || _updatingScrollBar) return;
            NativeReader.GetScrollMetrics(out double offset, out double scrollable, out double viewport);
            ApplyScrollBarMetrics(offset, scrollable, viewport);
        }

        private async Task UpdateScrollBarFromWebViewAsync()
        {
            if (!_platformActive || UsesNativeReader || _updatingScrollBar || ArticleDisplayWebView?.IsReady != true) return;
            try
            {
                string raw = await ArticleDisplayWebView.ExecuteScriptAsync(
                    "(function(){var d=document.documentElement,b=document.body;var sh=Math.max(d?d.scrollHeight:0,b?b.scrollHeight:0);var ih=window.innerHeight||0;var y=window.pageYOffset||(d?d.scrollTop:0)||0;return y+','+Math.max(0,sh-ih)+','+ih;})()");
                if (string.IsNullOrEmpty(raw)) return;
                raw = raw.Trim('"');
                var parts = raw.Split(',');
                if (parts.Length == 3
                    && double.TryParse(parts[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double offset)
                    && double.TryParse(parts[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double scrollable)
                    && double.TryParse(parts[2], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double viewport))
                {
                    ApplyScrollBarMetrics(offset, scrollable, viewport);
                }
            }
            catch (Exception) { }
        }

        private void ApplyScrollBarMetrics(double offset, double scrollable, double viewport)
        {
            _updatingScrollBar = true;
            try
            {
                if (scrollable <= 1)
                {
                    ArticleScrollBar.Visibility = Windows.UI.Xaml.Visibility.Collapsed;
                    return;
                }
                ArticleScrollBar.Minimum = 0;
                ArticleScrollBar.Maximum = scrollable;
                ArticleScrollBar.ViewportSize = Math.Max(1, viewport);
                ArticleScrollBar.SmallChange = 48;
                ArticleScrollBar.LargeChange = Math.Max(48, viewport * 0.9);
                ArticleScrollBar.Value = Math.Max(0, Math.Min(scrollable, offset));
                ArticleScrollBar.Visibility = Windows.UI.Xaml.Visibility.Visible;
            }
            finally { _updatingScrollBar = false; }
        }

        private async void ArticleScrollBar_Scroll(object sender, Windows.UI.Xaml.Controls.Primitives.ScrollEventArgs e)
        {
            if (_updatingScrollBar) return;
            if (UsesNativeReader)
            {
                NativeReader.ScrollToOffset(e.NewValue);
            }
            else if (ArticleDisplayWebView?.IsReady == true)
            {
                string y = e.NewValue.ToString(System.Globalization.CultureInfo.InvariantCulture);
                await ArticleDisplayWebView.ExecuteScriptAsync($"window.scrollTo(0, {y});");
            }
        }

        private void UpdateReaderVisibility()
        {
            WikiViewer.Uwp.Controls.ReaderModeControl.Update(ViewerModeButton, _viewerMode);
            WikiTextModeItem.IsChecked = _viewerMode == ViewerMode.WikiText;
            WebViewModeItem.IsChecked = _viewerMode == ViewerMode.WebView;
            WebViewClassicModeItem.IsChecked = _viewerMode == ViewerMode.WebViewClassic;
            bool native = UsesNativeReader;
            NativeReader.Visibility = native ? Windows.UI.Xaml.Visibility.Visible : Windows.UI.Xaml.Visibility.Collapsed;
            ArticleDisplayWebView.Visibility = native ? Windows.UI.Xaml.Visibility.Collapsed : Windows.UI.Xaml.Visibility.Visible;
            ArticleDisplayWebView.UpdateBackgroundColor(_viewerMode != ViewerMode.WebViewClassic);
            if (native)
            {
                _webScrollSyncTimer?.Stop();
                UpdateScrollBarFromNative();
            }
            else
            {
                _webScrollSyncTimer?.Start();
            }
        }

        private void ViewerModeItem_Click(object sender, Windows.UI.Xaml.RoutedEventArgs e)
        {
            if (sender is Windows.UI.Xaml.FrameworkElement item && Enum.TryParse(item.Tag as string, out ViewerMode selected))
            {
                if (_viewerMode == selected) return;
                _viewerMode = selected;
                AppSettings.ViewerMode = selected;
                UpdateReaderVisibility();
                ArticleDisplayWebView.Stop();
                NativeReader.ClearArticle();
                StartArticleFetch();
            }
        }

        protected override async Task<bool> TryDisplayNativeArticleAsync(ArticleContent content)
        {
            if (!UsesNativeReader) return false;
            try
            {
            var wiki = _pageWikiContext;
            bool shown = await NativeReader.ShowArticleAsync(content, new Uri(wiki.GetWikiPageUrl(_pageTitleToFetch)), async uri =>
            {
                var target = WikiManager.GetWikiByHost(uri.Host);
                string prefix = "/" + (target?.ArticlePath ?? "").Trim('/');
                prefix = prefix.TrimEnd('/') + "/";
                if (target != null && uri.AbsolutePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    HandleValidPageNavigation(uri.AbsolutePath.Substring(prefix.Length), target, uri);
                else await ShowWikiDetectionPromptAsync(uri);
            }, (url, token) => MediaCacheService.GetLocalUriAsync(url, wiki, cancellationToken: token));
            UpdateScrollBarFromNative();
            return shown;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("Native reader fallback: " + ex.Message);
                NativeReader.ClearArticle();
                _viewerMode = ViewerMode.WebView;
                UpdateReaderVisibility();
                return false;
            }
        }

        protected override TextBlock ArticleTitleTextBlock => ArticleTitle;
        protected override TextBlock LoadingTextBlock => LoadingText;
        protected override TextBlock LastUpdatedTextBlock => LastUpdatedText;
        protected override Grid LoadingOverlayGrid => LoadingOverlay;
        protected override Grid VerificationPanelGrid => VerificationPanel;
        protected override AppBarButton EditAppBarButton => EditButton;
        protected override AppBarButton FavoriteAppBarButton => FavoriteButton;
        protected override AppBarButton RefreshAppBarButton => RefreshButton;

        protected override Type GetArticleViewerPageType() => typeof(ArticleViewerPage);

        protected override Type GetEditPageType() => typeof(EditPage);

        protected override Type GetLoginPageType() => typeof(LoginPage);

        protected override Type GetCreateAccountPageType() => typeof(CreateAccountPage);

        private string GetVirtualHostName() => $"local-content.{_pageWikiContext.Host}";

        protected override void ShowLoadingOverlay()
        {
            LoadingOverlay.IsHitTestVisible = true;
            FadeInAnimation.Begin();
        }

        protected override void HideLoadingOverlay()
        {
            void OnAnimationCompleted(object s, object e)
            {
                LoadingOverlay.IsHitTestVisible = false;
                FadeOutAnimation.Completed -= OnAnimationCompleted;
            }
            FadeOutAnimation.Completed += OnAnimationCompleted;
            FadeOutAnimation.Begin();
        }

        protected override async Task DisplayProcessedHtmlAsync(string html)
        {
            NativeReader.Visibility = Windows.UI.Xaml.Visibility.Collapsed;
            ArticleDisplayWebView.Visibility = Windows.UI.Xaml.Visibility.Visible;
            await InitializeBrowserAsync();
            if (!_platformActive) return;

            await ArticleDisplayWebView.ShowArticleHtmlAsync(html, GetVirtualHostName());
            await UpdateScrollBarFromWebViewAsync();
        }

        protected override async void ShowVerificationPanel(string url)
        {
            HideLoadingOverlay();
            VerificationPanel.Visibility = Windows.UI.Xaml.Visibility.Visible;
            await VerificationWebView.EnsureInitializedAsync();
            EventHandler<WikiNavigationCompletedEventArgs> successHandler = null;
            successHandler = async (sender, args) =>
            {
                if (args.IsSuccess && args.Uri != null && args.Uri.Host != "challenges.cloudflare.com")
                {
                    VerificationWebView.NavigationCompleted -= successHandler;
                    await Dispatcher.RunAsync(
                        Windows.UI.Core.CoreDispatcherPriority.Normal,
                        () =>
                        {
                            VerificationPanel.Visibility = Windows.UI.Xaml.Visibility.Collapsed;
                            _verificationUrl = null;

                            if (_isVerificationOnlyFlow)
                            {
                                var mainPage = this.FindParent<MainPageBase>();
                                if (mainPage != null)
                                {
                                    _ = mainPage._postVerificationAction?.Invoke();
                                    mainPage._postVerificationAction = null;
                                }

                                if (Frame.CanGoBack)
                                {
                                    Frame.GoBack();
                                }
                            }
                            else
                            {
                                StartArticleFetch();
                            }
                        }
                    );
                }
            };
            VerificationWebView.NavigationCompleted += successHandler;
            await VerificationWebView.NavigateAsync(new Uri(url));
        }

        protected override async Task ExecuteScriptInWebViewAsync(string script)
        {
            try
            {
                if (ArticleDisplayWebView?.IsReady == true)
                {
                    await ArticleDisplayWebView.ExecuteScriptAsync(script);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[1809-JS] Script injection failed: {ex.Message}"
                );
            }
        }

        protected override string GetImageUpdateScript(string originalUrl, string localPath)
        {
            string finalLocalUrl = WikiBrowser.LocalAssetUrl(GetVirtualHostName(), localPath);
            string escapedOriginalUrl = JsonConvert.ToString(originalUrl);
            string escapedLocalUrl = JsonConvert.ToString(finalLocalUrl);

            return $@"
        (function() {{
            var selector = 'img[src=' + {escapedOriginalUrl} + ']';
            var imgs = document.querySelectorAll(selector);
            for (var i = 0; i < imgs.length; i++) {{
                imgs[i].src = {escapedLocalUrl};
            }}
        }})();";
        }

        protected override void InitializePlatformControls()
        {
            _platformActive = true;
            AppearanceService.AppearanceChanged += OnAppearanceChanged;
            if (AppSettings.ViewerMode != ViewerMode.WebViewClassic)
            {
                Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "00FFFFFF");
            }
            else
            {
                Environment.SetEnvironmentVariable("WEBVIEW2_DEFAULT_BACKGROUND_COLOR", "FFFFFFFF");
            }

        }

        protected override void UninitializePlatformControls()
        {
            _platformActive = false;
            _webHandlersAttached = false;
            _webScrollSyncTimer?.Stop();
            AppearanceService.AppearanceChanged -= OnAppearanceChanged;
            NativeReader.ClearArticle();
            if (ArticleDisplayWebView?.IsReady == true)
                ArticleDisplayWebView.NavigationStarting -=
                    ArticleDisplayWebView_NavigationStarting;
            ArticleDisplayWebView?.Close();
            VerificationWebView?.Close();
        }

        private async void OnAppearanceChanged(object sender, EventArgs e)
        {
            if (!_platformActive || UsesNativeReader || ArticleDisplayWebView?.IsReady != true) return;
            string css = await ThemeManager.GetThemeCssAsync();
            string escapedCss = JsonConvert.ToString(css);
            string script =
                $@"var styleElement = document.getElementById('custom-theme-style'); if (styleElement) {{ styleElement.innerHTML = {escapedCss}; }}";
            await ExecuteScriptInWebViewAsync(script);
        }

        private async Task InitializeBrowserAsync()
        {
            await ArticleDisplayWebView.EnsureInitializedAsync();
            if (!_platformActive || _webHandlersAttached) return;
            ArticleDisplayWebView.NavigationStarting +=
                ArticleDisplayWebView_NavigationStarting;
            _webHandlersAttached = true;
        }

        private async void ArticleDisplayWebView_NavigationStarting(
            object sender,
            WikiNavigationStartingEventArgs args
        )
        {
            args.Cancel = true;

            var uri = args.Uri;
            if (uri == null) return;

            if (uri.Scheme == "ms-appdata" || uri.Scheme == "about" || uri.Host.Equals(GetVirtualHostName(), StringComparison.OrdinalIgnoreCase))
            {
                args.Cancel = false;
                return;
            }

            var targetWiki = WikiManager.GetWikiByHost(uri.Host);

            if (targetWiki != null)
            {
                string cleanArticlePath = targetWiki.ArticlePath?.Trim('/');

                if (!string.IsNullOrEmpty(cleanArticlePath))
                {
                    string articlePathPrefix = $"/{cleanArticlePath}/";

                    if (
                        uri.AbsolutePath.StartsWith(
                            articlePathPrefix,
                            StringComparison.OrdinalIgnoreCase
                        )
                    )
                    {
                        string pageTitle = uri.AbsolutePath.Substring(articlePathPrefix.Length);
                        HandleValidPageNavigation(pageTitle, targetWiki, uri);
                        return;
                    }
                }
                else
                {
                    if (uri.AbsolutePath.Length > 1)
                    {
                        string pageTitle = uri.AbsolutePath.Substring(1);
                        HandleValidPageNavigation(pageTitle, targetWiki, uri);
                        return;
                    }
                }
            }

            await ShowWikiDetectionPromptAsync(uri);
        }

        private void HandleValidPageNavigation(
            string pageTitle,
            WikiInstance targetWiki,
            Uri originalUri
        )
        {
            pageTitle = Uri.UnescapeDataString(pageTitle);

            if (string.IsNullOrEmpty(pageTitle))
                return;

            if (
                pageTitle.StartsWith("File:", StringComparison.OrdinalIgnoreCase)
                || pageTitle.StartsWith("Image:", StringComparison.OrdinalIgnoreCase)
            )
            {
                _ = ShowImageViewerAsync(pageTitle);
                return;
            }

            if (HandleSpecialLink(originalUri))
            {
                return;
            }

            if (targetWiki.Id == _pageWikiContext.Id)
            {
                NavigateToInternalPage(pageTitle);
            }
            else
            {
                Frame.Navigate(
                    GetArticleViewerPageType(),
                    new ArticleNavigationParameter { WikiId = targetWiki.Id, PageTitle = pageTitle }
                );
            }
        }

        protected override void UpdateRefreshButtonVisibility()
        {
            RefreshAppBarButton.Visibility = AppSettings.ShowCssRefreshButton
                ? Windows.UI.Xaml.Visibility.Visible
                : Windows.UI.Xaml.Visibility.Collapsed;
        }
    }
}
