using System;
using System.Collections.Generic;
using LCCCore;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR;

public class LCCRenderer : MonoBehaviour
{
    public LCCManager m_manager;
    public string m_FilePath;

    private LCCCore.Renderer m_renderer;
    private bool m_isLoaded;
    private bool m_isLoading;
    private bool m_hasCollision;

    // 场景加载开始/完成/卸载事件
    public event Action OnLoadStarted;
    public event Action OnSceneLoaded;
    public event Action OnSceneUnloaded;

    public bool IsLoaded => m_isLoaded;
    public bool IsLoading => m_isLoading;
    public bool HasCollision => m_hasCollision;
    public LCCManager Manager => m_manager;

    private InputDevice m_RightController;
    private bool m_BButtonPrev;

    // 退出场景时恢复 XR Origin 位置和朝向
    private XROrigin m_XROrigin;
    private Vector3 m_SavedOriginPos;
    private Quaternion m_SavedOriginRot;

    void Start()
    {
#if UNITY_EDITOR
        m_manager.SetPlatformType(PlatformType.PC);
        ((UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline).renderScale = 1.0f;
#else
        ((UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline).renderScale = 0.6f;
        m_manager.SetPlatformType(PlatformType.PicoSP);
#endif
        m_renderer = m_manager.GetRender(this.gameObject.transform);
        m_XROrigin = FindFirstObjectByType<XROrigin>();
    }

    void Update()
    {
        if (!m_isLoaded) return;

#if UNITY_EDITOR
        // 编辑器中用 Escape 键模拟右手柄B按钮
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            UnloadScene();
            return;
        }
#endif
        CheckBButton();
    }

    /// <summary>
    /// 加载LCC场景，供外部（如 UITestPanel）调用
    /// </summary>
    public void LoadScene()
    {
        if (m_renderer == null || m_isLoaded || m_isLoading) return;
        m_isLoading = true;

        // 保存 XR Origin 位置和朝向，退出时恢复
        if (m_XROrigin != null)
        {
            m_SavedOriginPos = m_XROrigin.transform.position;
            m_SavedOriginRot = m_XROrigin.transform.rotation;
        }

        OnLoadStarted?.Invoke();

        string path;
#if UNITY_EDITOR
        path = m_FilePath;
#else
        path = $"{Application.persistentDataPath}/LccData/meta.lcc2";
#endif
        m_renderer.Load(path, onProgress, onLoaded, onLoadError);
    }

    /// <summary>
    /// 卸载LCC场景，释放已加载数据（Renderer实例保留可重用）
    /// </summary>
    public void UnloadScene()
    {
        if (m_renderer == null || !m_isLoaded) return;
        m_renderer.Unload();
        m_isLoaded = false;
        m_hasCollision = false;

        // 恢复 XR Origin 到加载前的位置和朝向
        if (m_XROrigin != null)
            m_XROrigin.transform.SetPositionAndRotation(m_SavedOriginPos, m_SavedOriginRot);

        Debug.Log("LCC场景已卸载，XR Origin 已恢复");
        SafeInvoke(OnSceneUnloaded);
    }

    // 逐个调用委托，单个 handler 异常不阻塞后续 handler
    private static void SafeInvoke(Action action)
    {
        if (action == null) return;
        foreach (var d in action.GetInvocationList())
        {
            try { ((Action)d).Invoke(); }
            catch (System.Exception e) { Debug.LogException(e); }
        }
    }

    private void onProgress(float v)
    {
        Debug.Log("progress:" + v);
    }

    private void onLoaded()
    {
        // 根据场景 meta 信息动态选择起始 LOD（目标：80万~160万 splats）
        int startLod = CalculateStartLod();
        m_manager.SetStartLod(startLod);

        m_renderer.SetEnvironment(false);
        m_hasCollision = m_renderer.SetColliderEnable(true);
        Debug.Log($"Data loaded, startLod: {startLod}, collision: {m_hasCollision}");
        m_isLoaded = true;
        m_isLoading = false;
        OnSceneLoaded?.Invoke();
    }

    // PICO Space Pro 渲染能力约 80 万 splats，目标范围 80万~160万
    private const int LOD_UPPER = 1600000;

    private int CalculateStartLod()
    {
        SplatMeta meta;
        if (!m_renderer.GetMeta(out meta) || meta.totalLevels <= 0)
            return 0;

        // 从最高精度往下找，第一个不超过设备上限的层级
        for (int i = 0; i < meta.totalLevels; i++)
        {
            if (meta.lodSplats[i] <= LOD_UPPER)
            {
                Debug.Log($"[LCCRenderer] LOD{i} selected: {meta.lodSplats[i]} splats (totalLevels: {meta.totalLevels})");
                return i;
            }
        }

        // 所有层级都超过上限，使用最低精度
        int last = meta.totalLevels - 1;
        Debug.Log($"[LCCRenderer] All LODs exceed {LOD_UPPER}, fallback to LOD{last}: {meta.lodSplats[last]} splats");
        return last;
    }

    private void onLoadError(string error)
    {
        Debug.LogError($"LCC加载失败: {error}");
        m_isLoading = false;
    }

    // 检测右手柄B按钮（secondaryButton）按下
    private void CheckBButton()
    {
        if (!m_RightController.isValid)
        {
            var devices = new List<InputDevice>();
            InputDevices.GetDevicesWithCharacteristics(
                InputDeviceCharacteristics.Right | InputDeviceCharacteristics.Controller,
                devices);
            if (devices.Count > 0) m_RightController = devices[0];
        }

        if (!m_RightController.isValid) return;

        bool pressed;
        if (m_RightController.TryGetFeatureValue(CommonUsages.secondaryButton, out pressed))
        {
            if (pressed && !m_BButtonPrev)
            {
                Debug.Log("[LCCRenderer] 右手柄B按钮按下，卸载LCC场景");
                UnloadScene();
            }
            m_BButtonPrev = pressed;
        }
    }
}
