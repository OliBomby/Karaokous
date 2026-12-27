using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Sockets;

namespace Karaokous;

// The desktop can change access mode while the player is running.
// The standalone server uses Remote directly and keeps its requested port.
internal sealed class GuestServer(Settings settings, Catalog catalog, Playlist queue, Notifications notifications) : IDisposable
{
    WebApplication? remote;
    string? address;

    public bool Stopping => remote?.Lifetime.ApplicationStopping.IsCancellationRequested == true;
    public string? GuestUrl => settings.Lan || settings.Url.Length > 0 ? address : null;

    public void Restart()
    {
        if (remote != null)
        {
            remote.DisposeAsync().AsTask().GetAwaiter().GetResult();
            remote = null;
        }
        address = null;
        if (settings.Port == 0) return;
        try
        {
            try { remote = Remote.Start(settings, catalog, queue); }
            catch (IOException) when (settings.Port == Settings.DefaultPort)
            {
                settings.Port++;
                remote = Remote.Start(settings, catalog, queue);
            }

            var host = settings.Lan
                ? Dns.GetHostAddresses(Dns.GetHostName())
                    .FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                : null;

            address = settings.Url != "" ? settings.Url : $"http://{host ?? IPAddress.Loopback}:{settings.Port}";
            Console.WriteLine($"Requests: {address}");
        }
        catch (Exception e) { notifications.Report(e); }
    }

    public void Dispose() => remote?.DisposeAsync().AsTask().GetAwaiter().GetResult();
}
