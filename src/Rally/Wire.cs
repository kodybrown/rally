using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Rally;

internal sealed record Request( string Type, Guid DeviceId, string? Project = null, string? Name = null );
internal sealed record Reply( string Type, string? Error = null, Guid? DeviceId = null,
  string? Client = null, DateTimeOffset? LastHeartbeatUtc = null, Ownership[]? Ownership = null );

internal static class Wire {
  private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) {
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
  };
  private const int Limit = 256 * 1024;

  public static async Task SendAsync<T>( WebSocket socket, T message, CancellationToken cancellation ) {
    var bytes = JsonSerializer.SerializeToUtf8Bytes(message, Json);
    if (bytes.Length > Limit)
      throw new InvalidDataException("Response too large.");
    await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, true, cancellation);
  }

  public static async Task<T> ReadAsync<T>( WebSocket socket, CancellationToken cancellation ) {
    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
    timeout.CancelAfter(TimeSpan.FromSeconds(15));
    using var data = new MemoryStream();
    var buffer = new byte[4096];
    while (true) {
      var result = await socket.ReceiveAsync(buffer.AsMemory(), timeout.Token);
      if (result.MessageType == WebSocketMessageType.Close)
        throw new EndOfStreamException("Peer disconnected.");
      if (result.MessageType != WebSocketMessageType.Text || data.Length + result.Count > Limit)
        throw new InvalidDataException("Expected a bounded JSON text message.");
      data.Write(buffer, 0, result.Count);
      if (result.EndOfMessage)
        return JsonSerializer.Deserialize<T>(data.GetBuffer().AsSpan(0, (int)data.Length), Json)
          ?? throw new InvalidDataException("Empty message.");
    }
  }
}
