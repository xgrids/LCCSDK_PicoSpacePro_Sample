using TMPro;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

// 测试面板：按钮点击反馈，并实时显示眼缓冲尺寸 / RenderScale / Overlay RT 尺寸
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

    private int m_Clicks;
    private float m_NextInfo;
    private float m_LastInfoTime;
    private int m_LastInfoFrame;

    void Start()
    {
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
