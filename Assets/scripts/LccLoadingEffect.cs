// 加载进度显示 + VFX 揭示特效
// 参照 PortalPark 的 LoadingIndicator + LoadingCube + ModelViewerVfxCoordinator
//
// 流程：
// 1. 加载开始 → SetAlpha(0) 隐藏模型，显示旋转立方体 + "Loading ... X%" 文本
// 2. 轮询 LCCManager.GetLoadRatio() 更新进度
// 3. 进度 > 90% 且 onLoaded 已回调 → 额外等待数秒（GPU 上传缓冲）
// 4. 等待结束 → SetAlpha(1) 显示模型，TriggerVFX 触发环形扩散特效，隐藏 Indicator

using System.Collections;
using System.Collections.Generic;
using LCCCore;
using TMPro;
using UnityEngine;

public class LccLoadingEffect : MonoBehaviour
{
    [Header("引用")]
    [SerializeField] private LCCRenderer m_LccRenderer;

    [Header("Loading 显示")]
    [SerializeField] private float m_Distance = 1.5f;
    [SerializeField] private float m_HideRatio = 0.9f;
    [SerializeField] private float m_HideDelay = 5.0f;
    [SerializeField] private float m_PollInterval = 0.1f;
    [SerializeField] private float m_SmoothSpeed = 5f;
    [SerializeField] private float m_AngleDeadZone = 20f;
    [SerializeField] private string m_TextFormat = "Loading ... {0}%";

    [Header("立方体")]
    [SerializeField] private float m_CubeEdge = 0.08f;
    [SerializeField] private float m_CubeHeightOffset = 0.12f;
    [SerializeField] private float m_CycleDuration = 3f;
    [SerializeField] private Color m_CubeColor = new Color(0.4f, 0.75f, 1f, 0.85f);

    [Header("VFX 参数")]
    [SerializeField] private float m_VfxSpeed = 0.05f;
    [SerializeField] private float m_VfxRingWidth = 1.0f;
    [SerializeField] private float m_VfxMaxDistance = 60.0f;

    // Loading 根节点（SetActive 控制整体显隐）
    private GameObject m_Root;
    // 立方体层级：CubeRoot → Iso → Body
    private Transform m_CubeRoot;
    private Transform m_CubeBody;
    // Canvas + 文本
    private Transform m_CanvasTransform;
    private TMP_Text m_Text;

    private Mesh m_CubeMesh;
    private Material m_CubeMaterial;
    private TMP_FontAsset m_Font;

    private Transform m_CameraTransform;
    private Vector3 m_AnchorPos;
    private float m_LastHeadYaw;
    private float m_DisplayRatio;
    private int m_LastPercent;
    private bool m_LoadCompleted;
    private bool m_Cancelled;
    private Coroutine m_Coroutine;
    private float m_CubeTime;

    // 进度门控
    private float m_RatioAtLoad;
    private bool m_RatioArmed;
    private float m_ArmStartTime;
    private const float RATIO_ARM_TIMEOUT = 2f;

    // 等效 PortalPark 的 s_IsoRotation：CSS rotateX(-35.264) rotateY(-45)
    private static readonly Quaternion ISO_ROTATION =
        Quaternion.Euler(-35.264f, 0f, 0f) * Quaternion.Euler(0f, -45f, 0f);

    // cubic-bezier(.68, 0, .35, 1) 参数
    private static readonly Vector4 EASING = new Vector4(0.68f, 0f, 0.35f, 1f);

    #region Unity Lifecycle

    void Awake()
    {
        // 从场景已有 TMP 组件获取字体（运行时创建的 TMP 需要显式设置）
        var existingTMP = FindFirstObjectByType<TMP_Text>(FindObjectsInactive.Include);
        if (existingTMP != null) m_Font = existingTMP.font;

        BuildAll();
        m_Root.SetActive(false);
    }

    void Start()
    {
        if (m_LccRenderer != null)
        {
            m_LccRenderer.OnLoadStarted += OnLoadStarted;
            m_LccRenderer.OnSceneLoaded += OnSceneLoaded;
            m_LccRenderer.OnSceneUnloaded += OnSceneUnloaded;
        }
    }

    void OnDestroy()
    {
        if (m_LccRenderer != null)
        {
            m_LccRenderer.OnLoadStarted -= OnLoadStarted;
            m_LccRenderer.OnSceneLoaded -= OnSceneLoaded;
            m_LccRenderer.OnSceneUnloaded -= OnSceneUnloaded;
        }
        if (m_Root != null) Destroy(m_Root);
        if (m_CubeMesh != null) Destroy(m_CubeMesh);
        if (m_CubeMaterial != null) Destroy(m_CubeMaterial);
    }

