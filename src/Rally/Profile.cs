using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Weekend.PowerCode.Settings;

namespace Rally;

internal sealed record Layout( string Shared, string Local ) {
  public static Layout Default() {
    var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
    if (!Path.IsPathFullyQualified(home) || !Path.IsPathFullyQualified(local))
      throw new InvalidOperationException("A user profile and local application data directory are required.");
    var paths = new Layout(Path.Combine(home, "Rally"), Path.Combine(local, "Rally"));
    var relative = Path.GetRelativePath(paths.Shared, paths.Local);
    if (!Path.IsPathFullyQualified(relative) && relative.Split(Path.DirectorySeparatorChar)[0] != "..")
      throw new InvalidOperationException("Local application data must be outside shared settings.");
    return paths;
  }

  public string Settings => Path.Combine(Shared, "settings");
  public string Hub => SettingsLoader.Resolve(Path.Combine(Settings, "hub.yaml"));
  public string Host => SettingsLoader.Resolve(SettingsLoader.GetHostFilePath(Path.Combine(Settings, "hosts", "rally.yaml")));
  public string Projects => Path.Combine(Settings, "projects");
  public string Database => Path.Combine(Local, "hub.sqlite");
  public string Identity => Path.Combine(Local, "device.id");
  public string ServerKey => Path.Combine(Local, "hub.pfx");
  public string ClientKey => Path.Combine(Local, "client.pfx");

  public async Task InitializeAsync( CancellationToken cancellation, string format = "yaml" ) {
    if (format is not ("yaml" or "yml" or "json" or "xml"))
      throw new InvalidDataException("Use yaml, yml, json or xml for --format.");
    await using var lease = await SettingsFileLease.AcquireAsync(Identity, cancellation);
    if (new[] { Hub, Host, Identity, ServerKey, ClientKey, Database }.Any(File.Exists))
      throw new InvalidOperationException("Existing Rally state found. Refusing to replace settings, identity or ownership.");

    if (OperatingSystem.IsWindows())
      Directory.CreateDirectory(Local);
    else
      Directory.CreateDirectory(Local, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    var hostFile = Path.ChangeExtension(Host, format);
    var hubFile = Path.ChangeExtension(Hub, format);
    Directory.CreateDirectory(Path.GetDirectoryName(hostFile)!);
    Directory.CreateDirectory(Projects);
    var device = Guid.NewGuid();
    Create(Identity, System.Text.Encoding.UTF8.GetBytes($"{device:D}\n"));
    Create(ServerKey, Certificates.Generate(true));
    Create(ClientKey, Certificates.Generate(false));
    new Ledger(Database).Initialize(device);
    CreateSettings(hostFile, new {
      name = SettingsLoader.GetHostName(),
      hub = new { enabled = true },
      client = new { enabled = true, acceptJobs = false }
    });
    CreateSettings(hubFile, new { deviceId = device.ToString("D"), port = 47831 });
  }

  private static void CreateSettings( string path, object settings ) {
    string text = SettingsLoader.Serialize(settings, path).TrimEnd('\n') + "\n";
    Create(path, System.Text.Encoding.UTF8.GetBytes(text));
  }

  private static void Create( string path, byte[] bytes ) {
    var options = new FileStreamOptions {
      Access = FileAccess.Write,
      Mode = FileMode.CreateNew,
      Share = FileShare.None
    };
    if (!OperatingSystem.IsWindows())
      options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
    using var stream = new FileStream(path, options);
    stream.Write(bytes);
  }

  public Profile Read() {
    if (!File.Exists(Identity))
      throw new InvalidOperationException("No local identity. Run rally init --hub on the designated Hub.");
    var device = Guid.ParseExact(File.ReadAllText(Identity).Trim(), "D");
    var hub = SettingsLoader.Load(Hub);
    if (device == Guid.Empty || !Guid.TryParseExact(hub["deviceId"]?.ToString(), "D", out var configured) || configured != device)
      throw new InvalidDataException("Hub deviceId does not match the local identity.");
    if (!int.TryParse(hub["port"]?.ToString(), out var port) || port is < 1024 or > 65535)
      throw new InvalidDataException("Expected a Hub port from 1024 through 65535.");
    var host = Host;
    var settings = HostDocument.Parse(File.ReadAllText(host), host);
    return new(this, device, port, settings);
  }
}

internal sealed record Profile( Layout Paths, Guid Device, int Port, HostDocument Host ) {
  public Uri Endpoint => new($"wss://127.0.0.1:{Port}/v1");
}

internal static class Certificates {
  public static byte[] Generate( bool server ) {
    using var key = RSA.Create(3072);
    var request = new CertificateRequest(server ? "CN=Rally Hub" : "CN=Rally Client", key,
      HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
      [new Oid(server ? "1.3.6.1.5.5.7.3.1" : "1.3.6.1.5.5.7.3.2")], true));
    if (server) {
      var names = new SubjectAlternativeNameBuilder();
      names.AddIpAddress(IPAddress.Loopback);
      request.CertificateExtensions.Add(names.Build());
    }
    var now = DateTimeOffset.UtcNow;
    using var certificate = request.CreateSelfSigned(now.AddMinutes(-5), now.AddYears(2));
    return certificate.Export(X509ContentType.Pfx);
  }

  public static X509Certificate2 Load( string path ) =>
    X509CertificateLoader.LoadPkcs12FromFile(path, null,
      OperatingSystem.IsWindows() ? X509KeyStorageFlags.DefaultKeySet : X509KeyStorageFlags.EphemeralKeySet);

  public static bool Matches( X509Certificate? peer, X509Certificate2 expected ) =>
    peer != null && peer.Equals(expected) && peer.GetRawCertData().AsSpan().SequenceEqual(expected.RawDataMemory.Span)
      && DateTime.Now >= expected.NotBefore && DateTime.Now <= expected.NotAfter;
}
