namespace Karaokous;

internal sealed class AudioDevices
{
    string[] outputs = [];
    int selected;

    // SDL uses the empty preference for the system default. Keep the choice
    // local until Enter so Escape can leave the saved output untouched.
    int Default => outputs.Length - 1;
    public string Output => outputs[selected];

    public void Open(string current)
    {
        int count = Math.Max(0, SDL_GetNumAudioDevices(0));
        outputs = [.. Enumerable.Range(0, count).Select(i => SDL_GetAudioDeviceName(i, 0)), ""];
        selected = Array.IndexOf(outputs, current);
        if (selected < 0) selected = Default;
    }

    public void HandleKey(Key key, bool ctrl)
    {
        switch (key)
        {
            case Key.Left or Key.Up: selected = selected == 0 ? Default : selected - 1; break;
            case Key.Right or Key.Down: selected = selected == Default ? 0 : selected + 1; break;
            case Key.R when ctrl: selected = Default; break;
        }
    }

    public int Selected => selected;
    public IReadOnlyList<string> Outputs => outputs;
    public void Select(int index) => selected = index;
}
