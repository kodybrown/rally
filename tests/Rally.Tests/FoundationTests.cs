using System.Net.WebSockets;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Rally.Tests;

public sealed class FoundationTests : IDisposable {
  private readonly string root = Path.Combine(AppContext.BaseDirectory, $"fixture-{Guid.NewGuid():N}");
  private Layout Paths => new(Path.Combine(root, "shared"), Path.Combine(root, "local"));

  public void Dispose() {
    if (Directory.Exists(root))
      Directory.Delete(root, true);
  }

  [Fact]
  public async Task InventoryPreservesManualSettingsAndSkipsIdenticalWrites() {
    const string manual = "# Keep this\r\nname: 'DEV01'  # display\r\nhub: {enabled: true}\r\nclient: {enabled: false}\r\nfuture: [a, b]\r\n";
    Directory.CreateDirectory(Path.GetDirectoryName(Paths.Host)!);
    File.WriteAllText(Paths.Host, manual, new System.Text.UTF8Encoding(true));
    var before = File.ReadAllBytes(Paths.Host);
    var inventory = new Inventory("Example", "X64", "Test", 8, 8192, [new("Example card", 1024)]);
    await HostDocument.UpdateAsync(Paths.Host, inventory, default);
    Assert.True(File.ReadAllBytes(Paths.Host).AsSpan().StartsWith(before));
    Assert.False(HostDocument.Parse(File.ReadAllText(Paths.Host)).ClientEnabled);
    File.SetLastWriteTimeUtc(Paths.Host, DateTime.UtcNow.AddDays(-1));
    var stamp = File.GetLastWriteTimeUtc(Paths.Host);
    await HostDocument.UpdateAsync(Paths.Host, inventory, default);
    Assert.Equal(stamp, File.GetLastWriteTimeUtc(Paths.Host));
    await HostDocument.UpdateAsync(Paths.Host, inventory with { LogicalProcessors = 12 }, default);
    var after = File.ReadAllText(Paths.Host);
    Assert.StartsWith(manual, after);
    Assert.Contains("logicalProcessors: 12", after);
    Assert.DoesNotContain("logicalProcessors: 8", after);
    File.AppendAllText(Paths.Host, "manual: do-not-remove\n");
    await Assert.ThrowsAsync<InvalidDataException>(() => HostDocument.UpdateAsync(Paths.Host, inventory, default));
    Assert.Contains("do-not-remove", File.ReadAllText(Paths.Host));
  }

  [Theory]
  [InlineData("../demo")]
  [InlineData("demo/test")]
  [InlineData("demo.git")]
  [InlineData("test ")]
  [InlineData("")]
  public void RejectUnsafeProjectIds( string value ) =>
    Assert.Throws<InvalidDataException>(() => Ledger.Normalize(value));

  [Fact]
  public async Task InvalidHostIsNeverOverwritten() {
    const string broken = "name: DEV01\nhub: {enabled: true}\nclient: {enabled: maybe}\n";
    Directory.CreateDirectory(Path.GetDirectoryName(Paths.Host)!);
    File.WriteAllText(Paths.Host, broken);
    await Assert.ThrowsAsync<InvalidDataException>(() => HostDocument.UpdateAsync(Paths.Host,
      new("Example", "X64", null, 8, null, null), default));
    Assert.Equal(broken, File.ReadAllText(Paths.Host));
  }

  [Fact]
  public void ConfigurationCannotChooseAnotherHubOrAnInvalidPort() {
    Directory.CreateDirectory(Paths.Local);
    Directory.CreateDirectory(Paths.Settings);
    var id = Guid.NewGuid();
    File.WriteAllText(Paths.Identity, id.ToString("D"));
    File.WriteAllText(Paths.Hub, $"deviceId: {Guid.NewGuid():D}\nport: 12345\n");
    Assert.Throws<InvalidDataException>(() => Paths.Read());
    File.WriteAllText(Paths.Hub, $"deviceId: {id:D}\nport: 0\n");
    Assert.Throws<InvalidDataException>(() => Paths.Read());
  }

