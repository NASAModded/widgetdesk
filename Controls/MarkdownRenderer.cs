using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;

namespace WidgetDesk.Controls;

/// <summary>
/// Small Markdown renderer for AI answers: headings, bullets, fenced code,
/// bold/italic/inline code and links. RichTextBlock handles the layout.
/// </summary>
internal static class MarkdownRenderer
{
    public static void Render(RichTextBlock block, string markdown)
    {
        block.Blocks.Clear();
        if (string.IsNullOrWhiteSpace(markdown)) return;

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var code = new List<string>();
        var inCode = false;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();

            if (line.TrimStart().StartsWith("```", StringComparison.Ordinal))
            {
                if (inCode)
                {
                    AddCode(block, code);
                    code.Clear();
                    inCode = false;
                }
                else
                {
                    inCode = true;
                }

                continue;
            }

            if (inCode)
            {
                code.Add(rawLine);
                continue;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                var spacer = new Paragraph { FontSize = 4, Margin = new Thickness(0, 1, 0, 1) };
                spacer.Inlines.Add(new Run { Text = " " });
                block.Blocks.Add(spacer);
                continue;
            }

            var trimmed = line.TrimStart();

            if (trimmed.StartsWith("### ", StringComparison.Ordinal))
            {
                AddHeading(block, trimmed[4..], 16);
            }
            else if (trimmed.StartsWith("## ", StringComparison.Ordinal))
            {
                AddHeading(block, trimmed[3..], 18);
            }
            else if (trimmed.StartsWith("# ", StringComparison.Ordinal))
            {
                AddHeading(block, trimmed[2..], 21);
            }
            else if (trimmed.StartsWith("- ", StringComparison.Ordinal) ||
                     trimmed.StartsWith("* ", StringComparison.Ordinal) ||
                     trimmed.StartsWith("• ", StringComparison.Ordinal))
            {
                var paragraph = new Paragraph { Margin = new Thickness(10, 0, 0, 2) };
                paragraph.Inlines.Add(new Run { Text = "•  ", FontWeight = FontWeights.SemiBold });
                AddInlines(paragraph, trimmed[2..]);
                block.Blocks.Add(paragraph);
            }
            else if (trimmed.StartsWith("> ", StringComparison.Ordinal))
            {
                var paragraph = new Paragraph
                {
                    Margin = new Thickness(10, 0, 0, 2),
                    Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                };
                AddInlines(paragraph, trimmed[2..]);
                block.Blocks.Add(paragraph);
            }
            else
            {
                var paragraph = new Paragraph { Margin = new Thickness(0, 0, 0, 2) };
                AddInlines(paragraph, line);
                block.Blocks.Add(paragraph);
            }
        }

        if (inCode)
        {
            AddCode(block, code);
        }
    }

    private static void AddHeading(RichTextBlock block, string text, double size)
    {
        var paragraph = new Paragraph
        {
            FontSize = size,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 3),
        };
        AddInlines(paragraph, text);
        block.Blocks.Add(paragraph);
    }

    private static void AddCode(RichTextBlock block, List<string> lines)
    {
        if (lines.Count == 0) return;

        var paragraph = new Paragraph
        {
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
            FontSize = 12,
            Margin = new Thickness(8, 2, 0, 6),
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
        };
        paragraph.Inlines.Add(new Run { Text = string.Join("\n", lines) });
        block.Blocks.Add(paragraph);
    }

    private static void AddInlines(Paragraph paragraph, string text)
    {
        var index = 0;

        while (index < text.Length)
        {
            if (index + 1 < text.Length && text[index] == '*' && text[index + 1] == '*')
            {
                var end = text.IndexOf("**", index + 2, StringComparison.Ordinal);
                if (end > index)
                {
                    AddRun(paragraph, text[(index + 2)..end], bold: true);
                    index = end + 2;
                    continue;
                }
            }

            if (text[index] == '`')
            {
                var end = text.IndexOf('`', index + 1);
                if (end > index)
                {
                    AddRun(paragraph, text[(index + 1)..end], code: true);
                    index = end + 1;
                    continue;
                }
            }

            if (text[index] == '*')
            {
                var end = text.IndexOf('*', index + 1);
                if (end > index)
                {
                    AddRun(paragraph, text[(index + 1)..end], italic: true);
                    index = end + 1;
                    continue;
                }
            }

            if (text[index] == '[')
            {
                var close = text.IndexOf(']', index + 1);
                var openParen = close > 0 ? text.IndexOf('(', close + 1) : -1;
                var closeParen = openParen > 0 ? text.IndexOf(')', openParen + 1) : -1;

                if (close > 0 && openParen == close + 1 && closeParen > openParen)
                {
                    var label = text[(index + 1)..close];
                    var url = text[(openParen + 1)..closeParen];
                    if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
                    {
                        var link = new Hyperlink { NavigateUri = uri };
                        link.Inlines.Add(new Run { Text = label });
                        paragraph.Inlines.Add(link);
                        index = closeParen + 1;
                        continue;
                    }
                }
            }

            var next = text.IndexOfAny(new[] { '*', '`', '[' }, index + 1);
            if (next < 0) next = text.Length;
            AddRun(paragraph, text[index..next]);
            index = next;
        }
    }

    private static void AddRun(
        Paragraph paragraph, string text, bool bold = false, bool italic = false, bool code = false)
    {
        if (text.Length == 0) return;

        var run = new Run { Text = text };

        if (bold) run.FontWeight = FontWeights.Bold;
        if (italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;

        if (code)
        {
            run.FontFamily = new FontFamily("Cascadia Mono, Consolas");
            run.FontSize = 13;
        }

        paragraph.Inlines.Add(run);
    }
}
