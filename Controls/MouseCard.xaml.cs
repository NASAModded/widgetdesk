using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WidgetDesk.Services;

namespace WidgetDesk.Controls;

public sealed partial class MouseCard : UserControl
{
    private List<MouseProfileDefinition> _profiles = new();
    private bool _updating;

    public MouseCard()
    {
        InitializeComponent();
    }

    public event EventHandler<string>? MacroRequested;

    public event EventHandler<string>? ProfileChanged;

    public void SetProfiles(List<MouseProfileDefinition> profiles, string active)
    {
        _profiles = profiles;

        _updating = true;
        ProfileCombo.Items.Clear();
        foreach (var profile in profiles)
        {
            ProfileCombo.Items.Add(profile.Name);
        }

        var index = profiles.FindIndex(p => p.Name == active);
        if (index < 0) index = 0;
        ProfileCombo.SelectedIndex = profiles.Count > 0 ? index : -1;
        _updating = false;

        RebuildMacros(profiles.ElementAtOrDefault(index));
    }

    private void RebuildMacros(MouseProfileDefinition? profile)
    {
        MacroGrid.Children.Clear();
        MacroGrid.RowDefinitions.Clear();
        MacroGrid.ColumnDefinitions.Clear();

        if (profile is null) return;

        MacroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        MacroGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        for (var i = 0; i < profile.Macros.Count; i++)
        {
            var row = i / 2;
            while (MacroGrid.RowDefinitions.Count <= row)
            {
                MacroGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            var macro = profile.Macros[i];
            var button = new Button
            {
                Content = new TextBlock
                {
                    Text = macro.Label,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    FontSize = 12,
                    HorizontalAlignment = HorizontalAlignment.Center,
                },
                Style = (Style)Application.Current.Resources["MacroButton"],
                HorizontalAlignment = HorizontalAlignment.Stretch,
            };

            var keys = macro.Keys;
            button.Click += (_, _) => MacroRequested?.Invoke(this, keys);

            Grid.SetRow(button, row);
            Grid.SetColumn(button, i % 2);
            MacroGrid.Children.Add(button);
        }
    }

    private void Profile_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;

        var index = ProfileCombo.SelectedIndex;
        if (index < 0 || index >= _profiles.Count) return;

        RebuildMacros(_profiles[index]);
        ProfileChanged?.Invoke(this, _profiles[index].Name);
    }
}
