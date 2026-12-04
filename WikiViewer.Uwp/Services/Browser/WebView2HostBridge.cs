using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel;
using Windows.ApplicationModel.AppService;
using Windows.ApplicationModel.Background;
using Windows.Foundation.Collections;
using Windows.Foundation.Metadata;
using Windows.Storage;
using Windows.System.Profile;

namespace WikiViewer.Uwp.Services.Browser
{
    public static class WebView2HostBridge
    {
        public const string AppServiceName = "com.megabytesme.wikiviewer.webview2";

        private static readonly SemaphoreSlim _connectLock = new SemaphoreSlim(1, 1);
        private static TaskCompletionSource<AppServiceConnection> _pendingConnection;
        private static BackgroundTaskDeferral _deferral;
        private static AppServiceConnection _connection;
        private static bool? _isAvailable;

        public static bool IsAvailable => _isAvailable == true;

        public static async Task<bool> IsAvailableAsync()
        {
            if (_isAvailable.HasValue)
                return _isAvailable.Value;

            bool available = await ProbeAsync();
            _isAvailable = available;
            return available;
        }

        private static async Task<bool> ProbeAsync()
        {
            try
            {
                if (!ApiInformation.IsApiContractPresent("Windows.ApplicationModel.FullTrustAppContract", 1))
                    return false;

                if (AnalyticsInfo.VersionInfo.DeviceFamily != "Windows.Desktop")
                    return false;

                var folder = await Package.Current.InstalledLocation.TryGetItemAsync("WikiViewer.WebView2Host") as StorageFolder;
                if (folder == null || !(await folder.TryGetItemAsync("WikiViewer.WebView2Host.exe") is StorageFile))
                    return false;

                var response = await SendAsync(new ValueSet { { "cmd", "ping" } });
                return response != null && response.TryGetValue("ok", out var ok) && ok is bool b && b;
            }
            catch
            {
                return false;
            }
        }

        public static void AttachConnection(AppServiceConnection connection, BackgroundTaskDeferral deferral)
        {
            _deferral = deferral;
            _connection = connection;
            _connection.ServiceClosed += (s, e) =>
            {
                _connection = null;
                _deferral?.Complete();
                _deferral = null;
            };
            _pendingConnection?.TrySetResult(connection);
        }

        private static async Task<AppServiceConnection> EnsureConnectedAsync()
        {
            if (_connection != null)
                return _connection;

            await _connectLock.WaitAsync();
            try
            {
                if (_connection != null)
                    return _connection;

                _pendingConnection = new TaskCompletionSource<AppServiceConnection>();
                await LaunchHostAsync();

                var completed = await Task.WhenAny(_pendingConnection.Task, Task.Delay(8000));
                if (completed != _pendingConnection.Task)
                    return null;

                return await _pendingConnection.Task;
            }
            finally
            {
                _pendingConnection = null;
                _connectLock.Release();
            }
        }

        private static async Task LaunchHostAsync()
        {
            var launcherType = Type.GetType("Windows.ApplicationModel.FullTrustProcessLauncher, Windows, ContentType=WindowsRuntime");
            var method = launcherType?.GetMethod("LaunchFullTrustProcessForCurrentAppAsync", new[] { typeof(string) });
            if (method == null)
                throw new PlatformNotSupportedException("FullTrustProcessLauncher is unavailable.");

            var asyncAction = method.Invoke(null, new object[] { "WebView2HostGroup" }) as Windows.Foundation.IAsyncAction;
            if (asyncAction != null)
                await asyncAction.AsTask();
        }

        public static async Task<ValueSet> SendAsync(ValueSet message)
        {
            var conn = await EnsureConnectedAsync();
            if (conn == null)
                return null;

            var response = await conn.SendMessageAsync(message);
            if (response.Status == AppServiceResponseStatus.Success)
                return response.Message;

            return null;
        }
    }
}
