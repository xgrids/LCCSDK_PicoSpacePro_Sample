using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

// 测试面板：按钮点击反馈，并实时显示眼缓冲尺寸 / RenderScale / Overlay RT 尺寸
// 点击任意按钮加载LCC场景；右手柄B按钮卸载场景并返回UI
public class UITestPanel : MonoBehaviour
{
    public string panelName;
    public TMP_Text statusText;
    public TMP_Text infoText;
    [Tooltip("只有 Overlay 面板需要赋值")]
    public OverlayUIPanel overlayPanel;
    [Tooltip("输入框测试：监听选中/输入/结束/系统键盘状态事件")]
    public TMP_InputField[] inputFields;
    [Tooltip("显示系统键盘状态")]
    public TMP_Text keyboardText;
    [Tooltip("LCC渲染器，点击按钮时调用 LoadScene")]
    public LCCRenderer lccRenderer;
    [Tooltip("加载LCC场景时隐藏/卸载时显示的UI根节点")]
    public GameObject uiPanelRoot;

    private int m_Clicks;
    private float m_NextInfo;
    private float m_LastInfoTime;
    private int m_LastInfoFrame;

    void Start()
    {
        // 注册LCC场景加载/卸载回调
        if (lccRenderer != null)
        {
            lccRenderer.OnSceneLoaded += OnLCCSceneLoaded;
            lccRenderer.OnSceneUnloaded += OnLCCSceneUnloaded;
        }

        if (inputFields == null) return;
        foreach (var f in inputFields)
        {
            if (f == null) continue;
            var field = f;
            string n = field.name;
            field.onSelect.AddListener(_ => Log($"{n} select   kbSupported={TouchScreenKeyboard.isSupported}"));
            // 回显校验：状态栏同步显示当前文本，和输入框自身显示做对照
            field.onValueChanged.AddListener(v => Log($"{n} value: \"{v}\""));
            field.onEndEdit.AddListener(v => Log($"{n} endEdit: \"{v}\""));
            field.onDeselect.AddListener(_ => Log($"{n} deselect"));
            field.onTouchScreenKeyboardStatusChanged.AddListener(s => Log($"{n} keyboard status: {s}"));
        }
    }

    void OnDestroy()
    {
        if (lccRenderer != null)
        {
            lccRenderer.OnSceneLoaded -= OnLCCSceneLoaded;
            lccRenderer.OnSceneUnloaded -= OnLCCSceneUnloaded;
        }
    }

    void Log(string msg)
    {
        if (statusText != null) statusText.text = $"[{panelName}] {msg}";
        Debug.Log($"[UITestPanel] {panelName} {msg}");
    }

    // 系统键盘可能导致应用失焦，记录下来便于排查
    void OnApplicationFocus(bool focus)
    {
        Debug.Log($"[UITestPanel] OnApplicationFocus {focus}");
    }

    public void OnButtonClicked(string id)
    {
        m_Clicks++;
        if (statusText != null) statusText.text = $"[{panelName}] Clicked: {id}   (total {m_Clicks})";
        Debug.Log($"[UITestPanel] {panelName} clicked {id}");

        // 点击任意按钮时立即隐藏UI面板并加载LCC场景
        if (lccRenderer != null && !lccRenderer.IsLoaded && !lccRenderer.IsLoading)
        {
            HideUI();
            lccRenderer.LoadScene();
        }
    }

    private void OnLCCSceneLoaded()
    {
        Debug.Log("[UITestPanel] LCC场景加载完成");
    }

    private void OnLCCSceneUnloaded()
    {
        Debug.Log("[UITestPanel] LCC场景已卸载，显示UI");
        ShowUI();
    }

    private void HideUI()
    {
        // 禁用整个 Overlay_Panel（Canvas + Camera + Quad + PXR_OverLay 一起关掉）
        // enableSubmitLayer 在部分 PXR SDK 版本上无效，直接 SetActive 最可靠
        if (overlayPanel != null)
            overlayPanel.gameObject.SetActive(false);
    }

    private void ShowUI()
    {
        if (overlayPanel != null)
            overlayPanel.gameObject.SetActive(true);
    }

    // 注意：直接修改 URP Asset，编辑器里运行时改动会保留在资源上
    public void SetRenderScale(float scale)
    {
        var asset = UniversalRenderPipeline.asset;
        if (asset != null) asset.renderScale = scale;
        OnButtonClicked($"RenderScale {scale:0.00}");
    }

    public void SetOverlayResolution(int width)
    {
        if (overlayPanel != null) overlayPanel.SetResolution(width);
        OnButtonClicked($"Overlay RT {width}");
    }

    void Update()
    {
        if (infoText == null || Time.unscaledTime < m_NextInfo) return;
        m_NextInfo = Time.unscaledTime + 0.5f;

        var asset = UniversalRenderPipeline.asset;
        // 帧时间用于对比不同按钮数量下的开销
        float dt = (Time.unscaledTime - m_LastInfoTime) / Mathf.Max(1, Time.frameCount - m_LastInfoFrame);
        m_LastInfoTime = Time.unscaledTime;
        m_LastInfoFrame = Time.frameCount;
        string info = $"{dt * 1000f:0.0} ms ({1f / Mathf.Max(dt, 1e-4f):0} fps)   Eye RT:{XRSettings.eyeTextureWidth}x{XRSettings.eyeTextureHeight}   RenderScale: {(asset != null ? asset.renderScale : 0f):0.00}";
        var rt = overlayPanel != null && overlayPanel.uiCamera != null ? overlayPanel.uiCamera.targetTexture : null;
        if (rt != null) info += $"   Overlay RT: {rt.width}x{rt.height}";
        infoText.text = info;

        if (keyboardText != null)
        {
            // isInPlaceEditingAllowed 为 true 时 TMP 不会调起软键盘，只接收按键事件
            string kb = $"Keyboard  supported:{TouchScreenKeyboard.isSupported}  visible:{TouchScreenKeyboard.visible}  inPlace:{TouchScreenKeyboard.isInPlaceEditingAllowed}";
            var area = TouchScreenKeyboard.area;
            if (area.width > 0) kb += $"  area:{area.width:0}x{area.height:0}";
            keyboardText.text = kb;
        }
    }
}
