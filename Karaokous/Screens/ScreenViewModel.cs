using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Karaokous;

// The window draws each screen's background behind its controls.
internal abstract class ScreenViewModel : ObservableObject
{
    public Bitmap? Background { get; protected set => SetProperty(ref field, value); }
}
