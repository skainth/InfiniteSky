namespace InfiniteSky.App.Views.Controls;

public partial class PassphrasePromptModal : ContentPage
{
    private readonly TaskCompletionSource<string?> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly bool _requireConfirmation;
    private readonly int _minLength;
    private bool _isClosing;

    public PassphrasePromptModal(
        string title,
        string message,
        string confirmText,
        bool requireConfirmation,
        int minLength)
    {
        InitializeComponent();

        _requireConfirmation = requireConfirmation;
        _minLength = Math.Max(1, minLength);

        TitleLabel.Text = title;
        MessageLabel.Text = message;
        ConfirmButton.Text = confirmText;
        ConfirmContainer.IsVisible = requireConfirmation;
    }

    public static async Task<string?> ShowAsync(
        Page hostPage,
        string title,
        string message,
        string confirmText = "Continue",
        bool requireConfirmation = false,
        int minLength = 1)
    {
        var modal = new PassphrasePromptModal(title, message, confirmText, requireConfirmation, minLength);
        await MainThread.InvokeOnMainThreadAsync(() => hostPage.Navigation.PushModalAsync(modal, animated: false));
        return await modal._tcs.Task;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();
        MainThread.BeginInvokeOnMainThread(() => PassphraseEntry.Focus());
    }

    protected override bool OnBackButtonPressed()
    {
        _ = CloseWithResultAsync(null);
        return true;
    }

    private void OnToggleMaskClicked(object? sender, EventArgs e)
    {
        var nextIsPassword = !PassphraseEntry.IsPassword;
        PassphraseEntry.IsPassword = nextIsPassword;
        ConfirmPassphraseEntry.IsPassword = nextIsPassword;
        ToggleMaskButton.Text = nextIsPassword ? "Show" : "Hide";
    }

    private async void OnCancelClicked(object? sender, EventArgs e)
    {
        await CloseWithResultAsync(null);
    }

    private async void OnConfirmClicked(object? sender, EventArgs e)
    {
        var value = PassphraseEntry.Text ?? string.Empty;
        if (value.Length < _minLength)
        {
            ErrorLabel.Text = _minLength > 1
                ? $"Passphrase must be at least {_minLength} characters."
                : "Please enter a passphrase.";
            ErrorLabel.IsVisible = true;
            return;
        }

        if (_requireConfirmation)
        {
            var confirm = ConfirmPassphraseEntry.Text ?? string.Empty;
            if (!string.Equals(value, confirm, StringComparison.Ordinal))
            {
                ErrorLabel.Text = "Passphrases do not match.";
                ErrorLabel.IsVisible = true;
                return;
            }
        }

        ErrorLabel.IsVisible = false;
        await CloseWithResultAsync(value);
    }

    private async Task CloseWithResultAsync(string? result)
    {
        if (_isClosing)
            return;

        _isClosing = true;
        PassphraseEntry.Text = string.Empty;
        ConfirmPassphraseEntry.Text = string.Empty;

        try
        {
            await Navigation.PopModalAsync(animated: false);
        }
        catch
        {
            // Ignore navigation teardown errors.
        }
        finally
        {
            _tcs.TrySetResult(result);
        }
    }
}
