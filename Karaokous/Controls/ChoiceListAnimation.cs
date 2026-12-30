namespace Karaokous;

/// <summary>Moves the Home and Configure highlights at ten rows per second.</summary>
internal sealed class ChoiceListAnimation
{
    double? previous;
    double start;
    double cursor;
    bool editing;

    /// <summary>Captures the starting menu state for the next transition.</summary>
    public void Start(ChoiceListViewModel list)
    {
        editing = list is SettingsViewModel { Editing: true };
        cursor = list.Target;
        start = -1;
        previous = null;
        Place(list, 1);
    }

    /// <summary>
    /// Advances the current transition and reports whether another animation frame is needed.
    /// </summary>
    /// <param name="list">Active menu whose visual offsets and opacity will be updated.</param>
    /// <param name="now">Avalonia frame timestamp in seconds.</param>
    public bool Tick(ChoiceListViewModel list, double now)
    {
        bool showValue = list is SettingsViewModel { Editing: true };
        if (editing != showValue)
        {
            start = now;
            editing = showValue;
            cursor = list.Target;
        }
        else
        {
            double travel = (now - (previous ?? now)) * 10;
            cursor += Math.Clamp(list.Target - cursor, -travel, travel);
        }

        double opacity = Math.Clamp((now - start) * 3, 0, 1);
        Place(list, opacity);

        bool moving = opacity < 1 || cursor != list.Target;
        previous = moving ? now : null;

        return moving;
    }

    void Place(ChoiceListViewModel list, double opacity)
    {
        list.SelectionY = cursor * list.Step + (list is HomeViewModel ? .5 : 0);

        if (list is SettingsViewModel settings)
        {
            settings.Opacity = opacity;
            settings.ValueY = (cursor + 1) * settings.Step;
        }
    }
}
