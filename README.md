<p align="center"><img src="docs/icon.png" width="96" alt="nFence icon"></p>

<h1 align="center">nFence</h1>

<p align="center">A lightweight desktop organizer for Windows 10/11: translucent, roll-up "fences" that group your desktop items.</p>

<p align="center"><img src="docs/screenshot.png" width="600" alt="nFence preview"></p>

## Download

Grab `nFence.exe` from the [latest release](https://github.com/nirli-439/nfence/releases/latest) and run it. It installs for your Windows account, creates a **Start menu** shortcut, enables **Start with Windows**, and starts immediately. No administrator access or .NET install is needed.

nFence lives in `%LOCALAPPDATA%\Programs\nFence` and appears in Windows **Installed Apps** with an uninstaller. Disable autorun at any time through the tray's **Start with Windows** toggle. Uninstalling preserves your layout settings and files in `nFence Storage`.

To update, use the tray's **Get updates** command and run the new `nFence.exe`. It closes the installed copy, replaces it, and restarts it while preserving your layout and startup preference. For portable use, run `nFence.exe --portable` instead.

## nstart77 integration

In [nstart77](https://github.com/nirli-439/nstart77), search **nFence** to open the organizer, show/hide fences, create a new fence, browse storage, or get updates. If nFence is missing, the launch commands open its download page.

Other launchers can use `nFence.exe --show`, `--toggle`, or `--new-fence`. These control the running instance, or start nFence if needed. `--quit` saves the layout and exits.

## Build and release

Run `./build.ps1` with the .NET 8 SDK or newer on Windows to publish the self-contained Windows x64 executable in `dist`. GitHub Actions builds pushes and pull requests; pushing a `v*` tag publishes the executable as a GitHub release. Keep the tag aligned with the version in `src/nFence/nFence.csproj`.

Run `dotnet run --project tests/IconRendering/IconRendering.csproj -c Release` to check custom icon proportions. `./tools/Test-Installation.ps1` exercises installation and updating on your account, verifies shortcuts and remote commands, and restores your startup preference afterward.

## Using it

| Action | How |
|---|---|
| Add items to a fence | Drag files from the desktop (or Explorer) onto it. Hold **Ctrl** to copy instead of move. |
| Take items out | Drag them to the desktop, or right-click → **Move to desktop**. |
| Move a fence | Drag its title bar. It snaps to a 10 px grid and to the edges of other fences. |
| Resize | Drag any edge. The size in pixels shows live while you drag. |
| Roll up / unroll | Double-click the title. A rolled-up fence opens while the mouse is over it. |
| Fit to icons | Hover the fence and click the fit icon on the left of the title bar. The fence resizes so every icon shows. Turn on **Auto-fit to icons** in the fence options to keep it fitted. |
| Delete a fence | Hover the fence and click **×** on the right of the title bar. Its items go back to your desktop. |
| Rename a fence | Click **⋯** on the title → **Rename fence**. |
| Fence options | Click **⋯** on the title, or right-click an empty part of the fence: color, opacity, blur, icon size, sort, rules, lock, delete. |
| Hide/show all fences | Double-click an empty part of the desktop, press **Ctrl+Alt+H**, or left-click the tray icon. |
| Folder portal | Tray → **New folder portal…** shows any folder in a fence. Double-click a subfolder to browse into it; **‹** goes back. |
| Auto-sort | Set per-fence rules (`.pdf, png, invoice*, [folders]`), then turn on Tray → **Auto-sort new desktop items** or run **Sort desktop now**. |

Keyboard shortcuts inside a fence: **Enter** opens the selection, **Delete** sends it to the Recycle Bin, **F2** renames, **Backspace** goes back in a portal.

## Your files

Each fence is an ordinary folder in `%USERPROFILE%\nFence Storage`, so your files stay put even when nFence isn't running. Deleting a fence moves its items back to the desktop. Removing a folder portal never touches the folder.
