using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WidgetDesk.Services;

namespace WidgetDesk.Controls;

public sealed partial class WeatherCard : UserControl
{
    public WeatherCard()
    {
        InitializeComponent();
    }

    public event EventHandler? SettingsRequested;

    public void ShowLoading()
    {
        DescText.Text = "Fetching weather…";
        RangeText.Text = string.Empty;
    }

    public void ShowError(string message)
    {
        GlyphText.Text = "\u26A0\uFE0F";
        TempText.Text = "--°";
        DescText.Text = message;
        RangeText.Text = string.Empty;
    }

    public void Apply(WeatherSnapshot snapshot, bool fahrenheit)
    {
        var unit = fahrenheit ? "°F" : "°C";

        PlaceText.Text = snapshot.Place.ToUpperInvariant();
        GlyphText.Text = snapshot.Glyph;
        TempText.Text = $"{Deg(snapshot.Temperature)}{unit}";
        DescText.Text = $"{snapshot.Description} · feels {Deg(snapshot.FeelsLike)}°";
        RangeText.Text = $"H {Deg(snapshot.High)}°   L {Deg(snapshot.Low)}°   ·   {snapshot.Humidity}% humidity";
    }

    private static string Deg(double value) => ((int)Math.Round(value)).ToString("0");

    private void Settings_Click(object sender, RoutedEventArgs e) =>
        SettingsRequested?.Invoke(this, EventArgs.Empty);
}
