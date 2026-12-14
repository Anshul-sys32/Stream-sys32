# Camera controls — native desktop studio

Camera capture is optional and disabled by default. A desktop-only stream requires neither a webcam nor a segmentation model. Selecting a camera does not enable capture by itself.

## Local webcam test (v0.4.80+)

With end-to-end native streaming enabled, Detect cameras and Test webcam use the installed Native Engine's Media Foundation device enumeration and the same native camera worker and 640 × 360 BGRA mailbox as a live session. The preview is raw by design so near-black source frames can be distinguished from compositor effects. The desktop log includes source brightness, frame delivery, processing rate and HRESULT failures. GPU effects and rounded corners are not tested by this raw preview. No FFmpeg fallback, recording or publishing. The test requests stop after 30 seconds or when dismissed; a blocked driver ReadSample can delay release, and the host waits before allowing a new session. In compatibility mode the existing FFmpeg DirectShow test remains available. Paired phone camera preview remains unchanged.

## Native setup

1. Open Scenes, enable the optional camera scene, detect cameras and choose a DirectShow video device.
2. Choose None, Blur background, or Remove background (solid color). None uses the existing unprocessed DirectShow capture path.
3. For either AI effect, click Install AI model or import the official unquantized PP-HumanSeg model. The app verifies the SHA-256 checksum before installing it and executes a sample inference on the selected processing device before starting a session. The model is saved under LocalAppData/Stream-sys32/models. No automatic download is performed.
4. For blur, choose a strength from 1 to 5. Set the effect before starting a session.
5. Start capture. If camera or model preflight fails, you can explicitly continue without a camera.
6. Use Full-screen camera or the configured global shortcut (default Ctrl+Alt+F10) to switch between desktop and camera. Break screen takes priority and resumes the previous scene.

AI effects use ONNX Runtime CPU inference with two intra-op threads and a 640x360 camera feed targeting 15 fps. Processing defaults to the PC. To offload camera AI, enable Settings → Experimental → PC offloading for camera processing before starting an Android relay stream. The experimental toggle is off on each app launch and cannot be changed during a session. No video is uploaded to a cloud AI service. Blur preserves the segmented person while blurring the background. Removal replaces the background with opaque dark color in the full-screen scene, not a transparent video track. Segmentation may miss edges or reveal background and is not a privacy guarantee. Audio is unchanged. The camera remains open and processing continues for the active session when enabled, even if the desktop scene is selected. Disable the camera or choose None for lower resource usage. If the effect processor fails during capture, the session stops rather than silently exposing raw camera frames.

Native live scene switching requires an FFmpeg build with the zmq video filter. Camera capture and final FFmpeg compositing/encoding always run on the PC. In direct/default, dedicated-PC-interface, and recording-only sessions, AI inference and background compositing also run on the PC. In either Android publishing mode, when the experimental offload setting is enabled, the paired phone performs inference and blur/removal, while the PC sends compressed webcam frames and receives processed JPEGs over a separate pinned TLS connection bound to the streaming adapter. The relay loads the checksum-verified model over that same authenticated connection. No additional internet traffic is required for camera processing. The AI channel permits one session, bounds packets and timeouts, and rejects other model hashes. A latest-frame queue discards stale input; the compositor is paced independently using the newest processed frame. The phone CPU, local-link bandwidth and PC JPEG encoding/decoding still incur overhead; no promise of zero gaming latency impact. Model or relay preflight failure offers desktop-only capture; no silent fallback to PC inference or raw camera. A runtime processor failure stops capture. Update both apps together.

Model and attribution: [OpenCV Zoo PP-HumanSeg](https://github.com/opencv/opencv_zoo/tree/main/models/human_segmentation_pphumanseg), upstream model and license in that directory. Model weights are downloaded on request, not bundled in the repository. [Model download](https://huggingface.co/opencv/opencv_zoo/resolve/main/models/human_segmentation_pphumanseg/human_segmentation_pphumanseg_2023mar.onnx). Expected SHA-256: `552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24`.

## Validation

Before a public release, verify camera-disabled streaming without a model; camera-enabled startup and fallback; correct foreground in blur/removal; both output orientations; repeated break/camera shortcuts; camera disconnect and processor failure; and actual gaming frame time with each effect. Verify that the experimental switch defaults off, that disabled offloading uses PC AI even when streaming via Android, and that direct/recording-only routes ignore the switch. Test the Android AI path in both relay modes with the switch enabled, old/mismatched versions, malformed/oversized packets, incorrect token or pin, phone disconnect, and thermal throttling. AI mode does not guarantee 15 fps on every device. No real webcam or GPU benchmark is provided by the standard build pipeline.

## Previous OBS companion design

The older OBS companion design relied on OBS scene-item visibility and a separately installed portrait segmentation filter. It is not required for the standalone native implementation above.
