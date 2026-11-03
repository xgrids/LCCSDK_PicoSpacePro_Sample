using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit.UI;

// 合成层画在眼缓冲之上，手柄射线靠近面板的那一段会被 Overlay 盖住看不见。
// 所以把光标直接画进 Overlay 的 Canvas（随 Canvas 一起渲染进 RT），用来指示命中点。
[RequireComponent(typeof(Canvas))]
public class OverlayUICursor : MonoBehaviour
{
    [Tooltip("光标对象，最多同时显示这么多个（左右手各一个）")]
    public RectTransform[] cursors;

    private RectTransform m_CanvasRect;
    private readonly List<IUIInteractor> m_Interactors = new List<IUIInteractor>();
    private float m_NextScan;

    void Awake()
    {
        m_CanvasRect = (RectTransform)transform;
        foreach (var c in cursors)
            if (c != null) c.gameObject.SetActive(false);
    }

    void LateUpdate()
    {
        if (m_Interactors.Count == 0 && Time.unscaledTime >= m_NextScan)
        {
            m_NextScan = Time.unscaledTime + 1f;
            foreach (var mb in FindObjectsByType<MonoBehaviour>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (mb is IUIInteractor ui) m_Interactors.Add(ui);
        }

        int used = 0;
        foreach (var interactor in m_Interactors)
        {
            if (used >= cursors.Length) break;
            if (!(interactor is Behaviour b) || b == null || !b.isActiveAndEnabled) continue;
            if (!interactor.TryGetUIModel(out var model)) continue;
            var hit = model.currentRaycast;
            if (!hit.isValid || hit.gameObject == null || !hit.gameObject.transform.IsChildOf(transform)) continue;

            var cursor = cursors[used++];
            Vector3 local = m_CanvasRect.InverseTransformPoint(hit.worldPosition);
            cursor.localPosition = new Vector3(local.x, local.y, 0f);
            cursor.gameObject.SetActive(true);
        }

        for (int i = used; i < cursors.Length; i++)
            if (cursors[i] != null && cursors[i].gameObject.activeSelf) cursors[i].gameObject.SetActive(false);
    }
}
