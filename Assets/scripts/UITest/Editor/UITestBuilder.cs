using TMPro;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using UnityEngine.XR.Interaction.Toolkit.UI;
using ByteDance.PICO.XR;

#pragma warning disable 618 // PXR_OverLay 已标记 Obsolete

// 一键搭建 UI 清晰度对比测试：
//   左：普通 World Space Canvas，走眼缓冲，受 RenderScale 影响
//   右：PXR Overlay 面板，Canvas -> uiCamera -> RT -> 合成层，可被射线交互
public static class UITestBuilder
{
    const string RootName = "UITest_Root";
    const string AssetDir = "Assets/UITest";
    const string RTPath = AssetDir + "/OverlayUI_RT.renderTexture";
    const string MatPath = AssetDir + "/OverlayUI_Preview.mat";
    const string TexDir = "Assets/Texture";

    // Canvas 尺寸（单位：canvas 像素）和缩放：800x500 * 0.001 = 0.8m x 0.5m
    const float CanvasW = 800, CanvasH = 500, CanvasScale = 0.001f;
    const int RTWidth = 1600; // 默认 2x 超采样
    const float PanelGap = 0.45f;

    static readonly string[] ImageNames = { "Button1", "Button2", "fish", "girl" };

    // 性能测试参数：按钮数量（图片按钮和文字按钮交替），以及是否显示眼缓冲 Canvas 作对照
    // 输入框测试占用下半部分，按钮保留两行
    const int ButtonCount = 12;
    const int GridColumns = 6;
    const bool EyeCanvasActive = false;

    [MenuItem("PicoSwan/UI Test/Build UI Test")]
    public static void Build()
    {
        RemoveRoot();
        if (!AssetDatabase.IsValidFolder(AssetDir)) AssetDatabase.CreateFolder("Assets", "UITest");

        var textures = LoadTextures();
        var rt = EnsureRT();
        var mat = EnsurePreviewMaterial(rt);
        var mainCam = Camera.main;

        var root = new GameObject(RootName);
        Undo.RegisterCreatedObjectUndo(root, "Build UI Test");
        PlaceInFrontOf(root.transform, mainCam);
        EnsureEventSystem();

        int uiLayer = LayerMask.NameToLayer("UI");

        // ---------- 左：眼缓冲 Canvas ----------
        var eyeCanvas = CreateCanvas("EyeBuffer_Canvas", root.transform, mainCam, 0);
        eyeCanvas.transform.localPosition = new Vector3(-PanelGap, 0, 0);
        var eyePanel = eyeCanvas.gameObject.AddComponent<UITestPanel>();
        eyePanel.panelName = "EyeBuffer";
        BuildContent(eyeCanvas.transform, eyePanel, textures, "Eye Buffer UI  (World Space Canvas)");
        // 不渲染时直接关掉整个对象：不绘制、不参与射线检测、不重建网格
        eyeCanvas.gameObject.SetActive(EyeCanvasActive);

        // ---------- 右：PXR Overlay 面板 ----------
        var ovRoot = new GameObject("Overlay_Panel");
        ovRoot.transform.SetParent(root.transform, false);
        ovRoot.transform.localPosition = new Vector3(PanelGap, 0, 0);

        var ovCanvas = CreateCanvas("Overlay_Canvas", ovRoot.transform, mainCam, uiLayer);
        var ovPanel = ovCanvas.gameObject.AddComponent<UITestPanel>();
        ovPanel.panelName = "Overlay";
        BuildContent(ovCanvas.transform, ovPanel, textures, "PXR Overlay UI  (Canvas -> RT -> Compositor)");
        var cursor = ovCanvas.gameObject.AddComponent<OverlayUICursor>();
        cursor.cursors = CreateCursors(ovCanvas.transform);

        var uiCam = CreateUICamera(ovRoot.transform, rt, uiLayer);
        var quad = CreateOverlayQuad(ovRoot.transform, rt, mat);

        var ovUI = ovRoot.AddComponent<OverlayUIPanel>();
        ovUI.uiCamera = uiCam;
        ovUI.canvas = ovCanvas;
        ovUI.previewRenderer = quad.GetComponent<Renderer>();
        ovUI.overlay = quad.GetComponent<PXR_OverLay>();
        ovPanel.overlayPanel = ovUI;

        // 编辑器里也让主相机不画 Overlay Canvas（运行时 OverlayUIPanel.Awake 还会再设一次）
        if (mainCam != null)
        {
            Undo.RecordObject(mainCam, "Exclude UI layer");
            mainCam.cullingMask &= ~(1 << uiLayer);
        }

        UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(root.scene);
        Selection.activeGameObject = root;
        Debug.Log("[UITestBuilder] UI test built.");
    }

