using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;

namespace Karaokous;

/// <summary>
/// Runs the browser's local animations and forwards committed search text to its view model.
/// </summary>
internal sealed partial class BrowserView : UserControl
{
    readonly BrowserAnimation animation = new();
    BrowserViewModel? browser;
    bool pending;

    /// <summary>Connects the text input client so the system can compose search characters near the caption.</summary>
    public BrowserView()
    {
        InitializeComponent();
        var search = new SearchInput(SearchCaption);
        TextInputMethodClientRequested += (_, e) => e.Client = search;
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        Focus();
        browser = (BrowserViewModel)DataContext!;
        browser.PropertyChanged += OnBrowserChanged;
        animation.Reset();
        RequestFrame();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        if (browser != null)
            browser.PropertyChanged -= OnBrowserChanged;

        browser = null;
        base.OnUnloaded(e);
    }

    /// <summary>Keep refreshed artwork at the current position between frames.</summary>
    void OnBrowserChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(BrowserViewModel.Songs) && browser != null)
            animation.RefreshCovers(browser);

        if (e.PropertyName is nameof(BrowserViewModel.Songs) or nameof(BrowserViewModel.Requests)
            or nameof(BrowserViewModel.Artwork) or nameof(BrowserViewModel.Tile))
            RequestFrame();
    }

    /// <summary>Schedules a single Avalonia animation callback for the visible browser.</summary>
    void RequestFrame()
    {
        if (pending || TopLevel.GetTopLevel(this) is not { } window)
            return;

        pending = true;
        window.RequestAnimationFrame(Animate);
    }

    /// <summary>Advances the carousel and background while the screen remains attached.</summary>
    void Animate(TimeSpan timestamp)
    {
        pending = false;

        if (browser != null && animation.Tick(browser, timestamp.TotalSeconds))
            RequestFrame();
    }

    /// <summary>Receives text input for song search without requiring a visible editor.</summary>
    sealed class SearchInput(Button caption) : TextInputMethodClient
    {
        public override Visual TextViewVisual => caption;
        public override bool SupportsPreedit => false;
        public override bool SupportsSurroundingText => false;
        public override string SurroundingText => "";
        public override TextSelection Selection { get; set; }
        public override Rect CursorRectangle => new(caption.Bounds.Width / 2, caption.Bounds.Height / 2, 1, 24);
    }
}