  [Fact]
  public async Task ConcurrentClaimsHaveOneDurableOwnerAndOneAuditEvent() {
    Directory.CreateDirectory(Paths.Local);
    var ledger = new Ledger(Paths.Database);
    var first = Guid.NewGuid();
    var second = Guid.NewGuid();
    ledger.Initialize(first);
    ledger.Register(first);
    ledger.Register(second);
    var claims = await Task.WhenAll(Task.Run(() => ledger.Claim("Demo", first)),
      Task.Run(() => ledger.Claim("DEMO", second)));
    Assert.NotEqual(claims[0], claims[1]);
    var reopened = new Ledger(Paths.Database);
    var owner = Assert.Single(reopened.List());
    Assert.Equal(claims[0] ? first : second, owner.DeviceId);
    Assert.True(reopened.Claim("demo", owner.DeviceId));
    Assert.False(reopened.Claim("demo", claims[0] ? second : first));
    Assert.Equal(owner, Assert.Single(reopened.List()));
    Assert.Throws<InvalidDataException>(() => reopened.VerifyHub(second));
    using var connection = new SqliteConnection($"Data Source={Paths.Database};Pooling=False");
    connection.Open();
    using var events = connection.CreateCommand();
    events.CommandText = "SELECT count(*) FROM events WHERE kind='claimed'";
    Assert.Equal(1L, events.ExecuteScalar());
  }

  [Fact]
  [Trait("Tier", "Integration")]
  public async Task LocalTlsRegistrationOwnershipAndRestart() {
    using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(45));
    var token = deadline.Token;
    await Paths.InitializeAsync(token);
    await Assert.ThrowsAsync<InvalidOperationException>(() => Paths.InitializeAsync(token));
    var profile = Paths.Read();
    var id = profile.Device;

    async Task WithHub( Func<Profile, Task> run ) {
      using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
      var ready = new TaskCompletionSource<Uri>(TaskCreationOptions.RunContinuationsAsynchronously);
      var hub = new Hub(profile with { Port = 0 }).RunAsync(stop.Token, uri => ready.SetResult(uri));
      try {
        await await Task.WhenAny(hub, ready.Task).WaitAsync(token);
        var endpoint = await ready.Task.WaitAsync(token);
        await run(profile with { Port = endpoint.Port });
      } finally {
        stop.Cancel();
        await hub;
      }
    }

    await WithHub(async live => {
      Task<Reply> Send( Request request ) => Client.ExchangeAsync(live, request, token);
      var valid = File.ReadAllBytes(Paths.ClientKey);
      File.WriteAllBytes(Paths.ClientKey, Certificates.Generate(false));
      await Assert.ThrowsAsync<WebSocketException>(() => Send(new("status", id)));
      File.WriteAllBytes(Paths.ClientKey, valid);
      var server = File.ReadAllBytes(Paths.ServerKey);
      File.WriteAllBytes(Paths.ServerKey, Certificates.Generate(true));
      await Assert.ThrowsAsync<WebSocketException>(() => Send(new("status", id)));
      File.WriteAllBytes(Paths.ServerKey, server);
      await Assert.ThrowsAsync<InvalidOperationException>(() => Send(new("status", Guid.NewGuid())));
      await Assert.ThrowsAsync<InvalidOperationException>(() => Send(new("claim", id, "demo")));
      var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
      using var end = CancellationTokenSource.CreateLinkedTokenSource(token);
      var register = new Request("register", id, Name: profile.Host.Name);
      var client = Client.ExchangeAsync(live, register, end.Token, () => ready.SetResult());
      try {
        await await Task.WhenAny(client, ready.Task).WaitAsync(token);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(register));
        var status = await Send(new("status", id));
        Assert.Equal(profile.Host.Name, status.Client);
        Assert.NotNull(status.LastHeartbeatUtc);
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(new("claim", id, "demo")));
        File.WriteAllText(Path.Combine(Paths.Projects, "demo.yaml"), $"eligibleDevices: [{Guid.NewGuid():D}]\n");
        await Assert.ThrowsAsync<InvalidOperationException>(() => Send(new("claim", id, "demo")));
        File.WriteAllText(Path.Combine(Paths.Projects, "demo.yaml"), $"eligibleDevices: [{id:D}]\n");
        Assert.Equal("claimed", (await Send(new("claim", id, "demo"))).Type);
      } finally {
        end.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client);
      }
    });
    await WithHub(async live => {
      var status = await Client.ExchangeAsync(live, new("status", id), token);
      Assert.Null(status.Client);
      Assert.Equal(id, Assert.Single(status.Ownership!).DeviceId);
    });
    File.Delete(Paths.Database);
    Assert.Throws<SqliteException>(() => new Ledger(Paths.Database).VerifyHub(id));
    Assert.False(File.Exists(Paths.Database));
  }
}
