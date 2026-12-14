using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Weekend.PowerCode.Settings;

namespace Rally;

// Use parser positions to edit only the root inventory. Comments, nested keys,
// string literals and unknown fields must survive byte-for-byte.
internal static class InventorySection {
  private const string Key = "auto-generated";

  public static string UpdateJson( string source, Inventory inventory, string path ) {
    string payload = SettingsLoader.Serialize(new { inventory }, path).Replace("\n", "\n  ");
    int bom = source.StartsWith('\uFEFF') ? 1 : 0;
    var utf8 = Encoding.UTF8.GetBytes(source[bom..]);
    var reader = new Utf8JsonReader(utf8, new JsonReaderOptions {
      CommentHandling = JsonCommentHandling.Skip,
      AllowTrailingCommas = true
    });
    int lastValue = 0;
    int Offset( long bytes ) => bom + Encoding.UTF8.GetCharCount(utf8, 0, checked((int)bytes));
    while (reader.Read()) {
      if (reader.TokenType != JsonTokenType.PropertyName || reader.CurrentDepth != 1)
        continue;
      bool generated = reader.ValueTextEquals(Key);
      reader.Read();
      var start = reader.TokenStartIndex;
      reader.Skip();
      lastValue = Offset(reader.BytesConsumed);
      if (generated)
        return source[..Offset(start)] + payload + source[lastValue..];
    }
    // A validated host always has at least name, hub and client.
    if (lastValue == 0)
      throw new InvalidDataException("No JSON host fields found.");
    return source.Insert(lastValue, $",\n  \"{Key}\": {payload}");
  }

  public static string UpdateXml( string source, Inventory inventory, string path ) {
    var fragment = SettingsLoader.Serialize(new Dictionary<string, object> { [Key] = new { inventory } }, path);
    var payload = XElement.Parse(fragment).Element(Key)!.ToString().ReplaceLineEndings("\n  ");
    int bom = source.StartsWith('\uFEFF') ? 1 : 0;
    using var reader = XmlReader.Create(new StringReader(source[bom..]), new XmlReaderSettings {
      DtdProcessing = DtdProcessing.Prohibit
    });
    // XML line positions refer to the first name character after '<' or '</'.
    var lines = new List<int> { bom };
    for (int i = bom; i < source.Length; i++) {
      if (source[i] == '\r' && i + 1 < source.Length && source[i + 1] == '\n')
        i++;
      if (source[i] is '\n' or '\r')
        lines.Add(i + 1);
    }
    var info = (IXmlLineInfo)reader;
    int NameOffset() => lines[info.LineNumber - 1] + info.LinePosition - 1;
    int start = -1;
    while (reader.Read()) {
      if (reader.Depth == 1 && reader.Name == Key) {
        if (reader.NodeType == XmlNodeType.Element)
          start = NameOffset() - 1;
        if (reader.NodeType == XmlNodeType.EndElement && start >= 0) {
          int end = source.IndexOf('>', NameOffset()) + 1;
          return source[..start] + payload + source[end..];
        }
      }
      if (reader.Depth == 0 && reader.NodeType == XmlNodeType.EndElement) {
        int closing = NameOffset() - 2;
        string newline = source[closing - 1] == '\n' ? "" : "\n";
        return source.Insert(closing, $"{newline}  <!-- Automatically maintained by Rally. -->\n  {payload}\n");
      }
    }
    throw new InvalidDataException("Missing XML host closing tag.");
  }
}
