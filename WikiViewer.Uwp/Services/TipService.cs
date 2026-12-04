using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Windows.ApplicationModel.Store;
using Windows.Foundation.Metadata;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Automation;
using Windows.UI.Xaml.Controls;

namespace WikiViewer.Uwp.Services
{
    public static class TipService
    {
        private static readonly string[] TipProductIds =
        {
            "tip_consumable_1",
            "tip_consumable_2",
            "tip_consumable_3",
        };

        private static bool _tipInProgress;

        public static async Task ShowTipsAsync(FrameworkElement themeOwner)
        {
            if (_tipInProgress) return;
            _tipInProgress = true;
            try
            {
                var listing = await CurrentApp.LoadListingInformationByProductIdsAsync(TipProductIds);
                var tips = TipProductIds
                    .Where(id => listing.ProductListings.ContainsKey(id))
                    .Select(id => listing.ProductListings[id])
                    .Where(tip => tip.ProductType == ProductType.Consumable)
                    .ToList();

                if (tips.Count == 0)
                {
                    await ShowNoticeAsync(
                        themeOwner,
                        "Tips unavailable",
                        "Tip options are available through the Microsoft Store when offered in your region."
                    );
                    return;
                }

                var content = new StackPanel();
                content.Children.Add(
                    new TextBlock
                    {
                        Text = "An optional tip supports development. All features are available without a tip.",
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 12),
                    }
                );

                string selected = null;
                var dialog = new ContentDialog
                {
                    Title = "Leave a tip",
                    Content = new ScrollViewer
                    {
                        Content = content,
                        HorizontalScrollMode = ScrollMode.Disabled,
                    },
                    PrimaryButtonText = "Cancel",
                };
                ApplyThemeIfSupported(dialog, themeOwner);

                foreach (var tip in tips)
                {
                    var button = new Button
                    {
                        Content = new TextBlock
                        {
                            Text = $"{tip.Name} · {tip.FormattedPrice}",
                            TextWrapping = TextWrapping.Wrap,
                        },
                        HorizontalAlignment = HorizontalAlignment.Stretch,
                        Margin = new Thickness(0, 0, 0, 8),
                    };
                    AutomationProperties.SetName(button, $"{tip.Name}, {tip.FormattedPrice}");
                    button.Click += (sender, args) =>
                    {
                        selected = tip.ProductId;
                        dialog.Hide();
                    };
                    content.Children.Add(button);
                }

                await dialog.ShowAsync();
                if (selected != null)
                {
                    await PurchaseTipAsync(themeOwner, selected);
                }
            }
            catch (Exception)
            {
                await ShowNoticeAsync(
                    themeOwner,
                    "Tips unavailable",
                    "The Microsoft Store could not complete this request. Open the Store or try again later."
                );
            }
            finally
            {
                _tipInProgress = false;
            }
        }

        private static async Task PurchaseTipAsync(FrameworkElement themeOwner, string productId)
        {
            var pending = (await CurrentApp.GetUnfulfilledConsumablesAsync())
                .FirstOrDefault(item => item.ProductId == productId);
            if (pending != null)
            {
                await FulfillTipAsync(themeOwner, productId, pending.TransactionId);
                return;
            }

            var purchase = await CurrentApp.RequestProductPurchaseAsync(productId);
            switch (purchase.Status)
            {
                case ProductPurchaseStatus.Succeeded:
                    await FulfillTipAsync(themeOwner, productId, purchase.TransactionId);
                    break;
                case ProductPurchaseStatus.NotFulfilled:
                    pending = (await CurrentApp.GetUnfulfilledConsumablesAsync())
                        .FirstOrDefault(item => item.ProductId == productId);
                    if (pending != null)
                    {
                        await FulfillTipAsync(themeOwner, productId, pending.TransactionId);
                    }
                    else
                    {
                        await ShowNoticeAsync(
                            themeOwner,
                            "Tip pending",
                            "The Store is still confirming this transaction. Try this tip again later."
                        );
                    }
                    break;
                case ProductPurchaseStatus.NotPurchased:
                    break;
                default:
                    await ShowNoticeAsync(
                        themeOwner,
                        "Tip could not be completed",
                        "Check the Microsoft Store and try again later."
                    );
                    break;
            }
        }

        private static async Task FulfillTipAsync(
            FrameworkElement themeOwner,
            string productId,
            Guid transactionId
        )
        {
            var result = await CurrentApp.ReportConsumableFulfillmentAsync(productId, transactionId);
            if (result == FulfillmentResult.Succeeded || result == FulfillmentResult.NothingToFulfill)
            {
                await ShowNoticeAsync(
                    themeOwner,
                    "Thank you for the tip",
                    "Your support helps keep development going."
                );
            }
            else
            {
                await ShowNoticeAsync(
                    themeOwner,
                    "Tip pending",
                    "Select this tip again to finish the existing transaction."
                );
            }
        }

        internal static void ApplyThemeIfSupported(ContentDialog dialog, FrameworkElement owner)
        {
            if (owner != null
                && ApiInformation.IsPropertyPresent("Windows.UI.Xaml.FrameworkElement", "ActualTheme"))
            {
                SetActualTheme(dialog, owner);
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetActualTheme(ContentDialog dialog, FrameworkElement owner)
        {
            dialog.RequestedTheme = owner.ActualTheme;
        }

        internal static async Task ShowNoticeAsync(
            FrameworkElement themeOwner,
            string title,
            string message
        )
        {
            var notice = new ContentDialog
            {
                Title = title,
                Content = new TextBlock
                {
                    Text = message,
                    TextWrapping = TextWrapping.Wrap,
                },
                PrimaryButtonText = "OK",
            };
            ApplyThemeIfSupported(notice, themeOwner);
            await notice.ShowAsync();
        }
    }
}
