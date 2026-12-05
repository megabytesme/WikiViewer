using System;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using WikiViewer.Core;
using WikiViewer.Core.Enums;
using WikiViewer.Core.Managers;
using WikiViewer.Core.Models;
using WikiViewer.Core.Services;
using WikiViewer.Uwp.Services;
using Windows.ApplicationModel;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using Windows.System.Profile;
using Newtonsoft.Json.Linq;
using Windows.UI.Text;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Documents;
using Windows.UI.Xaml.Media.Imaging;

namespace WikiViewer.Uwp.Pages
{
    public abstract class SettingsPageBase : Page
    {
        protected readonly ObservableCollection<WikiInstance> Wikis =
            new ObservableCollection<WikiInstance>();

        protected abstract ComboBox DefaultConnectionMethodComboBoxControl { get; }
        protected abstract ToggleSwitch CachingToggleControl { get; }
        protected abstract ComboBox ConcurrencyComboBoxControl { get; }
        protected abstract TextBlock CacheSizeTextControl { get; }
        protected abstract Button ClearCacheButtonControl { get; }
        protected abstract ListView WikiListViewControl { get; }
        protected abstract TextBlock ConcurrencyDescriptionTextControl { get; }
        protected abstract ToggleSwitch ShowCssRefreshButtonToggleControl { get; }
        protected abstract ComboBox ViewerModeComboBoxControl { get; }
        protected abstract TextBox ResolverUrlControl { get; }
        protected abstract TextBox ResolverUsernameControl { get; }
        protected abstract PasswordBox ResolverPasswordControl { get; }
        protected abstract TextBlock ResolverStatusControl { get; }
        private bool _isLoaded;
        private bool _appearanceReady;
        private bool _expandersApplied;
        private ComboBox AppearanceComboBox => (ComboBox)FindName("AppAppearanceComboBox");
        private ToggleSwitch ResolverVerifyHttpsToggle => (ToggleSwitch)FindName("ResolverVerifyHttpsToggle");

