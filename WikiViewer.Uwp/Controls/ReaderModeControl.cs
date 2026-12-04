using WikiViewer.Core;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Media;

namespace WikiViewer.Uwp.Controls
{
    internal static class ReaderModeControl
    {
        public static void Update(AppBarButton button, ViewerMode mode)
        {
            string glyph = mode == ViewerMode.WikiText ? "\uE7C3" : mode == ViewerMode.WebView ? "\uEB41" : "\uE774";
            string label = mode == ViewerMode.WikiText ? "WikiText" : mode == ViewerMode.WebView ? "WebView" : "WebView - Classic";
            string description = mode == ViewerMode.WikiText
                ? "Reading mode: WikiText (native)"
                : mode == ViewerMode.WebView
                    ? "Reading mode: WebView (themed)"
                    : "Reading mode: WebView - Classic (unstyled)";
            button.Icon = new FontIcon { FontFamily = new FontFamily("Segoe MDL2 Assets"), Glyph = glyph };
            button.Label = label;
            AutomationProperties.SetName(button, description);
            ToolTipService.SetToolTip(button, description);
        }
    }
}
