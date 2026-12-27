using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Sockets;

namespace Karaokous;

internal enum GuestAccess { Off, Local, Network }

// The desktop can change access mode without restarting the player.
// The standalone server uses Remote directly and keeps its requested port.
internal sealed class GuestServer(Settings settings, Catalog catalog, Playlist queue,
    Notifications notifications) : IDisposable
{
    WebApplication? remote;
    string? address;

    public bool Stopping => remote?.Lifetime.ApplicationStopping.IsCancellationRequested == true;
    public string? GuestUrl => settings.Lan || settings.Url.Length > 0 ? address : null;

    public GuestAccess Access => settings.Port == 0 ? GuestAccess.Off
        : settings.Lan ? GuestAccess.Network : GuestAccess.Local;

    public void SetAccess(GuestAccess access)
    {
        settings.Lan = access == GuestAccess.Network;
        if (access == GuestAccess.Off) settings.Port = 0;
        else if (settings.Port == 0) settings.Port = Settings.DefaultPort;

        Restart();
    }

    public void Restart()
    {
        Stop();
        if (Access == GuestAccess.Off) return;

        try
        {
            remote = Listen();
            address = settings.Url != "" ? settings.Url : $"http://{HostAddress()}:{settings.Port}";
            Console.WriteLine($"Requests: {address}");
        }
        catch (Exception error) { notifications.Report(error); }
    }

    WebApplication Listen()
    {
        try { return Remote.Start(settings, catalog, queue); }
        catch (IOException) when (settings.Port == Settings.DefaultPort)
        {
            settings.Port++;
            return Remote.Start(settings, catalog, queue);
        }
    }

    IPAddress HostAddress()
    {
        if (!settings.Lan) return IPAddress.Loopback;
        return Dns.GetHostAddresses(Dns.GetHostName())
            .FirstOrDefault(ip => ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
            ?? IPAddress.Loopback;
    }

    void Stop()
    {
        remote?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        remote = null;
        address = null;
    }

    public void Dispose() => Stop();
}
