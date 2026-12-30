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
    int first;

    // SDL uses the empty preference for the system default. Keep the choice
    // local until Enter so Escape can leave the saved output untouched.
    int Default => outputs.Length - 1;
    public string Output => outputs[selected];

    /// <summary>Refreshes the list and restores the current output selection.</summary>
    public void Open(string current)
    {
        int count = Math.Max(0, SDL_GetNumAudioDevices(0));
        Open(current, Enumerable.Range(0, count).Select(i => SDL_GetAudioDeviceName(i, 0)));
    }

    internal void Open(string current, IEnumerable<string> names)
    {
        first = 0;
        outputs = [.. names, ""];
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
    public double SelectorSize { get; private set => SetProperty(ref field, value); }
    public double SpeakerSize { get; private set => SetProperty(ref field, value); }
    public DeviceScroll? Scroll { get; private set => SetProperty(ref field, value); }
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

        // Fit whole rows between the logo and the fixed Default line. Tighten
        // the selector as well as the strips when the normal pitch won't fit.
        bool compact = last * 56 > bottom - 201;
        SelectorSize = compact ? 36 : 68;
        SpeakerSize = compact ? 27 : 42;
        double step = compact ? 35 : 56;
        double top = Math.Min(compact ? 180 : 201, bottom - step);
        int count = Math.Min(last, Math.Max(1, (int)((bottom - top) / step)));

        first = Math.Min(first, last - count);
        if (selected != last)
            first = Math.Clamp(first, Math.Max(0, selected - count + 1), selected);

        double y = selected == last ? bottom : top + (selected - first) * step;
        double stripHeight = compact ? 26 : 40;
        double track = (count - 1) * step + stripHeight;
        Scroll = count < last ? new DeviceScroll(new Thickness(0, top - stripHeight / 2, 10, 0),
            track, track * first / last, track * count / last) : null;

        Offset = new Thickness(22, top - step / 2, 22, 0);
        Cursor = new Thickness(91 - SelectorSize / 2, y - SelectorSize / 2, 0, 0);
        Rows = Enumerable.Range(first, count).Select(i => new DeviceRow(outputs[i], strip,
            step, stripHeight, actions.Run(() => useDevice(i)))).ToArray();
        UseDefault = actions.Run(() => useDevice(last));

        return this;
    }
}

/// <summary>A selectable audio output with its display position and command.</summary>
internal sealed record DeviceRow(string Name, Bitmap? Strip, double Height, double StripHeight, ICommand Command);

/// <summary>Proportional indicator along the right edge of the visible device strips.</summary>
internal sealed record DeviceScroll(Thickness Margin, double Height, double Top, double Thumb);
