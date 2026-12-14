using Microsoft.Data.Sqlite;
using System.Text.Json.Nodes;
using Weekend.PowerCode.Settings;

namespace Rally;

internal sealed record Ownership( string Project, Guid DeviceId, string AcquiredUtc );

internal sealed class Ledger( string path ) {
  private SqliteConnection Open( bool create = false ) {
    var db = new SqliteConnection(new SqliteConnectionStringBuilder {
      DataSource = path,
      Mode = create ? SqliteOpenMode.ReadWriteCreate : SqliteOpenMode.ReadWrite,
      Pooling = false,
      ForeignKeys = true
    }.ToString());
    db.Open();
    return db;
  }

  public void Initialize( Guid hub ) {
    using var db = Open(true);
    using var transaction = db.BeginTransaction();
    using var command = db.CreateCommand();
    command.Transaction = transaction;
    command.CommandText = """
      CREATE TABLE hub (device TEXT PRIMARY KEY);
      INSERT INTO hub VALUES ($hub);
      CREATE TABLE devices (id TEXT PRIMARY KEY, registered TEXT NOT NULL);
      CREATE TABLE ownership (
        project TEXT PRIMARY KEY COLLATE NOCASE,
        device TEXT NOT NULL REFERENCES devices(id),
        acquired TEXT NOT NULL
      );
      CREATE TABLE events (id INTEGER PRIMARY KEY, utc TEXT NOT NULL, kind TEXT NOT NULL,
        project TEXT, device TEXT NOT NULL REFERENCES devices(id));
      """;
    command.Parameters.AddWithValue("$hub", hub.ToString("D"));
    command.ExecuteNonQuery();
    transaction.Commit();
  }

  public void VerifyHub( Guid hub ) {
    using var db = Open();
    using var command = db.CreateCommand();
    command.CommandText = "SELECT device FROM hub";
    if ((string?)command.ExecuteScalar() != hub.ToString("D"))
      throw new InvalidDataException("Database belongs to another Hub.");
  }

  public void Register( Guid device ) {
    using var db = Open();
    using var transaction = db.BeginTransaction();
    using var command = db.CreateCommand();
    command.Transaction = transaction;
    command.CommandText = "INSERT INTO devices VALUES ($device, $now) ON CONFLICT(id) DO NOTHING";
    command.Parameters.AddWithValue("$device", device.ToString("D"));
    command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
    if (command.ExecuteNonQuery() == 1) {
      command.CommandText = "INSERT INTO events (utc,kind,device) VALUES ($now,'registered',$device)";
      command.ExecuteNonQuery();
    }
    transaction.Commit();
  }

  public static string Normalize( string? project ) {
    if (string.IsNullOrEmpty(project) || project.Length > 64 || !char.IsAsciiLetterOrDigit(project[0])
        || !project.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'))
      throw new InvalidDataException("Use a project ID of 1–64 ASCII letters, digits, underscores or hyphens starting with a letter or digit.");
    return project.ToLowerInvariant();
  }

  public static bool Eligible( Layout paths, string project, Guid device ) {
    var file = SettingsLoader.Resolve(Path.Combine(paths.Projects, Normalize(project) + ".yaml"));
    if (!File.Exists(file))
      return false;
    var fields = SettingsLoader.Load(file);
    return fields["eligibleDevices"] is JsonArray devices &&
      devices.Any(value => Guid.TryParseExact(value?.ToString(), "D", out var id) && id == device);
  }

  public bool Claim( string project, Guid device ) {
    project = Normalize(project);
    using var db = Open();
    using var transaction = db.BeginTransaction();
    using var command = db.CreateCommand();
    command.Transaction = transaction;
    command.Parameters.AddWithValue("$project", project);
    command.Parameters.AddWithValue("$device", device.ToString("D"));
    command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
    // Never upsert the owner. A retry succeeds only for the original device.
    command.CommandText = "INSERT INTO ownership VALUES ($project,$device,$now) ON CONFLICT(project) DO NOTHING";
    var inserted = command.ExecuteNonQuery() == 1;
    if (inserted) {
      command.CommandText = "INSERT INTO events (utc,kind,project,device) VALUES ($now,'claimed',$project,$device)";
      command.ExecuteNonQuery();
    }
    command.CommandText = "SELECT device FROM ownership WHERE project=$project";
    bool owned = (string?)command.ExecuteScalar() == device.ToString("D");
    transaction.Commit();
    return owned;
  }

  public Ownership[] List() {
    using var db = Open();
    using var command = db.CreateCommand();
    command.CommandText = "SELECT project, device, acquired FROM ownership ORDER BY project";
    using var reader = command.ExecuteReader();
    var entries = new List<Ownership>();
    while (reader.Read())
      entries.Add(new(reader.GetString(0), reader.GetGuid(1), reader.GetString(2)));
    return entries.ToArray();
  }
}
