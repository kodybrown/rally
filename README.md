# Rally

Rally coordinates development and testing across computers. Its first working
step runs a Hub and one Client under the same user on one computer. The Client
reports its presence and records local hardware. The Hub keeps project ownership
across disconnects and restarts. No AI provider or GPU is required.

### Build

Use a stable .NET 10 SDK (10.0.300 or later in the 10.0 family) with the
ASP.NET Core runtime, Git and DoTask. Run the commands from the checkout root
so [global.json](global.json) selects a compatible SDK even when .NET 11 is
installed.

Rally pins `Weekend.PowerCode` under `external/Weekend.PowerCode`. The relative
submodule URL assumes a sibling repository. The shared .NET development environment
keeps intermediate and publish output outside the checkout under `/tmp/_code`.
Configure that user-level MSBuild policy before building in a synchronized tree.

```sh
git submodule update --init
dotask build
dotask check-format
dotask test --filter 'Tier!=Integration' --timeout-seconds 90
dotask test --filter 'Tier=Integration' --timeout-seconds 90
git diff --check
```

The first filter selects fast tests. The second starts a temporary loopback
Hub with disposable keys and a database. Use `dotask test` for the whole suite
and `dotask format` to format Rally code. The formatter excludes dependencies.

Build delivers a framework-dependent app to `artifacts/releases/<os>-<arch>/`.
It replaces files from the current publish inventory, preserves unrelated files
and leaves stale files in place. Stop running copies before rebuilding.
Use `dotask publish --OS linux --architecture x64` to cross-publish Linux x64.
Cross-publishing does not test the target runtime.

### First connection

Run the delivered executable from its directory. On Windows use `.\rally.exe`
in place of `./rally`. Run initialization **once**, only on the designated Hub.
It creates private credentials, a database and shared settings. It refuses to
replace existing state.

New profiles use YAML by default. Use `./rally init --hub --format json` or
`./rally init --hub --format xml` to select another initial format. Existing
files are discovered independently by extension. See the
[settings examples](docs/CONFIGURATION.md) before editing them.

```sh
./rally init --hub
./rally hub
```

Keep that terminal open. In a second terminal run `./rally client`. In a third,
inspect the connection and ownership records.

```sh
./rally status
./rally status --yaml
./rally ownership --yaml
```

From the checkout, `dotask run --mode status` uses the delivered Windows x64
build. For another platform pass its directory, for example
`--directory artifacts/releases/linux-x64`. Use `--mode hub` or `--mode client`
to launch those processes. Ctrl+C stops a foreground process.

### Read next

1. [Configuration and ownership](docs/CONFIGURATION.md) explains private
   files, inventory and the lasting effect of claiming a project.
2. [Architecture and protocol](docs/ARCHITECTURE.md) covers trust, messages
   and the limits of local coordination.
3. [Roadmap](docs/ROADMAP.md) separates future work from experiments.

Keep operational files, hardware details, credentials, prompts, screenshots,
reports and logs out of this public repository. Review staged changes before
committing. Use fictional examples in issues and documentation.
