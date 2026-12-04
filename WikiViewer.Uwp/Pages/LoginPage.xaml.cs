using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using WikiViewer.Core.Models;
using WikiViewer.Core.Services;
using WikiViewer.Uwp.Pages;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;

namespace WikiViewer.Uwp
{
    public sealed partial class LoginPage : LoginPageBase
    {
        public LoginPage()
        {
            this.InitializeComponent();
        }

        protected override TextBlock LoginTitleTextBlock => LoginTitle;
        protected override TextBox UsernameTextBox => UsernameBox;
        protected override PasswordBox UserPasswordBox => PasswordBox;
        protected override CheckBox RememberMeCheckBoxControl => RememberMeCheckBox;
        protected override Button LoginButtonControl => LoginButton;
        protected override ProgressRing LoadingProgressRing => LoadingRing;
        protected override TextBlock ErrorTextBlockControl => ErrorTextBlock;

        protected override Type GetCreateAccountPageType() => typeof(Pages.CreateAccountPage);

        protected override async Task<bool> ShowInteractiveLoginAsync(
            AuthUiRequiredException authException,
            Account account,
            AuthenticationService authService
        )
        {
            var currentException = authException;

            while (currentException != null)
            {
                var loginResult = currentException.LoginResult;
                var panel = new WikiViewer.Uwp.Controls.SpacedPanel { Spacing = 12 };
                var inputs = new Dictionary<string, Func<string>>();

                if (loginResult?.Requests != null)
                {
                    foreach (var request in loginResult.Requests)
                    {
                        if (request?.Fields == null)
                            continue;

                        foreach (var field in request.Fields)
                        {
                            panel.Children.Add(
                                new TextBlock
                                {
                                    Text = string.IsNullOrWhiteSpace(field.Value?.Label)
                                        ? field.Key
                                        : field.Value.Label,
                                    TextWrapping = TextWrapping.Wrap,
                                    Margin = new Thickness(0, 8, 0, 0),
                                }
                            );

                            if (string.Equals(field.Value?.Type, "password", StringComparison.OrdinalIgnoreCase))
                            {
                                var passwordBox = new PasswordBox
                                {
                                    PlaceholderText = field.Value?.Help ?? string.Empty,
                                };
                                panel.Children.Add(passwordBox);
                                inputs[field.Key] = () => passwordBox.Password;
                            }
                            else
                            {
                                var textBox = new TextBox
                                {
                                    PlaceholderText = field.Value?.Help ?? string.Empty,
                                };
                                panel.Children.Add(textBox);
                                inputs[field.Key] = () => textBox.Text;
                            }
                        }
                    }
                }

                var dialog = new ContentDialog
                {
                    Title = "Two-Factor Authentication",
                    Content = panel,
                    PrimaryButtonText = "Submit",
                    CloseButtonText = "Cancel",
                };

                var result = await dialog.ShowAsync();
                if (result != ContentDialogResult.Primary)
                {
                    authService.CancelPendingLogin();
                    ErrorTextBlockControl.Text = "Verification was cancelled.";
                    return false;
                }

                var fieldData = inputs.ToDictionary(kvp => kvp.Key, kvp => kvp.Value());
                LoadingProgressRing.IsActive = true;
                LoginButtonControl.IsEnabled = false;
                try
                {
                    await authService.ContinueLoginAsync(fieldData);
                    ErrorTextBlockControl.Text = string.Empty;
                    return true;
                }
                catch (AuthUiRequiredException nextException)
                {
                    currentException = nextException;
                    ErrorTextBlockControl.Text = string.IsNullOrWhiteSpace(nextException.LoginResult?.message)
                        ? "Additional verification is required. Please check your code and try again."
                        : nextException.LoginResult.message;
                }
                catch (Exception ex)
                {
                    authService.CancelPendingLogin();
                    ErrorTextBlockControl.Text = $"An error occurred: {ex.Message}";
                    return false;
                }
                finally
                {
                    LoadingProgressRing.IsActive = false;
                    LoginButtonControl.IsEnabled = true;
                }
            }

            return false;
        }
    }
}
