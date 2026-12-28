using Avalonia;
using Avalonia.Media.Imaging;
using System.Windows.Input;

namespace Karaokous;

/// <summary>
/// Enumerates available SDL output devices and applies the selected playback destination.
/// </summary>
internal sealed class AudioDevicesViewModel : ScreenViewModel
{
    string[] outputs = [];
    int selected;

    // SDL uses the empty preference for the system default. Keep the choice
    // local until Enter so Escape can leave the saved output untouched.
    int Default => outputs.Length - 1;
    public string Output => outputs[selected];

    /// <summary>Refreshes the list and restores the current output selection.</summary>
    public void Open(string current)
    {
        int count = Math.Max(0, SDL_GetNumAudioDevices(0));
        outputs = [.. Enumerable.Range(0, count).Select(i => SDL_GetAudioDeviceName(i, 0)), ""];
        selected = Array.IndexOf(outputs, current);

        if (selected < 0)
            selected = Default;
    }

    public void Move(int direction) => selected = (selected + direction + outputs.Length) % outputs.Length;

    /// <summary>Moves through available outputs or accepts the highlighted one.</summary>
    public void HandleKey(Key key, bool ctrl)
    {
        switch (key)
        {
            case Key.Left or Key.Up:
                Move(-1);
                break;

            case Key.Right or Key.Down:
                Move(1);
                break;

            case Key.R when ctrl:
                selected = Default;
                break;
        }
    }

    public int Selected => selected;

    public void Select(int index) => selected = index;

    public Bitmap? Selector { get; private set => SetProperty(ref field, value); }
    public Bitmap? Speaker { get; private set => SetProperty(ref field, value); }
    public Bitmap? Bar { get; private set => SetProperty(ref field, value); }
    public Thickness Offset { get; private set => SetProperty(ref field, value); }
    public Thickness Cursor { get; private set => SetProperty(ref field, value); }
    public DeviceRow[] Rows { get; private set => SetProperty(ref field, value); } = [];
    public ICommand? UseDefault { get; private set => SetProperty(ref field, value); }

    /// <summary>Places the device labels, speaker and selection bar for the current viewport.</summary>
    public ScreenViewModel RefreshView(MenuTheme theme, MenuActions actions, double height, Action<int> useDevice)
    {
        Background = theme.Picture("audiodevices_bg.svg");
        Selector = theme.Picture("device_selector.svg");
        Speaker = theme.Picture("icon_pdev.svg");
        Bar = theme.Picture("mainmenu_comment_bg.svg");

        var strip = theme.Picture("audiodevices_dev_bg.svg");

        // The last output is always the system default, in its own row.
        int last = Default;
        double bottom = height - 159;
        double top = Math.Min(201, bottom - 60);
        int count = Math.Min(last, Math.Max(1, (int)((bottom - top) / 60)));
        int first = Math.Clamp(selected - count + 1, 0, last - count);
        double step = (bottom - top) / Math.Max(1, count);
        double y = selected == last ? bottom : top + (selected - first) * step;

        Offset = new Thickness(22, top - step / 2, 22, 0);
        Cursor = new Thickness(57, y - 34, 0, 0);
        Rows = Enumerable.Range(first, count).Select(i => new DeviceRow(outputs[i], strip,
            step, actions.Run(() => useDevice(i)))).ToArray();
        UseDefault = actions.Run(() => useDevice(last));

        return this;
    }
}

/// <summary>A selectable audio output with its display position and command.</summary>
internal sealed record DeviceRow(string Name, Bitmap? Strip, double Height, ICommand Command);
