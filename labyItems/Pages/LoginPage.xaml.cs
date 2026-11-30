using labyItems.Services;
using labyItems.Helpers;

namespace labyItems.Pages;

public partial class LoginPage : ContentPage
{
    private bool _isSigningIn;
    private bool _storageWarmupStarted;
    private readonly Func<Task>? _prepareStorage;

    public LoginPage() : this(null) { }

    internal LoginPage(Func<Task>? prepareStorage)
    {
        _prepareStorage = prepareStorage;
        InitializeComponent();
        UsernameEntry.Autofilled += OnCredentialsAutofilled;
        PasswordEntry.Autofilled += OnCredentialsAutofilled;
        UsernameEntry.HandlerChanged += (_, _) => ConfigureAutofill();
        PasswordEntry.HandlerChanged += (_, _) => ConfigureAutofill();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        if (_prepareStorage == null || _storageWarmupStarted)
            return;

        _storageWarmupStarted = true;
        Dispatcher.Dispatch(WarmStorageAsync);
    }

    private async void WarmStorageAsync()
    {
        try { await _prepareStorage!(); }
        catch (Exception) { /* The next sign-in attempt retries preparation. */ }
    }

    private async Task<bool> WaitForStorageAsync()
    {
        if (_prepareStorage == null)
            return true;

        try
        {
            var preparation = _prepareStorage();
            StorageProgress.IsVisible = !preparation.IsCompleted;
            await preparation;
            return true;
        }
        catch (Exception)
        {
            StorageProgress.IsVisible = false;
            await DisplayAlert("Local storage unavailable",
                "Local storage could not be prepared. Tap Sign in or Log in as guest to retry.", "OK");
            return false;
        }
        finally
        {
            StorageProgress.IsVisible = false;
        }
    }

    private async void OnLoginClicked(object sender, EventArgs e)
    {
        if (_isSigningIn) return;
        await SignInAsync((UsernameEntry.Text ?? "").Trim(), PasswordEntry.Text ?? "");
    }

    private async Task SignInAsync(string email, string password)
    {
        DismissCredentialKeyboard();
        SetSigningIn(true);
        try
        {
            if (await WaitForStorageAsync())
                await CompleteSignInAsync(email, password);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            await DisplayAlert("Login failed", "incorrect username or password", "OK");
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or IOException or UnauthorizedAccessException)
        {
            await DisplayAlert("Account storage locked", "Your local account data could not be opened. It has been preserved. Please try again.", "OK");
        }
        finally { SetSigningIn(false); }
    }

    private async Task CompleteSignInAsync(string email, string password)
    {
        if (!await LabyrintheSession.Shared.LoginAsync(email, password))
        {
            await DisplayAlert("Login failed", "incorrect username or password", "OK");
            return;
        }
        PasswordEntry.Text = string.Empty;
        await TryOpenHomeAsync();
    }

    private async Task TryOpenHomeAsync()
    {
        try
        {
            await AccountDataAccess.Workspace!.OpenAsync();
            AccountStorageCoordinator.ResetCaches();
            if (Window != null) Window.Page = new NavigationPage(new ItemRoutePage());
        }
        catch (Exception ex)
        {
            LabyrintheSession.Shared.Logout();
            RuntimeLog.Write("STARTUP", "Could not open the account workspace.", ex);
            await DisplayAlert("Account storage locked",
                "Your local account data could not be opened. It has been preserved. Please try again.", "OK");
        }
    }

    private void SetSigningIn(bool value)
    {
        _isSigningIn = value;
        LoginButton.IsEnabled = GuestLoginButton.IsEnabled = PasswordVisibilityButton.IsEnabled = !value;
        UsernameEntry.IsEnabled = PasswordEntry.IsEnabled = !value;
    }

    private void OnCredentialsAutofilled()
    {
        // Run after both fields have been filled and the provider restores focus.
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(150), () =>
        {
            if (Window == null || string.IsNullOrWhiteSpace(UsernameEntry.Text) || string.IsNullOrEmpty(PasswordEntry.Text)) return;
            DismissCredentialKeyboard();
        });
    }

    private void DismissCredentialKeyboard()
    {
        UsernameEntry.Unfocus();
        PasswordEntry.Unfocus();
#if ANDROID
        if (Handler?.PlatformView is Android.Views.View page)
        {
            page.FocusableInTouchMode = true;
            page.RequestFocus();
            if (page.Context?.GetSystemService(Android.Content.Context.InputMethodService) is Android.Views.InputMethods.InputMethodManager keyboard)
                keyboard.HideSoftInputFromWindow(page.WindowToken, Android.Views.InputMethods.HideSoftInputFlags.None);
        }
#endif
    }

    private void ConfigureAutofill()
    {
#if ANDROID
        if (!OperatingSystem.IsAndroidVersionAtLeast(26)) return;
        if (UsernameEntry.Handler?.PlatformView is Android.Widget.EditText email)
            email.SetAutofillHints(Android.Views.View.AutofillHintUsername);
        if (PasswordEntry.Handler?.PlatformView is Android.Widget.EditText password)
            password.SetAutofillHints(Android.Views.View.AutofillHintPassword);
#elif IOS || MACCATALYST
        if (UsernameEntry.Handler?.PlatformView is UIKit.UITextField email)
            email.TextContentType = UIKit.UITextContentType.Username;
        if (PasswordEntry.Handler?.PlatformView is UIKit.UITextField password)
            password.TextContentType = UIKit.UITextContentType.Password;
#endif
    }

    private void OnUsernameCompleted(object sender, EventArgs e) => PasswordEntry.Focus();

    private void OnTogglePasswordClicked(object sender, EventArgs e)
    {
        PasswordEntry.IsPassword = !PasswordEntry.IsPassword;
        PasswordVisibilityButton.Text = PasswordEntry.IsPassword ? FontAwesomeGlyphs.Eye : FontAwesomeGlyphs.EyeSlash;
        SemanticProperties.SetDescription(PasswordVisibilityButton, PasswordEntry.IsPassword ? "Show password" : "Hide password");
    }

    private async void OnGuestLoginClicked(object sender, EventArgs e)
    {
        if (_isSigningIn) return;
        SetSigningIn(true);
        try
        {
            if (!await WaitForStorageAsync())
                return;
            LabyrintheSession.Shared.LoginAsGuest();
            PasswordEntry.Text = string.Empty;
            await TryOpenHomeAsync();
        }
        finally { SetSigningIn(false); }
    }
}
