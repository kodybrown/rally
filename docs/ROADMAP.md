# Rally roadmap

### Working today

One local Hub and Client, authenticated WebSockets, host inventory, CLI
inspection and durable project claims. See the [quick start](../README.md).
The milestones below are planned. No job execution, service installation,
dashboard, MCP server or benchmark runner ships in this foundation.

### 2. Bounded local assignment

1. Check available libraries for direct LM Studio discovery and tool
   calling before writing an adapter. Verify the available model and its
   advertised capabilities on the target machine.
2. Expose submission, progress, cancellation and results through the official
   C# MCP SDK. Admit a project-scoped subset of tools from configured MCP
   servers including Weekend MCP Server. Keep secrets local.
3. Prove the complete path from coordinator to Hub to Client to model, then
   through a constrained tool and an independent check back to the coordinator.
   Use disposable source, bounded retries and explicit time and token budgets.
   Return changed files, diff, commands, exit codes, timing and blockers.
   A model's success statement never substitutes for verification.

### 3. Operations and visibility

- Add job dependencies, attempts, audit queries, cancellation, resource
  reservations and deterministic scheduling. Keep incoming work, locally
  initiated work, inference, assistance and testing permissions independent.
  Draining should finish current work and decline new assignments.
- Add validated live reload with last-known-good settings. Extend settings to
  global, provider, model, dashboard and scheduling policy. Add CLI exports.
- Monitor Syncthing per folder. Publish completed, consistent SQLite backups
  atomically under `~/Rally/hub/` from the designated Hub only. Keep multiple
  generations and test restoration against stale ownership before enabling it.
- Build a configurable Spectre.Console Dashboard with terminal-aware local
  and fleet views. Include elapsed time, queue, resources, verification,
  synchronization and interventions. Closing a view must leave jobs alone.
- Add Windows Service and systemd operation with explicit profile ownership.
  Use DoInstall through a future `dotask create-installer` for installation
  and updates. Keep operational distribution under `~/Rally/bin/<os>-<arch>/`
  separate from source delivery and active installations.

### 4. Rally Bench

Freeze each version's prompt bytes, starting snapshot, dependencies, tests,
verification, scoring weights and tool definitions. Keep reference solutions
hidden and run candidates in isolated workspaces. Compare original toolchains
and current environments separately. Start with one precisely specified
function before expanding to debugging, refactoring and multi-file work.

Write standalone Markdown with narrow tables for correctness, review,
elapsed time, hardware, model, quantization, context, tokens, utilization,
tool failures, retries, interventions, diff and verification. Label
measurements, estimates and unavailable fields. Keep general runs under
`~/Rally/benchmarks/` and project results in private project artifacts.
An optional index should always be rebuildable from the reports.

### 5. Multiple computers and interactive testing

- Design enrollment, revocation, certificate renewal and recovery before
  opening a network listener. Verify Windows and Linux natively. Route
  secondary assignments and remote inference through the Hub.
- Require safe suspension or completion, explicit outgoing release, Git
  consistency, healthy synchronization, expected destination state and no
  competing writer before transfer. Design an audited unavailable-owner
  procedure. Integrate checks with external development sessions.
- Reserve an unlocked, permitted desktop through a user-session companion.
  Account for remote activity without recording input contents. Suspend or
  cancel on human activity. Run disruptive tests against isolated snapshots
  with no access to the owner's synchronized checkout.

### Open decisions and experiments

Evaluate a public dependency distribution path, additional inference
providers, CPU-only inference and benchmark-assisted worker recommendations.
Verify runtime availability separately on other operating systems. Exercise
the language-independent protocol with a small C client before expanding
the wire contract.
