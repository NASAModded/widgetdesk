namespace WidgetDesk.Services;

public sealed class MouseProfileDefinition
{
    public string Name { get; set; } = string.Empty;

    public List<MouseMacroDefinition> Macros { get; set; } = new();
}

public sealed class MouseMacroDefinition
{
    public string Label { get; set; } = string.Empty;

    public string Keys { get; set; } = string.Empty;
}

public sealed class DeckActionDefinition
{
    public string Title { get; set; } = string.Empty;

    /// <summary>Segoe Fluent Icons glyph, e.g. "\uE8D6".</summary>
    public string Icon { get; set; } = string.Empty;

    /// <summary>launch | url | macro</summary>
    public string Type { get; set; } = "launch";

    public string Value { get; set; } = string.Empty;
}

public sealed class StackGroupSettings
{
    public List<string> Widgets { get; set; } = new();

    public string? Active { get; set; }

    public int X { get; set; }

    public int Y { get; set; }

    public double WidthDip { get; set; }

    public double HeightDip { get; set; }
}

/// <summary>
/// Starter content for the configurable widgets. Written into settings.json on
/// first run so it can be edited by hand.
/// </summary>
internal static class WidgetDefaults
{
    public static void Ensure(AppSettings settings)
    {
        var changed = false;

        if (settings.MouseProfiles is null || settings.MouseProfiles.Count == 0)
        {
            settings.MouseProfiles = CreateMouseProfiles();
            changed = true;
        }

        if (settings.StreamDeckActions is null || settings.StreamDeckActions.Count == 0)
        {
            settings.StreamDeckActions = CreateDeckActions();
            changed = true;
        }
        else
        {
            // Repair glyphs lost to a hand-edit or an ASCII round-trip.
            var defaults = CreateDeckActions();
            foreach (var action in settings.StreamDeckActions)
            {
                if (string.IsNullOrWhiteSpace(action.Icon) || action.Icon.Length != 1 || action.Icon == "?")
                {
                    var match = defaults.FirstOrDefault(d => d.Title == action.Title);
                    if (match is not null)
                    {
                        action.Icon = match.Icon;
                        changed = true;
                    }
                }
            }
        }

        if (changed)
        {
            SettingsStore.Save(settings);
        }
    }

    public static List<MouseProfileDefinition> CreateMouseProfiles() => new()
    {
        new()
        {
            Name = "Work",
            Macros = new()
            {
                new() { Label = "Copy", Keys = "CTRL+C" },
                new() { Label = "Paste", Keys = "CTRL+V" },
                new() { Label = "Undo", Keys = "CTRL+Z" },
                new() { Label = "Save", Keys = "CTRL+S" },
                new() { Label = "Find", Keys = "CTRL+F" },
                new() { Label = "Snip", Keys = "WIN+SHIFT+S" },
            },
        },
        new()
        {
            Name = "Edit",
            Macros = new()
            {
                new() { Label = "Cut", Keys = "CTRL+X" },
                new() { Label = "Undo", Keys = "CTRL+Z" },
                new() { Label = "Redo", Keys = "CTRL+Y" },
                new() { Label = "Select all", Keys = "CTRL+A" },
                new() { Label = "Find", Keys = "CTRL+F" },
                new() { Label = "Save", Keys = "CTRL+S" },
            },
        },
        new()
        {
            Name = "Media",
            Macros = new()
            {
                new() { Label = "Play / pause", Keys = "PLAYPAUSE" },
                new() { Label = "Next", Keys = "NEXTTRACK" },
                new() { Label = "Previous", Keys = "PREVTRACK" },
                new() { Label = "Mute", Keys = "MUTE" },
                new() { Label = "Volume up", Keys = "VOLUP" },
                new() { Label = "Volume down", Keys = "VOLDOWN" },
            },
        },
    };

    public static List<DeckActionDefinition> CreateDeckActions() => new()
    {
        new() { Title = "Spotify", Icon = "\uE8D6", Type = "launch", Value = "spotify:" },
        new() { Title = "Edge", Icon = "\uE774", Type = "url", Value = "https://www.google.com" },
        new() { Title = "Explorer", Icon = "\uE8B7", Type = "launch", Value = "explorer.exe" },
        new() { Title = "Terminal", Icon = "\uE756", Type = "launch", Value = "wt.exe" },
        new() { Title = "Calc", Icon = "\uE8EF", Type = "launch", Value = "calc.exe" },
        new() { Title = "Snip", Icon = "\uE722", Type = "macro", Value = "WIN+SHIFT+S" },
        new() { Title = "Mute", Icon = "\uE74F", Type = "macro", Value = "MUTE" },
        new() { Title = "Play", Icon = "\uE768", Type = "macro", Value = "PLAYPAUSE" },
        new() { Title = "Next", Icon = "\uE893", Type = "macro", Value = "NEXTTRACK" },
        new() { Title = "Prev", Icon = "\uE892", Type = "macro", Value = "PREVTRACK" },
        new() { Title = "Lock", Icon = "\uE72E", Type = "macro", Value = "WIN+L" },
        new() { Title = "ChatGPT", Icon = "\uE8BD", Type = "url", Value = "https://chatgpt.com" },
    };
}
