using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Foundation.Metadata;
using Windows.Services.Store;
using Windows.Storage;
using Windows.System;

namespace WikiViewer.Uwp.Services
{
    public static class ReviewRequestService
    {
        public const string StoreProductId = "9nxgg8m4xf48";
        private static readonly ApplicationDataContainer _localSettings = ApplicationData
            .Current
            .LocalSettings;
        private const string LaunchCountKey = "AppLaunchCount";
        private const string PageLoadCountKey = "PageLoadCount";
        private const string ReviewRequestShownKey = "ReviewRequestShown";

        public static bool CanRequestReview
        {
            get
            {
                bool alreadyShown = _localSettings.Values[ReviewRequestShownKey] as bool? ?? false;
                int launchCount = _localSettings.Values[LaunchCountKey] as int? ?? 0;
                int pageLoadCount = _localSettings.Values[PageLoadCountKey] as int? ?? 0;

                return !alreadyShown && launchCount >= 2 && pageLoadCount >= 5;
            }
        }

        public static bool HasRequestedReview
        {
            get
            {
                return _localSettings.Values[ReviewRequestShownKey] as bool? ?? false;
            }
            set
            {
                _localSettings.Values[ReviewRequestShownKey] = value;
            }
        }

        public static void Initialize()
        {
            // StoreContext is resolved on demand when RequestRateAndReviewAppAsync is supported.
        }

        public static void IncrementLaunchCount()
        {
            int launchCount = _localSettings.Values[LaunchCountKey] as int? ?? 0;
            _localSettings.Values[LaunchCountKey] = launchCount + 1;
        }

        public static void IncrementPageLoadCount()
        {
            int pageLoads = _localSettings.Values[PageLoadCountKey] as int? ?? 0;
            _localSettings.Values[PageLoadCountKey] = pageLoads + 1;
        }

        public static async void RequestReview()
        {
            await RequestReviewAsync();
        }

        public static async Task<bool> RequestReviewAsync()
        {
            _localSettings.Values[ReviewRequestShownKey] = true;

            if (ApiInformation.IsMethodPresent("Windows.Services.Store.StoreContext", "RequestRateAndReviewAppAsync"))
            {
                try
                {
                    if (await TryRequestStoreReviewAsync())
                    {
                        return true;
                    }
                }
                catch (COMException) { }
                catch (Exception) { }
            }

            try
            {
                var reviewUri = new Uri($"ms-windows-store://review/?ProductId={StoreProductId}");
                return await Launcher.LaunchUriAsync(reviewUri);
            }
            catch (COMException) { }
            catch (Exception) { }

            return false;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static async Task<bool> TryRequestStoreReviewAsync()
        {
            var context =
                User.GetDefault() != null
                    ? StoreContext.GetForUser(User.GetDefault())
                    : StoreContext.GetDefault();
            if (context == null)
            {
                return false;
            }

            var result = await context.RequestRateAndReviewAppAsync();
            return result.Status == StoreRateAndReviewStatus.Succeeded
                || result.Status == StoreRateAndReviewStatus.CanceledByUser;
        }

        public static void TryRequestReview()
        {
            if (CanRequestReview)
            {
                RequestReview();
            }
        }
    }
}
