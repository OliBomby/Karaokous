using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.TextInput;
using Avalonia.Interactivity;

namespace Karaokous;

internal sealed partial class BrowserView : UserControl
{
    readonly BrowserAnimation animation = new();
    BrowserViewModel? browser;
    bool pending;

    public BrowserView()
    {
        InitializeComponent();
        var search = new SearchInput(this);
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
        if (browser != null) browser.PropertyChanged -= OnBrowserChanged;
        browser = null;
        base.OnUnloaded(e);
    }

    void OnBrowserChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(BrowserViewModel.Songs) or nameof(BrowserViewModel.Requests)
            or nameof(BrowserViewModel.Artwork)) RequestFrame();
    }

    void RequestFrame()
    {
        if (pending || TopLevel.GetTopLevel(this) is not { } window) return;
        pending = true;
        window.RequestAnimationFrame(Animate);
    }

    void Animate(TimeSpan timestamp)
    {
        pending = false;
        if (browser != null && animation.Tick(browser, Bounds.Height, timestamp.TotalSeconds, browser.IdleSeconds))
            RequestFrame();
    }

    // The browser accepts committed characters at the end of its search.
    // Let the system handle composition near the caption, including CJK input.
    sealed class SearchInput(BrowserView view) : TextInputMethodClient
    {
        public override Visual TextViewVisual => view;
        public override bool SupportsPreedit => false;
        public override bool SupportsSurroundingText => false;
        public override string SurroundingText => "";
        public override TextSelection Selection { get; set; }
        public override Rect CursorRectangle => new(view.Bounds.Width / 2, view.Bounds.Height - 42, 1, 24);
    }
}
