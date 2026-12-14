# Screen rules

Kovan reads an agent's state from its terminal screen and window title when the agent doesn't report it itself:
folder trust prompts, Codex's hook review and queued questions, Gemini CLI, OpenCode 1.x, Claude Code without hooks. Rules are data, so when a CLI
changes its wording, a JSON file changes, not Kovan.

## Where rules come from

1. **Built in:** `src/KovanTerm/Resources/screen-rules.json`, the `kovan` pack.
2. **Packs** in `<data dir>\screen-rules\*.json`. A pack with the same name and a higher `version` than the built-in
   one replaces it as a whole, so updated rules don't need a Kovan release. A pack with another name is added. A pack
   whose `min_engine_version` is newer than this Kovan understands is skipped.
3. **Your file**, `<data dir>\screen-rules.json`: a rule with the same `id` replaces the one from a pack, a new id is
   added. It always wins.

### Updates between releases

With **Settings → About → Get updated agent status rules between releases** (off by default), Kovan downloads
`src/KovanTerm/Resources/screen-rules.json` from this repository's `main` branch over HTTPS, 20 seconds after it opens
and then every 12 hours (15 minutes after a failed attempt, and right away when you turn it on; changing other
settings doesn't download anything). That is the same file the next release embeds: it
changes only through reviewed pull requests, with captured screens checked by CI. Nothing else is downloaded, and no
other address can be configured. The request carries only Kovan's name and version as its user agent.

The file is installed as `<data dir>\screen-rules\kovan.json` and used at once, without a restart, only if all of
these hold; otherwise it's ignored and the status log says why:

- its `pack` is `kovan` and its `version` is higher than the one in use;
- its `min_engine_version` is one this Kovan understands, and every rule in it can be read (a pack with a rule this
  Kovan would skip is refused as a whole);
- it's smaller than 512 KB.

To go back to the built-in rules, turn the setting off and delete `<data dir>\screen-rules\kovan.json`.

With `KOVAN_STATUS_LOG=<file>`, Kovan logs which packs it loaded (`screen rules: kovan v2 (built in), …`) and every
match.

## A rule file

```json
{
  "pack": "kovan",
  "version": 2,
  "min_engine_version": 2,
  "rules": [
    {
      "id": "claude-working",
      "agent": "claude",
      "state": "working",
      "priority": 50,
      "region": "after_last_horizontal_rule",
      "any": ["esc to interrupt"]
    }
  ]
}
```

- `pack` defaults to the file name; `version` to 0; `min_engine_version` to 1.
- `agent`: `claude`, `codex`, `gemini`, `cursor`, `antigravity`, `qwen`, `opencode`, `copilot` (from the program's name).
- `state`: `blocked`, `working` or `idle`. For `blocked`, `kind` is `permission` (Allow/Deny can answer it), `trust`
  or `question`, and `detail` is shown on the node ("Needs you · Trust this folder?").
- `priority`: the highest priority rule that matches wins. No match means "no opinion".
- `skip_state_update: true` (instead of `state`): the screen shows something that says nothing about the state, such as
  a transcript viewer or a picker. The node keeps the state it had. Claude Code's own views (the transcript on Ctrl+O,
  `/model`, `/config`) don't need one: its window title keeps saying whether it works, and a skip rule would hide the
  end of a turn that happens while the transcript is open. The tests check those screens against the title rules.

A rule that can't be understood (an unknown field, a bad regex, an unknown region) is skipped, and so is a rule with
only `not` / `none` (it would match nearly every screen); the rest of the file still loads. With `KOVAN_STATUS_LOG`,
every skipped file and rule is logged with the reason. Field names are case sensitive.

## Matching

Every clause in a rule (or in a group) must hold:

| Clause | Holds when |
| --- | --- |
| `contains: "text"` or `["a", "b"]` | every phrase appears |
| `all: [...]` | every item holds |
| `any: [...]` | at least one item holds |
| `none: [...]` | no item holds |
| `not: ...` | the item doesn't hold |
| `regex: "..."` | the regex matches the region's lines joined with `\n` |
| `line_regex: "..."` | the regex matches one of the region's lines |

An item is a phrase (`"esc to cancel"`) or an object with its own clauses, so groups nest:

```json
"all": ["do you want to", { "any": ["esc to cancel", "press enter"] }],
"not": { "any": ["transcript", "history"] }
```

Phrases ignore case, line breaks and repeated spaces, so a phrase wrapped across two lines still matches. Regexes
(.NET syntax) ignore case and give up after 20 ms. In JSON, a backslash is written twice: `"^\\u2733\\s"`.

## Regions

`region` (and `lines`) choose which part of the screen a rule or group looks at; nested groups inherit it.

| Region | What it is |
| --- | --- |
| `bottom_non_empty_lines` | The last `lines` non-empty lines (16 by default). The default. |
| `whole_recent` | Every non-empty line on the screen. |
| `osc_title` | The window title the program set, if it set one in the last 30 s (a killed program's last title doesn't linger). Claude Code shows a spinner there while it works and `✳` when idle. |
| `after_last_horizontal_rule` | The lines under the last `────` line: an agent's footer below its prompt box. |
| `prompt_box_body` | The lines between the last two `────` lines: what's typed in the prompt box. |
| `last_non_empty_above_prompt_box` | The last non-empty line above the prompt box: often a status line. |

A horizontal rule is a line of at least 8 dashes (`─━═╌╍┄┅┈┉-—`), optionally between box corners. Use a region to keep
words the user typed, or an old prompt further up, from matching a rule meant for a live prompt.

## Adding or fixing a rule

1. Capture the screen: the visible text of the terminal as Kovan reads it, saved to
   `tests/KovanTerm.Tests/ScreenFixtures/<agent>-<state>.screen`.
2. Add or change the rule, and bump the pack's `version`.
3. Add the fixture to `ScreenRulesTests.Fixtures_MatchTheExpectedRule`, and run `dotnet test`.
4. Once it's merged into `main`, Kovans with rule updates turned on pick it up within 12 hours. If the change needs
   something the rule engine doesn't have yet, raise `min_engine_version` (and `ScreenRules.EngineVersion` in the same
   pull request), so older Kovans keep their rules instead of half-reading the new ones.
