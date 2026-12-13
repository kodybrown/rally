using System.Net.WebSockets;

namespace Rally;

internal static class Client {
  public static async Task<Reply> ExchangeAsync( Profile profile, Request request, CancellationToken cancellation,
    Action? registered = null ) {
    using var server = Certificates.Load(profile.Paths.ServerKey);
    using var client = Certificates.Load(profile.Paths.ClientKey);
    using var socket = new ClientWebSocket();
    socket.Options.Proxy = null;
    socket.Options.ClientCertificates.Add(client);
    socket.Options.RemoteCertificateValidationCallback = ( _, peer, _, _ ) => Certificates.Matches(peer, server);
    using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation)) {
      timeout.CancelAfter(TimeSpan.FromSeconds(10));
      await socket.ConnectAsync(profile.Endpoint, timeout.Token);
    }
    await Wire.SendAsync(socket, request, cancellation);
    var reply = await Wire.ReadAsync<Reply>(socket, cancellation);
    if (reply.Error != null)
      throw new InvalidOperationException(reply.Error);
    if (request.Type != "register")
      return reply;
    if (reply.Type != "registered" || reply.DeviceId != profile.Device)
      throw new InvalidDataException("Unexpected registration response.");
    Console.WriteLine($"Connected as {profile.Host.Name} ({profile.Device:D}).");
    registered?.Invoke();
    while (true) {
      await Task.Delay(TimeSpan.FromSeconds(3), cancellation);
      await Wire.SendAsync(socket, new Request("heartbeat", profile.Device), cancellation);
      if ((await Wire.ReadAsync<Reply>(socket, cancellation)).Type != "ack")
        throw new InvalidDataException("Heartbeat rejected.");
    }
  }

  public static async Task RunAsync( Profile profile, CancellationToken cancellation ) {
    if (!profile.Host.ClientEnabled)
      throw new InvalidOperationException("Client disabled by host settings.");
    await HostDocument.UpdateAsync(profile.Paths.Host, await Inventory.DiscoverAsync(cancellation), cancellation);
    while (true) {
      try {
        await ExchangeAsync(profile, new("register", profile.Device, Name: profile.Host.Name), cancellation);
      } catch (Exception ex) when (!cancellation.IsCancellationRequested &&
        ex is WebSocketException or EndOfStreamException or OperationCanceledException) {
        Console.Error.WriteLine($"Hub unavailable ({ex.Message}). Retrying in 3 seconds.");
        await Task.Delay(TimeSpan.FromSeconds(3), cancellation);
      }
    }
  }
}
