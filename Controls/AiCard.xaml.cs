using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace WidgetDesk.Controls;

public sealed partial class AiCard : UserControl
{
    public AiCard()
    {
        InitializeComponent();
        MarkdownRenderer.Render(AnswerBlock, "Ask anything — free AI works without a key.");
    }

    public event EventHandler<string>? AskRequested;

    public void ShowThinking()
    {
        StatusText.Text = "Thinking…";
        SendButton.IsEnabled = false;
    }

    public void ShowAnswer(string answer, string model)
    {
        MarkdownRenderer.Render(AnswerBlock, answer);
        AnswerScroll.ChangeView(null, 0, null, true);
        StatusText.Text = model;
        SendButton.IsEnabled = true;
        PromptBox.Focus(FocusState.Programmatic);
    }

    public void ShowError(string message)
    {
        MarkdownRenderer.Render(AnswerBlock, message);
        AnswerScroll.ChangeView(null, 0, null, true);
        StatusText.Text = "Error";
        SendButton.IsEnabled = true;
    }

    public void FocusInput() => PromptBox.Focus(FocusState.Programmatic);

    private void Send_Click(object sender, RoutedEventArgs e) => Send();

    private void Prompt_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Enter)
        {
            e.Handled = true;
            Send();
        }
    }

    private void Send()
    {
        var prompt = PromptBox.Text.Trim();
        if (prompt.Length == 0) return;

        PromptBox.Text = string.Empty;
        AskRequested?.Invoke(this, prompt);
    }
}
