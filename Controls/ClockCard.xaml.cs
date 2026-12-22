using Microsoft.UI.Xaml.Controls;

namespace WidgetDesk.Controls;

public sealed partial class ClockCard : UserControl
{
    public ClockCard()
    {
        InitializeComponent();
        Update(DateTime.Now);
    }

    public void Update(DateTime now)
    {
        TimeText.Text = now.ToString("h:mm");
        SecondsText.Text = now.ToString("ss");
        DayText.Text = now.ToString("dddd").ToUpperInvariant();
        DateText.Text = now.ToString("MMMM d, yyyy");
    }
}
