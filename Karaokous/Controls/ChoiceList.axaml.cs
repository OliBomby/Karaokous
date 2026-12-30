using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Karaokous;

/// <summary>Displays themed menu rows and animates the highlight between selections.</summary>
internal sealed partial class ChoiceList : UserControl
{
    readonly ChoiceListAnimation animation = new();
    readonly Stopwatch clock = Stopwatch.StartNew();
    ChoiceListViewModel? list;
    bool pending;

    public ChoiceList() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        list = (ChoiceListViewModel)DataContext!;
        animation.Start(list);
        list.PropertyChanged += OnListChanged;
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (list != null)
            list.PropertyChanged -= OnListChanged;

        list = null;
        base.OnUnloaded(e);
    }

    /// <summary>Restarts the transition when the bound list selection changes.</summary>
    void OnListChanged(object? sender, PropertyChangedEventArgs e)
    {
        // The highlight moves at ten rows per second, even when keys repeat.
        if (e.PropertyName == nameof(ChoiceListViewModel.Rows) && !pending)
            Animate(TimeSpan.Zero);
    }

    /// <summary>Advances the visible menu on the next Avalonia animation frame.</summary>
    void Animate(TimeSpan timestamp)
    {
        pending = list != null && animation.Tick(list, clock.Elapsed.TotalSeconds);

        if (pending)
            TopLevel.GetTopLevel(this)?.RequestAnimationFrame(Animate);
    }
}
