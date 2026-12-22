using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using WidgetDesk.Services;

namespace WidgetDesk.Controls;

public sealed partial class VolumeCard : UserControl
{
    private const int MaxSessions = 3;

    private readonly Dictionary<string, (Slider Slider, TextBlock Text)> _sessionRows = new();
    private bool _updating;

    public VolumeCard()
    {
        InitializeComponent();
    }

    public event EventHandler<float>? MasterVolumeChanged;

    public event EventHandler? MuteRequested;

    public event EventHandler<(string Process, float Volume)>? SessionVolumeChanged;

    public void Apply(AudioSnapshot snapshot)
    {
        _updating = true;

        MasterSlider.Value = Math.Round(snapshot.Master * 100);
        MasterText.Text = $"{Math.Round(snapshot.Master * 100)}%";
        MuteGlyph.Glyph = snapshot.Muted || snapshot.Master <= 0.001f ? "\uE74F" : "\uE767";
        DeviceText.Text = snapshot.DeviceName;
        ToolTipService.SetToolTip(DeviceText, snapshot.DeviceName);

        var sessions = snapshot.Sessions.Take(MaxSessions).ToList();
        var names = sessions.Select(s => s.ProcessName).ToHashSet(StringComparer.OrdinalIgnoreCase);

        if (!names.SetEquals(_sessionRows.Keys))
        {
            RebuildSessions(sessions);
        }
        else
        {
            foreach (var session in sessions)
            {
                var (slider, text) = _sessionRows[session.ProcessName];
                slider.Value = Math.Round(session.Volume * 100);
                text.Text = $"{Math.Round(session.Volume * 100)}%";
            }
        }

        _updating = false;
    }

    private void RebuildSessions(IReadOnlyList<AudioSessionInfo> sessions)
    {
        SessionPanel.Children.Clear();
        _sessionRows.Clear();

        if (sessions.Count == 0)
        {
            SessionPanel.Children.Add(new TextBlock
            {
                Text = "No apps playing",
                Style = (Style)Application.Current.Resources["WidgetCaption"],
            });
            return;
        }

        foreach (var session in sessions)
        {
            var row = new Grid { ColumnSpacing = 8 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(96) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var name = new TextBlock
            {
                Text = FriendlyName(session.ProcessName),
                Style = (Style)Application.Current.Resources["WidgetCaption"],
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };

            var slider = new Slider
            {
                Minimum = 0,
                Maximum = 100,
                StepFrequency = 1,
                Value = Math.Round(session.Volume * 100),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 0),
            };

            var text = new TextBlock
            {
                Text = $"{Math.Round(session.Volume * 100)}%",
                Style = (Style)Application.Current.Resources["WidgetCaption"],
                Width = 34,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
            };

            var process = session.ProcessName;
            slider.ValueChanged += (_, e) =>
            {
                if (_updating) return;
                text.Text = $"{Math.Round(e.NewValue)}%";
                SessionVolumeChanged?.Invoke(this, (process, (float)(e.NewValue / 100.0)));
            };

            Grid.SetColumn(slider, 1);
            Grid.SetColumn(text, 2);
            row.Children.Add(name);
            row.Children.Add(slider);
            row.Children.Add(text);

            _sessionRows[process] = (slider, text);
            SessionPanel.Children.Add(row);
        }
    }

    private static string FriendlyName(string process) => process switch
    {
        "msedge" => "Edge",
        "chrome" => "Chrome",
        "spotify" => "Spotify",
        "firefox" => "Firefox",
        "vmplayer" => "VMware",
        _ => char.ToUpperInvariant(process[0]) + process[1..],
    };

    private void Master_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (_updating) return;

        MasterText.Text = $"{Math.Round(e.NewValue)}%";
        MasterVolumeChanged?.Invoke(this, (float)(e.NewValue / 100.0));
    }

    private void Mute_Click(object sender, RoutedEventArgs e) => MuteRequested?.Invoke(this, EventArgs.Empty);
}
