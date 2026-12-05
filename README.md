<p align="center"><img src="docs/icon.png" width="96" alt="nFence icon"></p>

<h1 align="center">nFence</h1>

<p align="center">A lightweight desktop organizer for Windows 10/11: translucent, roll-up "fences" that group your desktop items.</p>

<p align="center"><img src="docs/screenshot.png" width="600" alt="nFence preview"></p>

## Download

Grab `nFence.exe` from the [latest release](../../releases/latest). It's a single self-contained file, so no .NET install is needed. Run it, then right-click the tray icon → **Start with Windows** to keep it running.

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
