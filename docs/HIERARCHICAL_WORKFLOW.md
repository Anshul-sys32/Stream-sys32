# Windows Studio navigation

Studio opens on the scene canvas. A single toolbar changes with the task. The workspace and status bar stay inside the window. Long lists and settings pages scroll inside their own panels.

## Prepare a stream

Open **Connection** for guided setup. Continue through **Display & apps**, **Audio & camera**, **Destinations**, **Scenes** and **Review stream**. The four toolbar shortcuts also let you revisit individual setup steps. **Back** returns one step. **Studio** returns to the canvas.

- **File** contains profiles, recording settings and Exit.
- **Scene** opens the layout editor, scene library or scene settings.
- **View** controls the right panel, guides and event log. The vertical guide is available on the horizontal canvas.
- **Settings** (Ctrl+,) groups stream and workspace preferences. Expand **Advanced** for diagnostics and experimental options.
- **Help** opens the first-stream guide or About & updates.

**Review stream** takes you to the preflight summary. Starting a session requires a separate action. The normal route, application capture, device and destination checks still apply.

## Edit a scene

Pick a scene on the left. The source list follows the layer order, with the topmost layer first. Use **+** to add a source. The eye and padlock on each row toggle visibility and editing. Locks are local to that scene, orientation and source for this Studio session.

Select a source on the canvas or in the list to show its ordering controls and properties. Drag to move, drag the corner to resize, hold Shift to preserve proportions or Ctrl to disable snapping. Arrow keys move by two pixels, or twenty with Shift. Choose **Transform** or **Crop** for exact values. Camera rounding is available on camera sources. Clear the selection to see the scene overview.

Use **16:9** and **9:16** to switch layouts. The idle canvas shows the layout. Its guides stay local and do not appear in the outgoing video.

## Monitor a stream

Live Studio puts scene and microphone actions on the left, opt-in program preview in the center and **Destinations** or **Chat** on the right. The footer keeps session status and **Stop stream** in reach. **Stream health** contains capture, audio, delivery and network details. **More controls** contains live bitrate, applicable platform and extension controls, and recent activity.

The Windows installer check runs the actual WPF workspace at logical sizes from 1000 × 580 to 3840 × 2120. It exercises navigation, source selection, locks, dock restoration, themes and live panel changes without starting a broadcast. Check physical DPI scaling, keyboard focus and high contrast on Windows as well.
