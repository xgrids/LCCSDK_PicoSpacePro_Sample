# LCCSDK PICO Space Pro 示例工程

基于 Unity 和 XGRIDS LCC SDK 的 3D Gaussian Splatting（3DGS）场景渲染示例，运行在 **PICO Space Pro**（内部代号 Swan）头显设备上，支持设备端本地渲染（非串流）。

## 效果展示

| 场景选择 UI 面板 | 3DGS 场景渲染 + 传送 |
|---|---|
| ![UI 面板](images/01.jpeg) | ![3DGS 场景](images/02.jpeg) |

## 工程简介

本工程演示了如何在 PICO Space Pro 头显上加载和浏览 LCC 格式的 3DGS 场景。核心功能包括：

- **UI 场景选择面板** — 6 个按钮，点击任意按钮加载 LCC 场景
- **加载进度与 VFX 特效** — 加载过程中显示 "Loading ... X%"；加载完成后模型淡入并播放环形扩散 VFX 特效（`LCCManager.TriggerVFX`）
- **LCC 场景渲染** — 通过 LCC SDK 加载 `.lcc2` 格式的 3DGS 数据并渲染
- **传送移动** — 抛物线弧形传送，使用 `LCCManager.RaycastMesh` 对 3DGS 场景进行碰撞检测（无需 Unity Collider）
- **场景卸载与返回** — 在 LCC 场景中按右手柄 **B 按钮** 卸载场景，返回 UI 面板
- **Overlay UI** — 基于 PXR_Overlay 的合成层 UI，清晰度独立于眼缓冲 RenderScale

### 技术栈

| 项目 | 版本 |
|---|---|
| Unity | 6000.0.69f1 |
| URP | 17.0.4 |
| LCC SDK (`com.xgrids.lccsdk`) | v2.4.1 |
| PICO Unity SDK (`com.bytedance.pico.xr`) | Git 引用 |
| 目标平台 | Android / IL2CPP / ARM64 |
| 最低 Android SDK | 29 |
| Application ID | `com.xgrids.PicoSwan` |

### 工程结构

```
Assets/
├── Scenes/
│   └── SampleScene.unity          # 唯一场景
├── scripts/
│   ├── LCCRenderer.cs             # LCC 场景加载/卸载，B 按钮检测
│   ├── LccTeleportInteractor.cs   # 抛物线传送，基于 LCCManager.RaycastMesh 碰撞
│   ├── LccLoadingEffect.cs        # 加载进度 UI + VFX 揭示特效
│   ├── DeviceDetector.cs          # 头显设备类型识别
│   └── UITest/
│       ├── UITestPanel.cs         # UI 面板逻辑，按钮点击触发加载
│       ├── OverlayUIPanel.cs      # PXR_Overlay UI 管理（RT 创建、RenderScale 隔离）
│       └── OverlayUICursor.cs     # Overlay Canvas 手柄光标
├── Settings/
│   └── Mobile_RPAsset.asset       # URP 渲染管线配置
├── UITest/
│   └── OverlayUI_RT.renderTexture # UI 渲染目标纹理（1100×900）
└── Texture/
    └── 01~06.png                  # 按钮贴图
```

## 使用说明

### 环境准备

1. 安装 **Unity 6000.0.69f1**（通过 Unity Hub）
2. 获取 **LCC SDK**，放置到本地目录。打开 `Packages/manifest.json`，将 `com.xgrids.lccsdk` 的路径修改为你本地的 SDK 目录：
   ```json
   "com.xgrids.lccsdk": "file:你的本地路径/LCCSDK(v2.4.1)"
   ```
3. 用 Unity Hub 打开本工程，等待包管理器自动拉取依赖

> - LCC SDK 文档：https://docs.xgrids.cn/zh-cn/07-plugin-sdk/02-unity/latest/10-picosp-dev-guide.html
> - LCC Unity SDK 下载：https://www.xgrids.cn/support/download/lcc-for-unity?version=6.x

### 准备 LCC 数据

从以下地址下载测试场景数据：https://developer.xgrids.cn/#/download?page=sampledata

> 由于 PICO Space Pro 端侧渲染能力有限，为保证体验，请使用室内场景数据，如：Room Tour、Conference Hall、Apartment、Office Showroom 等小型数据。

设备端运行时从 `persistentDataPath` 读取场景数据：

