using UnityEngine;

public class DeviceDetector : MonoBehaviour
{
    public XRDeviceType CurrentDevice { get; private set; } = XRDeviceType.Unknown;

    void Awake()
    {
        DetectDevice();
    }

    private void DetectDevice()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        string model = SystemInfo.deviceModel;
        Debug.Log($"[DeviceDetector] Current Android Device Model: {model}");

        // 识别 Meta Quest 系列
        if (model.ToLower().Contains("quest"))
        {
            if (model.ToLower().Contains("quest 3"))
            {
                CurrentDevice = XRDeviceType.MetaQuest3;
                Debug.Log("Detected: Meta Quest 3");
            }
            else
            {
                CurrentDevice = XRDeviceType.MetaQuestOther; // Quest 2, Pro, 3S 等
                Debug.Log($"Detected: Other Meta Quest Device ({model})");
            }
        }
        // 识别 PICO 系列
        else if (model.ToLower().Contains("pico"))
        {
            CurrentDevice = XRDeviceType.PicoDevice; 
            Debug.Log($"Detected: PICO Device ({model})");

            if (model.ToLower().Contains("pico swan"))
            {
                CurrentDevice = XRDeviceType.PicoSwan;
                Debug.Log("Detected: Pico swan");
            }
            else
            {
                CurrentDevice = XRDeviceType.PicoDevice; 
                Debug.Log($"Detected: Other Meta Quest Device ({model})");
            }
        }
        else
        {
            CurrentDevice = XRDeviceType.Unknown;
            Debug.LogWarning($"Unknown VR Device: {model}");
        }
#else
        // 编辑器串流或非Android平台测试
        Debug.Log("[DeviceDetector] Running in Editor or Non-Android Platform.");
#endif
    }

    public enum XRDeviceType
    {
        Unknown,
        PicoSwan,
        MetaQuest3,
        MetaQuestOther,
        PicoDevice
    }
}
