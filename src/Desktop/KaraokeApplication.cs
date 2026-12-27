using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;

namespace Karaokous;

internal sealed class KaraokeApplication(IServiceProvider services) : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime lifetime)
        {
            // Resolve the window only after Avalonia has a platform and a UI thread.
            var window = services.GetRequiredService<MainWindow>();
            window.Opened += (_, _) => StartAnimation(window);
            lifetime.MainWindow = window;
        }

        base.OnFrameworkInitializationCompleted();
    }

    static void StartAnimation(MainWindow window)
    {
        // Leave time for input and window events even if a large video
        // takes longer than one refresh. The audio device keeps song time.
        const double frameMilliseconds = 1000d / 60;
        var timer = new DispatcherTimer(DispatcherPriority.Background);

        void Tick()
        {
            var start = Stopwatch.GetTimestamp();
            window.RenderFrame();
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            timer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, frameMilliseconds - elapsed));
        }

        timer.Tick += (_, _) => Tick();
        window.Closed += (_, _) => timer.Stop();
        Tick();
        timer.Start();
    }
}
