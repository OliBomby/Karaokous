namespace Karaokous;

// Keep animation time independent of the rate of keyboard repeats.
internal sealed class SettingsAnimation
{
    double? previous;
    double start;
    double cursor;
    bool editing;

    public void Start(SettingsViewModel settings)
    {
        editing = settings.Editing;
        cursor = settings.Target;
        start = -1;
        previous = null;
        settings.Opacity = 1;
        Place(settings);
    }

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

    void Place(SettingsViewModel settings)
    {
        settings.SelectionY = cursor * settings.Step;
        settings.ValueY = (cursor + 1) * settings.Step;
    }
}