    [MenuItem("PicoSwan/UI Test/Remove UI Test")]
    public static void Remove()
    {
        RemoveRoot();
        var mainCam = Camera.main;
        if (mainCam != null)
        {
            Undo.RecordObject(mainCam, "Restore UI layer");
            mainCam.cullingMask |= 1 << LayerMask.NameToLayer("UI");
        }
    }

    static void RemoveRoot()
    {
        var old = GameObject.Find(RootName);
        if (old != null) Undo.DestroyObjectImmediate(old);
    }

    // 放在 XR Origin 前方 1.5m、离地 1.4m，朝向与相机水平朝向一致
    static void PlaceInFrontOf(Transform t, Camera cam)
    {
        if (cam == null)
        {
            t.position = new Vector3(0, 1.4f, 1.5f);
            return;
        }
        var fwd = cam.transform.forward;
        fwd.y = 0;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        var p = cam.transform.position;
        p.y = cam.transform.root.position.y + 1.4f;
        t.position = p + fwd * 1.5f;
        t.rotation = Quaternion.LookRotation(fwd, Vector3.up);
    }

    // XRI 的 UI 交互需要 EventSystem + XRUIInputModule，场景里原来没有
    static void EnsureEventSystem()
    {
        if (Object.FindFirstObjectByType<EventSystem>() != null) return;
        var go = new GameObject("EventSystem", typeof(EventSystem), typeof(XRUIInputModule));
        Undo.RegisterCreatedObjectUndo(go, "Create EventSystem");
    }

    static RectTransform NewUI(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        return (RectTransform)go.transform;
    }

