using System;
using System.Collections.Generic;
using LCCCore;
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
        Debug.Log("LCC场景已卸载");
        OnSceneUnloaded?.Invoke();
    }

    private void onProgress(float v)
    {
        Debug.Log("progress:" + v);
    }

    private void onLoaded()
    {
        m_manager.SetStartLod(3);
        m_renderer.SetEnvironment(false);
        m_hasCollision = m_renderer.SetColliderEnable(true);
        Debug.Log($"Data loaded, collision: {m_hasCollision}");
        m_isLoaded = true;
        m_isLoading = false;
        OnSceneLoaded?.Invoke();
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
