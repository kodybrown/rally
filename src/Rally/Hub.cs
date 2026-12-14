using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace Rally;

internal sealed class Hub( Profile profile ) {
  private readonly Ledger ledger = new(profile.Paths.Database);
  private readonly Lock gate = new();
  private sealed class Session( string name ) {
    public string Name => name;
    public DateTimeOffset Heartbeat { get; set; } = DateTimeOffset.UtcNow;
  }
  private Session? active;

  public async Task RunAsync( CancellationToken cancellation, Action<Uri>? ready = null ) {
    if (!profile.Host.HubEnabled)
      throw new InvalidOperationException("Hub disabled by host settings.");
    ledger.VerifyHub(profile.Device);
    using var server = Certificates.Load(profile.Paths.ServerKey);
    using var client = Certificates.Load(profile.Paths.ClientKey);
    // No environment, command-line or appsettings listeners on this local-only Hub.
    var builder = WebApplication.CreateEmptyBuilder(new());
    builder.Services.AddRouting();
    builder.WebHost.UseKestrelCore().UseKestrelHttpsConfiguration().ConfigureKestrel(options => {
      options.Listen(IPAddress.Loopback, profile.Port, listen => listen.UseHttps(tls => {
        tls.ServerCertificate = server;
        tls.ClientCertificateMode = ClientCertificateMode.RequireCertificate;
        tls.ClientCertificateValidation = ( peer, _, _ ) => Certificates.Matches(peer, client);
      }));
    });
    await using var app = builder.Build();
    app.UseWebSockets();
    app.Map("/v1", async ( HttpContext context ) => {
      if (!context.WebSockets.IsWebSocketRequest) {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
      }
      using var socket = await context.WebSockets.AcceptWebSocketAsync();
      using var stop = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, app.Lifetime.ApplicationStopping, cancellation);
      await HandleAsync(socket, stop.Token);
    });
    await app.StartAsync(cancellation);
    var endpoint = new UriBuilder(app.Urls.Single()) { Scheme = "wss", Path = "/v1" }.Uri;
    Console.WriteLine($"Hub listening on {endpoint}");
    ready?.Invoke(endpoint);
    await app.WaitForShutdownAsync(cancellation);
  }

  private async Task HandleAsync( WebSocket socket, CancellationToken cancellation ) {
    Session? session = null;
    try {
      while (true) {
        var request = await Wire.ReadAsync<Request>(socket, cancellation);
        Reply reply;
        lock (gate) {
          reply = Dispatch(request, ref session);
        }
        await Wire.SendAsync(socket, reply, cancellation);
        if (session == null || reply.Error != null) {
          await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, cancellation);
          return;
        }
      }
    } catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or EndOfStreamException) {
      // Disconnects and expired heartbeats end the session only.
    } catch (Exception ex) when (ex is JsonException or InvalidDataException) {
      Console.Error.WriteLine("Rejected malformed request.");
    } catch (Exception ex) {
      Console.Error.WriteLine($"Hub request failed ({ex.GetType().Name}).");
    } finally {
      if (session != null) {
        lock (gate) {
          if (active == session)
            active = null;
        }
        Console.WriteLine("Client disconnected.");
      }
    }
  }

  private Reply Dispatch( Request request, ref Session? session ) {
    // The only admitted certificate belongs to the provisioned local device.
    if (request.DeviceId != profile.Device)
      return new("error", "Device identity mismatch.");
    if (session != null) {
      if (request.Type != "heartbeat")
        return new("error", "Expected a heartbeat.");
      session.Heartbeat = DateTimeOffset.UtcNow;
      return new("ack");
    }

    switch (request.Type) {
      case "register":
        if (active != null)
          return new("error", "Client already connected.");
        if (!profile.Host.ClientEnabled || request.Name != profile.Host.Name)
          return new("error", "Check host settings and restart the Hub.");
        ledger.Register(profile.Device);
        active = session = new(profile.Host.Name);
        Console.WriteLine($"Registered {active.Name}.");
        return new("registered", DeviceId: profile.Device);
      case "status":
      case "ownership":
        return new(request.Type, DeviceId: profile.Device, Client: active?.Name,
          LastHeartbeatUtc: active?.Heartbeat, Ownership: ledger.List());
      case "claim":
        if (active == null)
          return new("error", "Connect the Client before claiming a project.");
        try {
          var project = Ledger.Normalize(request.Project);
          if (!Ledger.Eligible(profile.Paths, project, profile.Device))
            return new("error", "Project missing or device excluded by eligibleDevices.");
          return ledger.Claim(project, profile.Device)
            ? new("claimed", DeviceId: profile.Device)
            : new("error", "Project already owned by another device.");
        } catch (Exception ex) when (ex is InvalidDataException or ArgumentException) {
          Console.Error.WriteLine($"Invalid project ID or settings. {ex.Message}");
          return new("error", "Check the project ID and keep one valid settings file per project.");
        }
      default:
        return new("error", "Unknown request.");
    }
  }
}
