# Live camera controls (OBS Companion)

Stream-sys32 now exposes two quick controls outside the locked streaming configuration: Hide / Show camera and Background blur on / off. They work while the stream is live; no encoder restart and no changes to network routes.

## Setup

1. In OBS 28+ open Tools -> WebSocket Server Settings. Enable the server, keep authentication enabled, and note the port (default 4455) and password.
2. Add a webcam source to the scene. If desired, install a portrait segmentation filter such as [Background Removal](https://obsproject.com/forum/resources/background-removal-virtual-green-screen-low-light-enhance.1260/) that supports background blur. In OBS configure it to blur the background rather than remove it or blur the entire image. Choose the model/inference device and strength in OBS. The plugin is optional and not bundled.
3. In Stream-sys32 expand Camera setup (OBS Companion), enter port/password, and Load camera sources. Select the actual webcam placement (scene or group). All source placements are listed so virtual cameras are supported; do not select the game capture accidentally.
4. Select your configured portrait blur filter. Use the two quick buttons during a stream. Refresh camera state after changing the scene collection or filter externally.

Hide/show applies only to the selected scene item (or shared group item), not every independent placement of the same camera. Repeated placements in landscape and portrait scenes must be toggled separately. Background blur is a source filter and applies to all placements of that OBS source. Camera hiding does not mute audio, guarantee sensor shutdown, or remove already-buffered frames. For privacy, verify the actual output preview. A local connection/authentication error disables toggles until refreshed. Password is not persisted.

The standalone FFmpeg/GDI capture mode still has no webcam compositor. This implementation uses OBS for segmentation and capture; it is not a bundled AI segmentation engine. No extra Stream-sys32 video encode is needed, but the OBS blur filter consumes CPU/GPU resources. Keep blur off for maximum gaming performance if needed.

Protocol reference: https://github.com/obsproject/obs-websocket/blob/master/docs/generated/protocol.md

Validation: build in CI, then test with real OBS during a private/unlisted stream; check scene-item visibility and filter state changes, missing filter, bad password, scene changes, stream continuity and actual landscape/portrait outputs.
