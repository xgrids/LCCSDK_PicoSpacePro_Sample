# LCCSDK PICO Space Pro Sample

A Unity sample project demonstrating 3D Gaussian Splatting (3DGS) scene rendering on the **PICO Space Pro** headset using the XGRIDS LCC SDK. Scenes are rendered locally on-device (not streamed).

[中文文档](README_cn.md)

## Overview

This project shows how to load and view LCC-format 3DGS scenes on the PICO Space Pro headset. Key features:

- **Scene Selection UI** — 6 buttons; tap any button to load an LCC scene
- **LCC Scene Rendering** — loads and renders `.lcc2` 3DGS data via the LCC SDK
- **Scene Unload & Return** — press the right controller **B button** to unload the scene and return to the UI panel
- **Overlay UI** — compositor-layer UI via PXR_Overlay, with resolution independent of the eye buffer RenderScale

### Tech Stack

| Component | Version |
|---|---|
| Unity | 6000.0.69f1 |
| URP | 17.0.4 |
| LCC SDK (`com.xgrids.lccsdk`) | v2.4.1 |
| PICO Unity SDK (`com.bytedance.pico.xr`) | Git ref |
| Target Platform | Android / IL2CPP / ARM64 |
| Min Android SDK | 29 |
| Application ID | `com.xgrids.PicoSwan` |

### Project Structure

```
Assets/
├── Scenes/
│   └── SampleScene.unity          # Single scene
├── scripts/
│   ├── LCCRenderer.cs             # LCC scene load/unload, B button detection
│   ├── DeviceDetector.cs          # Headset device type detection
│   └── UITest/
│       ├── UITestPanel.cs         # UI panel logic, button press triggers loading
│       ├── OverlayUIPanel.cs      # PXR_Overlay UI management (RT creation, RenderScale isolation)
│       └── OverlayUICursor.cs     # Overlay Canvas controller cursor
├── Settings/
│   └── Mobile_RPAsset.asset       # URP render pipeline config
├── UITest/
│   └── OverlayUI_RT.renderTexture # UI render target (1100×900)
└── Texture/
    └── 01~06.png                  # Button textures
```

## Getting Started

### Prerequisites

1. Install **Unity 6000.0.69f1** (via Unity Hub)
2. Download the **LCC SDK** and place it in a local directory. Open `Packages/manifest.json` and update the `com.xgrids.lccsdk` path to point to your local SDK directory:
   ```json
   "com.xgrids.lccsdk": "file:your/local/path/LCCSDK(v2.4.1)"
   ```
3. Open the project in Unity Hub and wait for the Package Manager to resolve dependencies

> - LCC SDK Documentation: https://docs.xgrids.com/en-us/07-plugin-sdk/02-unity/latest/10-picosp-dev-guide.html
> - LCC Unity SDK Download: https://www.xgrids.com/intl/support/download/lcc-for-unity?version=6.x

### Prepare LCC Data

Download sample scene data from: https://developer.xgrids.com/#/download?page=sampledata

> Due to the limited on-device rendering capability of PICO Space Pro, use indoor scene data for the best experience, such as: Room Tour, Conference Hall, Apartment, Office Showroom, and other small-scale datasets.

The device build reads scene data from `persistentDataPath`:

```bash
# Push the LCC data file to the device
adb push meta.lcc2 /sdcard/Android/data/com.xgrids.PicoSwan/files/LccData/meta.lcc2
```

When running in the Editor, set the local `.lcc2` file path in the `m_FilePath` field of the LCCRenderer component in the Inspector.

### Build & Install

1. In Unity, go to **File → Build Profiles** and select the Android platform
2. Click **Build** to generate the APK (output: `Build/picoSwan.apk`)
3. Install on device:
   ```bash
   adb install -r Build/picoSwan.apk
   ```

### Usage

1. Launch the app → the UI panel with 6 scene buttons is displayed
2. Tap any button → LCC scene begins loading; UI hides automatically when loading completes
3. Browse the 3DGS scene
4. Press the right controller **B button** → the scene unloads and the UI panel reappears
5. Repeat to load different scenes

### Editor Debugging

- In the Editor, the platform type is set to `PC` and RenderScale is set to `1.0`
- Press **Escape** to simulate the right controller B button (unload scene)
- View device logs:
  ```bash
  adb logcat -s Unity
  ```

## Important Notes

### LCC SDK Dependency

The LCC SDK (`com.xgrids.lccsdk`) is referenced by local path and is **not included in this repository**. Before use:
- Obtain the SDK package separately
- Update the path in `Packages/manifest.json` to point to your local SDK directory

### LCC Data Files

`.lcc2` scene data files are large and not included in the repository. They must be manually pushed to the device's `persistentDataPath/LccData/` directory before running.

### Signing Configuration

The Android signing keystore (`user.keystore`) has been removed from version control. To build:
- Place your own `user.keystore` file in the project root
- Configure signing details in Unity under **Player Settings → Publishing Settings**

### Rendering Configuration

- Device URP RenderScale defaults to **0.6** (set in `LCCRenderer.Start()`)
- Overlay UI uses an independent RenderScale (default 1.0), unaffected by the eye buffer RenderScale
- The LCC renderer's Transform requires `Rotation.x = -90` and `Scale.x = -1` (LCC data uses a Z-up right-handed coordinate system)

### XR Configuration

- Stereo rendering mode is set to **MultiPass** (`stereoRenderingModeAndroid: 0` in `PXR_Settings.asset`)
- Only `PXR_Loader` is enabled for Android; `OpenXRLoader` is not active
- Standalone platform has no XR Loader configured

### Scene Loading Behavior

- `LCCRenderer.LoadScene()` has re-entrancy protection — it will not trigger again while loading or already loaded
- `Renderer.Unload()` releases GPU data but preserves the instance, supporting Load → Unload → Load reuse cycles
- After loading, environment splats are disabled (`SetEnvironment(false)`) and the starting LOD is set to 3
