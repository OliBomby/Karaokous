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

    public void HandleKey(SDL_Keycode key, bool ctrl)
    {
        switch (key)
        {
            case SDLK_LEFT or SDLK_UP: selected = selected == 0 ? Default : selected - 1; break;
            case SDLK_RIGHT or SDLK_DOWN: selected = selected == Default ? 0 : selected + 1; break;
            case SDLK_r when ctrl: selected = Default; break;
        }
    }

    public void Draw(Canvas canvas)
    {
        canvas.Background(canvas.Image("audiodevices_bg.svg"));

        // The bottom position is reserved for the system default. Distribute
        // physical outputs between the logo and that position, as in Performous.
        double bottom = canvas.Height - 159;
        double top = Math.Min(201, bottom - 60);
        int capacity = Math.Max(1, (int)((bottom - top) / 60));
        int count = Math.Min(Default, capacity);
        int first = Math.Clamp(selected - count + 1, 0, Default - count);
        double spacing = (bottom - top) / Math.Max(1, count);

        for (int i = first; i < first + count; i++)
        {
            double y = top + (i - first) * spacing;
            canvas.Draw(canvas.Image("audiodevices_dev_bg.svg"), 22, y - 20, 1322, 40);
            canvas.Text.Label("mainmenu_comment", outputs[i], 795, y, 1050, center: true);
        }

        double speaker = selected == Default ? bottom : top + (selected - first) * spacing;
        canvas.Draw(canvas.Image("device_selector.svg"), 57, speaker - 34, 68, 68);
        canvas.Draw(canvas.Image("icon_pdev.svg"), 70, speaker - 21, 42, 42);
        canvas.Text.Label("mainmenu_comment", "Default", 137, bottom);

        Footer(canvas, 108, "Use arrow keys to choose a playback device. Enter to save, Esc to cancel. Ctrl + R to reset defaults.");
        Footer(canvas, 48, "The selected device will be used the next time playback starts.");
    }

    static void Footer(Canvas canvas, int offset, string text)
    {
        double top = canvas.Height - offset;
        canvas.Draw(canvas.Image("mainmenu_comment_bg.svg"), 0, top, Canvas.Width, 34);
        canvas.Text.Label("mainmenu_comment", text, 27, top + 17, 1312);
    }
}
