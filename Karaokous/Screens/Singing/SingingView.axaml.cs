using Avalonia.Controls;
using Avalonia.Input;

namespace Karaokous;

/// <summary>Hosts the progress bar hit target and pause overlay above the custom-rendered karaoke stage.</summary>
internal sealed partial class SingingView : UserControl
{
    public SingingView() => InitializeComponent();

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
