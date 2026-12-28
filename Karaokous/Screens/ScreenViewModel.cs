using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

/// <summary>
/// Shares observable presentation state between the screens hosted by the main window.
/// </summary>
internal abstract class ScreenViewModel : ObservableObject
{
    public Bitmap? Background { get; protected set => SetProperty(ref field, value); }
}
