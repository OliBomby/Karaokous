using Avalonia.Controls;

namespace Karaokous;

/// <summary>
/// Shows song folders, directory contents and the drive list on systems with multiple roots.
/// </summary>
internal sealed partial class FolderPickerView : UserControl
{
    public FolderPickerView() => InitializeComponent();
}
