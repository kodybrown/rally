using System.Text;
using PowerCode.Settings;
using PowerCode.Settings.Codecs;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Rally;

internal sealed record HostDocument( string Name, bool HubEnabled, bool ClientEnabled, string Manual ) {
  private const string Marker = "# Automatically maintained by Rally.";
  private const string Warning = "# Manual changes below this line may be replaced.";
  private static readonly UTF8Encoding Utf8 = new(false, true);

  public static HostDocument Parse( string source ) {
    var codec = new YamlCodec();
    var fields = codec.ParseDocument(source.TrimStart('\uFEFF'));
    var name = (string?)fields["name"];
    if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(char.IsControl))
      throw new InvalidDataException("Host name is required (1–80 printable characters).");
    bool Enabled( string section ) =>
      bool.TryParse((string?)fields[section]?["enabled"], out var value)
        ? value : throw new InvalidDataException($"Expected {section}.enabled to be true or false.");

    // Slice original UTF-8 text instead of serializing settings we do not own.
    int start = source.IndexOf("\n" + Marker, StringComparison.Ordinal);
    string manual = source;
    if (start >= 0) {
      manual = source[..(start + 1)];
      string suffix = source[(start + 1)..].ReplaceLineEndings("\n");
      var tail = codec.ParseDocument(suffix);
      if (!fields.ContainsKey("auto-generated")
          || !suffix.StartsWith($"{Marker}\n{Warning}\nauto-generated:\n", StringComparison.Ordinal)
          || tail.Count != 1 || tail["auto-generated"]?["inventory"] == null
          || suffix.LastIndexOf(Marker, StringComparison.Ordinal) != 0)
        throw new InvalidDataException("Unexpected content in generated section. Move manual fields above the marker.");
    }
    if (codec.ParseDocument(manual.TrimStart('\uFEFF')).ContainsKey("auto-generated"))
      throw new InvalidDataException("Reserved auto-generated key without the expected header.");
    return new(name, Enabled("hub"), Enabled("client"), manual);
  }

  public static async Task UpdateAsync( string path, Inventory inventory, CancellationToken cancellation ) {
    await using var lease = await SettingsFileLease.AcquireAsync(path, cancellation);
    var original = await File.ReadAllBytesAsync(path, cancellation);
    var source = Utf8.GetString(original);
    var manual = Parse(source).Manual;
    var yaml = new SerializerBuilder().WithNamingConvention(CamelCaseNamingConvention.Instance)
      .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull).Build()
      .Serialize(new Dictionary<string, object> { ["auto-generated"] = new { inventory } });
    var updated = manual + (manual.EndsWith('\n') ? "" : "\n") + $"{Marker}\n{Warning}\n" + yaml.ReplaceLineEndings("\n");
    Parse(updated);
    if (updated == source)
      return;

    var stage = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
    var backup = stage + ".previous";
    try {
      await File.WriteAllTextAsync(stage, updated, Utf8, cancellation);
      var latest = await File.ReadAllBytesAsync(path, cancellation);
      if (!original.SequenceEqual(latest))
        throw new IOException("Host settings changed during discovery. Retry after editing.");
      // A non-cooperating editor can race even the final read. Retain its bytes.
      File.Replace(stage, path, backup);
      if (!original.SequenceEqual(File.ReadAllBytes(backup)))
        throw new IOException($"Concurrent host edit preserved at {backup}. Review before continuing.");
      File.Delete(backup);
    } finally {
      File.Delete(stage);
    }
  }
}
