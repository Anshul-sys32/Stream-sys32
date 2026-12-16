# Stream layout editor

Open **Scenes → Edit horizontal / vertical layouts** before starting capture. Choose Horizontal (1920 × 1080) or Vertical (1080 × 1920). Both layouts are saved independently in the local application data directory. The **Use custom stream layouts** checkbox switches between custom composition and the existing optimized full-canvas screen capture.

## Fixed background and editable layers

The black background canvas is fixed at the output resolution. It is not a draggable or resizable source. Screen, camera, PNG/JPEG and animated GIF layers are independent of that background. The desktop timing source supplies the compositor clock; the background branch replaces all captured pixels with black before building the canvas. No stream layer changes the encoder's dimensions.

- Drag a layer to position it; drag the bottom-right handle to resize it. The properties panel also accepts X/Y, width/height in canvas pixels, and separate crop percentages for each source edge.
- Layers stay inside the canvas. Width and height are even and at least 32 pixels. Cropping leaves at least 10% of the source on each axis. Source aspect ratio is preserved within the layer rectangle; unused space is transparent. Chroma-subsampled output may round an odd offset by a pixel.
- Use the layer list to select covered layers, change visibility, remove media or move any layer up/down in the stack. Put an image behind the gameplay layer to create a decorative background without resizing the output canvas.
- Screen and camera layers always exist in the profile and may be hidden. Hiding the screen replaces its contribution with the fixed background and other visible layers. This does not stop desktop capture, nor is it a privacy guarantee.
- Camera picture-in-picture needs **Enable optional camera scene** and a working camera in Scenes. The editor's camera representation is a placeholder; verify actual framing in the outgoing monitor. The existing blur/removal and phone processing settings continue to apply. Full-screen camera and break scenes remain independent live controls above the custom composition.

## Media and preview

Add local PNG, JPEG or GIF files. Up to eight media layers per orientation, with at most two visible GIFs per orientation. Files must be at most 20 MB, dimensions 2–4096 pixels, GIFs at most 300 frames and a bounded decoded pixel budget. An active session snapshots its visible media to temporary local files (80 MB total) after validation, preventing an edited or moved source file from interrupting the active compositor. Assets are not uploaded, and the profile stores paths rather than stream keys or copies of assets. Keep original files available for future sessions.

The editor uses lightweight image thumbnails and GIF first frames; GIFs loop in the actual outgoing composition. Capture screen sample explicitly takes one local screenshot of the chosen display after minimizing the editor. Hide guides removes editing outlines and hidden sources; the editor is a layout preview, not a live camera or ingest preview. Actual outgoing preview works on both desktop and Android as before. Editing is performed before capture; changes take effect at the next session start. No silent encoder restart is used to apply edits during a broadcast.

The custom compositor shares each orientation's encoded feed across destinations, and works with all existing network modes, Android relay, recording and recovery. Extra scaling, overlays and GIF decoding add PC load, so keep layers modest when prioritizing game FPS. Leaving custom layouts disabled preserves the original capture fast path.

## Validation

The host-side FFmpeg composition smoke test renders synthetic media, checks exact 1920 × 1080 and 1080 × 1920 output sizes, validates the independent black background, screen/camera/image positioning and source crop, layer ordering, animated GIF behavior and hidden screen output. CI also exercises model validation and compiles the Windows client. Real Windows UI interaction, actual cameras, game performance and phone playback remain device test cases.

## Direct manipulation on the Studio stage

The Studio workspace's layout canvas is interactive before capture starts (it is locked while a session is active):

- Click a source on the canvas to select it; the Scene tree and inspector follow. Click empty canvas to clear the selection.
- Drag a source to move it. Drag the accent corner handle to resize it; hold **Shift** to keep its proportions.
- Edges and centers snap to the canvas and to other visible sources. Hold **Ctrl** while dragging to disable snapping. Dashed guides show the active snap line.
- With the canvas focused, the arrow keys nudge the selected source by 2 px (20 px with Shift).
- Locked sources cannot be moved or resized from the stage.

Each change is committed on release through the same validated path as the inspector fields (even dimensions, minimum 32 px, fully inside the fixed canvas) and saved with the scene. If validation rejects a change, the stage is rebuilt from the saved model. Per-layer opacity and user-made folders are not part of this change.
