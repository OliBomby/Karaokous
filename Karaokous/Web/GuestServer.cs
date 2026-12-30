using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace Karaokous;

/// <summary>Scope of the phone listener, from disabled to local or network access.</summary>
internal enum GuestAccess { Off, Local, Network }

/// <summary>
/// Separates the listener endpoint from the address advertised to a phone or reverse proxy.
/// </summary>
/// <remarks>
/// A reverse proxy can advertise an event URL even for a loopback listener.
/// A phone scanning its own localhost address would never reach the host.
/// </remarks>
internal sealed class GuestAddress
{
    public string Text { get; }
    public string Url { get; }
    public bool CanScan { get; }

    /// <summary>Chooses a guest address from the configured access mode and optional public URL.</summary>
    public static GuestAddress For(Settings settings, int? boundPort = null)
    {
        var host = settings.Lan ? NetworkAddress() : IPAddress.Loopback;
        return new GuestAddress($"{host}:{boundPort ?? settings.Port}", settings.Url);
    }

    /// <summary>
    /// Prefers the default route's local address, then an active LAN adapter when offline.
    /// </summary>
    static IPAddress NetworkAddress()
    {
        // Like Performous, ask the OS which local address it would use
        // for the default route. A UDP connect alone sends no packets.
        try
        {
            using var route = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            route.Connect(new IPAddress([1, 1, 1, 1]), 80);

            if (route.LocalEndPoint is IPEndPoint endpoint && IsLanAddress(endpoint.Address))
                return endpoint.Address;
        }
        catch (SocketException) { }

        // A venue can have a working LAN with no route to the internet.
        // Prefer an active Wi-Fi or Ethernet adapter over a virtual one.
        return NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .OrderByDescending(n => n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(IsLanAddress)
            ?? IPAddress.Loopback;
    }

    /// <summary>
    /// Rejects loopback and self-assigned addresses that a phone on the venue network cannot use.
    /// </summary>
    /// <remarks>
    /// A disconnected Windows adapter can retain a self-assigned 169.254
    /// address. Phones on the Wi-Fi network cannot use that address.
    /// </remarks>
    internal static bool IsLanAddress(IPAddress ip) =>
        ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip)
        && !ip.Equals(IPAddress.Any) && ip.GetAddressBytes() is not [169, 254, ..];

    /// <summary>Combines the listening endpoint with any public URL chosen by the host.</summary>
    public GuestAddress(string endpoint, string configuredUrl)
    {
        string custom = configuredUrl.Trim();
        Text = custom.Length > 0 ? custom : endpoint;
        Url = custom.Length > 0 ? custom : $"http://{endpoint}";
        CanScan = Uri.TryCreate(Url, UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https" && !uri.IsLoopback;
    }
}

/// <summary>Manages the desktop guest listener independently of the standalone server mode.</summary>
/// <remarks>
/// The desktop can change access mode without restarting the player.
/// The standalone server uses Remote directly and keeps its requested port.
/// </remarks>
internal sealed class GuestServer(Settings settings, Catalog catalog, Playlist queue,
    Notifications notifications, IHostApplicationLifetime lifetime) : IDisposable
{
    WebApplication? remote;

    CancellationTokenRegistration stopping;

    public GuestAddress? Address { get; private set; }

    /// <summary>Access mode implied by the configured port and LAN preference.</summary>
    public GuestAccess Access => settings.Port == 0 ? GuestAccess.Off
        : settings.Lan ? GuestAccess.Network : GuestAccess.Local;

    /// <summary>
    /// Applies the selected scope and restarts the listener without restarting the desktop.
    /// </summary>
    public void SetAccess(GuestAccess access)
    {
        settings.Lan = access == GuestAccess.Network;

        if (access == GuestAccess.Off)
            settings.Port = 0;
        else if (settings.Port == 0)
            settings.Port = Settings.DefaultPort;

        Restart();
    }

    /// <summary>Change only the link on the home screen, leaving active requests connected.</summary>
    public void SetUrl(string url)
    {
        settings.Url = url;
        if (remote != null)
            Address = GuestAddress.For(settings);
    }

    /// <summary>Replaces the listener and refreshes the advertised guest address.</summary>
    public void Restart()
    {
        Stop();

        if (Access == GuestAccess.Off)
            return;

        try
        {
            remote = Listen();
            stopping = remote.Lifetime.ApplicationStopping.Register(lifetime.StopApplication);
            Address = GuestAddress.For(settings);
            Console.WriteLine($"Requests: {Address.Url}");
        }
        catch (Exception error)
        {
            notifications.Report(error);
        }
    }

    /// <summary>
    /// Starts the desktop server, retrying on a different port when the default is busy.
    /// </summary>
    WebApplication Listen()
    {
        try
        {
            return Remote.Start(settings, catalog, queue);
        }
        catch (IOException) when (settings.Port == Settings.DefaultPort)
        {
            settings.Port++;
            return Remote.Start(settings, catalog, queue);
        }
    }

    /// <summary>Shuts down the active listener before its services are released.</summary>
    void Stop()
    {
        // Changing access restarts just the web server.
        stopping.Dispose();
        remote?.DisposeAsync().AsTask().GetAwaiter().GetResult();
        remote = null;
        Address = null;
    }

    public void Dispose() => Stop();
}