    static Canvas CreateCanvas(string name, Transform parent, Camera cam, int layer)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.layer = layer;
        go.transform.SetParent(parent, false);
        var canvas = go.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.WorldSpace;
        canvas.worldCamera = cam;
        var rect = (RectTransform)go.transform;
        rect.sizeDelta = new Vector2(CanvasW, CanvasH);
        rect.localScale = Vector3.one * CanvasScale;
        go.AddComponent<CanvasScaler>();
        go.AddComponent<TrackedDeviceGraphicRaycaster>();
        return canvas;
    }

    static TextMeshProUGUI CreateText(Transform parent, string name, string text, Vector2 pos, Vector2 size, float fontSize, Color color)
    {
        var rect = NewUI(name, parent);
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        var t = rect.gameObject.AddComponent<TextMeshProUGUI>();
        t.font = TMP_Settings.defaultFontAsset;
        t.text = text;
        t.fontSize = fontSize;
        t.color = color;
        t.alignment = TextAlignmentOptions.Center;
        t.raycastTarget = false;
        return t;
    }

    // 两个面板内容完全相同，只有渲染路径不同
    static void BuildContent(Transform canvas, UITestPanel panel, Texture2D[] textures, string title)
    {
        var bg = NewUI("Background", canvas);
        bg.anchorMin = Vector2.zero;
        bg.anchorMax = Vector2.one;
        bg.sizeDelta = Vector2.zero;
        // 不透明背景：RT 的 alpha 处处为 1，合成时不涉及半透明混合问题；同时让整块面板都能被射线命中
        bg.gameObject.AddComponent<Image>().color = new Color(0.08f, 0.1f, 0.14f, 1f);

        CreateText(canvas, "Title", title, new Vector2(0, 225), new Vector2(780, 40), 26, Color.white).fontStyle = FontStyles.Bold;

        CreateText(canvas, "SmallText",
            "<size=16>16px: The quick brown fox jumps over the lazy dog 0123456789</size>\n" +
            "<size=12>12px: The quick brown fox jumps over the lazy dog 0123456789</size>",
            new Vector2(0, 182), new Vector2(780, 44), 16, new Color(0.85f, 0.85f, 0.85f));

        // 按钮网格：偶数位是图片按钮（RawImage + 标签），奇数位是文字按钮（Sliced Image + TMP）
        int rows = (ButtonCount + GridColumns - 1) / GridColumns;
        const float pitchX = 130, pitchY = 62, cellW = 120, cellH = 54, gridTop = 130;
        for (int i = 0; i < ButtonCount; i++)
        {
            int col = i % GridColumns, row = i / GridColumns;
            var pos = new Vector2((col - (GridColumns - 1) * 0.5f) * pitchX, gridTop - row * pitchY);
            string id = $"#{i + 1:00}";
            if (i % 2 == 0)
            {
                int t = (i / 2) % textures.Length;
                id += " " + ImageNames[t];
                var btnRect = NewUI("Btn_" + id, canvas);
                btnRect.anchoredPosition = pos + new Vector2(0, 8);
                btnRect.sizeDelta = FitSize(textures[t], new Vector2(cellW, cellH - 16));
                var img = btnRect.gameObject.AddComponent<RawImage>();
                img.texture = textures[t];
                var btn = btnRect.gameObject.AddComponent<Button>();
                btn.targetGraphic = img;
                SetColors(btn);
                UnityEventTools.AddStringPersistentListener(btn.onClick, panel.OnButtonClicked, id);
                CreateText(canvas, "Label_" + id, id, pos + new Vector2(0, -cellH * 0.5f + 7), new Vector2(cellW, 16), 13, Color.white);
            }
            else
            {
                var btn = CreateTextButton(canvas, "Btn_" + id, "Button " + id, pos, new Vector2(cellW, cellH), 17);
                UnityEventTools.AddStringPersistentListener(btn.onClick, panel.OnButtonClicked, id);
            }
        }
        // 最后一行底边不能压到下方的输入框（顶边 y = 23）
        if (gridTop - (rows - 1) * pitchY - cellH * 0.5f < 25) Debug.LogWarning($"[UITestBuilder] {ButtonCount} buttons / {GridColumns} columns overflow the canvas");

        // 输入框：单行 + 多行，点击后由 TMP_InputField 调用 TouchScreenKeyboard.Open 调起系统键盘
        var labelColor = new Color(0.85f, 0.85f, 0.85f);
        CreateText(canvas, "Label_Input_Single", "Single line", new Vector2(-325, 0), new Vector2(120, 46), 18, labelColor);
        var single = CreateInputField(canvas, "Input_Single", "Click to type (single line)...", new Vector2(60, 0), new Vector2(640, 46), false);
        CreateText(canvas, "Label_Input_Multi", "Multi line", new Vector2(-325, -80), new Vector2(120, 90), 18, labelColor);
        var multi = CreateInputField(canvas, "Input_Multi", "Click to type (multi line)...", new Vector2(60, -80), new Vector2(640, 90), true);
        panel.inputFields = new[] { single, multi };
        panel.keyboardText = CreateText(canvas, "Keyboard", "Keyboard  -", new Vector2(0, -152), new Vector2(780, 22), 14, new Color(0.6f, 0.8f, 0.6f));

        panel.statusText = CreateText(canvas, "Status", "Point & click a button or input field", new Vector2(0, -190), new Vector2(780, 26), 18, new Color(1f, 0.85f, 0.3f));
        panel.infoText = CreateText(canvas, "Info", "", new Vector2(0, -222), new Vector2(780, 24), 14, new Color(0.6f, 0.7f, 0.8f));
    }

    static Button CreateTextButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, float fontSize)
    {
        var rect = NewUI(name, parent);
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        var img = rect.gameObject.AddComponent<Image>();
        img.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/UISprite.psd");
        img.type = Image.Type.Sliced;
        img.color = new Color(0.25f, 0.45f, 0.8f);
        var btn = rect.gameObject.AddComponent<Button>();
        btn.targetGraphic = img;
        SetColors(btn);
        CreateText(rect, "Text", label, Vector2.zero, rect.sizeDelta, fontSize, Color.white);
        return btn;
    }

    // 结构与 TMP_DefaultControls.CreateInputField 一致，但所有子物体都在父 Canvas 的层上（Overlay 面板要求 UI 层）
    static TMP_InputField CreateInputField(Transform parent, string name, string placeholder, Vector2 pos, Vector2 size, bool multiLine)
    {
        var rect = NewUI(name, parent);
        rect.anchoredPosition = pos;
        rect.sizeDelta = size;
        var img = rect.gameObject.AddComponent<Image>();
        img.sprite = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/InputFieldBackground.psd");
        img.type = Image.Type.Sliced;

        var area = NewUI("Text Area", rect);
        area.anchorMin = Vector2.zero;
        area.anchorMax = Vector2.one;
        area.offsetMin = new Vector2(10, 6);
        area.offsetMax = new Vector2(-10, -7);
        area.gameObject.AddComponent<RectMask2D>().padding = new Vector4(-8, -5, -8, -5);

        var ph = CreateInputText(area, "Placeholder", placeholder, multiLine);
        ph.fontStyle = FontStyles.Italic;
        ph.color = new Color(0.2f, 0.2f, 0.2f, 0.5f);
        var text = CreateInputText(area, "Text", "", multiLine);

        var field = rect.gameObject.AddComponent<TMP_InputField>();
        field.textViewport = area;
        field.textComponent = text;
        field.placeholder = ph;
        field.fontAsset = text.font;
        field.pointSize = 22;
        field.richText = false;
        field.lineType = multiLine ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
        field.caretWidth = 2;
        SetColors(field);
        // shouldHideMobileInput / shouldHideSoftKeyboard 保持默认 false：需要弹出系统键盘
        // （编辑器里这两个属性的 setter 会强制写 true，所以这里不去设置）
        return field;
    }

    static TextMeshProUGUI CreateInputText(RectTransform area, string name, string text, bool multiLine)
    {
        var t = CreateText(area, name, text, Vector2.zero, Vector2.zero, 22, new Color(0.1f, 0.1f, 0.1f));
        var r = t.rectTransform;
        r.anchorMin = Vector2.zero;
        r.anchorMax = Vector2.one;
        r.offsetMin = Vector2.zero;
        r.offsetMax = Vector2.zero;
        t.alignment = multiLine ? TextAlignmentOptions.TopLeft : TextAlignmentOptions.Left;
        t.textWrappingMode = multiLine ? TextWrappingModes.Normal : TextWrappingModes.NoWrap;
        t.extraPadding = true;
        return t;
    }

    // 悬停变色明显一些，方便在 Overlay 面板上确认 RT 每帧都在刷新
    static void SetColors(Selectable btn)
    {
        var c = btn.colors;
        c.normalColor = Color.white;
        c.highlightedColor = new Color(1f, 0.9f, 0.5f);
        c.pressedColor = new Color(1f, 0.6f, 0.2f);
        c.selectedColor = Color.white;
        c.fadeDuration = 0.05f;
        btn.colors = c;
    }

    // 按原图宽高比放进 box（导入时非 2 的幂图片会被缩放成 2 的幂，所以取源图尺寸）
    static Vector2 FitSize(Texture tex, Vector2 box)
    {
        if (tex == null) return box;
        float w = tex.width, h = tex.height;
        if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(tex)) is TextureImporter imp)
        {
            imp.GetSourceTextureWidthAndHeight(out int sw, out int sh);
            w = sw;
            h = sh;
        }
        float s = Mathf.Min(box.x / w, box.y / h);
        return new Vector2(w * s, h * s);
    }

    static RectTransform[] CreateCursors(Transform canvas)
    {
        var knob = AssetDatabase.GetBuiltinExtraResource<Sprite>("UI/Skin/Knob.psd");
        var result = new RectTransform[2];
        for (int i = 0; i < result.Length; i++)
        {
            var rect = NewUI("Cursor_" + i, canvas);
            rect.sizeDelta = new Vector2(18, 18);
            var img = rect.gameObject.AddComponent<Image>();
            img.sprite = knob;
            img.color = new Color(1f, 0.85f, 0.2f, 1f);
            img.raycastTarget = false;
            rect.gameObject.SetActive(false);
            result[i] = rect;
        }
        return result;
    }

    // 正交相机正对 Canvas，视口刚好框住整个 Canvas；只渲染 UI 层到 RT
    static Camera CreateUICamera(Transform parent, RenderTexture rt, int layer)
    {
        var go = new GameObject("UI_Camera");
        go.transform.SetParent(parent, false);
        go.transform.localPosition = new Vector3(0, 0, -1f);
        var cam = go.AddComponent<Camera>();
        cam.orthographic = true;
        cam.orthographicSize = CanvasH * CanvasScale * 0.5f;
        cam.nearClipPlane = 0.5f;
        cam.farClipPlane = 1.5f;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0, 0, 0, 0);
        cam.cullingMask = 1 << layer;
        cam.targetTexture = rt;
        cam.depth = -10;
        cam.allowHDR = false;
        cam.useOcclusionCulling = false;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = false;
        data.renderShadows = false;
        data.antialiasing = AntialiasingMode.None;
        data.allowXRRendering = false;
        data.requiresColorOption = CameraOverrideOption.Off;
        data.requiresDepthOption = CameraOverrideOption.Off;
        return cam;
    }

    // 合成层的位置/大小取自这个 Quad 的 Transform；它的 MeshRenderer 只在编辑器里用于预览
    static GameObject CreateOverlayQuad(Transform parent, RenderTexture rt, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = "Overlay_Quad";
        Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        // 稍微靠后一点，避免和 Canvas 在 Scene 视图里 Z-fighting
        go.transform.localPosition = new Vector3(0, 0, 0.002f);
        go.transform.localScale = new Vector3(CanvasW * CanvasScale, CanvasH * CanvasScale, 1);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;

        var ov = go.AddComponent<PXR_OverLay>();
        ov.overlayType = PXR_OverLay.OverlayType.Overlay;
        ov.overlayShape = PXR_OverLay.OverlayShape.Quad;
        ov.textureType = PXR_OverLay.TextureType.DynamicTexture;
        ov.isExternalAndroidSurface = false;
        ov.isDynamic = true; // UI 有悬停/点击变化，每帧拷贝 RT
        ov.layerTextures = new Texture[] { rt, rt };
        return go;
    }

    static RenderTexture EnsureRT()
    {
        var rt = AssetDatabase.LoadAssetAtPath<RenderTexture>(RTPath);
        if (rt != null) return rt;
        int h = Mathf.RoundToInt(RTWidth * CanvasH / CanvasW);
        // D24S8：UI 的 Mask 组件需要 stencil；4x MSAA 用于图片边缘
        rt = new RenderTexture(RTWidth, h, GraphicsFormat.R8G8B8A8_SRGB, GraphicsFormat.D24_UNorm_S8_UInt)
        {
            name = "OverlayUI_RT",
            antiAliasing = 4,
        };
        AssetDatabase.CreateAsset(rt, RTPath);
        return rt;
    }

    static Material EnsurePreviewMaterial(RenderTexture rt)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(MatPath);
        if (mat == null)
        {
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            AssetDatabase.CreateAsset(mat, MatPath);
        }
        mat.mainTexture = rt;
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static Texture2D[] LoadTextures()
    {
        var result = new Texture2D[ImageNames.Length];
        for (int i = 0; i < ImageNames.Length; i++)
        {
            result[i] = AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{ImageNames[i]}.jpeg");
            if (result[i] == null) Debug.LogWarning($"[UITestBuilder] Missing texture {TexDir}/{ImageNames[i]}.jpeg");
        }
        return result;
    }
}
