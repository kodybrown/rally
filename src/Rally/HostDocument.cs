using System.Text;
using System.Text.Json.Nodes;
using Weekend.PowerCode.Settings;

namespace Rally;

internal sealed record HostDocument( string Name, bool HubEnabled, bool ClientEnabled ) {
  private const string Marker = "# Automatically maintained by Rally.";
  private const string Warning = "# Manual changes below this line may be replaced.";
  private static readonly UTF8Encoding Utf8 = new(false, true);

  public static HostDocument Parse( string source, string path ) => Parse(source, path, out _);

  private static HostDocument Parse( string source, string path, out string manual ) {
    var fields = SettingsLoader.Parse(source, path);
    var name = fields["name"] is JsonValue value && value.TryGetValue<string>(out var label) ? label : null;
    if (string.IsNullOrWhiteSpace(name) || name.Length > 80 || name.Any(char.IsControl))
      throw new InvalidDataException("Host name is required (1–80 printable characters).");
    bool Enabled( string section ) =>
      fields[section] is JsonObject group && bool.TryParse(group["enabled"]?.ToString(), out var enabled)
        ? enabled : throw new InvalidDataException($"Expected {section}.enabled to be true or false.");
    if (fields.TryGetPropertyValue("auto-generated", out var generated) &&
        (generated is not JsonObject { Count: 1 } block || block["inventory"] is not JsonObject))
      throw new InvalidDataException("The reserved auto-generated object may contain only inventory.");
    manual = SettingsLoader.FormatFor(path) == SettingsFormat.Yaml ? ManualYaml(source, path) : source;
    return new(name, Enabled("hub"), Enabled("client"));
  }

  private static string ManualYaml( string source, string path ) {
    int start = source.IndexOf("\n" + Marker, StringComparison.Ordinal);
    string manual = source;
    if (start >= 0) {
      manual = source[..(start + 1)];
      string suffix = source[(start + 1)..].ReplaceLineEndings("\n");
      var tail = SettingsLoader.Parse(suffix, path);
      if (!suffix.StartsWith($"{Marker}\n{Warning}\nauto-generated:\n", StringComparison.Ordinal)
          || tail.Count != 1 || tail["auto-generated"]?["inventory"] == null
          || suffix.LastIndexOf(Marker, StringComparison.Ordinal) != 0)
        throw new InvalidDataException("Unexpected content in generated section. Move manual fields above the marker.");
    }
    if (SettingsLoader.Parse(manual, path).ContainsKey("auto-generated"))
      throw new InvalidDataException("Reserved auto-generated key without the expected header.");
    return manual;
  }

  public static async Task UpdateAsync( string path, Inventory inventory, CancellationToken cancellation ) {
    await using var lease = await SettingsFileLease.AcquireAsync(path, cancellation);
    var original = await File.ReadAllBytesAsync(path, cancellation);
    var source = Utf8.GetString(original);
    Parse(source, path, out var manual);
    var updated = SettingsLoader.FormatFor(path) switch {
      SettingsFormat.Yaml => AppendYaml(manual, inventory, path),
      SettingsFormat.Json => InventorySection.UpdateJson(source, inventory, path),
      SettingsFormat.Xml => InventorySection.UpdateXml(source, inventory, path),
      _ => throw new NotSupportedException()
    };
    Parse(updated, path);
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

  private static string AppendYaml( string manual, Inventory inventory, string path ) {
    var yaml = SettingsLoader.Serialize(new Dictionary<string, object> { ["auto-generated"] = new { inventory } }, path);
    return manual + (manual.EndsWith('\n') ? "" : "\n") + $"{Marker}\n{Warning}\n" + yaml;
  }
}
