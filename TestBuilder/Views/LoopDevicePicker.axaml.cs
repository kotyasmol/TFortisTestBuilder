using Avalonia.Controls;
using TestBuilder.ViewModels.StepVM;

namespace TestBuilder.Views;

public partial class LoopDevicePicker : UserControl
{
    public LoopDevicePicker() => InitializeComponent();

    private void OnSingleDeviceChanged(object? sender, SelectionChangedEventArgs args)
    {
        // Replacing the list on reconnect clears the selection before the new row is bound.
        if (sender is ComboBox { SelectedItem: LoopDeviceChoice choice, DataContext: ForEachSlaveNodeViewModel loop })
            loop.SingleDevice = choice;
    }
}
