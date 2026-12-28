namespace Karaokous;

/// <summary>Animates category motion and option values only while Configure is visible.</summary>
internal sealed class SettingsAnimation
{
    double? previous;
    double start;
    double cursor;
    bool editing;

    /// <summary>Captures the starting menu state for the next transition.</summary>
    public void Start(SettingsViewModel settings)
    {
        editing = settings.Editing;
        cursor = settings.Target;
        start = -1;
        previous = null;
        settings.Opacity = 1;
        Place(settings);
    }

    /// <summary>
    /// Advances the current transition and reports whether another animation frame is needed.
    /// </summary>
    /// <param name="settings">Active menu whose visual offsets and opacity will be updated.</param>
    /// <param name="now">Avalonia frame timestamp in seconds.</param>
    public bool Tick(SettingsViewModel settings, double now)
    {
        if (editing != settings.Editing)
        {
            start = now;
            editing = settings.Editing;
            cursor = settings.Target;
        }
        else
        {
            double travel = (now - (previous ?? now)) * 10;
            cursor += Math.Clamp(settings.Target - cursor, -travel, travel);
        }

        settings.Opacity = Math.Clamp((now - start) * 3, 0, 1);
        Place(settings);

        bool moving = settings.Opacity < 1 || cursor != settings.Target;
        previous = moving ? now : null;

        return moving;
    }

    /// <summary>Applies the interpolated offsets and opacity to the visible settings.</summary>
    void Place(SettingsViewModel settings)
    {
        settings.SelectionY = cursor * settings.Step;
        settings.ValueY = (cursor + 1) * settings.Step;
    }
}
