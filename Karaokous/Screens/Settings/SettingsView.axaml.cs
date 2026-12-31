using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Karaokous;

/// <summary>Hosts the category and option lists and focuses the text editor.</summary>
internal sealed partial class SettingsView : UserControl
{
    SettingsViewModel? settings;
    LyricSample? sample;
    IDisposable? animation;

    public SettingsView() => InitializeComponent();

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        settings = (SettingsViewModel)DataContext!;
        settings.PropertyChanged += OnSettingsChanged;
        FocusField();
        UpdatePreview();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (settings != null)
            settings.PropertyChanged -= OnSettingsChanged;

        settings = null;
        UpdatePreview();
        base.OnUnloaded(e);
    }

    void UpdatePreview()
    {
        animation?.Dispose();
        Preview.Source = null;
        sample?.Dispose();
        sample = null;
        if (settings?.Sample is not { } options)
            return;

        sample = new LyricSample(options);
        sample.Draw(.55);
        Preview.Source = sample.Bitmap;
        if (!LyricSample.HasMotion(options))
            return;

        var clock = System.Diagnostics.Stopwatch.StartNew();
        animation = DispatcherTimer.Run(() =>
        {
            if (sample == null)
                return false;
            sample.Draw((.55 + clock.Elapsed.TotalSeconds) % LyricSample.Duration);
            Preview.InvalidateVisual();
            return true;
        }, TimeSpan.FromMilliseconds(50));
    }

    void FocusField()
    {
        if (settings?.EditingField == true)
            Dispatcher.UIThread.Post(() =>
            {
                if (settings?.EditingField == true && Editor.Focus())
                    Editor.SelectAll();
            }, DispatcherPriority.Loaded);
    }

    void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.EditingField))
            FocusField();
        if (e.PropertyName == nameof(SettingsViewModel.Sample))
            UpdatePreview();
    }
}
