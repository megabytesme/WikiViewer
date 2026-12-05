using System;
using System.Collections.Generic;
using System.Linq;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using WikiViewer.Core;
using WikiViewer.Core.Models;
using WikiViewer.Core.Services;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace WikiViewer.Uwp.Services
{
    public static class LiveTileService
    {
        private static readonly SemaphoreSlim _refreshLock = new SemaphoreSlim(1, 1);
        private static readonly Random _random = new Random();
        private static bool _initialized;

        public static void Initialize()
        {
            if (_initialized) return;
            _initialized = true;
            WikiManager.WikisChanged += (s, e) => _ = RefreshAsync();
            FavouritesService.FavouritesChanged += (s, e) => _ = RefreshAsync();
            AuthenticationService.AuthenticationStateChanged += (s, e) => _ = RefreshAsync();
            _ = RefreshAsync();
        }

        public static async Task RefreshAsync()
        {
            await _refreshLock.WaitAsync();
            try
            {
                TileUpdater updater;
                try
                {
                    updater = TileUpdateManager.CreateTileUpdaterForApplication();
                }
                catch (Exception)
                {
                    return;
                }

                if (!AppSettings.LiveTilesEnabled)
                {
                    updater.Clear();
                    return;
                }

                updater.EnableNotificationQueue(true);
                updater.Clear();

                var notifications = new List<Tuple<string, string, string>>();
                var wikis = WikiManager.GetWikis() ?? new List<WikiInstance>();

                if (AppSettings.LiveTileShowWikis && wikis.Count > 0)
                {
                    string names = string.Join(", ", wikis.Take(4).Select(w => w.Name));
                    if (wikis.Count > 4) names += $" (+{wikis.Count - 4})";
                    notifications.Add(Tuple.Create(
                        "Wikis",
                        $"{wikis.Count} configured",
                        names
                    ));
                }

                if (AppSettings.LiveTileShowAccounts && wikis.Count > 0)
                {
                    var accountEntries = new List<string>();
                    foreach (var wiki in wikis)
                    {
                        var loggedIn = AccountManager.GetAccountsForWiki(wiki.Id)
                            .Where(a => a.IsLoggedIn && !string.IsNullOrWhiteSpace(a.Username))
                            .Select(a => $"{a.Username} ({wiki.Name})");
                        accountEntries.AddRange(loggedIn);
                    }

                    if (accountEntries.Count > 0)
                    {
                        notifications.Add(Tuple.Create(
                            "Accounts",
                            $"{accountEntries.Count} signed in",
                            string.Join(", ", accountEntries.Take(3))
                        ));
                    }
                }

                if (AppSettings.LiveTileShowFavourites && wikis.Count > 0)
                {
                    var favEntries = new List<string>();
                    foreach (var wiki in wikis)
                    {
                        var favs = FavouritesService.GetFavourites(wiki.Id);
                        if (favs != null)
                        {
                            favEntries.AddRange(favs.Select(f => f.Replace('_', ' ')));
                        }
                    }

                    if (favEntries.Count > 0)
                    {
                        notifications.Add(Tuple.Create(
                            "Favourites",
                            $"{favEntries.Count} saved",
                            string.Join(", ", favEntries.Take(3))
                        ));
                    }
                }

                if (AppSettings.LiveTileShowRandomArticles && wikis.Count > 0)
                {
                    var randomItem = await TryGetRandomTileEntryAsync(wikis);
                    if (randomItem != null)
                    {
                        notifications.Add(randomItem);
                    }
                }

                foreach (var entry in notifications.Take(5))
                {
                    try
                    {
                        var xml = BuildTileXml(entry.Item1, entry.Item2, entry.Item3);
                        var doc = new XmlDocument();
                        doc.LoadXml(xml);
                        updater.Update(new TileNotification(doc));
                    }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            finally
            {
                _refreshLock.Release();
            }
        }

        private static async Task<Tuple<string, string, string>> TryGetRandomTileEntryAsync(List<WikiInstance> wikis)
        {
            var wiki = wikis[_random.Next(wikis.Count)];
            try
            {
                var worker = SessionManager.GetAnonymousWorkerForWiki(wiki);
                var title = await NetworkOperationTimeout.RunAsync(async () =>
                {
                    await worker.InitializeAsync(wiki.BaseUrl);
                    return await ArticleProcessingService.GetRandomPageTitleAsync(worker, wiki);
                }, TimeSpan.FromSeconds(8), "Live tile random article timed out.");

                if (!string.IsNullOrWhiteSpace(title))
                {
                    return Tuple.Create("Random Article", title.Replace('_', ' '), wiki.Name);
                }
            }
            catch (Exception) { }

            var fallbackFavs = FavouritesService.GetFavourites(wiki.Id);
            if (fallbackFavs != null && fallbackFavs.Count > 0)
            {
                string pick = fallbackFavs[_random.Next(fallbackFavs.Count)].Replace('_', ' ');
                return Tuple.Create("Featured Favourite", pick, wiki.Name);
            }
            return null;
        }

        private static string BuildTileXml(string header, string title, string subtitle)
        {
            string h = SecurityElement.Escape(header ?? string.Empty);
            string t = SecurityElement.Escape(title ?? string.Empty);
            string s = SecurityElement.Escape(subtitle ?? string.Empty);
            return $@"<tile>
  <visual branding=""nameAndLogo"">
    <binding template=""TileMedium"">
      <text hint-style=""caption"">{h}</text>
      <text hint-style=""body"" hint-wrap=""true"">{t}</text>
      <text hint-style=""captionSubtle"" hint-wrap=""true"">{s}</text>
    </binding>
    <binding template=""TileWide"">
      <text hint-style=""caption"">{h}</text>
      <text hint-style=""subtitle"" hint-wrap=""true"">{t}</text>
      <text hint-style=""captionSubtle"" hint-wrap=""true"">{s}</text>
    </binding>
    <binding template=""TileLarge"">
      <text hint-style=""subtitle"">{h}</text>
      <text hint-style=""title"" hint-wrap=""true"">{t}</text>
      <text hint-style=""bodySubtle"" hint-wrap=""true"">{s}</text>
    </binding>
  </visual>
</tile>";
        }
    }
}
