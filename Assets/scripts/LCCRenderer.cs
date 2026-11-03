using LCCCore;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class LCCRenderer : MonoBehaviour
{
    public LCCManager m_manager;
    public string m_FilePath;

    private LCCCore.Renderer m_renderer;

    void Start()
    {
#if UNITY_EDITOR
        m_manager.SetPlatformType(PlatformType.PC);  
        ((UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline).renderScale = 0.5f;
        m_renderer = m_manager.GetRender(this.gameObject.transform);
        m_renderer.Load(m_FilePath, onProgress, onLoaded);
        

#else
        ((UniversalRenderPipelineAsset)GraphicsSettings.defaultRenderPipeline).renderScale = 0.55f;
        m_manager.SetPlatformType(PlatformType.PicoSwan);       
        m_renderer = m_manager.GetRender(this.gameObject.transform);
        m_renderer.Load($"{Application.persistentDataPath}/LccData/meta.lcc2", onProgress, onLoaded);
#endif

    }


    private void onProgress(float v)
    {
        Debug.Log("progress:" + v);
    }
    private void onLoaded()
    {
        //m_manager.SetMaxRenderSplats(50);
        m_manager.SetStartLod(3);
        m_renderer.SetEnvironment(false);
        Debug.Log("Data loaded");
    }
}
