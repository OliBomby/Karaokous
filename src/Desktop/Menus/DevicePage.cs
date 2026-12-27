using Avalonia;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

internal sealed class DevicePage
{
    public Bitmap? Background { get; }
    public Bitmap? Selector { get; }
    public Bitmap? Speaker { get; }
    public Bitmap? Bar { get; }
    public Thickness Offset { get; }
    public Thickness Cursor { get; }
    public DeviceRow[] Rows { get; }
    public ICommand UseDefault { get; }

    public DevicePage(AudioDevices devices, MenuActions actions, MenuTheme theme, double height)
    {
        Background = theme.Picture("audiodevices_bg.svg");
        Selector = theme.Picture("device_selector.svg");
        Speaker = theme.Picture("icon_pdev.svg");
        Bar = theme.Picture("mainmenu_comment_bg.svg");
        var strip = theme.Picture("audiodevices_dev_bg.svg");

        // The last output is always the system default, in its own row.
        int last = devices.Outputs.Count - 1;
        double bottom = height - 159;
        double top = Math.Min(201, bottom - 60);
        int count = Math.Min(last, Math.Max(1, (int)((bottom - top) / 60)));
        int first = Math.Clamp(devices.Selected - count + 1, 0, last - count);
        double step = (bottom - top) / Math.Max(1, count);
        double y = devices.Selected == last ? bottom : top + (devices.Selected - first) * step;

        Offset = new Thickness(22, top - step / 2, 22, 0);
        Cursor = new Thickness(57, y - 34, 0, 0);
        Rows = Enumerable.Range(first, count).Select(i => new DeviceRow(devices.Outputs[i], strip,
            step, actions.Activate(() => devices.Select(i)))).ToArray();
        UseDefault = actions.Activate(() => devices.Select(last));
    }
}

internal sealed record DeviceRow(string Name, Bitmap? Strip, double Height, ICommand Command);
