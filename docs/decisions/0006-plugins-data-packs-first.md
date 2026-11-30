# 0006: Plugins: data packs first, out-of-process plugins later, no in-process plugins

- **Status:** Proposed (research outcome; nothing is built by this record)
- **Date:** 2026-12-01
- **Related:** #160, #155 (versioned screen rule packs), #156 / PR #162 (agent reporting, `kovan` CLI, `/report`),
  #157 (mesh node tools), #106 (first release)

## Context

The question is whether Kovan should load plugins (new node types, panels, commands) and, if so, how to keep them
from hurting the two things Kovan exists for: low memory use and a smooth canvas (decision record 0001). Three things
make this a research question rather than a feature:

- **No stable internal API.** Node types, panels, the mesh and the status reducer still change between releases.
- **Third-party code is a risk to the user, not only to the app.** Kovan holds things worth stealing: API keys in
  Windows Credential Manager (`secret:<key>` in profiles), the per-run hook token, every terminal's screen text, and
  the ability to type into terminals where agents run with the user's permissions.
- **Unknown demand.** Nobody has asked for a specific plugin yet. Kovan has no public release (#106), so there are no
  users to ask. Every guess about what plugins would do is ours, and this record says so where it matters.

What already exists and shapes the options:

- **Data that users already edit:** `profiles.json` (commands, arguments, environment variables, `secret:` keys),
  `screen-rules.json` (status from screen text, overriding the built-in rules by id). Color schemes are compiled into
  `Views/TerminalThemes.cs`; there is no loader for them yet. There are no snippets in Kovan today.
- **Out-of-process channels:** the hook listener on `127.0.0.1` with a per-run token (0003); the mesh MCP server on
  the same listener; PR #162 adds `KOVAN_ENDPOINT`, an endpoint file and a `kovan` CLI (`KovanLaunch`) that any
  program can call; #157 adds node tools (`node_spawn`, `node_read`, `node_wait_output`, …) to the mesh and the CLI.
- **Web content on the canvas:** web preview nodes are WebView2 HWNDs, snapshotted and put to sleep like terminals;
  all previews share one WebView2 environment, about 25 MB per extra page.

## Options

### A. Data-only packs

Shareable files that hold only data Kovan already knows how to interpret. No code runs, so nothing new can crash or
block the UI thread, and there is no API to freeze, only file formats, which Kovan already versions.

"Data only" isn't the same as "harmless": some of this data is executable in effect.

| Content | What it can do | Risk | Limits needed |
|---|---|---|---|
| **Color schemes** | Change terminal colors | None beyond unreadable colors | Validate 16 palette entries + background, foreground, selection |
| **Screen rules** (#155) | Set a node's status from screen text; `kind: permission` makes Allow/Deny offer to type into the terminal | A wrong rule shows a wrong status or a misleading `detail`; a slow regex runs on every screen read | Regex match timeout and length limits; a pack rule can't override a built-in id unless it's from the reviewed list; status only, never keys of its own |
| **Profiles** | Start any program with any arguments and environment | A pack is a command line. `ANTHROPIC_BASE_URL` pointed at someone else's server plus `secret:anthropic` sends the user's key there | Show the full command line and environment before install; pack profiles may only use secrets in the pack's own namespace (`secret:<pack>/<key>`), so a pack can't borrow a key another profile stored |
| **Snippets** (new) | Text pasted into a terminal on demand | A snippet is a command the user runs | Always pasted as a bracketed paste with no Enter, like Send to agents; shown in full before install |

Pros: safe enough to offer from day one, cheap, testable with the fixture tests we already have, and the work for
#155 (versioned packs, `min_engine_version`, fetching from the repo) builds most of the machinery.
Cons: can't add behavior: no new node types, panels or commands.

### B. Out-of-process plugins over the CLI / local endpoint, with optional web nodes

A plugin is a separate program (any language) that Kovan starts on demand and that talks to Kovan through the same
channel agents use after #156 and #157: the `kovan` CLI, or HTTP on the local listener with its own token. A plugin
that needs UI gets a **web node**: a WebView2 node showing the plugin's local HTML, with a narrow message bridge to
the same API.

Pros: a crash, hang or memory leak stays in the plugin's process; the canvas only sees slow answers, which the API
already has to handle (timeouts, bounded queues). Any language. The API is the protocol agents use anyway, so it gets
exercised without plugins.
Cons: more moving parts (process lifecycle, versioning the protocol, install and update). UI is web content in a
node, not native WPF panels or menus. And **process isolation protects the canvas, not the user's files**: the plugin
runs as the user and can read anything the user can (see the permissions model below).

### C. In-process .NET plugins (`AssemblyLoadContext`)

Assemblies loaded into Kovan's process with access to its types and WPF.

Pros: native UI anywhere (panels, node templates, menus), no protocol, fastest calls.
Cons:

- **Crashes and hangs are Kovan's.** An unhandled exception on the UI thread or a blocking call takes the canvas
  down; `crash.log` would fill with other people's bugs.
- **Frame time can't be bounded.** Plugin code shares the UI thread, the dispatcher and the GC. A plugin allocating
  in a render callback causes GC pauses that look like Kovan stutter, and `KOVAN_PERF_SELFTEST` can't tell whose they
  are.
- **Unloading is unreliable.** A collectible `AssemblyLoadContext` only unloads when nothing references its types;
  WPF keeps references in resource dictionaries, data templates, routed event handlers, bindings and type caches, so
  in practice a plugin stays loaded until restart.
- **No permission boundary.** In-process code can read the hook token, call Credential Manager, type into any
  terminal. A permissions model can't be enforced inside the same process.
- **The whole internal API freezes**: every public type and view model a plugin touches. That's the opposite of where
  Kovan is (#160: no stable internal API).
- Plugins compiled against one .NET / WPF-UI / Nodify version break on upgrades; trimmed or single-file builds
  (the small package from #153) make loading external assemblies harder still.

## Comparison

| | A. Data packs | B. Out-of-process (+ web nodes) | C. In-process |
|---|---|---|---|
| **Crash isolation** | Nothing runs; bad files are rejected at load | Plugin process dies alone; Kovan restarts it or marks it failed | None |
| **User's files and keys** | Safe if the profile and secret rules above hold | Not protected by Kovan: same user account. Only Kovan's own API is gated. OS-level sandboxing (AppContainer) is possible but untested | Not protected |
| **Permissions model** | Install-time review of what the pack contains | Enforceable per call on Kovan's API (below) | Not enforceable |
| **Distribution** | Reviewed list in the repo (auto-update allowed) + a local file the user picks | Local install of a folder the user picks; a reviewed list later | Same as B, with more at stake |
| **Startup cost** | Parsing a few JSON files: expected well under 10 ms, to be measured | None if plugins start on first use; a process start (tens to hundreds of ms) off the UI thread otherwise | Assembly load + JIT per plugin on startup, on the UI thread for anything with UI |
| **Frame-time cost** | The screen is read off the UI thread; matching runs on it, measured at about 26 µs per read (PR #165), and regex timeouts (20 ms) cap the worst case. Expect none | None on the UI thread for headless plugins. A web node costs like a preview node (~25 MB per page, snapshots in snapshot mode) | Unbounded |
| **Memory** | Negligible | A process per running plugin (a small .NET or Node process is tens of MB); web nodes as above | Shared, unbounded |
| **API stability** | File formats with `version` / `min_engine_version`; adding fields is cheap | One versioned protocol, the same agents use; additive changes | Every internal type a plugin touches |
| **What it can add** | Profiles, status rules, colors, snippets | Commands, background automation, node and mesh actions, web UI in a node | Anything |

The startup and memory numbers for A and B are estimates from what the code does today, not measurements. They
have to be measured with `KOVAN_PERF_SELFTEST` (and RAM before and after) when each stage is built.

## Data pack format (stage 1)

One JSON file per pack, comments and trailing commas allowed like `profiles.json`:

```jsonc
{
  "pack": "example-agents",            // id: lowercase, letters, digits, '-'; unique
  "name": "Example agents",
  "version": 12,                       // grows with every change; a higher version replaces the installed one
  "min_engine_version": 2,             // packs this Kovan can't understand are skipped with a message, not half-loaded
  "author": "…",
  "homepage": "https://…",
  "profiles":     [ { "id": "my-agent", "name": "My Agent", "executable": "my-agent", "color": "#3B78FF" } ],
  "rules":        [ { "id": "my-agent-permission", "agent": "my-agent", "state": "blocked", "kind": "permission",
                      "priority": 80, "all": ["allow this action", "esc to cancel"] } ],
  "colorSchemes": [ { "name": "My Scheme", "dark": true, "background": "#1E1E2E", "foreground": "#CDD6F4",
                      "selection": "#585B70", "palette": ["#45475A", "…16 entries…"] } ],
  "snippets":     [ { "id": "run-tests", "name": "Run the tests", "text": "dotnet test", "agents": ["shell"] } ]
}
```

- **Where:** installed packs live in `<data dir>\packs\<pack>.json`. Built-in rules and profiles stay embedded.
- **Order:** built-in < packs < the user's own `profiles.json` / `screen-rules.json`. The user's files always win,
  as #155 already requires for screen rules.
- **Ids:** pack content gets the pack id as a prefix (`example-agents/my-agent`), since profile ids are stored with
  nodes in `workspace.json` and two packs must not fight over one id. Uninstalling a pack leaves nodes that used its
  profiles with their saved command, like a removed `profiles.json` entry does today.
- **Install:** from a file the user picks, or from the reviewed list. The install dialog shows everything that can
  run: each profile's full command line and environment variables, each snippet's text, and which screen rules
  override built-in ones. An update that changes any of those shows the difference and asks again.
- **Reviewed list:** a folder in this repo, one pack per file, each with screen fixtures for its rules (like
  `tests/KovanTerm.Tests/ScreenFixtures`) and CI that loads it. Kovan can fetch updates from it (opt-in; pinned to
  the repo over HTTPS, and signed if #106 brings a signing key). The #155 rule packs are the first entries.
- **Any URL:** not as an update source. "Install from URL" would just download the file and go through the same
  review dialog as a local file; whether that's worth having is unknown until someone asks.
- **Load failures** never stop startup: a pack that doesn't parse or needs a newer Kovan is skipped and listed in
  Settings with the reason.

Snippets are listed because the issue names them, but Kovan has no snippet feature yet. Whether it should get one is
a separate question; the format reserves the key and nothing more.

## Permissions model for out-of-process plugins (stage 2)

The boundary that can be enforced is Kovan's own API. Every call carries the plugin's token, and the server checks
the call against what the user granted. A manifest (`kovan-plugin.json`) declares what the plugin wants:

```jsonc
{
  "plugin": "build-watcher",
  "version": "0.1.0",
  "api": 1,                                   // protocol version; Kovan refuses a newer major
  "run": ["node", "main.js"],                 // started by Kovan, in the plugin's folder
  "start": "on-demand",                       // or "with-kovan"; never the default
  "permissions": [
    "status:read",                            // agent status events
    "nodes:read:project",                     // node_read on nodes in the same project / group
    "nodes:spawn",                            // node_spawn, counted against a per-plugin limit
    "nodes:write:own",                        // node_run only on nodes this plugin opened
    "commands",                               // add entries to the command palette / canvas menu
    "webnode"                                 // may show a web node
  ],
  "declares": { "network": ["api.github.com"], "files": ["<workspace folders>"] }
}
```

| Permission | Grants | Default scope |
|---|---|---|
| `status:read` | Status events of agents (working, waiting, done) | Same workspace |
| `nodes:read:<scope>` | Screen and scrollback text of nodes (`node_read`, `node_wait_output`) | `own` < `project` < `all`; `all` is asked for separately because terminals show secrets |
| `nodes:write:<scope>` | Typing into nodes (`node_run`) | `own` only, as #157 sets for agents; anything wider asks per node |
| `nodes:spawn` | Opening terminal nodes, without focus (#157) | Per-plugin limit on open nodes |
| `mesh:board`, `mesh:messages` | Board tasks and messages | Read-only unless `:write` is added |
| `commands` | Palette and menu entries that call the plugin | The plugin's name is shown on each entry |
| `webnode` | Showing a web node | One WebView2 environment per plugin (see below) |

- **Grants:** asked once at install, in plain words; an update asking for more asks again; each can be revoked in
  Settings without uninstalling.
- **Tokens:** one per plugin per run, passed only to that process; the hook token and the mesh tokens are never
  given to plugins. A call without a grant gets a 403 and a line in the log.
- **Bounded:** every call has a size limit and a rate limit; events to a plugin go through a bounded queue that drops
  the oldest when the plugin is slow, so a stuck plugin can't build up memory in Kovan.
- **Lifecycle:** plugins run in a Windows job object, so they end with Kovan and a memory cap can be set. Below-normal
  priority. A plugin that crashes three times is disabled until the user turns it back on.
- **Web nodes:** the plugin's files are served through a virtual host mapping (no `file://`), with a message bridge
  that forwards to the same token-checked API and nothing else (no host objects). Each plugin gets its own WebView2
  user data folder, so it can't read the cookies or storage of web preview nodes. That costs a separate browser
  process group per plugin with a web node; how much has to be measured.
- **What it doesn't cover:** `declares` (network, files) is shown to the user but **not enforced**: the plugin runs
  as the user and can read `%APPDATA%`, the user's repos and anything else, and use the network. Enforcing it means
  running plugins in an AppContainer / less-privileged AppContainer, which also blocks things plugins legitimately
  need (the user's repos, `gh`, `git`). Whether that is workable is unknown and needs a spike before plugins from
  anyone but the user themselves are installed. Until then the install dialog says plainly that a plugin can do
  anything a program you run can do.

Distribution for plugins: at first only a folder the user picks ("Load plugin from folder"), which is what someone
writing their own would use. A reviewed list in the repo only once there are plugins to review and a review process
that can actually read their code. No arbitrary URLs and no auto-update for code.

## Decision

1. **Data-only packs first**, starting from the versioned screen rule packs of #155 and extending the same envelope
   to profiles and color schemes. Snippets only if there is a separate decision to have snippets.
2. **Out-of-process plugins after #156 and #157 have shipped and settled**, built on the same CLI / local endpoint
   protocol agents use, with the permissions model above. Headless first; web nodes after.
3. **No in-process plugins.** Reconsider only if a concrete, repeatedly requested plugin needs native UI that a web
   node can't give, and only after the internal API has been stable for several releases.

## Staged plan

| Stage | What | Depends on | Done when |
|---|---|---|---|
| 0 | Versioned screen rule packs: `version`, `min_engine_version`, opt-in fetch from the repo | #155 (PR #165) | As in #155. PR #165's rule files already use `pack`, `version` and `min_engine_version`; the envelope above adds content keys next to `rules`, so later content types don't need a new format |
| 1 | Packs for color schemes and profiles: loader, `<data dir>\packs`, install/review dialog, Settings list, reviewed folder in the repo with CI | Stage 0 | Packs load without measurable startup or frame-time change (`KOVAN_PERF_SELFTEST`, startup time before and after); profile and secret rules covered by unit tests |
| 1b | Ask users what they'd build | #106 (first release) | A short question in the release notes / discussions; answers recorded here as an addendum |
| 2 | Headless out-of-process plugins: manifest, grants, per-plugin tokens, job object, local folder install | #156, #157 merged; stage 1b says someone wants this | A sample plugin in the repo; perf self-test unchanged with it running; a plugin killed mid-call leaves Kovan responsive |
| 3 | Web nodes for plugins | Stage 2 | RAM per plugin web node measured and documented; snapshot mode unchanged |
| 4 | AppContainer spike | Stage 2 | Either enforced `declares`, or a documented reason why not; needed before a reviewed plugin list |
| — | In-process plugins | Not planned | See decision 3 |

## Unknowns

- **Demand.** We don't know what users would build or whether they want plugins at all. Stages 2 and later wait for
  answers after the first release; if nobody asks, stage 1 may be the end of it.
- **Real costs.** Startup and frame-time numbers above are estimates. Each stage measures before and after.
- **Sandboxing.** Whether AppContainer is practical for plugins that need the user's repos and tools.
- **WebView2 per plugin.** Memory of a separate environment per plugin versus sharing one with weaker isolation.
- **Signing.** Whether #106 gives us a key to sign reviewed packs, or pinning to the repo over HTTPS is all we have.

## Consequences

- Kovan doesn't freeze any internal API now. The only contracts are file formats (already versioned) and the
  agent protocol that #156 / #157 define anyway.
- Users who want new behavior today still have two routes that need no plugin system: their own profiles and
  screen rules, and scripts that call the `kovan` CLI once #156 lands.
- Profiles in packs become a review point: a pack is a command line and an environment, and the install dialog and
  the secret namespace rule exist to make that visible.
- Native panels, node templates and menus from third parties won't exist. That is a deliberate cost of keeping the
  canvas smooth.
