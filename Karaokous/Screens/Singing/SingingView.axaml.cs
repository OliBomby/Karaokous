using Avalonia.Controls;
using Avalonia.Input;

namespace Karaokous;

/// <summary>Hosts the progress bar hit target and pause overlay above the custom-rendered karaoke stage.</summary>
internal sealed partial class SingingView : UserControl
{
    public SingingView() => InitializeComponent();

    /// <summary>Converts a progress-bar press into a seek on the active performance.</summary>
    /// <param name="sender">Control receiving the pointer press.</param>
    /// <param name="e">Pointer position and button state.</param>
    void SeekPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is not Border bar || DataContext is not SingingViewModel { SeekAt: { } seek })
            return;

        var point = e.GetCurrentPoint(bar);
        if (point.Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed)
            return;

        seek(point.Position.X);
        e.Handled = true;
    }
}
