# Camera controls — native desktop studio

Camera capture is optional and disabled by default. A desktop-only stream requires neither a webcam nor a segmentation model. Selecting a camera does not enable capture by itself.

## Native setup

1. Open Scenes, enable the optional camera scene, detect cameras and choose a DirectShow video device.
2. Choose None, Blur background, or Remove background (solid color). None uses the existing unprocessed DirectShow capture path.
3. For either AI effect, click Install AI model or import the official unquantized PP-HumanSeg model. The app verifies the SHA-256 checksum and executes a sample inference before installing it. The model is saved under LocalAppData/Stream-sys32/models. No automatic download is performed.
4. For blur, choose a strength from 1 to 5. Set the effect before starting a session.
5. Start capture. If camera or model preflight fails, you can explicitly continue without a camera.
6. Use Full-screen camera or the configured global shortcut (default Ctrl+Alt+F10) to switch between desktop and camera. Break screen takes priority and resumes the previous scene.

AI effects use ONNX Runtime CPU inference with two intra-op threads and a 640x360 camera feed targeting 15 fps. The model runs locally; no video is uploaded for inference. Blur preserves the segmented person while blurring the background. Removal replaces the background with opaque dark color in the full-screen scene, not a transparent video track. Segmentation may miss edges or reveal background and is not a privacy guarantee. Audio is unchanged. The camera remains open and processing continues for the active session when enabled, even if the desktop scene is selected. Disable the camera or choose None for lower resource usage. If the effect processor fails during capture, the session stops rather than silently exposing raw camera frames.

Native live scene switching requires an FFmpeg build with the zmq video filter. Camera capture and effects run on the PC, not the Android relay.

Model and attribution: [OpenCV Zoo PP-HumanSeg](https://github.com/opencv/opencv_zoo/tree/main/models/human_segmentation_pphumanseg), upstream model and license in that directory. Model weights are downloaded on request, not bundled in the repository. [Model download](https://huggingface.co/opencv/opencv_zoo/resolve/main/models/human_segmentation_pphumanseg/human_segmentation_pphumanseg_2023mar.onnx). Expected SHA-256: `552d8a984054e59b5d773d24b9b12022b22046ceb2bbc4c9aaeaceb36a9ddf24`.

## Validation

Before a public release, verify camera-disabled streaming without a model; camera-enabled startup and fallback; correct foreground in blur/removal; both output orientations; repeated break/camera shortcuts; camera disconnect and processor failure; and actual gaming frame time with each effect. AI mode does not guarantee 15 fps on every PC. No real webcam or GPU benchmark is provided by the standard build pipeline.

## Previous OBS companion design

The older OBS companion design relied on OBS scene-item visibility and a separately installed portrait segmentation filter. It is not required for the standalone native implementation above.
