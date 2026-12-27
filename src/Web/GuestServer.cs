using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Sockets;

namespace Karaokous;

internal enum GuestAccess { Off, Local, Network }

// A reverse proxy can advertise an event URL even for a loopback listener.
// A phone scanning its own localhost address would never reach the host.
internal sealed class GuestAddress
{
    public string Text { get; }
    public string Url { get; }
    public bool CanScan { get; }

    public GuestAddress(string endpoint, string configuredUrl)
    {
        string custom = configuredUrl.Trim();
        Text = custom.Length > 0 ? custom : endpoint;
        Url = custom.Length > 0 ? custom : $"http://{endpoint}";
        CanScan = Uri.TryCreate(Url, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && !uri.IsLoopback;
    }
}

// The desktop can change access mode without restarting the player.
// The standalone server uses Remote directly and keeps its requested port.
internal sealed class GuestServer(Settings settings, Catalog catalog, Playlist queue,
    Notifications notifications) : IDisposable
{
    WebApplication? remote;

    public bool Stopping => remote?.Lifetime.ApplicationStopping.IsCancellationRequested == true;
    public GuestAddress? Address { get; private set; }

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
            string endpoint = $"{HostAddress()}:{settings.Port}";
            Address = new GuestAddress(endpoint, settings.Url);
            Console.WriteLine($"Requests: {Address.Url}");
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
        Address = null;
    }

    public void Dispose() => Stop();
}
