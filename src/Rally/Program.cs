using Rally;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

const string usage = """
  rally init --hub [--format yaml|yml|json|xml]  Provision this computer once
  rally hub                 Start the local Hub
  rally client              Discover inventory and connect
  rally status [--yaml]     Inspect the Hub and live Client
  rally ownership [--yaml]  List persistent owners
  rally claim PROJECT       Claim an eligible project for this device
  """;
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += ( _, e ) => {
  e.Cancel = true;
  stop.Cancel();
};
try {
  var paths = Layout.Default();
  switch (args) {
    case [] or ["--help"] or ["help"]:
      Console.WriteLine(usage);
      return 0;
    case ["init", "--hub"] or ["init", "--hub", "--format", _]:
      await paths.InitializeAsync(stop.Token, args.Length == 4 ? args[3] : "yaml");
      Console.WriteLine($"Initialized local Hub and Client. Settings in {paths.Settings}");
      return 0;
    case ["hub"]:
      await new Hub(paths.Read()).RunAsync(stop.Token);
      return 0;
    case ["client"]:
      await Client.RunAsync(paths.Read(), stop.Token);
      return 0;
    case ["ownership" or "status"] or ["ownership" or "status", "--yaml"] or ["claim", _]:
      var profile = paths.Read();
      var project = args[0] == "claim" ? Ledger.Normalize(args[1]) : null;
      var reply = await Client.ExchangeAsync(profile, new(args[0], profile.Device, project), stop.Token);
      if (args[^1] == "--yaml") {
        var serializer = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance).Build();
        object view = args[0] == "ownership" ? reply.Ownership ?? [] : new {
          hubDeviceId = reply.DeviceId,
          clientOnline = reply.Client != null,
          reply.Client,
          lastHeartbeatUtc = reply.LastHeartbeatUtc?.ToString("O"),
          reply.Ownership
        };
        Console.Write(serializer.Serialize(view));
      } else if (project != null) {
        Console.WriteLine($"{project} owned by {reply.DeviceId:D}");
      } else {
        if (args[0] == "status") {
          Console.WriteLine($"Hub online ({reply.DeviceId:D})");
          Console.WriteLine(reply.Client == null ? "Client offline" :
            $"Client online: {reply.Client} | Last heartbeat {reply.LastHeartbeatUtc:O}");
        }
        Console.WriteLine($"Owned projects: {reply.Ownership?.Length}");
        foreach (var owner in reply.Ownership ?? [])
          Console.WriteLine($"{owner.Project}  {owner.DeviceId:D}  {owner.AcquiredUtc}");
      }
      return 0;
    default:
      Console.Error.WriteLine(usage);
      return 2;
  }
} catch (OperationCanceledException) when (stop.IsCancellationRequested) {
  return 0;
} catch (Exception ex) {
  Console.Error.WriteLine($"Rally: {ex.GetBaseException().Message}");
  return 1;
}