        protected void NativeArticleTheme_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_appearanceReady) return;
            AppSettings.ThemeNativeArticles = ((ToggleSwitch)sender).IsOn;
            AppearanceService.Apply();
        }

        protected void AppAppearance_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_appearanceReady || AppearanceComboBox.SelectedIndex < 0) return;
            var selected = AppearanceComboBox.SelectedItem as ComboBoxItem;
            AppAppearance appearance;
            if (selected == null || !Enum.TryParse(selected.Tag as string, out appearance) || !AppearanceService.IsSupported(appearance)) return;
            AppSettings.Appearance = appearance;
            AppearanceService.Apply();
            UpdateAppearanceRestartNote();
        }

        private void UpdateAppearanceRestartNote() => ((TextBlock)FindName("AppearanceRestartNote")).Visibility =
            AppearanceService.RequiresRestart ? Visibility.Visible : Visibility.Collapsed;

        private void ApplyWindows11Expanders()
        {
            if (_expandersApplied || AppearanceService.Current != AppAppearance.Windows11SunValley) return;
            if (!(FindName("SettingsCardsPanel") is Panel panel)) return;
            _expandersApplied = true;

            for (int i = 0; i < panel.Children.Count; i++)
            {
                if (panel.Children[i] is Border card)
                {
                    var expander = ConvertCardToExpander(card);
                    if (expander != null) panel.Children[i] = expander;
                }
                else if (panel.Children[i] is Grid wrapper && wrapper.Children.Count == 1 && wrapper.Children[0] is Border innerCard)
                {
                    var expander = ConvertCardToExpander(innerCard);
                    if (expander != null) wrapper.Children[0] = expander;
                }
            }
        }

        private static Microsoft.UI.Xaml.Controls.Expander ConvertCardToExpander(Border card)
        {
            if (!(card.Tag is string tag)) return null;
            var parts = tag.Split('|');
            if (parts.Length != 2 || !bool.TryParse(parts[1], out bool isExpanded)) return null;
            if (!(card.Child is Panel content)) return null;

            card.Child = null;
            if (content.Children.Count > 0 && content.Children[0] is TextBlock title && title.Text == parts[0])
            {
                content.Children.RemoveAt(0);
            }

            return new Microsoft.UI.Xaml.Controls.Expander
            {
                Header = parts[0],
                IsExpanded = isExpanded,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Content = content
            };
        }

        public SettingsPageBase()
        {
            this.Loaded += OnLoaded;
            this.Loaded += OnSettingsLoaded;
            this.Unloaded += OnUnloaded;
            this.SizeChanged += OnSettingsSizeChanged;
        }

        private void OnSettingsSizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateResponsiveSettingsLayout(e.NewSize.Width);
        }

        private void UpdateResponsiveSettingsLayout(double width)
        {
            bool narrow = width > 0 && width < 520;
            var orientation = narrow ? Orientation.Vertical : Orientation.Horizontal;
            if (FindName("CssThemeButtonsPanel") is WikiViewer.Uwp.Controls.SpacedPanel cssPanel)
                cssPanel.Orientation = orientation;
            if (FindName("ResolverButtonsPanel") is WikiViewer.Uwp.Controls.SpacedPanel resolverPanel)
                resolverPanel.Orientation = orientation;
            if (FindName("AboutButtonsPanel") is WikiViewer.Uwp.Controls.SpacedPanel aboutPanel)
                aboutPanel.Orientation = orientation;
            if (FindName("SettingsCardsPanel") is FrameworkElement cards)
                cards.Margin = new Thickness(narrow ? 12 : 24);
        }

        private async void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_isLoaded) return;
            _isLoaded = true;
            _appearanceReady = false;
            var desired = AppearanceService.IsSupported(AppSettings.Appearance) ? AppSettings.Appearance : AppearanceService.Current;
            foreach (ComboBoxItem item in AppearanceComboBox.Items)
            {
                AppAppearance appearance;
                if (!Enum.TryParse(item.Tag as string, out appearance)) continue;
                item.IsEnabled = AppearanceService.IsSupported(appearance);
                if (!item.IsEnabled) ToolTipService.SetToolTip(item, "Unavailable on this system.");
                if (appearance == desired && item.IsEnabled) AppearanceComboBox.SelectedItem = item;
            }
            ((ToggleSwitch)FindName("NativeArticleThemeToggle")).IsOn = AppSettings.ThemeNativeArticles;
            UpdateAppearanceRestartNote();
            ApplyWindows11Expanders();
            UpdateResponsiveSettingsLayout(this.ActualWidth);
            _appearanceReady = true;
            PopulateConcurrencyComboBox();
            PopulateDefaultConnectionMethodComboBox();
            LoadResolverControls();

            var savedLevel = AppSettings.DownloadConcurrencyLevel;

            var match = ConcurrencyComboBoxControl
                .Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => Equals(i.Tag, (int)savedLevel));

            if (match != null)
            {
                ConcurrencyComboBoxControl.SelectedItem = match;
                UpdateConcurrencyDescription(savedLevel);
            }

            var savedMethod = AppSettings.DefaultConnectionMethod;
            var methodMatch = DefaultConnectionMethodComboBoxControl
                .Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => Equals(i.Tag, (int)savedMethod));
            if (methodMatch != null)
            {
                DefaultConnectionMethodComboBoxControl.SelectedItem = methodMatch;
            }

            CachingToggleControl.IsOn = AppSettings.IsCachingEnabled;
            var savedViewerMode = AppSettings.ViewerMode;
            var viewerModeMatch = ViewerModeComboBoxControl
                .Items.OfType<ComboBoxItem>()
                .FirstOrDefault(i => string.Equals(i.Tag as string, savedViewerMode.ToString(), StringComparison.Ordinal));
            if (viewerModeMatch != null) ViewerModeComboBoxControl.SelectedItem = viewerModeMatch;
            ShowCssRefreshButtonToggleControl.IsOn = AppSettings.ShowCssRefreshButton;
            LoadLiveTileControls();

            LoadWikis();
            WikiListViewControl.ItemsSource = Wikis;
            WikiManager.WikisChanged += OnWikisChanged;

            try
            {
                CacheSizeTextControl.Text = "Calculating...";
                await UpdateCacheSizeAsync();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to update cache size: {ex.Message}");
                CacheSizeTextControl.Text = "Error";
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _isLoaded = false;
            ResolverPasswordControl.Password = "";
            WikiManager.WikisChanged -= OnWikisChanged;
        }

        private void LoadResolverControls()
        {
            var configuration = ResolverConfigurationService.Current?.Load();
            ResolverUrlControl.Text = configuration?.Endpoint.AbsoluteUri ?? "";
            ResolverUsernameControl.Text = configuration?.Username ?? "";
            ResolverPasswordControl.Password = "";
            if (ResolverVerifyHttpsToggle != null)
                ResolverVerifyHttpsToggle.IsOn = configuration?.VerifyHttps ?? true;
            ResolverStatusControl.Text = configuration != null ? "WikiFlareResolver configured. Available across the app. Leave the password blank to keep it." : "Configure WikiFlareResolver to enable proxy access. Credentials are stored in Windows Credential Locker.";
        }

        private void RefreshProxyChoice()
        {
            bool enabled = ResolverConfigurationService.Current?.Load() != null;
            var item = DefaultConnectionMethodComboBoxControl.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, (int)ConnectionMethod.HttpClientProxy));
            if (item != null) item.IsEnabled = enabled;
            if (!enabled && AppSettings.DefaultConnectionMethod == ConnectionMethod.HttpClientProxy)
            {
                AppSettings.DefaultConnectionMethod = ConnectionMethod.Auto;
                DefaultConnectionMethodComboBoxControl.SelectedItem = DefaultConnectionMethodComboBoxControl.Items.OfType<ComboBoxItem>().FirstOrDefault(i => Equals(i.Tag, (int)ConnectionMethod.Auto));
            }
        }

        protected void SaveResolverButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                bool verifyHttps = ResolverVerifyHttpsToggle?.IsOn ?? true;
                ResolverConfigurationService.Current.Save(ResolverUrlControl.Text, ResolverUsernameControl.Text, ResolverPasswordControl.Password, verifyHttps);
                LoadResolverControls(); RefreshProxyChoice();
            }
            catch (ArgumentException ex) { ResolverStatusControl.Text = ex.Message; }
            catch (Exception) { ResolverStatusControl.Text = "Windows could not save the WikiFlareResolver credentials. Your existing configuration has been kept."; }
        }

        protected void RemoveResolverButton_Click(object sender, RoutedEventArgs e)
        {
            try { ResolverConfigurationService.Current.Clear(); LoadResolverControls(); RefreshProxyChoice(); }
            catch (Exception) { ResolverStatusControl.Text = "Windows could not remove the WikiFlareResolver configuration. Try again."; }
        }

        protected async void ImportResolverButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileOpenPicker { SuggestedStartLocation = PickerLocationId.DocumentsLibrary };
                picker.FileTypeFilter.Add(".json");
                var file = await picker.PickSingleFileAsync();
                if (file == null) return;
                var json = JObject.Parse(await FileIO.ReadTextAsync(file));
                var resolver = json["Resolver"] as JObject ?? json;
                string username = (string)resolver.GetValue("Username", StringComparison.OrdinalIgnoreCase);
                string password = (string)resolver.GetValue("Password", StringComparison.OrdinalIgnoreCase);
                if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password)) { ResolverStatusControl.Text = "The file must contain Username and Password, optionally inside a Resolver object."; return; }
                string url = (string)(resolver.GetValue("Url", StringComparison.OrdinalIgnoreCase) ?? resolver.GetValue("Endpoint", StringComparison.OrdinalIgnoreCase));
                if (!string.IsNullOrWhiteSpace(url)) ResolverUrlControl.Text = url;
                ResolverUsernameControl.Text = username; ResolverPasswordControl.Password = password;
                ResolverStatusControl.Text = "Credentials imported. Check the WikiFlareResolver URL and select Save WikiFlareResolver to enable it.";
            }
            catch (Exception) { ResolverStatusControl.Text = "The WikiFlareResolver credentials could not be imported. Check the JSON file and try again."; }
        }

        protected void ViewerModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_appearanceReady) return;
            if (ViewerModeComboBoxControl.SelectedItem is ComboBoxItem item && Enum.TryParse(item.Tag as string, out ViewerMode mode))
            {
                AppSettings.ViewerMode = mode;
            }
        }

        protected void ShowCssRefreshButtonToggle_Toggled(object sender, RoutedEventArgs e)
        {
            var toggle = sender as ToggleSwitch;
            AppSettings.ShowCssRefreshButton = toggle.IsOn;
        }

        private void LoadLiveTileControls()
        {
            if (FindName("LiveTilesEnabledToggle") is ToggleSwitch enabledToggle)
                enabledToggle.IsOn = AppSettings.LiveTilesEnabled;
            if (FindName("LiveTileShowWikisToggle") is ToggleSwitch wikisToggle)
                wikisToggle.IsOn = AppSettings.LiveTileShowWikis;
            if (FindName("LiveTileShowAccountsToggle") is ToggleSwitch accountsToggle)
                accountsToggle.IsOn = AppSettings.LiveTileShowAccounts;
            if (FindName("LiveTileShowFavouritesToggle") is ToggleSwitch favsToggle)
                favsToggle.IsOn = AppSettings.LiveTileShowFavourites;
            if (FindName("LiveTileShowRandomToggle") is ToggleSwitch randomToggle)
                randomToggle.IsOn = AppSettings.LiveTileShowRandomArticles;
            UpdateLiveTileSubToggles(AppSettings.LiveTilesEnabled);
        }

        private void UpdateLiveTileSubToggles(bool enabled)
        {
            if (FindName("LiveTileShowWikisToggle") is ToggleSwitch wikisToggle) wikisToggle.IsEnabled = enabled;
            if (FindName("LiveTileShowAccountsToggle") is ToggleSwitch accountsToggle) accountsToggle.IsEnabled = enabled;
            if (FindName("LiveTileShowFavouritesToggle") is ToggleSwitch favsToggle) favsToggle.IsEnabled = enabled;
            if (FindName("LiveTileShowRandomToggle") is ToggleSwitch randomToggle) randomToggle.IsEnabled = enabled;
        }

        protected void LiveTilesEnabledToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_appearanceReady) return;
            bool isOn = ((ToggleSwitch)sender).IsOn;
            AppSettings.LiveTilesEnabled = isOn;
            UpdateLiveTileSubToggles(isOn);
            _ = LiveTileService.RefreshAsync();
        }

        protected void LiveTileOptionToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (!_appearanceReady) return;
            if (FindName("LiveTileShowWikisToggle") is ToggleSwitch wikisToggle)
                AppSettings.LiveTileShowWikis = wikisToggle.IsOn;
            if (FindName("LiveTileShowAccountsToggle") is ToggleSwitch accountsToggle)
                AppSettings.LiveTileShowAccounts = accountsToggle.IsOn;
            if (FindName("LiveTileShowFavouritesToggle") is ToggleSwitch favsToggle)
                AppSettings.LiveTileShowFavourites = favsToggle.IsOn;
            if (FindName("LiveTileShowRandomToggle") is ToggleSwitch randomToggle)
                AppSettings.LiveTileShowRandomArticles = randomToggle.IsOn;
            _ = LiveTileService.RefreshAsync();
        }

        private void PopulateConcurrencyComboBox()
        {
            // Store primitive option values so selection does not depend on boxed-enum projection.
            var mediumCores = Math.Max(2, Environment.ProcessorCount / 2);
            var highCores = Math.Max(2, Environment.ProcessorCount);
            var doubleCores = highCores * 2;

            ConcurrencyComboBoxControl.Items.Clear();
            ConcurrencyComboBoxControl.Items.Add(
                new ComboBoxItem { Content = $"Low (2 downloads)", Tag = (int)ConcurrencyLevel.Low }
            );
            ConcurrencyComboBoxControl.Items.Add(
                new ComboBoxItem
                {
                    Content = $"Medium ({mediumCores} downloads)",
                    Tag = (int)ConcurrencyLevel.Medium,
                }
            );
            ConcurrencyComboBoxControl.Items.Add(
                new ComboBoxItem
                {
                    Content = $"High ({highCores} downloads)",
                    Tag = (int)ConcurrencyLevel.High,
                }
            );
            ConcurrencyComboBoxControl.Items.Add(
                new ComboBoxItem
                {
                    Content = $"Double ({doubleCores} downloads)",
                    Tag = (int)ConcurrencyLevel.Double,
                }
            );
            ConcurrencyComboBoxControl.Items.Add(
                new ComboBoxItem
                {
                    Content = $"Extreme (256 downloads)",
                    Tag = (int)ConcurrencyLevel.Extreme,
                }
            );
            ConcurrencyComboBoxControl.Items.Add(
                new ComboBoxItem { Content = "Unlimited", Tag = (int)ConcurrencyLevel.Unlimited }
            );

        }

        private void PopulateDefaultConnectionMethodComboBox()
        {
            DefaultConnectionMethodComboBoxControl.Items.Clear();
            DefaultConnectionMethodComboBoxControl.Items.Add(
                new ComboBoxItem { Content = "Auto (Recommended)", Tag = (int)ConnectionMethod.Auto }
            );
            DefaultConnectionMethodComboBoxControl.Items.Add(
                new ComboBoxItem
                {
                    Content = "HttpClient (Recommended - Fastest)",
                    Tag = (int)ConnectionMethod.HttpClient,
                }
            );
            DefaultConnectionMethodComboBoxControl.Items.Add(
                new ComboBoxItem
                {
                    Content = WikiViewer.Uwp.Services.Browser.WebView2HostBridge.IsAvailable
                        ? "WebView2 (Backup - Compatibility)"
                        : "WebView (Backup - Compatibility)",
                    Tag = (int)ConnectionMethod.WebView,
                }
            );
            DefaultConnectionMethodComboBoxControl.Items.Add(
                new ComboBoxItem
                {
                    Content = "Proxy (Last Resort)",
                    Tag = (int)ConnectionMethod.HttpClientProxy,
                    IsEnabled = ResolverConfigurationService.Current?.Load() != null,
                }
            );
        }

        protected void DefaultConnectionMethodComboBox_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e
        )
        {
            if (
                DefaultConnectionMethodComboBoxControl.SelectedItem is ComboBoxItem selectedItem
                && selectedItem.Tag is int method
            )
            {
                AppSettings.DefaultConnectionMethod = (ConnectionMethod)method;
            }
        }

        private void UpdateConcurrencyDescription(ConcurrencyLevel level)
        {
            string description = "";
            switch (level)
            {
                case ConcurrencyLevel.Low:
                    description = "Recommended for slow or metered connections (2 threads).";
                    break;
                case ConcurrencyLevel.Medium:
                    description =
                        "Balanced performance. Recommended for most devices (1/2 CPU Core count).";
                    break;
                case ConcurrencyLevel.High:
                    description =
                        "Uses all available processor cores for faster loading on powerful devices (All CPU core count).";
                    break;
                case ConcurrencyLevel.Double:
                    description =
                        "Aggressive loading. May impact system responsiveness on some devices (Double core count).";
                    break;
                case ConcurrencyLevel.Extreme:
                    description =
                        "Warning: High values can lead to increased memory usage and may cause instability or rate-limiting by the wiki server (256 threads).";
                    break;
                case ConcurrencyLevel.Unlimited:
                    description =
                        "Warning: High values can lead to increased memory usage and may cause instability or rate-limiting by the wiki server (Unlimited).";
                    break;
            }
            ConcurrencyDescriptionTextControl.Text = description;
        }

        private async Task OnWikisChanged()
        {
            _ = Dispatcher.RunAsync(Windows.UI.Core.CoreDispatcherPriority.Normal, () => { if (_isLoaded) LoadWikis(); });
        }

        private void LoadWikis()
        {
            Wikis.Clear();
            foreach (var wiki in WikiManager.GetWikis().OrderBy(w => w.Name))
            {
                Wikis.Add(wiki);
            }
        }

        private async Task UpdateCacheSizeAsync()
        {
            var sizeInBytes = await ArticleCacheManager.GetCacheSizeAsync();
            var sizeInMb = sizeInBytes / 1024.0 / 1024.0;
            CacheSizeTextControl.Text = $"{sizeInMb:F2} MB used";
        }

        protected void CachingToggle_Toggled(object sender, RoutedEventArgs e)
        {
            var toggle = sender as ToggleSwitch;
            AppSettings.IsCachingEnabled = toggle.IsOn;
        }

        protected void ConcurrencyComboBox_SelectionChanged(
            object sender,
            SelectionChangedEventArgs e
        )
        {
            if (ConcurrencyComboBoxControl.SelectedItem is ComboBoxItem item && item.Tag is int value)
            {
                var level = (ConcurrencyLevel)value;
                AppSettings.DownloadConcurrencyLevel = level;
                UpdateConcurrencyDescription(level);
            }
        }

        protected async void ClearCacheButton_Click(object sender, RoutedEventArgs e)
        {
            var button = sender as Button;
            button.IsEnabled = false;
            await ArticleCacheManager.ClearCacheAsync();
            await MediaCacheService.ClearMappingsAsync();
            await UpdateCacheSizeAsync();
            button.IsEnabled = true;
        }

        private async void OnSettingsLoaded(object sender, RoutedEventArgs e)
        {
            this.Loaded -= OnSettingsLoaded;
            if (!Windows.Foundation.Metadata.ApiInformation.IsApiContractPresent("Windows.ApplicationModel.FullTrustAppContract", 1) ||
                AnalyticsInfo.VersionInfo.DeviceFamily != "Windows.Desktop")
            {
                return;
            }

            if (!(this.FindName("McpCompanionCard") is FrameworkElement card))
                return;

            foreach (string folderName in new[] { "WikiViewer.Mcp", "Mcp" })
            {
                var folder = await Package.Current.InstalledLocation.TryGetItemAsync(folderName) as StorageFolder;
                if (folder != null && await folder.TryGetItemAsync("WikiViewer.Mcp.exe") is StorageFile)
                {
                    card.Visibility = Visibility.Visible;
                    return;
                }
            }
        }

        protected async void CopyMcpConfiguration_Click(object sender, RoutedEventArgs e)
        {
            const string configuration = "{\n  \"mcpServers\": {\n    \"wiki-viewer\": { \"command\": \"wiki-viewer-mcp.exe\" }\n  }\n}";
            var data = new Windows.ApplicationModel.DataTransfer.DataPackage();
            data.SetText(configuration);
            Windows.ApplicationModel.DataTransfer.Clipboard.SetContent(data);
            await TipService.ShowNoticeAsync(
                this,
                "MCP configuration copied",
                "Paste it into your MCP client's settings."
            );
        }

        private bool _aboutOpen;

        protected async void AboutButton_Click(object sender, RoutedEventArgs e)
        {
            if (_aboutOpen) return;
            var package = Package.Current.Id;
            var version = package.Version;
            string architecture = package.Architecture == ProcessorArchitecture.Arm ? "ARM32" :
                package.Architecture == ProcessorArchitecture.Arm64 ? "ARM64" :
                package.Architecture.ToString().ToLowerInvariant();

            string deviceFamily = AnalyticsInfo.VersionInfo.DeviceFamily;
            string platform = deviceFamily == "Windows.Desktop" ? "Windows desktop" : deviceFamily.Replace("Windows.", "Windows ");

            var heading = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heading.Children.Add(new Image
            {
                Source = new BitmapImage(new Uri("ms-appx:///Assets/Square44x44Logo.altform-unplated_targetsize-256.png")),
                Width = 44,
                Height = 44,
                VerticalAlignment = VerticalAlignment.Center
            });
            var details = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            details.Children.Add(new TextBlock
            {
                Text = "WikiViewer",
                FontSize = 18,
                FontWeight = FontWeights.SemiBold,
                TextWrapping = TextWrapping.Wrap
            });
            details.Children.Add(new TextBlock
            {
                Text = $"Version {version.Major}.{version.Minor}.{version.Build}.{version.Revision} · {architecture} · {platform}",
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(details, 1);
            heading.Children.Add(details);

            var content = new StackPanel();
            content.Children.Add(heading);
            content.Children.Add(new TextBlock
            {
                Text = "A UWP client for browsing MediaWiki-based wikis without your web browser, online and offline (after caching).",
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12)
            });
            content.Children.Add(new TextBlock { Text = "Copyright © 2026 MegaBytesMe", Margin = new Thickness(0, 0, 0, 12) });

            const string project = "https://github.com/megabytesme/WikiViewer";
            content.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
                Inlines =
                {
                    new Run { Text = "Source code available on " },
                    AboutLink("GitHub", project),
                    new LineBreak(),
                    new Run { Text = "Anything wrong? Let me know: " },
                    AboutLink("Support", project + "/issues"),
                    new LineBreak(),
                    new Run { Text = "Privacy Policy: " },
                    AboutLink("Privacy Policy", project + "/blob/HEAD/PRIVACYPOLICY.md")
                }
            });
            content.Children.Add(new TextBlock
            {
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 0, 0, 12),
                Inlines =
                {
                    new Run { Text = "Like what you see? View my " },
                    AboutLink("GitHub", "https://github.com/megabytesme"),
                    new Run { Text = " and maybe my " },
                    AboutLink("Other Apps,", "https://apps.microsoft.com/search/publisher?name=MegaBytesMe"),
                    new Run { Text = " or consider buying me a coffee (supporting me) on " },
                    AboutLink("Ko-fi! :-)", "https://ko-fi.com/megabytesme")
                }
            });

            var dialog = new ContentDialog
            {
                Title = "About WikiViewer",
                Content = new ScrollViewer { Content = content, HorizontalScrollMode = ScrollMode.Disabled },
                PrimaryButtonText = "Close"
            };
            TipService.ApplyThemeIfSupported(dialog, this);

            Func<Task> selected = null;
            AddAboutAction(content, "Rate and Review This App", Symbol.Favorite, () =>
            {
                selected = async () =>
                {
                    if (!await ReviewRequestService.RequestReviewAsync())
                    {
                        await TipService.ShowNoticeAsync(
                            this,
                            "Microsoft Store unavailable",
                            "Open the Store to rate and review WikiViewer."
                        );
                    }
                };
                dialog.Hide();
            });
            AddAboutAction(content, "Leave a Tip", Symbol.Shop, () =>
            {
                selected = () => TipService.ShowTipsAsync(this);
                dialog.Hide();
            });

            _aboutOpen = true;
            try { await dialog.ShowAsync(); }
            finally { _aboutOpen = false; }
            if (selected != null) await selected();
        }

        private static void AddAboutAction(Panel content, string label, Symbol symbol, Action selected)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new SymbolIcon(symbol) { Margin = new Thickness(0, 0, 8, 0) });
            row.Children.Add(new TextBlock { Text = label });
            var button = new Button
            {
                Content = row,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 8)
            };
            AutomationProperties.SetName(button, label);
            button.Click += (sender, args) => selected();
            content.Children.Add(button);
        }

        private static Hyperlink AboutLink(string label, string address)
        {
            var link = new Hyperlink { NavigateUri = new Uri(address) };
            link.Inlines.Add(new Run { Text = label });
            return link;
        }

        protected async void DisclaimerButton_Click(object sender, RoutedEventArgs e)
        {
            var wikis = WikiManager.GetWikis();
            var hostsList = string.Join(", ", wikis.Select(w => w.Host));

            var textBlock = new TextBlock { TextWrapping = TextWrapping.Wrap };

            textBlock.Inlines.Add(
                new Run
                {
                    Text =
                        "This is an unofficial, third-party client for browsing MediaWiki sites. This app was created by ",
                }
            );
            textBlock.Inlines.Add(
                new Hyperlink
                {
                    NavigateUri = new Uri("https://github.com/megabytesme"),
                    Inlines = { new Run { Text = "MegaBytesMe" } },
                }
            );
            textBlock.Inlines.Add(
                new Run
                {
                    Text =
                        " and is not affiliated with, endorsed, or sponsored by the operators of any wiki.",
                }
            );
            textBlock.Inlines.Add(new LineBreak());
            textBlock.Inlines.Add(new LineBreak());
            textBlock.Inlines.Add(
                new Run
                {
                    Text =
                        $"All article data, content, and trademarks presented from the configured wikis ({hostsList}) are the property of those sites and their respective contributors. This app simply provides a native viewing experience for publicly available content.",
                }
            );

            var dialog = new ContentDialog
            {
                Title = "Disclaimer",
                Content = new ScrollViewer { Content = textBlock },
                PrimaryButtonText = "OK",
            };
            await dialog.ShowAsync();
        }

        protected abstract Type GetWikiDetailPageType();

        protected void WikiListView_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is WikiInstance wiki)
            {
                Frame.Navigate(GetWikiDetailPageType(), wiki.Id);
            }
        }

        protected void AddWikiButton_Click(object sender, RoutedEventArgs e)
        {
            Frame.Navigate(GetWikiDetailPageType(), true);
        }

        private string GetAppName() => "WikiViewer";

        private string GetAppVersion()
        {
            var version = Windows.ApplicationModel.Package.Current.Id.Version;
            return $"{version.Major}.{version.Minor}.{version.Build}.{version.Revision}";
        }

        protected async void EditThemeButton_Click(object sender, RoutedEventArgs e)
        {
            await ThemeManager.GetThemeCssAsync();
            var file = await ApplicationData.Current.LocalFolder.GetFileAsync(
                ThemeManager.ThemeCssFileName
            );
            if (file != null)
            {
                await Windows.System.Launcher.LaunchFileAsync(file);
            }
        }

        protected async void ResetThemeButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new ContentDialog
            {
                Title = "Reset Theme?",
                Content =
                    "This will restore the default article appearance. Your custom CSS will be overwritten. Are you sure?",
                PrimaryButtonText = "Reset Theme",
                SecondaryButtonText = "Cancel",
            };

            var result = await dialog.ShowAsync();
            if (result == ContentDialogResult.Primary)
            {
                await ThemeManager.ResetThemeToDefaultAsync();
            }
        }
    }
}
