using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using ByteDance.PICO.XR;

#pragma warning disable 618 // PXR_OverLay 已标记 Obsolete，这里按测试需要继续使用

// 可交互的 PXR Overlay UI 面板
// - Canvas 放在单独的层上，主相机不渲染它；uiCamera 只渲染这一层到 RT
// - PXR_OverLay 把 RT 交给合成器显示，清晰度取决于 RT 分辨率，与眼缓冲的 RenderScale 无关
// - 射线检测由 Canvas 上的 TrackedDeviceGraphicRaycaster 完成，它只看 Canvas 的几何，
//   与 Canvas 是否被主相机渲染无关，所以合成层面板同样可以被手柄射线点中
[ExecuteAlways]
public class OverlayUIPanel : MonoBehaviour
{
    public Camera uiCamera;
    public Canvas canvas;
    [Tooltip("编辑器预览用的 Quad，设备上 PXR_OverLay 会自动关闭它的 MeshRenderer")]
    public Renderer previewRenderer;
    public PXR_OverLay overlay;
    [Tooltip("uiCamera 渲染时临时使用的 RenderScale，渲染完立刻还原")]
    public float uiRenderScale = 1f;

    private float m_SavedRenderScale = -1f;
    private RenderTexture m_RuntimeRT;

    void Awake()
    {
        if (!Application.isPlaying || canvas == null) return;
        // 主相机不渲染 Overlay Canvas，避免它在眼缓冲里以低分辨率再画一遍
        var main = Camera.main;
        if (main != null) main.cullingMask &= ~(1 << canvas.gameObject.layer);

        // 资源文件形式的 RT 在 Play 模式下会被编辑器每帧释放，帧末读到的是空纹理。
        // 换成运行时创建的同规格 RT；必须在 PXR_OverLay.Start 读取 layerTextures 尺寸之前完成
        var src = uiCamera != null ? uiCamera.targetTexture : null;
        if (src == null) return;
        var rt = CreateRT(src.width, src.height, src.antiAliasing);
        ApplyRT(rt, false);
        m_RuntimeRT = rt;
    }

    static RenderTexture CreateRT(int width, int height, int antiAliasing)
    {
        var rt = new RenderTexture(width, height, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.D24_UNorm_S8_UInt)
        {
            name = $"OverlayUI_RT_{width}",
            antiAliasing = antiAliasing,
        };
        rt.Create();
        return rt;
    }

    // layerCreated=false 时合成层还没创建，只改 layerTextures，由 PXR_OverLay.Start 按它创建
    void ApplyRT(RenderTexture rt, bool layerCreated)
    {
        uiCamera.targetTexture = rt;
        if (previewRenderer != null) previewRenderer.material.mainTexture = rt;
        if (overlay == null) return;
#if UNITY_ANDROID && !UNITY_EDITOR
        if (layerCreated)
        {
            overlay.SetTexture(rt, true);
            return;
        }
#endif
        overlay.layerTextures[0] = rt;
        overlay.layerTextures[1] = rt;
    }

    void OnEnable()
    {
        RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
        RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
    }

    void OnDisable()
    {
        RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
        RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
        RestoreRenderScale();
    }

    // URP 在 BeginCameraRendering 之后才读取 renderScale 创建相机数据，所以这里改的值只作用于 uiCamera
    void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (cam != uiCamera) return;
        var asset = UniversalRenderPipeline.asset;
        if (asset == null) return;
        m_SavedRenderScale = asset.renderScale;
        asset.renderScale = uiRenderScale;
    }

    void OnEndCameraRendering(ScriptableRenderContext context, Camera cam)
    {
        if (cam == uiCamera) RestoreRenderScale();
    }

    void RestoreRenderScale()
    {
        if (m_SavedRenderScale < 0f) return;
        var asset = UniversalRenderPipeline.asset;
        if (asset != null) asset.renderScale = m_SavedRenderScale;
        // URP 初始化每个相机时都会调用 XRSystem.SetRenderScale，uiCamera 把它设成了 1.0。
        // 必须马上改回去，否则接下来的 XR 眼缓冲会按 1.0 分配，RenderScale=0.55 就失效了
        XRSystem.SetRenderScale(m_SavedRenderScale);
        m_SavedRenderScale = -1f;
    }

    // 运行时切换 RT 分辨率（传入宽度，高度按 Canvas 比例计算），用于在设备上对比清晰度和开销
    public void SetResolution(int width)
    {
        if (uiCamera == null || canvas == null) return;
        var size = ((RectTransform)canvas.transform).rect.size;
        int height = Mathf.RoundToInt(width * size.y / size.x);
        var old = uiCamera.targetTexture;
        var rt = CreateRT(width, height, old != null ? old.antiAliasing : 1);
        ApplyRT(rt, true);
        if (m_RuntimeRT != null)
        {
            m_RuntimeRT.Release();
            Destroy(m_RuntimeRT);
        }
        m_RuntimeRT = rt;
    }

    void OnDestroy()
    {
        if (m_RuntimeRT == null) return;
        m_RuntimeRT.Release();
        Destroy(m_RuntimeRT);
    }
}
