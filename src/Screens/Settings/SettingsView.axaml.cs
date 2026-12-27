using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Karaokous;

internal sealed partial class SettingsView : UserControl
{
    readonly SettingsAnimation animation = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    SettingsViewModel? settings;
    bool pending;

    public SettingsView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        settings = (SettingsViewModel)DataContext!;
        animation.Start(settings);
        settings.PropertyChanged += OnSettingsChanged;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (settings != null) settings.PropertyChanged -= OnSettingsChanged;
        settings = null;
        base.OnUnloaded(e);
    }

    void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The highlight moves at ten rows per second, even when keys repeat.
        if (e.PropertyName == nameof(ChoiceListViewModel.Rows) && !pending) Animate(TimeSpan.Zero);
    }

    void Animate(TimeSpan timestamp)
    {
        pending = settings != null && animation.Tick(settings, clock.Elapsed.TotalSeconds);
        if (pending) TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Animate);
    }
}
