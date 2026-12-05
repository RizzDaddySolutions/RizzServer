using Avalonia.Controls;
using Avalonia.Interactivity;
using RizzServer.Core.Api;

namespace RizzServer.App.Views;

/// <summary>
/// File ▸ Connect to Service. The API key is typed once: after a successful connection it is kept in the operating
/// system's secure store (see <see cref="ApiKeyStore"/>) under the service address, and filled in from there next time.
/// Typing a key replaces the saved one; <b>Forget saved key</b> or clearing <b>Remember</b> removes it.
/// </summary>
public partial class ConnectWindow : Window
{
    private const string DefaultUrl = "http://127.0.0.1:5080";

    /// <summary>The saved key of the address in the box, or null.</summary>
    private string? _savedKey;
    private Uri? _savedFor;
    private int _lookup;

    public ConnectWindow()
    {
        InitializeComponent();
        UrlBox.Text = UiSettings.Instance.LastServiceUrl is { Length: > 0 } last ? last : DefaultUrl;

        if (ApiKeyStore.IsAvailable)
        {
            RememberBox.Content = $"Remember the key on this computer (in {ApiKeyStore.StoreName})";
        }
        else
        {
            RememberBox.Content = "Remember the key on this computer";
            RememberBox.IsChecked = false;
            RememberBox.IsEnabled = false;
            RememberNote.Text = OperatingSystem.IsLinux()
                ? "No keyring was found (libsecret and a Secret Service such as GNOME Keyring or KWallet), so the key can't be saved securely and is asked for each time."
                : "No secure credential store is available, so the key is asked for each time.";
            RememberNote.IsVisible = true;
        }

        UrlBox.LostFocus += async (_, _) => await LookUpSavedKeyAsync();
        Opened += async (_, _) =>
        {
            await LookUpSavedKeyAsync();
            if (_savedKey is not null) ConnectButton.Focus();
            else (UrlBox.Text is { Length: > 0 } && UrlBox.Text != DefaultUrl ? KeyBox : UrlBox).Focus();
        };
    }

    /// <summary>Shows whether a key is saved for the address in the box. The keyring may be slow or ask to be unlocked, so this runs off the UI thread.</summary>
    private async Task LookUpSavedKeyAsync()
    {
        var ticket = ++_lookup;
        ShowTrusted(TryParseUrl(UrlBox.Text, out var parsed) ? parsed : null);
        if (!ApiKeyStore.IsAvailable || !TryParseUrl(UrlBox.Text, out var url))
        {
            ShowSaved(null, null);
            return;
        }
        if (_savedFor is not null && ApiKeyStore.AccountFor(_savedFor) == ApiKeyStore.AccountFor(url)) return;
        var key = await Task.Run(() => ApiKeyStore.Get(url));
        if (ticket == _lookup) ShowSaved(url, key);
    }

    private void ShowSaved(Uri? url, string? key)
    {
        _savedFor = url;
        _savedKey = key;
        SavedPanel.IsVisible = key is not null;
        SavedText.Text = key is null ? "" : $"A key for this address is saved in {ApiKeyStore.StoreName}. Leave the box empty to use it, or type a new key to replace it.";
        KeyBox.PlaceholderText = key is null
            ? "printed once when the service first starts (or: rizzserver-service keys create)"
            : "●●●●●●●● saved key";
    }

    private async void OnConnect(object? sender, RoutedEventArgs e)
    {
        ErrorText.IsVisible = false;
        if (!TryParseUrl(UrlBox.Text, out var url))
        {
            Fail("Enter the service address, for example http://192.168.1.20:5080");
            return;
        }

        ConnectButton.IsEnabled = false;
        ConnectButton.Content = "Connecting…";
        try
        {
            await LookUpSavedKeyAsync();
            var typed = KeyBox.Text?.Trim() ?? "";
            var usingSaved = typed.Length == 0 && _savedKey is not null;
            var key = usingSaved ? _savedKey! : typed;
            try
            {
                if (!await ConnectTrustingAsync(url, key)) return;
            }
            catch (ServiceApiException ex) when (ex.IsUnauthorized && usingSaved)
            {
                Fail("The service rejected the saved API key (it may have been revoked or replaced). Enter the current key; it will replace the saved one.");
                KeyBox.Focus();
                return;
            }

            UiSettings.Instance.LastServiceUrl = url.ToString().TrimEnd('/');
            UiSettings.Instance.Save();
            await RememberAsync(url, typed);
            Close(true);
        }
        catch (ServiceApiException ex) { Fail(ex.IsUnauthorized ? "The service rejected the API key." : ex.FullMessage); }
        catch (ServiceCertificateException ex) { Fail(ex.Message + " It was not trusted, so the app did not connect."); }
        catch (InvalidOperationException ex) { Fail(ex.Message); }
        finally
        {
            ConnectButton.IsEnabled = true;
            ConnectButton.Content = "Connect";
        }
    }

