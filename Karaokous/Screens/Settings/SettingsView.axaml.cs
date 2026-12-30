using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Karaokous;

/// <summary>Hosts the category and option lists and focuses the address editor.</summary>
internal sealed partial class SettingsView : UserControl
{
    SettingsViewModel? settings;

    public SettingsView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        settings = (SettingsViewModel)DataContext!;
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

    void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.EditingAddress))
            FocusAddress();
    }
}
