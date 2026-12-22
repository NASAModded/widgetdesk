using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WidgetDesk.Services;
using Windows.Graphics;

namespace WidgetDesk;

public sealed partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly WeatherService _weather;
    private readonly AiService _ai = new();
    private readonly Func<UpdateInfo, Action<string>, Task<bool>>? _installUpdate;
    private bool _loadingModels;
    private bool _checkingUpdates;

    public SettingsWindow(
        AppSettings settings,
        WeatherService weather,
        Func<UpdateInfo, Action<string>, Task<bool>>? installUpdate = null)
    {
        InitializeComponent();

        _settings = settings;
        _weather = weather;
        _installUpdate = installUpdate;

        Title = "WidgetDesk settings";
        VersionText.Text = "Version " + UpdateService.CurrentVersionText;

        // Same acrylic material as the widgets: blurred wallpaper, light tint.
        if (AcrylicBackdrop.IsSupported)
        {
            SystemBackdrop = new AcrylicBackdrop();
        }

        CityBox.Text = settings.City ?? string.Empty;
        ProviderBox.SelectedIndex = ProviderIndex(EffectiveProvider(settings));
        AiBaseUrlBox.Text = settings.AiBaseUrl;
        AiModelBoxSet(settings.AiModel);
        AiKeyBox.Password = string.Empty;
        UpdateBaseUrlVisibility();

        UnitsBox.SelectedIndex = settings.UseFahrenheit ? 1 : 0;
        StartupSwitch.IsOn = settings.StartWithWindows;
        AutoUpdateSwitch.IsOn = settings.AutoUpdate;

        AppWindow.ResizeClient(new SizeInt32(540, 820));

        // Keep the caption bar in step with the content theme.
        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
        var dark = Application.Current.RequestedTheme == ApplicationTheme.Dark ? 1 : 0;
        Interop.Native.DwmSetWindowAttribute(hwnd, Interop.Native.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref dark, sizeof(int));

        var work = DisplayArea.Primary.WorkArea;
        AppWindow.Move(new PointInt32(
            work.X + (work.Width - 540) / 2,
            work.Y + Math.Max(0, (work.Height - 820) / 2)));

        if (!string.IsNullOrWhiteSpace(settings.AiKeyProtected) || ProviderName(ProviderBox.SelectedIndex) == "free")
        {
            DispatcherQueue.TryEnqueue(async () => await LoadModelsAsync(silent: true));
        }
    }

    public event EventHandler? Saved;

    private void AiModelBoxSet(string model) => ModelBox.Text = model;

    private void AiKey_LostFocus(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(AiKeyBox.Password)) return;

        var current = ProviderName(ProviderBox.SelectedIndex);
        if (current == "auto" || (current == "custom" && string.IsNullOrWhiteSpace(AiBaseUrlBox.Text)))
        {
            var detected = AiService.ResolveProvider("auto", AiKeyBox.Password);
            ProviderBox.SelectedIndex = ProviderIndex(detected);
            UpdateBaseUrlVisibility();
        }

        _ = LoadModelsAsync(silent: true);
    }

    private static string EffectiveProvider(AppSettings settings)
    {
        var provider = settings.AiProvider;

        if (string.Equals(provider, "auto", StringComparison.OrdinalIgnoreCase) ||
            (string.Equals(provider, "custom", StringComparison.OrdinalIgnoreCase) &&
             string.IsNullOrWhiteSpace(settings.AiBaseUrl)))
        {
            var key = SecretStore.Unprotect(settings.AiKeyProtected ?? string.Empty);
            if (!string.IsNullOrWhiteSpace(key))
            {
                return AiService.ResolveProvider("auto", key);
            }
        }

        return provider;
    }

    private void Provider_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (BaseUrlRow is null) return;
        UpdateBaseUrlVisibility();
    }

    private void UpdateBaseUrlVisibility()
    {
        BaseUrlRow.Visibility = ProviderName(ProviderBox.SelectedIndex) == "custom"
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private async void LoadModels_Click(object sender, RoutedEventArgs e) =>
        await LoadModelsAsync(silent: false);

    private async Task LoadModelsAsync(bool silent)
    {
        if (_loadingModels) return;

        var provider = ProviderName(ProviderBox.SelectedIndex);
        var key = AiKeyBox.Password;
        if (string.IsNullOrWhiteSpace(key))
        {
            key = SecretStore.Unprotect(_settings.AiKeyProtected ?? string.Empty);
        }

        if (string.IsNullOrWhiteSpace(key) && provider is not ("custom" or "openai" or "free"))
        {
            if (!silent) StatusText.Text = "Enter an API key first.";
            return;
        }

        _loadingModels = true;
        LoadModelsButton.IsEnabled = false;
        if (!silent) StatusText.Text = "Loading models…";

        try
        {
            var models = await _ai.ListModelsAsync(key, provider, AiBaseUrlBox.Text.Trim());

            ModelBox.ItemsSource = models;

            if (models.Count > 0 && string.IsNullOrWhiteSpace(ModelBox.Text))
            {
                ModelBox.Text = models[0];
            }

            StatusText.Text = models.Count == 0
                ? "No models returned for this key."
                : $"{models.Count} models available — pick one or type an id.";
        }
        catch (Exception ex)
        {
            ModelBox.ItemsSource = DefaultSuggestions(provider);
            if (!silent)
            {
                StatusText.Text = "Could not load models: " + ex.Message;
            }
        }
        finally
        {
            _loadingModels = false;
            LoadModelsButton.IsEnabled = true;
        }
    }

    private static List<string> DefaultSuggestions(string provider) => provider switch
    {
        "anthropic" => new List<string> { "claude-3-5-haiku-latest", "claude-3-5-sonnet-latest" },
        "gemini" => new List<string> { "gemini-2.0-flash", "gemini-2.0-pro" },
        "openrouter" => new List<string> { "openai/gpt-4o-mini", "anthropic/claude-3.5-sonnet" },
        "opencode-go" or "opencode" => new List<string> { "deepseek-v4.1-flash" },
        "free" => new List<string> { "openai-fast" },
        _ => new List<string> { "gpt-4o-mini", "gpt-4o" },
    };

    private void Model_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        // Suggestions are already filtered by the AutoSuggestBox.
    }

    private void Model_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string model)
        {
            sender.Text = model;
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        SaveButton.IsEnabled = false;
        StatusText.Text = string.Empty;

        try
        {
            var city = CityBox.Text.Trim();

            if (city.Length == 0)
            {
                _settings.City = null;
                _settings.Latitude = null;
                _settings.Longitude = null;
                _settings.PlaceName = null;
                _weather.ClearLocation();
            }
            else if (!string.Equals(city, _settings.City, StringComparison.OrdinalIgnoreCase) ||
                     _settings.Latitude is null)
            {
                StatusText.Text = "Looking up city…";
                var hit = await _weather.GeocodeAsync(city);

                if (hit is null)
                {
                    StatusText.Text = $"No match for \u201c{city}\u201d. Try a different spelling.";
                    return;
                }

                _settings.City = city;
                _settings.Latitude = hit.Value.Latitude;
                _settings.Longitude = hit.Value.Longitude;
                _settings.PlaceName = hit.Value.Place;
                _weather.SetLocation(hit.Value.Latitude, hit.Value.Longitude, hit.Value.Place);
            }

            _settings.UseFahrenheit = UnitsBox.SelectedIndex == 1;
            _settings.StartWithWindows = StartupSwitch.IsOn;
            _settings.AutoUpdate = AutoUpdateSwitch.IsOn;

            _settings.AiProvider = ProviderName(ProviderBox.SelectedIndex);
            _settings.AiBaseUrl = AiBaseUrlBox.Text.Trim();
            _settings.AiModel = ModelBox.Text.Trim();

            // Only replace the stored key when a new one was typed.
            if (!string.IsNullOrWhiteSpace(AiKeyBox.Password))
            {
                _settings.AiKeyProtected = SecretStore.Protect(AiKeyBox.Password.Trim());
            }

            SettingsStore.Save(_settings);
            Saved?.Invoke(this, EventArgs.Empty);
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Could not save settings. Check your connection.";
            Log.Write("settings save failed: " + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private static string ProviderName(int index) => index switch
    {
        0 => "free",
        2 => "openai",
        3 => "anthropic",
        4 => "gemini",
        5 => "openrouter",
        6 => "opencode-go",
        7 => "opencode",
        8 => "custom",
        _ => "auto",
    };

    private static int ProviderIndex(string? provider) => provider switch
    {
        "free" => 0,
        "auto" => 1,
        "openai" => 2,
        "anthropic" => 3,
        "gemini" => 4,
        "openrouter" => 5,
        "opencode-go" => 6,
        "opencode" => 7,
        "custom" => 8,
        _ => 1,
    };

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    // ---------------------------------------------------------------- updates

    /// <summary>Runs a manual update check; used by the tray's "Check for updates".</summary>
    public void BeginUpdateCheck() =>
        DispatcherQueue.TryEnqueue(async () => await CheckForUpdatesAsync());

    private async void CheckUpdates_Click(object sender, RoutedEventArgs e) =>
        await CheckForUpdatesAsync();

    private async Task CheckForUpdatesAsync()
    {
        if (_checkingUpdates)
        {
            return;
        }

        if (_installUpdate is null)
        {
            StatusText.Text = "Updates are not available in this build.";
            return;
        }

        _checkingUpdates = true;
        CheckUpdatesButton.IsEnabled = false;
        StatusText.Text = "Checking for updates…";

        try
        {
            using var http = UpdateService.CreateHttpClient();
            var info = await UpdateService.CheckAsync(http);

            if (info is null)
            {
                StatusText.Text = $"WidgetDesk {UpdateService.CurrentVersionText} is up to date.";
                return;
            }

            if (info.Sha256 is null)
            {
                StatusText.Text =
                    $"WidgetDesk {info.VersionText} is available, but its release has no SHA-256 checksum. " +
                    "Download it from GitHub.";
                return;
            }

            StatusText.Text = $"Downloading WidgetDesk {info.VersionText}…";
            void Report(string message) =>
                DispatcherQueue.TryEnqueue(() => StatusText.Text = message);

            var started = await _installUpdate(info, Report);
            if (!started)
            {
                StatusText.Text =
                    $"Could not start the update to WidgetDesk {info.VersionText} right now. " +
                    "Try again in a moment.";
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "Update check failed: " + ex.Message;
            Log.Write("manual update check failed: " + ex);
        }
        finally
        {
            _checkingUpdates = false;
            CheckUpdatesButton.IsEnabled = true;
        }
    }
}
