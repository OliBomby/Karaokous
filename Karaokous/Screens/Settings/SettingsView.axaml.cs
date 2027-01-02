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

    /// <summary>Attaches the settings model and restores the active editor or preview.</summary>
    /// <param name="e">Avalonia load event.</param>
    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        settings = (SettingsViewModel)DataContext!;
        settings.PropertyChanged += OnSettingsChanged;
        FocusField();
        UpdatePreview();
    }

    /// <summary>Stops the preview and detaches the settings model.</summary>
    /// <param name="e">Avalonia unload event.</param>
    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (settings != null)
            settings.PropertyChanged -= OnSettingsChanged;

        settings = null;
        UpdatePreview();
        base.OnUnloaded(e);
    }

    /// <summary>Refreshes the sample and runs its timer only while visible effects need it.</summary>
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

    /// <summary>Advances the sample clock and refreshes its image.</summary>
    /// <returns>True to keep the timer running, false after the sample has closed.</returns>
    bool DrawSample()
    {
        if (sample == null)
            return false;
        sample.Draw((.55 + clock.Elapsed.TotalSeconds) % LyricSample.Duration);
        Preview.InvalidateVisual();
        return true;
    }

    /// <summary>Selects the current editor contents once the control has loaded.</summary>
    void FocusField()
    {
        if (settings?.EditingField == true)
            Dispatcher.UIThread.Post(() =>
            {
                if (settings?.EditingField == true && Editor.Focus())
                    Editor.SelectAll();
            }, DispatcherPriority.Loaded);
    }

    /// <summary>Updates the active editor or lyric preview when its binding changes.</summary>
    /// <param name="sender">Settings model raising the notification.</param>
    /// <param name="e">Name of the changed property.</param>
    void OnSettingsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SettingsViewModel.EditingField))
            FocusField();
        if (e.PropertyName == nameof(SettingsViewModel.Sample))
            UpdatePreview();
    }
}
