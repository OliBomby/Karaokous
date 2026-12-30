using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Karaokous;

/// <summary>Hosts the category and option lists and drives their local transitions.</summary>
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
        FocusAddress();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (settings != null)
            settings.PropertyChanged -= OnSettingsChanged;

        settings = null;
        base.OnUnloaded(e);
    }

    void FocusAddress()
    {
        if (settings?.EditingAddress == true)
            Dispatcher.UIThread.Post(() =>
            {
                if (settings?.EditingAddress == true && Address.Focus())
                    Address.SelectAll();
            }, DispatcherPriority.Loaded);
    }

    /// <summary>Restarts the transition when the bound settings selection changes.</summary>
    void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.EditingAddress))
            FocusAddress();

        // The highlight moves at ten rows per second, even when keys repeat.
        if (e.PropertyName == nameof(ChoiceListViewModel.Rows) && !pending)
            Animate(TimeSpan.Zero);
    }

    /// <summary>Advances the visible menu on the next Avalonia animation frame.</summary>
    void Animate(TimeSpan timestamp)
    {
        pending = settings != null && animation.Tick(settings, clock.Elapsed.TotalSeconds);

        if (pending)
            TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Animate);
    }
}
