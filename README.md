<p align="center"><img src="assets/logo.png" width="128" alt="WinTab Widget logo"></p>

# WinTab Widget

A small Windows tray app that takes over **Win+Tab** and lets you choose what it does.
By default it opens a dark window-switcher widget with search.

## Install

- **Download:** get `WinTabWidget.exe` from the [latest release](https://github.com/GavinZhang2012/WinTabWidget/releases/latest) and run it. Nothing to install.
- **Scoop:**
  ```powershell
  scoop bucket add wintab https://github.com/GavinZhang2012/scoop-bucket
  scoop install wintab
  ```

## Use it

- Run `bin\WinTabWidget.exe`. A two-windows icon appears in the system tray.
- Press **Win+Tab**: the widget opens with the window you used before already picked.
  - Type to search, ↑ ↓ or Tab to pick (Shift+Tab goes up), Enter or click to switch, Esc to hide.
  - Click the **×** at the end of a row, or press **Ctrl+W**, to close that window (the same as its own close button, so apps can still ask to save). The row shows "Closing…" and leaves the list once it's gone. If it's still there after 3 seconds, the widget tells you it may be asking you something.
  - Press **Win+Tab again** while it's open to close it. (With *Hold to switch* on, Win+Tab while you're still holding Win moves down the list instead.)
- Press **Win+Shift+Tab** to open the normal Windows Task View straight away, whatever Win+Tab is set to.
- Right-click the tray icon for **Settings**, **Pause** (gives you the normal Win+Tab back) and **Exit**.

### Pinned apps

A row of app tiles sits under the search box. Click one, or press **Alt+1–9** while the widget is open, to launch it. It opens in front.

- **Pin app** tile: pick from your Start menu apps (Store apps too). It's pinned straight away.
- **Right-click** a tile: Open, Move left/right, Unpin, or Edit pinned apps. You can also **drag** tiles to reorder them.
- In **Settings → Pinned apps** you can type a website (`google.com`) or a path and press Enter, or use **Apps** / **Browse**. Up to 9 pins.

Older versions had one "App to launch" that replaced the widget. If you had one set, it becomes your first pin and Win+Tab goes back to opening the widget.

### Virtual desktops

The list is grouped by desktop: this desktop first, then Desktop 1, 2, 3… Each one has a heading, and empty desktops show "No windows here".

- **Drag** a window onto another desktop's group to move it there. The group lights up while you're over it. Drop it on the **New desktop** button to make a new desktop and move it there in one go.
- **Ctrl+Shift+← / →**: move the picked window one desktop left or right. Going right from the last desktop makes a new one.
- **Ctrl+1–9**: move the picked window to that desktop (the number is shown on each heading). One past the last makes a new desktop.
- **Right-click** a window: a menu of all desktops, plus Close window.
- **New desktop** button (or **Ctrl+N**): makes a new desktop *without* leaving the one you're on.
- **Rename a desktop**: double-click its heading, right-click it → Rename, or press **F2** (renames the picked window's desktop). Type a name, then Enter to save or Esc to cancel. Leave it empty to go back to "Desktop N". The name is saved in Windows itself, so Task View shows it too.
- A short message along the bottom says what happened.

## Settings

| Setting | Options |
|---|---|
| When I press Win+Tab | Widget, normal Task View, Alt+Tab switcher, show desktop, do nothing |
| Pinned apps | Type a website, path (quotes, arguments and `%USERPROFILE%` are fine) or app name like `notepad` and press Enter, or use **Apps** / **Browse**. Click a tile to move or remove it, or drag to reorder. A missing file is flagged in red instead of pinned |
| Widget colour / opacity | 7 preset colours or a custom one; 50–100% |
| Show a clock | On/off |
| Hold to switch | Hold Win, tap Tab, let go of Win to switch (like Alt+Tab) |
| Windows from every desktop | On (default): windows on other desktops are listed too, with a "Desktop 2" badge. Off: only this desktop |
| Full screen | Cover the whole screen instead of a small box |
| Start with Windows | Adds it to your startup apps |

The settings window is dark like the widget: shortcut and look on the left, on/off switches on the right, pinned apps underneath. Enter saves, Esc cancels.
The **Shortcuts** button (bottom left, or **F1**) opens a cheat sheet of every shortcut and mouse action, with the keys drawn as keycaps.

Settings are saved in `%APPDATA%\WinTabWidget\settings.ini`.

## Build

Uses the C# compiler that comes with Windows, so you don't need to install anything:

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

The logo (`assets/logo.ico` and `assets/logo.png`) is drawn by `tools/MakeLogo.cs`. To change it, edit that file and run `powershell -ExecutionPolicy Bypass -File tools\make-logo.ps1`.
The build puts the logo into the exe, where it's used for the exe icon, the tray, the windows and the widget header.

In Cursor: **Ctrl+Shift+B** builds it. *Terminal → Run Task → Build and run* builds it and starts it.
`WinTabWidget.exe --show` opens the widget as soon as it starts, and `--settings` opens the settings window. Both are handy for testing.

## How it works

| File | Job |
|---|---|
| `src/KeyboardHook.cs` | A low-level keyboard hook that catches Tab while Win is held and stops Windows seeing it. It runs on its own thread, so a busy widget can never make Windows drop it |
| `src/Launcher.cs` | Runs pinned apps, brings the new window to the front, and finds each pin's icon |
| `src/PinBar.cs` | The row of pinned-app tiles (wraps onto more rows, drag to reorder), used in the widget and in Settings |
| `src/AppPicker.cs` | The Apps list (Start menu apps, with icons) and app icons for modern Windows apps |
| `src/NativeMethods.cs` | Windows API calls, sending keys, forcing a window to the front |
| `src/WindowList.cs` | Finds the windows Alt+Tab shows (skips hidden and tool windows), plus ones on other desktops. Modern apps get their real name and icon instead of "ApplicationFrameHost" |
| `src/VirtualDesktops.cs` | Lists desktops, makes new ones and moves windows between them (see below); desktop names come from the registry |
| `src/RoundControls.cs` | Hand-drawn controls: pill buttons, evenly spaced button bar, rounded boxes, switches, slider, colour dots, dark drop-down and menus, and a list box that behaves while you drag |
| `src/SwitcherForm.cs` | The widget UI |
| `src/SettingsForm.cs` | The settings window |
| `src/ShortcutsForm.cs` | The shortcuts cheat sheet. Add a line to its list whenever a new shortcut is added |
| `src/Settings.cs` | Loading/saving settings, start-with-Windows |
| `src/TrayApp.cs` | Tray icon, runs the chosen action, `Main` |

Trick: when Win+Tab is caught, the app taps an unused key (0xE8). That stops the Start menu opening when you let go of Win.

Moving another app's window to a different desktop isn't possible with Windows' public API (it only moves your own windows).
So `VirtualDesktops.cs` uses the hidden API that Task View itself uses (`IVirtualDesktopManagerInternal`).
Microsoft changes its IDs between Windows versions. The ones in the code are for Windows 11 24H2 and later, tested on build 26300.
If a Windows update breaks them, New desktop falls back to Win+Ctrl+D (which switches to the new desktop), and moving shows "Windows wouldn't move that window".

## Limits

- Windows doesn't let normal apps catch keys while an **admin** window is focused (e.g. Task Manager). Win+Tab works normally there.
- Picking a window on another desktop makes Windows jump to that desktop.
- Windows pinned to every desktop can't be moved (the widget says so).

## License

MIT. See [LICENSE](LICENSE).
