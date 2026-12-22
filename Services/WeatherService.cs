using System.Globalization;
using System.Text.Json;

namespace WidgetDesk.Services;

public sealed record WeatherSnapshot(
    string Place,
    double Temperature,
    double FeelsLike,
    double High,
    double Low,
    string Description,
    string Glyph,
    int Humidity,
    double Wind,
    DateTimeOffset Updated);

public sealed class WeatherService
{
    private readonly HttpClient _http = new()
    {
        Timeout = TimeSpan.FromSeconds(20),
        DefaultRequestHeaders =
        {
            { "User-Agent", "WidgetDesk/1.0 (desktop widgets)" },
        },
    };

    public double? Latitude { get; private set; }
    public double? Longitude { get; private set; }
    public string? PlaceName { get; private set; }

    public void SetLocation(double latitude, double longitude, string place)
    {
        Latitude = latitude;
        Longitude = longitude;
        PlaceName = place;
    }

    public void ClearLocation()
    {
        Latitude = null;
        Longitude = null;
        PlaceName = null;
    }

    /// <summary>Resolves a typed city name to coordinates using Open-Meteo geocoding.</summary>
    public async Task<(double Latitude, double Longitude, string Place)?> GeocodeAsync(
        string query, CancellationToken ct = default)
    {
        var url = "https://geocoding-api.open-meteo.com/v1/search" +
                  $"?name={Uri.EscapeDataString(query)}&count=1&language=en&format=json";

        using var doc = JsonDocument.Parse(await _http.GetStringAsync(url, ct));
        if (!doc.RootElement.TryGetProperty("results", out var results) ||
            results.GetArrayLength() == 0)
        {
            return null;
        }

        var first = results[0];
        var lat = first.GetProperty("latitude").GetDouble();
        var lon = first.GetProperty("longitude").GetDouble();
        var name = first.GetProperty("name").GetString() ?? query;

        var label = name;
        if (first.TryGetProperty("admin1", out var admin) && admin.GetString() is { Length: > 0 } region)
        {
            label = $"{name}, {region}";
        }
        else if (first.TryGetProperty("country_code", out var cc) && cc.GetString() is { Length: > 0 } code)
        {
            label = $"{name}, {code}";
        }

        return (lat, lon, label);
    }

    public async Task<WeatherSnapshot> FetchAsync(bool fahrenheit, CancellationToken ct = default)
    {
        if (Latitude is null || Longitude is null)
        {
            await LocateAsync(ct);
        }

        var lat = Latitude!.Value.ToString("0.####", CultureInfo.InvariantCulture);
        var lon = Longitude!.Value.ToString("0.####", CultureInfo.InvariantCulture);

        var url = "https://api.open-meteo.com/v1/forecast" +
                  $"?latitude={lat}&longitude={lon}" +
                  "&current=temperature_2m,relative_humidity_2m,apparent_temperature,is_day,weather_code,wind_speed_10m" +
                  "&daily=temperature_2m_max,temperature_2m_min" +
                  "&timezone=auto&forecast_days=1";

        url += fahrenheit
            ? "&temperature_unit=fahrenheit&wind_speed_unit=mph"
            : "&temperature_unit=celsius&wind_speed_unit=kmh";

        using var doc = JsonDocument.Parse(await _http.GetStringAsync(url, ct));
        var root = doc.RootElement;
        var current = root.GetProperty("current");
        var daily = root.GetProperty("daily");

        var code = current.GetProperty("weather_code").GetInt32();
        var isDay = current.GetProperty("is_day").GetInt32() == 1;
        var (description, glyph) = Describe(code, isDay);

        var place = PlaceName ?? "Current location";

        return new WeatherSnapshot(
            Place: place,
            Temperature: current.GetProperty("temperature_2m").GetDouble(),
            FeelsLike: current.GetProperty("apparent_temperature").GetDouble(),
            High: daily.GetProperty("temperature_2m_max")[0].GetDouble(),
            Low: daily.GetProperty("temperature_2m_min")[0].GetDouble(),
            Description: description,
            Glyph: glyph,
            Humidity: current.GetProperty("relative_humidity_2m").GetInt32(),
            Wind: current.GetProperty("wind_speed_10m").GetDouble(),
            Updated: DateTimeOffset.Now);
    }

    private async Task LocateAsync(CancellationToken ct)
    {
        // Free, key-less IP geolocation. Good enough to pick a sane default.
        var json = await _http.GetStringAsync(
            "http://ip-api.com/json/?fields=status,city,regionName,countryCode,lat,lon", ct);

        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("status", out var status) || status.GetString() != "success")
        {
            throw new InvalidOperationException("Could not detect your location. Set a city in settings.");
        }

        var lat = root.GetProperty("lat").GetDouble();
        var lon = root.GetProperty("lon").GetDouble();
        var city = root.TryGetProperty("city", out var c) ? c.GetString() : null;
        var region = root.TryGetProperty("regionName", out var r) ? r.GetString() : null;

        PlaceName = string.IsNullOrWhiteSpace(city)
            ? "Current location"
            : string.IsNullOrWhiteSpace(region) || string.Equals(city, region, StringComparison.OrdinalIgnoreCase)
                ? city
                : $"{city}, {region}";

        Latitude = lat;
        Longitude = lon;
    }

    private static (string Description, string Glyph) Describe(int code, bool isDay) => code switch
    {
        0 => (isDay ? "Clear sky" : "Clear night", isDay ? "\U0001F31E" : "\U0001F319"),
        1 => ("Mainly clear", isDay ? "\U0001F324\uFE0F" : "\U0001F319"),
        2 => ("Partly cloudy", isDay ? "\u26C5" : "\u2601\uFE0F"),
        3 => ("Overcast", "\u2601\uFE0F"),
        45 or 48 => ("Fog", "\U0001F32B\uFE0F"),
        51 or 53 or 55 => ("Drizzle", "\U0001F326\uFE0F"),
        56 or 57 => ("Freezing drizzle", "\U0001F327\uFE0F"),
        61 or 63 => ("Rain", "\U0001F327\uFE0F"),
        65 => ("Heavy rain", "\U0001F327\uFE0F"),
        66 or 67 => ("Freezing rain", "\U0001F328\uFE0F"),
        71 or 73 or 75 => ("Snow", "\U0001F328\uFE0F"),
        77 => ("Snow grains", "\U0001F328\uFE0F"),
        80 or 81 => ("Rain showers", "\U0001F326\uFE0F"),
        82 => ("Heavy showers", "\U0001F327\uFE0F"),
        85 or 86 => ("Snow showers", "\U0001F328\uFE0F"),
        95 => ("Thunderstorm", "\u26C8\uFE0F"),
        96 or 99 => ("Thunderstorm with hail", "\u26C8\uFE0F"),
        _ => ("Unknown", "\u2601\uFE0F"),
    };
}
