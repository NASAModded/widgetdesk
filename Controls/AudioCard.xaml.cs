using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using WidgetDesk.Services;

namespace WidgetDesk.Controls;

public sealed partial class AudioCard : UserControl
{
    private bool _updating;

    public AudioCard()
    {
        InitializeComponent();
    }

    public event EventHandler<(string Id, bool Capture)>? DeviceSelected;

    public void Refresh(IReadOnlyList<AudioDeviceInfo> outputs, IReadOnlyList<AudioDeviceInfo> inputs)
    {
        _updating = true;

        Rebuild(OutputCombo, outputs);
        Rebuild(InputCombo, inputs);

        _updating = false;
    }

    private static void Rebuild(ComboBox combo, IReadOnlyList<AudioDeviceInfo> devices)
    {
        if (combo.IsDropDownOpen) return;

        var selectedId = (combo.SelectedItem as AudioDeviceInfo)?.Id;
        var target = devices.FirstOrDefault(d => d.Id == selectedId)
                     ?? devices.FirstOrDefault(d => d.IsDefault)
                     ?? devices.FirstOrDefault();

        // Same list and same default device: leave the UI alone.
        var current = combo.Items.OfType<AudioDeviceInfo>().ToList();
        var same = current.Count == devices.Count &&
                   current.Zip(devices).All(pair => pair.First.Id == pair.Second.Id);

        if (!same)
        {
            combo.Items.Clear();
            foreach (var device in devices)
            {
                combo.Items.Add(device);
            }
        }

        combo.SelectedItem = target;
    }

    private void Output_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        if (OutputCombo.SelectedItem is AudioDeviceInfo device)
        {
            DeviceSelected?.Invoke(this, (device.Id, false));
        }
    }

    private void Input_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_updating) return;
        if (InputCombo.SelectedItem is AudioDeviceInfo device)
        {
            DeviceSelected?.Invoke(this, (device.Id, true));
        }
    }
}
