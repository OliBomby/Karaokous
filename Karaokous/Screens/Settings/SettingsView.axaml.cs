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
    readonly System.Diagnostics.Stopwatch clock = new();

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
        var options = settings?.Sample;
        if (options == null || !LyricSample.HasMotion(options))
        {
            animation?.Dispose();
            animation = null;
            clock.Reset();
        }

        if (options == null || sample?.Theme != options.Theme)
        {
            Preview.Source = null;
            sample?.Dispose();
            sample = null;
        }
        if (options == null)
            return;

        if (sample == null)
        {
            sample = new LyricSample(options);
            Preview.Source = sample.Bitmap;
        }
        else
            sample.Refresh(options);

        DrawSample();
        if (animation != null || !LyricSample.HasMotion(options))
            return;

        clock.Start();
        animation = DispatcherTimer.Run(DrawSample, TimeSpan.FromMilliseconds(50));
    }

    bool DrawSample()
    {
        if (sample == null)
            return false;
        sample.Draw((.55 + clock.Elapsed.TotalSeconds) % LyricSample.Duration);
        Preview.InvalidateVisual();
        return true;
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