```bash
# 将 LCC 数据文件推送到设备
adb push meta.lcc2 /sdcard/Android/data/com.xgrids.PicoSwan/files/LccData/meta.lcc2
```

编辑器中运行时，通过 Inspector 中 LCCRenderer 组件的 `m_FilePath` 字段指定本地 `.lcc2` 文件路径。

### 构建与安装

1. Unity 菜单 **File → Build Profiles**，选择 Android 平台
2. 点击 **Build** 生成 APK（输出至 `Build/picoSwan.apk`）
3. 安装到设备：
   ```bash
   adb install -r Build/picoSwan.apk
   ```

### 操作流程

1. 启动应用 → 显示 UI 面板（6 个场景按钮）
2. 点击任意按钮 → UI 隐藏，眼前出现 **"Loading ... X%"** 加载进度文本
3. 进度达到 90% 并等待数秒 GPU 缓冲后，场景淡入并播放 **环形扩散 VFX** 特效
4. **传送移动**：推摇杆显示抛物线弧线，落点为有效地面（绿色弧线，坡度 ≤ 35°）时松开摇杆即可传送
5. 按右手柄 **B 按钮** → 卸载当前场景，UI 面板重新显示
6. 可反复选择加载不同场景

### 编辑器调试

- 在编辑器中运行时，平台类型自动设为 `PC`，RenderScale 设为 `1.0`
- 按 **Escape** 键可模拟右手柄 B 按钮的卸载操作
- 查看设备日志：
  ```bash
  adb logcat -s Unity
  ```

## 注意事项

### LCC SDK 依赖

LCC SDK (`com.xgrids.lccsdk`) 以本地路径引用，**不包含在本仓库中**。使用前必须：
- 单独获取 SDK 包
- 修改 `Packages/manifest.json` 中的路径指向本地 SDK 目录

### LCC 数据文件

`.lcc2` 场景数据文件体积较大，不包含在仓库中。运行前需手动推送到设备的 `persistentDataPath/LccData/` 目录。

### 签名配置

本工程的 Android 签名密钥 (`user.keystore`) 已从版本控制中移除。构建时需要：
- 在工程根目录放置自己的 `user.keystore` 文件
- 在 Unity 的 **Player Settings → Publishing Settings** 中配置签名信息

### 渲染配置

- 设备端 URP RenderScale 默认为 **0.6**（`LCCRenderer.Start()` 中设置）
- Overlay UI 使用独立 RenderScale（默认 1.0），不受眼缓冲 RenderScale 影响
- LCC 渲染器的 Transform 需要 `Rotation.x = -90`、`Scale.x = -1`（LCC 数据为 Z-up 右手坐标系）

### XR 配置

- 当前立体渲染模式为 **MultiPass**（`PXR_Settings.asset` 中 `stereoRenderingModeAndroid: 0`）
- XR Loader 仅启用 `PXR_Loader`（Android），`OpenXRLoader` 未激活
- Standalone 平台无 XR Loader 配置

### 传送移动

- 传送使用 `LCCManager.RaycastMesh` 而非 Unity Physics — 3DGS 场景没有 Unity Collider
- `LccTeleportInteractor` 挂载在左右手的 Teleport Interactor 上，复用 XRI 的抛物线参数
- 碰撞网格在加载完成后自动启用（`Renderer.SetColliderEnable(true)`）
- 有效落点最大坡度为 35°，墙面和天花板不可传送
- `XRInteractorLineVisual` 运行时被关闭，由自定义脚本绘制有效/无效颜色的弧线

### 加载特效与 VFX

- 加载过程中模型不可见（`SetAlpha(0)`），眼前显示世界空间 "Loading ... X%" 文本并跟随视线
- 进度通过 `LCCManager.GetLoadRatio()` 轮询，带门控机制处理 SDK 全局计数器不重置的问题
- 进度超过 90% 且 `onComplete` 回调后，额外等待 5 秒确保 GPU 上传完成
- 等待结束后 `SetAlpha(1)` 显示模型，`LCCManager.TriggerVFX` 播放从加载指示器位置扩散的环形特效

### 场景加载行为

- `LCCRenderer.LoadScene()` 有防重入保护，加载中或已加载状态下不会重复触发
- `Renderer.Unload()` 释放 GPU 数据但保留实例，支持 Load → Unload → Load 循环复用
- 加载完成后默认关闭环境 Splat（`SetEnvironment(false)`），起始 LOD 设为 3
