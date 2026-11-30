# Add Kovan support to your agent

If you build a coding agent (or a wrapper script around one), it can report to Kovan from your own code. You don't
need a change in Kovan or a Kovan release.

Once your agent reports, users get:

- its state on the node and in the Agents panel: **working**, **needs you** (blocked) or **done** when a turn ends
- notifications and the taskbar badge when it needs a decision
- the same conversation back in the same node after Kovan restarts

## How it works

Every process in a Kovan terminal inherits these environment variables:

| Variable | Meaning |
| --- | --- |
| `KOVAN_ENV` | `1` inside Kovan |
| `KOVAN_BIN_PATH` | The program that sends reports (`KovanLaunch.exe`, next to Kovan) |
| `KOVAN_ENDPOINT` | A file with the address of the running Kovan; the program reads it, you don't need to |
| `KOVAN_NODE_ID` | The node, where Kovan can set it (WSL terminals, profiles with environment variables). Elsewhere Kovan finds the node from the reporting process's parents, so you don't need it |

Inside WSL the variables are forwarded too (`WSLENV`), with `KOVAN_BIN_PATH` as a `/mnt/c/…` path you can run.

Only report when `KOVAN_ENV=1`. Outside Kovan your integration should do nothing.

Your agent makes three kinds of reports through `"$KOVAN_BIN_PATH"`:

1. **State.** `idle`, `working` or `blocked`, whenever it changes.
2. **Resume command.** The command that reopens the current conversation.
3. **Release.** When your agent quits.

## Report state

```sh
"$KOVAN_BIN_PATH" node report-agent --source my-agent --agent "My Agent" --state working --seq 1712345678901
```

- Report `working` when a turn starts, `idle` when your agent waits for input, and `blocked` when it needs the user to
  decide something. Add `--message "<text>"` (up to 200 characters) to say what it's doing or asking; the node shows it
  ("Working · Running tests", "Needs you · Delete 3 files?").
- Going from `working` to `idle` shows the node as **done** until the next turn.
- `--agent` is the name users see. `--source` identifies your integration: keep it stable and unique, letters, digits
  and `. _ : -`. Sources starting with `kovan:` are Kovan's own.
- `--seq` is optional but recommended. It must grow with every report from your source, also across runs of your
  agent (Kovan remembers the last one per node until it restarts), so use a timestamp in milliseconds, not a counter
  that starts again at 1. Kovan ignores a report whose number isn't higher than the last one it accepted from your source, so a
  late or reordered report can't overwrite a newer state.
- The node id can be given as the first argument (`node report-agent <id> …`); by default it's `KOVAN_NODE_ID`, and
  without it Kovan finds the node from the reporting process.

## Report the resume command

Put the command after `--`, with the options the conversation needs (model, permission mode) so it comes back the
same:

```sh
"$KOVAN_BIN_PATH" node report-agent --source my-agent --agent "My Agent" --state idle --seq 1712345679000 \
  --session-id "$SESSION_ID" -- my-agent --resume "$SESSION_ID" --model my-model
```

Attach it to any state report, or send it alone with `node report-agent-session` when only the conversation changes
(after a `/clear`, say). Your source must hold the node first: send a state report before or with it.

When Kovan restarts, the node opens in the same folder and runs the command **once**:

- In PowerShell and cmd terminals it runs inside the shell, which stays open when your agent quits.
- Any other terminal program is replaced by your agent.
- Your agent reports the command again while it runs, so the next restart has it too. A command that isn't reported
  again isn't run again.

Kovan types the command into a shell, so it must follow these rules, or the report is refused with
`invalid_resume_argv` and not applied:

- The first word is a plain command name on the user's `PATH` (`my-agent`, `my-agent.cmd`), not a path.
- No argument contains `'`, `"`, `` ` ``, `%`, a typographic quote (`‘ ’ ‚ ‛ “ ” „ ‟`) or a control character.
- At most 64 arguments and 8 KiB in total.

A command that can't be found any more is skipped; the node opens as before.

## Release on exit

```sh
"$KOVAN_BIN_PATH" node release-agent --source my-agent --seq 1712345680000
```

Releasing clears your agent's name, state and resume command from the node. Only release when the user actually quits;
if your agent switches conversations in the same process, report the new one instead.

If your agent was started from a shell (PowerShell, cmd, bash…) and exits without releasing, Kovan notices when its
process ends and releases the node itself. This is a safety net, not a replacement for releasing.

## Keep it out of the way

- Don't let Kovan slow your agent down. Send reports in the background or with a short timeout, and ignore failures.
- Send only the latest state. If several changes queue up while a report is in flight, drop the older ones.
- Each report starts a small program (around 100 ms): report changes, not every token.

## Results

`KovanLaunch node …` exits with:

| Code | Meaning |
| --- | --- |
| `0` | Applied, or ignored because it wasn't newer than the last report (`--seq`) |
| `1` | Refused; the reason is on stderr: `invalid_report`, `invalid_resume_argv`, `resume_not_accepted` (your source doesn't hold the node), `unknown_node`, `node_has_agent` (the node runs an agent Kovan follows itself, such as Claude Code or Codex, and your program was started from it) |
| `2` | Wrong arguments; the usage is on stderr |
| `3` | Not in a Kovan terminal, or Kovan didn't answer in time (closed, busy: `busy`, status 503) |

## Check your integration

Start Kovan with `KOVAN_STATUS_LOG=<file>`: every report is logged with its result and the node's new status. Then run
your agent in a node and watch the log, or try a report by hand:

```powershell
& $env:KOVAN_BIN_PATH node report-agent --source test --agent Test --state blocked --message "Hello"
```

The node shows **Needs you · Hello**; `release-agent --source test` clears it.

## Under the hood

`KovanLaunch` posts the report as JSON to `/report` on Kovan's local hook server (127.0.0.1, random port), with the
per-run token from the endpoint file. If your agent needs to skip the extra process, send the same request:

```http
POST /report HTTP/1.1
X-Kovan-Token: <token, the second line of $KOVAN_ENDPOINT>
Content-Type: application/json

{"kind":"state","source":"my-agent","agent":"My Agent","state":"working","seq":1712345678901,
 "message":"Running tests","session_id":"s1","resume_argv":["my-agent","--resume","s1"],"pid":1234}
```

`kind` is `state`, `session` or `release`. Give `node` (the node id) or `pid` (your process id, used to find the
node). The answer is `{"ok":true,"result":"applied"}` (or `"ignored"`), or status 400 with `"ok":false` and the
reason. The endpoint's address changes with every Kovan run: read the file for each report.
