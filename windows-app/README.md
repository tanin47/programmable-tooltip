Programmable Tooltip for Windows
=================================

**Work in progress.** This is the first version of the Windows app. It isn't released yet. To build it, see [Windows app in DEVELOP.md](../DEVELOP.md#windows-app).

Select text in any app, press `Ctrl+Shift+7`, and Tip shows the tips from your provider script next to the selection. It runs in the notification area. Its menu opens Settings, the provider script folder and the log, installs an example provider script, and quits. Double-click the icon to open Settings.


What works
-----------

* The global shortcut, `Ctrl+Shift+7` by default. To change it, open **Settings**, click the shortcut box and press the new one. It must use Ctrl, Alt or Win, or be one of F13 to F24. If another app already uses it, Tip says so and keeps the old one.
* Starting at sign-in. It's turned on the first time Tip starts, and you can turn it off in **Settings** or in Task Manager's **Startup apps**. Debug builds never turn it on or change it themselves, so they don't replace an installed Tip.
* Reading the selection in any app (see [How Tip reads the selection](#how-tip-reads-the-selection)).
* The provider script, with `text`, `url` and `execute` items and `autoExecuteIfFirst`, as described in [PROVIDER_SCRIPT.md](../PROVIDER_SCRIPT.md).
* The same notices as on the Mac when the script fails, prints malformed JSON or times out after 15 seconds.
* The arrow keys, Return and Escape in the tooltip, and a light or dark look that follows Windows.

Not yet: built-in tips, `ai_chat` items (they're hidden for now), localization, analytics, crash reporting, an installer and updates.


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

The example, [`scripts/provider.ps1`](../scripts/provider.ps1), needs nothing installed. Install it from the tray menu.


How Tip reads the selection
----------------------------

Windows has nothing like the Mac's Services menu, so Tip does this when you press the shortcut:

1. It asks [UI Automation](https://learn.microsoft.com/windows/win32/winauto/entry-uiauto-win32) for the focused control's selection. This works in most apps, including browsers, Office and Windows Terminal, and doesn't touch the clipboard. It also tells Tip where the selection is, so the tooltip opens next to it.
2. If that finds nothing, it presses `Ctrl+C` for you, reads the clipboard, and puts back what was on it before. The copied text may show up in the clipboard history (`Win+V`).

The tooltip opens below the selection, the text cursor, or the mouse pointer, in that order of preference.

Windows doesn't let a normal app read from or type into an app that runs as administrator, so Tip can't read selections in those.
