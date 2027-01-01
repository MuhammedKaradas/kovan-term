# Privacy

Kovan Term runs on your computer and has no account or server of its own. It doesn't send your files, prompts,
terminal text or agents' conversations anywhere. The agents you run in it (Claude Code, Codex…) talk to their own
services under their own privacy policies, as they would in any other terminal.

These are all the connections Kovan itself makes:

| What | Goes to | When | How to turn it off |
|---|---|---|---|
| Update check | `api.github.com` (this repository's latest release) | When Kovan opens | Settings → About |
| Agent status rules | `raw.githubusercontent.com` (this repository) | Only if you turn it on; then every 12 hours | Settings → About (off by default) |
| Crash reports | The address the build was given | Only if you agreed when asked | Settings → Privacy ([details](crash-reports.md)) |
| Usage statistics | The address the build was given | Only if you agreed when asked | Settings → Privacy ([details](usage-stats.md)) |
| Claude plan usage | `api.anthropic.com`, with Claude Code's own login | While Claude Code is logged in on this computer | Log out of Claude Code |
| DeepSeek balance | `api.deepseek.com`, with your DeepSeek profile's key | Only with a DeepSeek profile and a saved key | Remove the profile or its key |
| Dictation model | `huggingface.co` (the Whisper model file) | Once, when you first use dictation | Don't use dictation; speech is turned into text on your computer |

Crash reports and usage statistics are only sent by builds given an address to send to; the 0.1.0 release has none,
so it never asks or sends. Builds from source never do either.

Everything else Kovan connects to is on your computer: its own hook server on `127.0.0.1`, Ollama on `localhost`,
and the programs it starts (`git`, `gh`, `wsl`), which use your own logins.

Machines you add under **Settings → Other machines (SSH)** are reached with Windows' own `ssh.exe`, only for the
terminals you open on them (and to stop a terminal's session there when you close it). Kovan stores their names and
addresses in `settings.json`, never a password or a key, and puts nothing on them but a tmux session per terminal.

Your settings, workspaces and logs stay in `%APPDATA%\KovanTerm` (or the folder in `KOVAN_DATA_DIR`).