    void Update()
    {
        if (m_Root == null || !m_Root.activeSelf || m_CubeBody == null) return;
        AnimateCubeTumble();
    }

    void LateUpdate()
    {
        if (m_Root == null || !m_Root.activeSelf) return;
        UpdateAnchorTracking();
        FaceCameraCanvas();
        FaceCameraCube();
    }

    #endregion

    #region Loading Flow

    private void OnLoadStarted()
    {
        m_CameraTransform = Camera.main != null ? Camera.main.transform : null;
        if (m_CameraTransform == null) return;

        var manager = m_LccRenderer.Manager;
        if (manager != null) manager.SetAlpha(0f);

        m_RatioAtLoad = manager != null ? manager.GetLoadRatio() : 0f;
        m_RatioArmed = false;
        m_ArmStartTime = Time.unscaledTime;
        m_DisplayRatio = 0f;
        m_LastPercent = -1;
        m_LoadCompleted = false;
        m_Cancelled = false;
        m_CubeTime = 0f;

        InitAnchor();
        m_Root.SetActive(true);
        UpdateText(0f);

        if (m_Coroutine != null) StopCoroutine(m_Coroutine);
        m_Coroutine = StartCoroutine(LoadingRoutine());
    }

    private void OnSceneLoaded()
    {
        m_LoadCompleted = true;
        // 数据上 GPU 后 SDK 可能重置 alpha，立即强制回 0
        var manager = m_LccRenderer != null ? m_LccRenderer.Manager : null;
        if (manager != null) manager.SetAlpha(0f);
    }

    private void OnSceneUnloaded()
    {
        m_Cancelled = true;
        HideLoading();
    }

    private IEnumerator LoadingRoutine()
    {
        var wait = new WaitForSeconds(m_PollInterval);

        while (!m_Cancelled)
        {
            float ratio = ReadRatio();
            m_DisplayRatio = Mathf.Max(m_DisplayRatio, ratio);
            UpdateText(m_DisplayRatio);
            if (ratio > m_HideRatio) break;
            yield return wait;
        }
        if (m_Cancelled) yield break;

        while (!m_LoadCompleted && !m_Cancelled)
            yield return wait;
        if (m_Cancelled) yield break;

        UpdateText(1f);

        float elapsed = 0f;
        while (elapsed < m_HideDelay && !m_Cancelled)
        {
            elapsed += Time.unscaledDeltaTime;
            yield return null;
        }
        if (m_Cancelled) yield break;

        RevealScene();
    }

    private void RevealScene()
    {
        HideLoading();

        var manager = m_LccRenderer.Manager;
        if (manager == null) return;

        manager.SetAlpha(1f);

        var vfxParams = new VFXParams
        {
            floatParams = new Dictionary<string, float>
            {
                { "speed", m_VfxSpeed },
                { "ringWidth", m_VfxRingWidth },
                { "maxDistance", m_VfxMaxDistance }
            }
        };
        manager.TriggerVFX(m_AnchorPos, 0, vfxParams);
    }

    private void HideLoading()
    {
        if (m_Coroutine != null) { StopCoroutine(m_Coroutine); m_Coroutine = null; }
        if (m_Root != null) m_Root.SetActive(false);
    }

    #endregion

    #region Progress

    private float ReadRatio()
    {
        var manager = m_LccRenderer != null ? m_LccRenderer.Manager : null;
        if (manager == null) return 0f;
        float raw = manager.GetLoadRatio();
        if (!m_RatioArmed)
        {
            if (Mathf.Abs(raw - m_RatioAtLoad) > 0.001f)
                m_RatioArmed = true;
            else if (Time.unscaledTime - m_ArmStartTime > RATIO_ARM_TIMEOUT)
                m_RatioArmed = true;
            else
                return 0f;
        }
        return raw;
    }

    private void UpdateText(float ratio)
    {
        int percent = Mathf.Clamp(Mathf.RoundToInt(ratio * 100f), 0, 100);
        if (percent == m_LastPercent) return;
        m_LastPercent = percent;
        if (m_Text != null) m_Text.text = string.Format(m_TextFormat, percent);
    }

    #endregion

    #region Pose — 位置跟随 + 朝向

