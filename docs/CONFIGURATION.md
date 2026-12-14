# Configuration and ownership

### File locations

Use a private operations tree separate from any source checkout. The Hub and
Client currently read the following UTF-8 files under `~/Rally/settings/`.

| File | Purpose |
| --- | --- |
| `hub.yaml` | Designated device UUID and local port |
| `hosts/rally.<hostname>.yaml` | Host permissions and inventory |
| `projects/<id>.yaml` | Devices eligible to claim one project |

The filenames above show the default. Each file can independently use
`.yaml`, `.yml`, `.json` or `.xml`. Use lowercase extensions and keep only
one file per stem. Multiple matches stop loading that document to avoid
guessing which permissions apply. A malformed document never falls back
to another format. The wire protocol remains JSON and `--yaml` selects
CLI output independently of settings.

For a new profile use `rally init --hub` or add `--format yaml`,
`--format yml`, `--format json` or `--format xml`. For an existing profile,
stop both processes, convert the contents and extension together, and
retain the same device ID. Do not run initialization again. You can drop
the generated inventory section during conversion. The Client recreates
it in the selected format on startup.

Only the settings tree needs to exist for this milestone. The files may be
replicated with Syncthing. Rally does not configure or monitor it yet. Restrict
access to trusted peers. A writer can change settings, including eligibility.

The local directory is `%LOCALAPPDATA%\Rally` on Windows and normally
`~/.local/share/Rally` on Linux. Keep this directory private and outside sync.
It holds `device.id`, the two PFX files, and the Hub's active `hub.sqlite`
including any SQLite sidecars. The PFX files contain unencrypted private keys.
Both processes trust the local account and its filesystem permissions.

Do not copy this identity to another machine. Do not delete local state to fix
a connection problem. An absent database or wrong Hub identity stops startup.
After a partial initialization, preserve all existing files for inspection.

### Example settings

These values are fictional. Initialization generates the real UUID. The port
can be changed to any free port from 1024 through 65535. The interface stays
on IPv4 loopback.

```yaml
deviceId: 08bd51b7-f302-408c-a644-e656468a478a
port: 47831
```

Weekend.PowerCode selects the lowercase, sanitized hostname in the filename. The name
inside the file is a display label. After a machine rename, move its settings
to the new host filename, keeping its local identity. Restart the Hub and
Client after editing their settings. A malformed file stops startup. Running
processes keep the settings they loaded.

```yaml
name: DEV01
hub:
  enabled: true
client:
  enabled: true
  acceptJobs: false
# Automatically maintained by Rally.
# Manual changes below this line may be replaced.
auto-generated:
  inventory:
    os: Example OS
    architecture: X64
    processor: Example Processor
    logicalProcessors: 8
    memoryMiB: 16384
```

For example, the Hub can read `hub.json` while the Client uses
`hosts/rally.dev01.xml` and a project uses `projects/orchard.yml`.

```json
{
  "deviceId": "08bd51b7-f302-408c-a644-e656468a478a",
  "port": 47831
}
```

```xml
<Settings>
  <name>DEV01</name>
  <hub><enabled>true</enabled></hub>
  <client><enabled>true</enabled><acceptJobs>false</acceptJobs></client>
</Settings>
```

Keep field names and casing as shown. XML uses a `Settings` root, child
elements for properties and `item` for each array entry. For example,
an XML project's allowlist looks like this.

```xml
<Settings>
  <eligibleDevices>
    <item>08bd51b7-f302-408c-a644-e656468a478a</item>
  </eligibleDevices>
</Settings>
```

The Client refreshes inventory at startup. Keep custom fields and comments
above the two marker lines in YAML. Rally retains those bytes, adds a missing
newline and regenerates only the marked tail. JSON and XML reserve the
top-level `auto-generated` object or element. Rally updates it in place and
preserves surrounding text, including comments and unknown keys. Do not add
manual fields inside that section. Unchanged content skips replacement.
A local lease serializes cooperating writers. Rally checks for concurrent edits
and retains a displaced edit in a sibling `.tmp.previous` file if the final
replacement races an external writer. Reconcile conflicts before retrying.
This cannot prevent edits arriving later through synchronization.

Logical processors reflect what the runtime can use. Memory is OS-reported
physical memory. GPU discovery currently queries the standard system
`nvidia-smi` location when available. Missing data means unknown.
`acceptJobs` is reserved. This version cannot execute jobs or grant tool
permissions from inventory.

### Claiming a project

**Claims persist. This version has no release, transfer or forced recovery
command.** Use a test project before relying on ownership for real work.

Choose one canonical ID per repository, including every worktree sharing
its Git metadata. Use 1–64 ASCII letters, digits, underscores or hyphens,
starting with a letter or digit. Rally lowercases IDs. Two different IDs
for the same checkout would bypass this protection.

For a fictional project, create `~/Rally/settings/projects/orchard.yaml`.
Replace the example UUID with the one shown by `rally status`.

```yaml
eligibleDevices:
  - 08bd51b7-f302-408c-a644-e656468a478a
```

With the Client connected, run `rally claim orchard`, then `rally ownership`.
The Hub reads eligibility at claim time. A missing allowlist denies the claim.
Changing the allowlist does not release an existing owner. The same owner can
repeat a claim without changing its acquisition time.

### Recovery limits

There are no automatic snapshots yet. For a manual cold backup, stop both
processes, confirm no writer is active and preserve the entire local directory
and matching settings in secure storage. Restore the matching set only to the
original device while stopped. Before resuming, reconcile any ownership changes
since that backup and check for other writers. An old database can represent
obsolete ownership. Never synchronize the active database or private keys.
Automated recovery and certificate renewal are pending.
