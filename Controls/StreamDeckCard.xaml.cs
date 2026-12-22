using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Controls;
using WidgetDesk.Services;

namespace WidgetDesk.Controls;

public sealed partial class StreamDeckCard : UserControl
{
    private const int Columns = 4;
    private const int Rows = 3;

    public StreamDeckCard()
    {
        InitializeComponent();
    }

    public event EventHandler<DeckActionDefinition>? ActionRequested;

    public void SetActions(IReadOnlyList<DeckActionDefinition> actions)
    {
        ButtonGrid.Children.Clear();
        ButtonGrid.RowDefinitions.Clear();
        ButtonGrid.ColumnDefinitions.Clear();

        for (var c = 0; c < Columns; c++)
        {
            ButtonGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        }

        for (var r = 0; r < Rows; r++)
        {
            ButtonGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < actions.Count && i < Columns * Rows; i++)
        {
            var action = actions[i];

            var content = new StackPanel
            {
                Spacing = 3,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            };

            content.Children.Add(new FontIcon
            {
                Glyph = string.IsNullOrWhiteSpace(action.Icon) ? "\uE8B7" : action.Icon,
                FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
            });

            content.Children.Add(new TextBlock
            {
                Text = action.Title,
                FontSize = 10,
                MaxWidth = 64,
                TextTrimming = TextTrimming.CharacterEllipsis,
                HorizontalAlignment = HorizontalAlignment.Center,
            });

            var button = new Button
            {
                Content = content,
                Style = (Style)Application.Current.Resources["DeckButton"],
            };
            AutomationProperties.SetName(button, action.Title);

            button.Click += (_, _) => ActionRequested?.Invoke(this, action);

            Grid.SetRow(button, i / Columns);
            Grid.SetColumn(button, i % Columns);
            ButtonGrid.Children.Add(button);
        }
    }
}