    private void InitAnchor()
    {
        Vector3 fwd = HorizontalForward(m_CameraTransform);
        m_AnchorPos = m_CameraTransform.position + fwd * m_Distance;
        m_LastHeadYaw = GetHeadYaw();
        m_Root.transform.position = m_AnchorPos;
    }

    private void UpdateAnchorTracking()
    {
        if (m_CameraTransform == null) return;

        float headYaw = GetHeadYaw();
        float delta = Mathf.DeltaAngle(m_LastHeadYaw, headYaw);
        if (Mathf.Abs(delta) > m_AngleDeadZone)
            m_LastHeadYaw = headYaw - Mathf.Sign(delta) * m_AngleDeadZone;

        Vector3 fwd = Quaternion.Euler(0, m_LastHeadYaw, 0) * Vector3.forward;
        Vector3 target = m_CameraTransform.position + fwd * m_Distance;
        target.y = m_CameraTransform.position.y;

        float t = 1f - Mathf.Exp(-m_SmoothSpeed * Time.unscaledDeltaTime);
        m_AnchorPos = Vector3.Lerp(m_AnchorPos, target, t);
        m_Root.transform.position = m_AnchorPos;
    }

    // 世界空间 Canvas 的可读面在 -Z 侧（PortalPark 注释确认），
    // 所以让 +Z 朝背离相机方向 = LookRotation(canvasPos - camPos)
    private void FaceCameraCanvas()
    {
        if (m_CanvasTransform == null || m_CameraTransform == null) return;
        Vector3 away = m_CanvasTransform.position - m_CameraTransform.position;
        away.y = 0f;
        if (away.sqrMagnitude < 1e-6f) return;
        m_CanvasTransform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up);
    }

    // 立方体根节点：+Z 背离相机（isometric 视角用）
    private void FaceCameraCube()
    {
        if (m_CubeRoot == null || m_CameraTransform == null) return;
        Vector3 away = m_CubeRoot.position - m_CameraTransform.position;
        if (away.sqrMagnitude < 1e-6f) return;
        m_CubeRoot.rotation = Quaternion.LookRotation(away, m_CameraTransform.up);
    }

    private float GetHeadYaw()
    {
        Vector3 fwd = HorizontalForward(m_CameraTransform);
        return Mathf.Atan2(fwd.x, fwd.z) * Mathf.Rad2Deg;
    }

    private static Vector3 HorizontalForward(Transform t)
    {
        Vector3 fwd = Vector3.ProjectOnPlane(t.forward, Vector3.up);
        return fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
    }

    #endregion

    #region 立方体翻滚动画（移植自 PortalPark LoadingCube）

    private void AnimateCubeTumble()
    {
        float duration = Mathf.Max(m_CycleDuration, 0.01f);
        m_CubeTime = (m_CubeTime + Time.unscaledDeltaTime) % duration;

        // 三等分步进：X → Z → Y，每步 90°，前面的轴保持 90°，后面的保持 0°
        float p = m_CubeTime / duration * 3f;
        int step = Mathf.Min((int)p, 2);
        float angle = 90f * CubicBezier(p - step, EASING.x, EASING.y, EASING.z, EASING.w);

        float x = step == 0 ? angle : 90f;
        float z = step == 0 ? 0f : step == 1 ? angle : 90f;
        float y = step == 2 ? angle : 0f;

        m_CubeBody.localRotation = Quaternion.AngleAxis(-y, Vector3.up)
                                 * Quaternion.AngleAxis(-z, Vector3.forward)
                                 * Quaternion.AngleAxis(x, Vector3.right);
        m_CubeBody.localScale = Vector3.one * m_CubeEdge;
    }

    private static float CubicBezier(float x, float x1, float y1, float x2, float y2)
    {
        x = Mathf.Clamp01(x);
        float lo = 0f, hi = 1f, t = x;
        for (int i = 0; i < 20; i++)
        {
            t = (lo + hi) * 0.5f;
            if (BezierCurve(t, x1, x2) < x) lo = t; else hi = t;
        }
        return BezierCurve(t, y1, y2);
    }

    private static float BezierCurve(float t, float p1, float p2)
    {
        float u = 1f - t;
        return 3f * u * u * t * p1 + 3f * u * t * t * p2 + t * t * t;
    }

    #endregion

    #region 构建 UI 和 Mesh

    private void BuildAll()
    {
        m_Root = new GameObject("LCC_LoadingIndicator");
        m_Root.transform.SetParent(transform, false);

        BuildCube();
        BuildCanvas();
    }

    private void BuildCube()
    {
        // CubeRoot：在锚点上方，独立朝向（FaceCameraCube）
        var cubeRootGO = new GameObject("CubeRoot");
        cubeRootGO.transform.SetParent(m_Root.transform, false);
        cubeRootGO.transform.localPosition = new Vector3(0f, m_CubeHeightOffset, 0f);
        m_CubeRoot = cubeRootGO.transform;

        // Iso：等轴测旋转（静态）
        var isoGO = new GameObject("Iso");
        isoGO.transform.SetParent(cubeRootGO.transform, false);
        isoGO.transform.localRotation = ISO_ROTATION;

        // Body：翻滚动画 + mesh
        var bodyGO = new GameObject("Body");
        bodyGO.transform.SetParent(isoGO.transform, false);
        m_CubeBody = bodyGO.transform;

        m_CubeMesh = BuildCubeMesh();
        bodyGO.AddComponent<MeshFilter>().sharedMesh = m_CubeMesh;

        // 材质：优先 URP/Unlit，回退到 Sprites/Default
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) shader = Shader.Find("Sprites/Default");
        if (shader == null) shader = Shader.Find("UI/Default");
        m_CubeMaterial = new Material(shader);
        m_CubeMaterial.color = m_CubeColor;
        m_CubeMaterial.SetColor("_BaseColor", m_CubeColor);

        var mr = bodyGO.AddComponent<MeshRenderer>();
        mr.sharedMaterial = m_CubeMaterial;
        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        mr.receiveShadows = false;
    }

    private void BuildCanvas()
    {
        var canvasGO = new GameObject("LoadingCanvas");
        canvasGO.transform.SetParent(m_Root.transform, false);
        canvasGO.transform.localPosition = new Vector3(0f, -0.06f, 0f);
        m_CanvasTransform = canvasGO.transform;

        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = UnityEngine.RenderMode.WorldSpace;

        var rt = canvasGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(800, 120);
        rt.localScale = Vector3.one * 0.001f;

        // 禁用 raycaster 避免阻塞手柄射线
        var raycaster = canvasGO.GetComponent<UnityEngine.UI.GraphicRaycaster>();
        if (raycaster != null) raycaster.enabled = false;

        var textGO = new GameObject("LoadingText");
        textGO.transform.SetParent(canvasGO.transform, false);

        m_Text = textGO.AddComponent<TextMeshProUGUI>();
        if (m_Font != null) m_Text.font = m_Font;
        m_Text.text = "";
        m_Text.fontSize = 48;
        m_Text.alignment = TextAlignmentOptions.Center;
        m_Text.color = Color.white;
        m_Text.enableWordWrapping = false;
        m_Text.raycastTarget = false;

        var textRT = textGO.GetComponent<RectTransform>();
        textRT.anchorMin = Vector2.zero;
        textRT.anchorMax = Vector2.one;
        textRT.offsetMin = Vector2.zero;
        textRT.offsetMax = Vector2.zero;
    }

    private static Mesh BuildCubeMesh()
    {
        Vector3[] normals = { Vector3.forward, Vector3.back, Vector3.right, Vector3.left, Vector3.up, Vector3.down };
        var verts = new Vector3[24];
        var norms = new Vector3[24];
        var uvs = new Vector2[24];
        var tris = new int[36];

        for (int f = 0; f < 6; f++)
        {
            Vector3 n = normals[f];
            Vector3 up = Mathf.Abs(n.y) > 0.5f ? Vector3.forward : Vector3.up;
            Vector3 right = Vector3.Cross(up, n);
            int v = f * 4;
            verts[v + 0] = (n - right - up) * 0.5f;
            verts[v + 1] = (n + right - up) * 0.5f;
            verts[v + 2] = (n + right + up) * 0.5f;
            verts[v + 3] = (n - right + up) * 0.5f;
            uvs[v + 0] = new Vector2(0, 0);
            uvs[v + 1] = new Vector2(1, 0);
            uvs[v + 2] = new Vector2(1, 1);
            uvs[v + 3] = new Vector2(0, 1);
            for (int k = 0; k < 4; k++) norms[v + k] = n;
            int t = f * 6;
            tris[t + 0] = v; tris[t + 1] = v + 2; tris[t + 2] = v + 1;
            tris[t + 3] = v; tris[t + 4] = v + 3; tris[t + 5] = v + 2;
        }

        var mesh = new Mesh { name = "LoadingCube" };
        mesh.vertices = verts;
        mesh.normals = norms;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateBounds();
        return mesh;
    }

    #endregion
}
