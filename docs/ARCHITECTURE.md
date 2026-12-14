# Rally architecture

### Implemented foundation

A single .NET 10 executable runs as a foreground Hub, Client or inspection
command. Only the Hub opens the live SQLite ledger after provisioning. A
Client discovers its own inventory, updates host settings and maintains one
connection. Status and ownership commands use separate short connections.
Closing them leaves the Client session alone.

| Information | Authority |
| --- | --- |
| Host and project policy | Private YAML, JSON or XML |
| Discovered hardware | Generated section in the host file |
| Device identity and TLS keys | Machine-local files |
| Registrations, claims, events | Hub SQLite transactions |
| Connection and heartbeat | Hub memory |
| Permanent reports (planned) | Markdown |

Weekend.PowerCode.Settings supplies hostname selection, file discovery,
codecs and local file leases. Rally owns the schema and preserves source text
outside the generated section. CLI YAML views use YamlDotNet independently
of the settings format. Microsoft.Data.Sqlite stores the ledger. Kestrel,
WebSockets, cryptography and JSON come from the .NET shared frameworks.

### Local protocol v1

The Hub listens only on `wss://127.0.0.1:<port>/v1`. Local provisioning creates
two self-signed certificates valid for two years. Each peer checks the exact
expected certificate and validity dates. The Hub requires a client certificate
and compares the message device ID with the provisioned UUID. The CLI uses
the Client credential. Both private keys are accessible to the same user.
This is a single-account development boundary. Remote enrollment, distinct
operator credentials and key rotation require further design.

One UTF-8 JSON object per WebSocket text message, up to 256 KiB. Fragmentation
is allowed. Send one request at a time. Use camel-case fields, dashed UUIDs and
ISO 8601 UTC timestamps. The path selects the version. No runtime-specific
type names, absolute checkout paths or platform-specific handles are required.

```json
{"type":"register","deviceId":"08bd51b7-f302-408c-a644-e656468a478a","name":"DEV01"}
```

| Request type | Success type |
| --- | --- |
| `register` with matching name | `registered` with deviceId |
| `heartbeat` on registered socket | `ack` |
| `status` or `ownership` | Same type with snapshot |
| `claim` with project ID in `project` | `claimed` with deviceId |

All requests carry `deviceId`. A snapshot includes the Hub device ID,
`ownership` entries with project, deviceId and acquiredUtc, plus client and
lastHeartbeatUtc when connected. Rejections carry type `error` and an
`error` message. Malformed or timed-out frames can close the socket.
An admitted Client sends a heartbeat every three seconds. The Hub expires
a read after 15 seconds. The Client retries transport failures after three
seconds. A second registration is refused while the first remains active.

### Ownership boundary

A unique project ID and a transaction protect each claim. Registration and
claim events are recorded with their respective mutations. Neither a timeout
nor a process restart releases an owner. No automatic reassignment exists.
See [claim rules](CONFIGURATION.md) before using this command.

This guarantee currently covers the ledger only. Rally does not intercept
shells, Git, editors or independently launched agents. Before executing
assignments, enforce ownership at every write and Git entry point, including
operations on shared metadata across worktrees. An isolated test snapshot
must never grant write access to the synchronized checkout.

### Design for the next stages

A coordinator submits explicit assignments over MCP. Deterministic Hub policy
selects admitted workers from permissions, capabilities, available resources,
dependencies and ownership. Clients communicate through the Hub. Inference
providers propose tool calls. The Client validates each call against the
project and assignment, executes only permitted operations, verifies the
result and returns evidence. No model is needed to schedule ordinary work.

An independent terminal Dashboard will read the same operational views.
Long-running services must survive UI exits. Interactive testing belongs in
a separately authorized user session. See the [roadmap](ROADMAP.md) for
acceptance criteria and unresolved decisions.
