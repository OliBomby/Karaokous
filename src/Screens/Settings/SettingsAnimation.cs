namespace Karaokous;

// Keep animation time independent of the rate of keyboard repeats.
internal sealed class SettingsAnimation
{
    double? previous;
    double start;
    double cursor;
    bool editing;

    public void Reset() => previous = null;

    public void Tick(SettingsViewModel settings, double now)
    {
        if (previous == null || editing != settings.Editing)
        {
            start = previous ?? -1;
            editing = settings.Editing;
            cursor = settings.Target;
        }
        else
        {
            double travel = (now - previous.Value) * 10;
            cursor += Math.Clamp(settings.Target - cursor, -travel, travel);
        }

        settings.Opacity = Math.Clamp((now - start) * 3, 0, 1);
        settings.SelectionY = cursor * settings.Step;
        settings.ValueY = (cursor + 1) * settings.Step;
        previous = now;
    }
}
