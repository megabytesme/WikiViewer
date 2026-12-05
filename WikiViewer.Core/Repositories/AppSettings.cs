using System;
using WikiViewer.Core.Enums;
using WikiViewer.Core.Interfaces;
using WikiViewer.Core.Services;


namespace WikiViewer.Core
{
    public enum EditorThemeMode { Default, Light, Dark }
    public enum AppAppearance { Automatic = 0, Windows10 = 1, Windows10Fluent = 2, Windows11SunValley = 3 }
    public enum ViewerMode { WikiText = 0, WebView = 1, WebViewClassic = 2 }

    public enum ConcurrencyLevel
    {
        Low,
        Medium,
        High,
        Double,
        Extreme,
        Unlimited,
    }

    public static class AppSettings
    {
        public static bool ThemeNativeArticles
        {
            get => SettingsProvider.GetValue("ThemeNativeArticles", true);
            set => SettingsProvider.SetValue("ThemeNativeArticles", value);
        }
        public static AppAppearance Appearance
        {
            get
            {
                int current = SettingsProvider.GetValue("AppAppearanceV2", -1);
                if (current >= 0) return (AppAppearance)current;
                var migrated = AppThemeSupport.FromLegacyValue(SettingsProvider.GetValue("AppAppearance", 0));
                SettingsProvider.SetValue("AppAppearanceV2", (int)migrated);
                return migrated;
            }
            set
            {
                SettingsProvider.SetValue("AppAppearanceV2", (int)value);
            }
        }
        public static ISettingsProvider SettingsProvider { get; set; }

        private const string CachingEnabledKey = "IsCachingEnabled";
        private const string DisclaimerShownKey = "HasShownDisclaimer";
        private const string MaxConcurrentDownloadsKey = "MaxConcurrentDownloadsLevel";
        private const string ProxyDisclaimerKey = "HasAcceptedProxyDisclaimer";
        private const string EditorThemeKey = "EditorTheme";
        private const string ShowCssRefreshButtonKey = "ShowCssRefreshButton";
        private const string DefaultConnectionMethodKey = "DefaultConnectionMethodForNewWikis";
        private const string NativeReaderDefaultKey = "UseNativeReaderByDefault";
        private const string ViewerModeKey = "ViewerMode";

        private const string DefaultMainPageName = "Main Page";
        private const string LiveTilesEnabledKey = "LiveTilesEnabled";
        private const string LiveTileShowWikisKey = "LiveTileShowWikis";
        private const string LiveTileShowAccountsKey = "LiveTileShowAccounts";
        private const string LiveTileShowFavouritesKey = "LiveTileShowFavourites";
        private const string LiveTileShowRandomKey = "LiveTileShowRandomArticles";

        public static bool LiveTilesEnabled
        {
            get => SettingsProvider.GetValue(LiveTilesEnabledKey, true);
            set => SettingsProvider.SetValue(LiveTilesEnabledKey, value);
        }

        public static bool LiveTileShowWikis
        {
            get => SettingsProvider.GetValue(LiveTileShowWikisKey, true);
            set => SettingsProvider.SetValue(LiveTileShowWikisKey, value);
        }

        public static bool LiveTileShowAccounts
        {
            get => SettingsProvider.GetValue(LiveTileShowAccountsKey, true);
            set => SettingsProvider.SetValue(LiveTileShowAccountsKey, value);
        }

        public static bool LiveTileShowFavourites
        {
            get => SettingsProvider.GetValue(LiveTileShowFavouritesKey, true);
            set => SettingsProvider.SetValue(LiveTileShowFavouritesKey, value);
        }

        public static bool LiveTileShowRandomArticles
        {
            get => SettingsProvider.GetValue(LiveTileShowRandomKey, true);
            set => SettingsProvider.SetValue(LiveTileShowRandomKey, value);
        }

        public static bool IsCachingEnabled
        {
            get => SettingsProvider.GetValue(CachingEnabledKey, true);
            set => SettingsProvider.SetValue(CachingEnabledKey, value);
        }

        public static bool HasShownDisclaimer
        {
            get => SettingsProvider.GetValue(DisclaimerShownKey, false);
            set => SettingsProvider.SetValue(DisclaimerShownKey, value);
        }

        public static bool HasAcceptedProxyDisclaimer
        {
            get => SettingsProvider.GetValue(ProxyDisclaimerKey, false);
            set => SettingsProvider.SetValue(ProxyDisclaimerKey, value);
        }

        public static ConcurrencyLevel DownloadConcurrencyLevel
        {
            get =>
                (ConcurrencyLevel)
                    SettingsProvider.GetValue(
                        MaxConcurrentDownloadsKey,
                        (int)ConcurrencyLevel.Medium
                    );
            set => SettingsProvider.SetValue(MaxConcurrentDownloadsKey, (int)value);
        }

        public static EditorThemeMode EditorTheme
        {
            get
            {
                var themeName = SettingsProvider.GetValue(
                    EditorThemeKey,
                    EditorThemeMode.Default.ToString()
                );
                return Enum.TryParse(themeName, out EditorThemeMode parsedTheme)
                    ? parsedTheme
                    : EditorThemeMode.Default;
            }
            set => SettingsProvider.SetValue(EditorThemeKey, value.ToString());
        }

        public static bool ShowCssRefreshButton
        {
            get => SettingsProvider.GetValue(ShowCssRefreshButtonKey, false);
            set => SettingsProvider.SetValue(ShowCssRefreshButtonKey, value);
        }

        public static ViewerMode ViewerMode
        {
            get
            {
                int saved = SettingsProvider.GetValue(ViewerModeKey, -1);
                if (saved >= 0 && Enum.IsDefined(typeof(ViewerMode), saved))
                    return (ViewerMode)saved;
                var migrated = SettingsProvider.GetValue(NativeReaderDefaultKey, true)
                    ? ViewerMode.WikiText
                    : ViewerMode.WebView;
                SettingsProvider.SetValue(ViewerModeKey, (int)migrated);
                return migrated;
            }
            set => SettingsProvider.SetValue(ViewerModeKey, (int)value);
        }

        public static int MaxConcurrentDownloads
        {
            get
            {
                switch (DownloadConcurrencyLevel)
                {
                    case ConcurrencyLevel.Low:
                        return 2;
                    case ConcurrencyLevel.Medium:
                        return Math.Max(2, Environment.ProcessorCount / 2);
                    case ConcurrencyLevel.High:
                        return Math.Max(2, Environment.ProcessorCount);
                    case ConcurrencyLevel.Double:
                        return Math.Max(2, Environment.ProcessorCount * 2);
                    case ConcurrencyLevel.Extreme:
                        return 256;
                    case ConcurrencyLevel.Unlimited:
                        return int.MaxValue;
                    default:
                        return Environment.ProcessorCount;
                }
            }
        }

        public static ConnectionMethod DefaultConnectionMethod
        {
            get =>
                (ConnectionMethod)
                    SettingsProvider.GetValue(
                        DefaultConnectionMethodKey,
                        (int)ConnectionMethod.Auto
                    );
            set => SettingsProvider.SetValue(DefaultConnectionMethodKey, (int)value);
        }

        public static string MainPageName => DefaultMainPageName;
    }
}