    /// <summary>
    /// Connects with the certificate pinned for this address. When the service's certificate is not trusted by the OS (the
    /// service's self-signed one) or differs from the pinned one, asks the user; if they trust it, pins its fingerprint and
    /// connects again. False when the user declined.
    /// </summary>
    private async Task<bool> ConnectTrustingAsync(Uri url, string key)
    {
        var account = ApiKeyStore.AccountFor(url);
        var pinned = UiSettings.Instance.TrustedCertificates.GetValueOrDefault(account);
        try
        {
            await AppState.Instance.ConnectRemoteAsync(url, key, pinned);
            return true;
        }
        catch (ServiceCertificateException ex)
        {
            if (!await Dialogs.TrustCertificateAsync(this, url, ex))
            {
                Fail(ex.Changed
                    ? "The service's certificate has changed and was not trusted, so the app did not connect."
                    : "The service's certificate was not trusted, so the app did not connect. Trust it, or install a certificate this computer trusts on the service.");
                return false;
            }
            UiSettings.Instance.TrustedCertificates[account] = ex.Certificate.Sha256;
            UiSettings.Instance.Save();
            AppState.Instance.LogInfo($"Trusted the HTTPS certificate of {account} (SHA-256 {ex.Certificate.Sha256Display}).");
            ShowTrusted(url);
            await AppState.Instance.ConnectRemoteAsync(url, key, ex.Certificate.Sha256);   // a second refusal propagates
            return true;
        }
    }

    private void ShowTrusted(Uri? url)
    {
        var pin = url is null ? null : UiSettings.Instance.TrustedCertificates.GetValueOrDefault(ApiKeyStore.AccountFor(url));
        CertPanel.IsVisible = pin is not null;
        CertText.Text = pin is null ? "" : $"You trusted this service's HTTPS certificate (SHA-256 {pin[..Math.Min(16, pin.Length)]}…).";
    }

    private void OnForgetCertificate(object? sender, RoutedEventArgs e)
    {
        if (!TryParseUrl(UrlBox.Text, out var url)) return;
        var account = ApiKeyStore.AccountFor(url);
        if (UiSettings.Instance.TrustedCertificates.Remove(account))
        {
            UiSettings.Instance.Save();
            AppState.Instance.LogInfo($"Stopped trusting the HTTPS certificate of {account}.");
        }
        ShowTrusted(url);
    }

    /// <summary>After a successful connection: save a newly typed key, or drop the saved one when Remember is cleared.</summary>
    private async Task RememberAsync(Uri url, string typed)
    {
        if (!ApiKeyStore.IsAvailable) return;
        if (RememberBox.IsChecked == true)
        {
            if (typed.Length == 0 || typed == _savedKey) return;
            if (await Task.Run(() => ApiKeyStore.Save(url, typed)) is { } problem) AppState.Instance.LogWarning(problem);
            else AppState.Instance.LogInfo($"Saved the API key for {ApiKeyStore.AccountFor(url)} in {ApiKeyStore.StoreName}.");
        }
        else if (_savedKey is not null && await Task.Run(() => ApiKeyStore.Forget(url)))
        {
            AppState.Instance.LogInfo($"Removed the saved API key for {ApiKeyStore.AccountFor(url)}.");
        }
    }

    private async void OnForget(object? sender, RoutedEventArgs e)
    {
        if (_savedFor is not { } url) return;
        await Task.Run(() => ApiKeyStore.Forget(url));
        AppState.Instance.LogInfo($"Removed the saved API key for {ApiKeyStore.AccountFor(url)}.");
        ShowSaved(url, null);
        KeyBox.Focus();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);

    private void Fail(string message)
    {
        ErrorText.Text = message;
        ErrorText.IsVisible = true;
    }

    /// <summary>Accepts "host:port" without a scheme (http is assumed).</summary>
    public static bool TryParseUrl(string? text, out Uri url)
    {
        url = null!;
        text = text?.Trim();
        if (string.IsNullOrEmpty(text)) return false;
        if (!text.Contains("://")) text = "http://" + text;
        if (!Uri.TryCreate(text, UriKind.Absolute, out var parsed) || parsed.Scheme is not ("http" or "https")) return false;
        url = parsed;
        return true;
    }
}
