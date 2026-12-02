// 加载进度显示 + VFX 揭示特效
// 改编自 PortalPark 的 LoadingIndicator + ModelViewerVfxCoordinator
//
// 流程：
// 1. 加载开始 → SetAlpha(0) 隐藏模型，显示 "Loading ... X%" 文本
// 2. 轮询 LCCManager.GetLoadRatio() 更新进度
// 3. 进度 > 90% 且 onLoaded 已回调 → 额外等待数秒（GPU 上传缓冲）
// 4. 等待结束 → SetAlpha(1) 显示模型，TriggerVFX 触发环形扩散特效，隐藏文本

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
    [Tooltip("Loading 文本距离相机的距离（米）")]
    [SerializeField] private float m_Distance = 1.5f;
    [Tooltip("进度达到此比例后开始隐藏倒计时")]
    [SerializeField] private float m_HideRatio = 0.9f;
    [Tooltip("超过 HideRatio 后额外等待秒数（确保 GPU 上传完成）")]
    [SerializeField] private float m_HideDelay = 5.0f;
    [Tooltip("进度轮询间隔（秒）")]
    [SerializeField] private float m_PollInterval = 0.1f;
    [Tooltip("文本跟随相机的平滑速度")]
    [SerializeField] private float m_SmoothSpeed = 5f;
    [Tooltip("转头多少度后文本开始跟随")]
    [SerializeField] private float m_AngleDeadZone = 20f;
    [Tooltip("文本格式，{0} 为百分比数字")]
    [SerializeField] private string m_TextFormat = "Loading ... {0}%";

    [Header("VFX 参数")]
    [SerializeField] private float m_VfxSpeed = 0.05f;
    [SerializeField] private float m_VfxRingWidth = 1.0f;
    [SerializeField] private float m_VfxMaxDistance = 60.0f;

    private GameObject m_LoadingGO;
    private GameObject m_Cube;
    private TMP_Text m_Text;
    private Transform m_CameraTransform;
    private Vector3 m_AnchorPos;
    private Quaternion m_AnchorRot;
    private float m_LastHeadYaw;
    private float m_DisplayRatio;
    private int m_LastPercent;
    private bool m_LoadCompleted;
    private bool m_Cancelled;
    private Coroutine m_Coroutine;

    // 进度门控：SDK 的 GetLoadRatio 是全局计数器，Unload 后不重置
    private float m_RatioAtLoad;
    private bool m_RatioArmed;
    private float m_ArmStartTime;
    private const float RATIO_ARM_TIMEOUT = 2f;

    void Awake()
    {
        CreateLoadingUI();
        m_LoadingGO.SetActive(false);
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
        if (m_LoadingGO != null)
            Destroy(m_LoadingGO);
    }

    void LateUpdate()
    {
        if (m_LoadingGO == null || !m_LoadingGO.activeSelf) return;
        UpdatePose();
        // 旋转立方体
        if (m_Cube != null)
            m_Cube.transform.Rotate(new Vector3(30f, 90f, 15f) * Time.deltaTime, Space.Self);
    }

    #region Loading Flow

    private void OnLoadStarted()
    {
        m_CameraTransform = Camera.main != null ? Camera.main.transform : null;
        if (m_CameraTransform == null) return;

        // 隐藏模型（加载期间不可见，等 VFX 揭示）
        var manager = m_LccRenderer.Manager;
        if (manager != null) manager.SetAlpha(0f);

        // 初始化进度门控
        m_RatioAtLoad = manager != null ? manager.GetLoadRatio() : 0f;
        m_RatioArmed = false;
        m_ArmStartTime = Time.time;
        m_DisplayRatio = 0f;
        m_LastPercent = -1;
        m_LoadCompleted = false;
        m_Cancelled = false;

        // 定位在相机正前方
        InitAnchor();

        // 显示 Loading 文本
        m_LoadingGO.SetActive(true);
        UpdateText(0f);

        if (m_Coroutine != null) StopCoroutine(m_Coroutine);
        m_Coroutine = StartCoroutine(LoadingRoutine());
    }

    private void OnSceneLoaded()
    {
        m_LoadCompleted = true;
        // 数据上 GPU 后 SDK 可能重置 alpha，立即强制回 0，确保 indicator 消失前场景不可见
        var manager = m_LccRenderer != null ? m_LccRenderer.Manager : null;
        if (manager != null) manager.SetAlpha(0f);
    }

    private void OnSceneUnloaded()
    {
        m_Cancelled = true;
        HideLoading();
        // Unload 后数据已释放，不需要也不应该再调 SetAlpha
    }

    private IEnumerator LoadingRoutine()
    {
        var wait = new WaitForSeconds(m_PollInterval);

        // 轮询进度直到超过阈值
        while (!m_Cancelled)
        {
            float ratio = ReadRatio();
            m_DisplayRatio = Mathf.Max(m_DisplayRatio, ratio);
            UpdateText(m_DisplayRatio);

            if (ratio > m_HideRatio) break;
            yield return wait;
        }

        if (m_Cancelled) yield break;

        // 等待 onLoaded 回调（数据上传到 GPU 完成）
        while (!m_LoadCompleted && !m_Cancelled)
            yield return wait;

        if (m_Cancelled) yield break;

        // 显示 100%
        UpdateText(1f);

        // 额外等待（确保 GPU 数据完全就绪）
        float elapsed = 0f;
        while (elapsed < m_HideDelay && !m_Cancelled)
        {
            elapsed += Time.deltaTime;
            yield return null;
        }

        if (m_Cancelled) yield break;

        RevealScene();
    }

    private void RevealScene()
    {
        // 隐藏 Loading 文本
        HideLoading();

        var manager = m_LccRenderer.Manager;
        if (manager == null) return;

        // 显示模型
        manager.SetAlpha(1f);

        // 触发环形扩散 VFX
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
        Debug.Log("[LccLoadingEffect] VFX 已触发");
    }

    private void HideLoading()
    {
        if (m_Coroutine != null)
        {
            StopCoroutine(m_Coroutine);
            m_Coroutine = null;
        }
        if (m_LoadingGO != null)
            m_LoadingGO.SetActive(false);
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
            // 等计数器开始变化后才认为是本次加载的进度
            if (Mathf.Abs(raw - m_RatioAtLoad) > 0.001f)
                m_RatioArmed = true;
            else if (Time.time - m_ArmStartTime > RATIO_ARM_TIMEOUT)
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
        if (m_Text != null)
            m_Text.text = string.Format(m_TextFormat, percent);
    }

    #endregion

    #region Pose — Loading 文本跟随相机视线

    private void InitAnchor()
    {
        Vector3 forward = Vector3.ProjectOnPlane(m_CameraTransform.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f) forward = Vector3.forward;
        forward.Normalize();

        m_AnchorPos = m_CameraTransform.position + forward * m_Distance;
        m_AnchorRot = Quaternion.LookRotation(forward, Vector3.up);
        m_LastHeadYaw = GetHeadYaw();

        ApplyPose(m_AnchorPos, m_AnchorRot);
    }

    private void UpdatePose()
    {
        if (m_CameraTransform == null) return;

        float headYaw = GetHeadYaw();
        float delta = Mathf.DeltaAngle(m_LastHeadYaw, headYaw);

        if (Mathf.Abs(delta) > m_AngleDeadZone)
            m_LastHeadYaw = headYaw - Mathf.Sign(delta) * m_AngleDeadZone;

        Vector3 forward = Quaternion.Euler(0, m_LastHeadYaw, 0) * Vector3.forward;
        Vector3 targetPos = m_CameraTransform.position + forward * m_Distance;
        targetPos.y = m_CameraTransform.position.y;
        Quaternion targetRot = Quaternion.LookRotation(forward, Vector3.up);

        float t = 1f - Mathf.Exp(-m_SmoothSpeed * Time.deltaTime);
        m_AnchorPos = Vector3.Lerp(m_AnchorPos, targetPos, t);
        m_AnchorRot = Quaternion.Slerp(m_AnchorRot, targetRot, t);

        ApplyPose(m_AnchorPos, m_AnchorRot);
    }

    private void ApplyPose(Vector3 pos, Quaternion rot)
    {
        if (m_LoadingGO == null) return;
        m_LoadingGO.transform.SetPositionAndRotation(pos, rot);
    }

    private float GetHeadYaw()
    {
        Vector3 forward = Vector3.ProjectOnPlane(m_CameraTransform.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.001f) return 0f;
        return Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
    }

    #endregion

    #region UI 创建

    private void CreateLoadingUI()
    {
        m_LoadingGO = new GameObject("LCC_LoadingIndicator");
        m_LoadingGO.transform.SetParent(transform, false);

        // 旋转立方体（位于锚点上方）
        m_Cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
        m_Cube.name = "LoadingCube";
        m_Cube.transform.SetParent(m_LoadingGO.transform, false);
        m_Cube.transform.localPosition = new Vector3(0f, 0.1f, 0f);
        m_Cube.transform.localScale = Vector3.one * 0.06f;
        m_Cube.transform.localRotation = Quaternion.Euler(45f, 45f, 0f);
        var col = m_Cube.GetComponent<Collider>();
        if (col != null) Destroy(col);
        var cubeRenderer = m_Cube.GetComponent<MeshRenderer>();
        if (cubeRenderer != null)
        {
            var mat = new Material(cubeRenderer.sharedMaterial);
            mat.color = new Color(0.4f, 0.75f, 1f);
            cubeRenderer.material = mat;
        }

        // 世界空间 Canvas（位于锚点下方）
        var canvasGO = new GameObject("LoadingCanvas");
        canvasGO.transform.SetParent(m_LoadingGO.transform, false);
        canvasGO.transform.localPosition = new Vector3(0f, -0.08f, 0f);

        var canvas = canvasGO.AddComponent<Canvas>();
        canvas.renderMode = UnityEngine.RenderMode.WorldSpace;

        var rt = canvasGO.GetComponent<RectTransform>();
        rt.sizeDelta = new Vector2(800, 120);
        rt.localScale = Vector3.one * 0.001f;

        // TMP 文本
        var textGO = new GameObject("LoadingText");
        textGO.transform.SetParent(canvasGO.transform, false);

        m_Text = textGO.AddComponent<TextMeshProUGUI>();
        m_Text.text = "";
        m_Text.fontSize = 56;
        m_Text.alignment = TextAlignmentOptions.Center;
        m_Text.color = Color.white;
        m_Text.enableWordWrapping = false;

        var textRT = textGO.GetComponent<RectTransform>();
        textRT.anchorMin = Vector2.zero;
        textRT.anchorMax = Vector2.one;
        textRT.offsetMin = Vector2.zero;
        textRT.offsetMax = Vector2.zero;
    }

    #endregion
}
