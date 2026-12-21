Programmable Tooltip for Windows
=================================

**Work in progress.** This is the first version of the Windows app. Each GitHub release has a signed installer for x64 and ARM64, `ProgrammableTooltip-<version>-<arch>-Setup.exe`. To build it, see [Windows app in DEVELOP.md](../DEVELOP.md#windows-app).

Select text in any app, press `Ctrl+Shift+7`, and Tip shows the tips from your provider script next to the selection. It runs in the notification area. Its menu opens Settings, the provider script folder and the log, installs an example provider script, and quits. Double-click the icon to open Settings.


What works
-----------

* The global shortcut, `Ctrl+Shift+7` by default. To change it, open **Settings**, click the shortcut box and press the new one. It must use Ctrl, Alt or Win, or be one of F13 to F24. If another app already uses it, Tip says so and keeps the old one.
* Starting at sign-in. It's turned on the first time Tip starts, and you can turn it off in **Settings** or in Task Manager's **Startup apps**. Debug builds never turn it on or change it themselves, so they don't replace an installed Tip.
* Reading the selection in any app (see [How Tip reads the selection](#how-tip-reads-the-selection)).
* Built-in tips, set up in **Settings > Built-in Tips** without code (see [Built-in tips](#built-in-tips)).
* The provider script, with `text`, `url`, `execute` and `ai_chat` items and `autoExecuteIfFirst`, as described in [PROVIDER_SCRIPT.md](../PROVIDER_SCRIPT.md). **Settings > Programmable Tips** shows where it goes, whether Tip can run it and why not, and an instruction to paste into an AI agent to write it.
* The same notices as on the Mac when the script fails, prints malformed JSON or times out after 15 seconds. When Tip can't run the script at all, picking the notice opens **Settings > Programmable Tips**, which explains why.
* The arrow keys, Return and Escape in the tooltip, and a light or dark look that follows Windows.
* AI chat with Claude Code or Codex, as a built-in tip or from `ai_chat` items, and chats run by the provider script (see [AI chat](#ai-chat)).

* Anonymous usage events, the same as the Mac app's `tip_started` and `tip_process_*` events, sent only by a build made with an Aptabase app key (see [Analytics](../DEVELOP.md#analytics-1)).
* Crash reports with Sentry, sent only by a build made with a Sentry DSN (see [Crash reporting](../DEVELOP.md#crash-reporting-1)).

* Updates, with [NetSparkle](https://github.com/NetSparkleUpdater/NetSparkle), in the installers from GitHub Releases: Tip checks when it starts, once a day, and from **Check for Updates…** in its menu, and installs an update once you agree (see [Windows updates](../DEVELOP.md#windows-updates)).

Not yet: localization.



AI chat
--------

Add an AI chat tip in **Settings > Built-in Tips > Add: AI chat**, as on the Mac. It starts as **Revise with AI**, with a prompt that revises the selected text. Pick its agent, model, fast mode, Claude Code's permission mode and the folder to run in, and change the prompt; `{input}` is the selected text. Settings also shows whether Tip finds the agent, with where to install it if not, and which account it's logged in with.

Picking the tip, or an `ai_chat` item from the provider script, opens a chat window. The window shows the reply as it's written, in Markdown, and you can keep chatting. Enter sends; Shift+Enter starts a new line. Closing the window, or pressing **Stop**, stops the agent and everything it started.

With `"agent": "claude"` or `"agent": "codex"`, Tip runs [Claude Code](https://claude.com/claude-code) or [Codex](https://developers.openai.com/codex), which you install yourself. Tip looks for them each time a chat opens, so one you install while Tip runs is found:

* A program, `claude.exe` or `codex.exe`, on the `PATH` or where the installers put it: `%USERPROFILE%\.local\bin` (Claude Code's installer), `%APPDATA%\npm`, WinGet's and Scoop's folders, and `%USERPROFILE%\.bun\bin`.
* An npm install, which has only a `claude.cmd` or `codex.cmd` launcher. Tip doesn't run the launcher, since cmd.exe could run parts of the message as commands. It runs `node` with the package's JavaScript file instead, as the launcher would.

If Tip can't find the agent, the chat says so, with where to install it, and the bar at the top says **Not installed**. Otherwise the bar shows the account it's logged in with and the model. If you aren't logged in, the chat offers a button that runs the agent's login in your browser and then tries again.

The rest works as on the Mac (see [AI chat items in PROVIDER_SCRIPT.md](../PROVIDER_SCRIPT.md#ai-chat-items-chat-with-an-ai-agent)): Claude Code asks before it runs a command, changes a file or opens a web page, with **Allow** and **Deny** buttons and a permission mode menu, and Codex runs in its read-only sandbox. Differences from the Mac:

* Tip passes your message to the agent on stdin rather than as an argument, since a Windows command line holds only about 32,000 characters.
* Without a `folder`, the agent runs in `%LOCALAPPDATA%\ProgrammableTooltip\chat`. A `folder` can start with `~`, for your home folder.
* There's no helper script, and nothing to give access to: the Windows app isn't sandboxed, so it runs the agents itself.

Without an `agent`, the provider script runs each turn, with `--chat-session` and `--chat-message`, exactly as on the Mac.



Built-in tips
--------------

**Settings > Built-in Tips** lists tips that need no code. They come before the provider script's tips in the tooltip. Turn each one on or off with its checkbox, and pick when it shows up: for every text, text that starts with or contains something, or text that matches a regular expression.

| Tip | What it does |
| --- | --- |
| Convert Unix timestamp | Shows a timestamp, in seconds or milliseconds, as a date and time in UTC and in your time zone. |
| Text length | Shows how many characters the selected text has. |
| Open URL | Opens a URL made from a template such as `https://www.google.com/search?q={input}`. |
| Run PowerShell | Runs a PowerShell command when you pick it, and shows what it prints. |
| AI chat | Opens a chat with Claude Code or Codex, starting with a prompt made from the selected text (see [AI chat](#ai-chat)). |

New installations start with the same tips as the Mac: the timestamp, the text length and a Google search, plus a **Run PowerShell** example that's off. Add more with **Add: Open URL**, **Add: Run PowerShell** and **Add: AI chat**. The two tips that Tip works out itself, the timestamp and the text length, can be turned off but not deleted.

They're saved in `%LOCALAPPDATA%\ProgrammableTooltip\built-in-tips.json`. If that file can't be read, Tip renames it to `built-in-tips.json.broken-<date>` and starts again from the default tips.

Two differences from the Mac, both on purpose:

* **Open URL** encodes the whole selection, including `&`, `=` and `+`, so `a&b=c` stays one value in the URL.
* **Run PowerShell** never puts the selected text into the command. It replaces `{input}` with `$env:TIP_INPUT`, so text such as `; Remove-Item ~` is only ever a value, never code. That works for `{input}` on its own or in double quotes, but not in single quotes, where PowerShell doesn't expand variables. On the Mac, **Execute bash** pastes the text into the command and warns about it.


Provider scripts on Windows
----------------------------

The contract is the same as on the Mac, with these differences:

| | Mac | Windows |
| --- | --- | --- |
| Folder | `~/Library/Application Scripts/tanin.tip/` | `%USERPROFILE%\.programmable-tooltip\` |
| File | `provider.script`, executable | The first of `provider.exe`, `provider.ps1`, `provider.py`, `provider.rb`, `provider.js` and `provider.script` |
| `--bundle-identifier` | The app's bundle ID, e.g. `com.google.Chrome` | The app's executable name, e.g. `chrome.exe` |
| Log | **Show log** in the menu bar menu | **Show log** in the tray menu opens `%LOCALAPPDATA%\ProgrammableTooltip\logs\` |
| Shortcut | macOS's **Keyboard Shortcuts > Services** | Tip's **Settings**, saved in `%LOCALAPPDATA%\ProgrammableTooltip\settings.json` |

How each file runs:

| File | Runs with |
| --- | --- |
| `provider.exe` | Itself |
| `provider.ps1` | PowerShell 7 (`pwsh`) if it's installed, otherwise Windows PowerShell 5.1, with `-NoProfile -ExecutionPolicy Bypass -File` |
| `provider.py` | The `py` launcher (`py -3`), otherwise `python3` or `python` |
| `provider.rb`, `provider.js` | `ruby`, `node` |
| `provider.script` | The program named on its `#!` line, e.g. `#!/usr/bin/env ruby` runs `ruby` from the `PATH`. So a Mac script can be copied over as is. |

The interpreter must be on the `PATH`. Tip sets `PYTHONUTF8=1`, `PYTHONIOENCODING=utf-8` and `RUBYOPT=-EUTF-8`, so Python and Ruby read the arguments and print as UTF-8. A PowerShell script must set its output to UTF-8 itself, as the example does:

```powershell
[Console]::OutputEncoding = New-Object System.Text.UTF8Encoding $false
```

Batch files (`provider.cmd`, `provider.bat`) aren't supported on purpose: cmd.exe re-parses its command line, so selected text such as `"& del *` could run as a command however it's quoted.

`url` items must be URLs with a scheme, e.g. `https://` or `idea://`. Tip doesn't open file paths, which Windows would run if they're programs.

The example, [`scripts/provider.ps1`](../scripts/provider.ps1), needs nothing installed. Install it from **Settings > Programmable Tips** or the tray menu. Tip never replaces a provider script you already have.

**Settings > Programmable Tips** opens the script in Notepad rather than with its default app, since opening a `.py` or `.js` file usually runs it.


How Tip reads the selection
----------------------------

Windows has nothing like the Mac's Services menu, so Tip does this when you press the shortcut:

1. It asks [UI Automation](https://learn.microsoft.com/windows/win32/winauto/entry-uiauto-win32) for the focused control's selection. This works in most apps, including browsers, Office and Windows Terminal, and doesn't touch the clipboard. It also tells Tip where the selection is, so the tooltip opens next to it.
2. If that finds nothing, it presses `Ctrl+C` for you, reads the clipboard, and puts back what was on it before. The copied text may show up in the clipboard history (`Win+V`).

The tooltip opens below the selection, the text cursor, or the mouse pointer, in that order of preference.

Windows doesn't let a normal app read from or type into an app that runs as administrator, so Tip can't read selections in those.
