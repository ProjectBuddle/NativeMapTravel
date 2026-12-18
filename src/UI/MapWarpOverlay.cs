using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using NativeMapTravel.Discovery;
using NativeMapTravel.Guards;
using NativeMapTravel.Input;
using TMProOld;
using UnityEngine;
using UnityEngine.UI;

namespace NativeMapTravel.UI;

internal sealed class MapWarpOverlay
{
    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;

    private static readonly FieldInfo? PaneListTitleTextField = AccessTools.Field(typeof(InventoryPaneList), "currentPaneText");
    private static readonly FieldInfo? MapManagerKeyTextField = AccessTools.Field(typeof(InventoryMapManager), "keyText");

    private static readonly Color BoneWhite = new(0.95f, 0.92f, 0.86f, 0.98f);
    private static readonly Color IdleReticleColor = new(0.95f, 0.92f, 0.86f, 0.28f);
    private static readonly Color HoldArcColor = new(0.98f, 0.95f, 0.89f, 0.98f);
    private static readonly Color BlockedColor = new(0.84f, 0.36f, 0.38f, 0.92f);
    private static readonly Color ShadowColor = new(0.04f, 0.03f, 0.05f, 0.82f);

    private GameObject? _root;
    private RectTransform? _canvasRect;

    // Subtle idle center indicator shown only when panning empty map space (never over hovered pins).
    private RectTransform? _idleReticleRect;
    private Image? _idleReticleImage;

    // Bottom-edge horizontal row below the map: [Native Button Prompt + Radial Hold Ring] [Destination Name]
    private GameObject? _bottomBarRoot;
    private RectTransform? _promptContainerRect;
    private LayoutElement? _promptLayoutElement;
    private Image? _buttonImage;
    private Image? _holdArcImage;
    private TextMeshProUGUI? _buttonSymbolTmp;
    private Text? _buttonSymbolFallback;

    private TextMeshProUGUI? _labelTmp;
    private Text? _labelFallback;

    private TMP_FontAsset? _headerFont;
    private Material? _headerMaterial;
    private Color _headerColor = BoneWhite;
    private FontStyles _headerFontStyle = FontStyles.Normal;
    private float _headerCharacterSpacing;
    private float _headerFontSize = 44f;

    private TMP_FontAsset? _keyFont;
    private Material? _keyMaterial;

    private Sprite? _ringSprite;
    private Sprite? _arcSprite;
    private Font? _fallbackFont;
    private bool _boundNativeAssets;

    public void BindNativeAssets(InventoryMapManager? mapManager)
    {
        if (_boundNativeAssets && _headerFont != null)
        {
            return;
        }

        if (mapManager == null)
        {
            return;
        }

        var paneList = mapManager.GetComponentInParent<InventoryPaneList>();
        var titleTmp = paneList != null ? PaneListTitleTextField?.GetValue(paneList) as TextMeshPro : null;
        if (titleTmp != null && titleTmp.font != null)
        {
            _headerFont = titleTmp.font;
            _headerMaterial = titleTmp.fontSharedMaterial;
            _headerColor = titleTmp.color.a > 0.1f ? titleTmp.color : BoneWhite;
            _headerFontStyle = titleTmp.fontStyle;
            _headerCharacterSpacing = titleTmp.characterSpacing;
            _headerFontSize = ComputeReferenceFontSize(titleTmp);
            _boundNativeAssets = true;
        }

        var keyText = MapManagerKeyTextField?.GetValue(mapManager) as TMP_Text;
        if (keyText != null && keyText.font != null)
        {
            _keyFont = keyText.font;
            _keyMaterial = keyText.fontSharedMaterial;
            if (_headerFont == null)
            {
                _headerFont = keyText.font;
                _headerMaterial = keyText.fontSharedMaterial;
                _boundNativeAssets = true;
            }
        }

        if (_keyFont == null)
        {
            _keyFont = _headerFont;
            _keyMaterial = _headerMaterial;
        }

        ApplyNativeAssetsToWidgets();
    }

    public void EnsureCreated()
    {
        if (_root != null)
        {
            return;
        }

        _fallbackFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                        ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
        _ringSprite = BuildRingSprite(64, 24f, 29f);
        _arcSprite = BuildRingSprite(96, 38f, 45f);

        _root = new GameObject("NativeMapTravel_Overlay");
        Object.DontDestroyOnLoad(_root);

        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 520;

        var scaler = _root.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(ReferenceWidth, ReferenceHeight);
        scaler.matchWidthOrHeight = 0.5f;

        _canvasRect = _root.GetComponent<RectTransform>();

        BuildIdleReticle(_root.transform);
        BuildBottomEdgeBar(_root.transform);

        ApplyNativeAssetsToWidgets();
        Hide();
    }

    public void UpdateView(
        bool showReticle,
        Vector2 reticleScreenPos,
        WarpTarget? hoveredTarget,
        Vector2 pinScreenPos,
        EligibilityResult eligibility,
        PromptGlyphInfo glyph,
        float holdProgress)
    {
        EnsureCreated();
        if (_root == null || _canvasRect == null)
        {
            return;
        }

        if (!_root.activeSelf)
        {
            _root.SetActive(true);
        }

        bool hasTarget = hoveredTarget != null;

        // Never draw any icon on top of a hovered bench pin.
        if (_idleReticleRect != null && _idleReticleImage != null)
        {
            bool showIdle = showReticle && !hasTarget;
            _idleReticleRect.gameObject.SetActive(showIdle);
            if (showIdle)
            {
                _idleReticleRect.anchoredPosition = ScreenToCanvasPos(reticleScreenPos);
            }
        }

        if (_bottomBarRoot == null)
        {
            return;
        }

        if (!hasTarget || hoveredTarget == null)
        {
            _bottomBarRoot.SetActive(false);
            return;
        }

        _bottomBarRoot.SetActive(true);

        UpdateNativeButtonPrompt(eligibility.Allowed, glyph, holdProgress);

        string display = eligibility.Allowed
            ? hoveredTarget.DisplayName
            : (string.IsNullOrEmpty(eligibility.Reason) ? "Cannot warp here" : eligibility.Reason);
        Color textColor = eligibility.Allowed ? _headerColor : BlockedColor;
        SetLabelText(display, textColor);
    }

    public void Hide()
    {
        if (_root != null && _root.activeSelf)
        {
            _root.SetActive(false);
        }
    }

    public void Dispose()
    {
        if (_root != null)
        {
            Object.Destroy(_root);
            _root = null;
        }

        DestroyGeneratedSprite(ref _ringSprite);
        DestroyGeneratedSprite(ref _arcSprite);
    }

    private void UpdateNativeButtonPrompt(bool show, PromptGlyphInfo glyph, float holdProgress)
    {
        if (_promptContainerRect == null || _buttonImage == null || _holdArcImage == null || _promptLayoutElement == null)
        {
            return;
        }

        bool visible = show && glyph.NativeSprite != null;
        _promptContainerRect.gameObject.SetActive(visible);
        if (!visible)
        {
            return;
        }

        _buttonImage.sprite = glyph.NativeSprite;
        _buttonImage.color = BoneWhite;

        Vector2 size = glyph.SkinType switch
        {
            ButtonSkinType.WIDE => new Vector2(74f, 38f),
            ButtonSkinType.BLANK => new Vector2(64f, 36f),
            ButtonSkinType.SQUARE => new Vector2(42f, 42f),
            _ => new Vector2(42f, 42f)
        };

        _promptContainerRect.sizeDelta = size;
        _promptLayoutElement.preferredWidth = size.x;
        _promptLayoutElement.preferredHeight = size.y;

        float scale = 1f + Mathf.Clamp01(holdProgress) * 0.08f;
        _promptContainerRect.localScale = new Vector3(scale, scale, 1f);

        bool showArc = holdProgress > 0.005f;
        _holdArcImage.enabled = showArc;
        _holdArcImage.fillAmount = Mathf.Clamp01(holdProgress);

        SetSymbolText(glyph.NativeSymbol ?? string.Empty, glyph.SkinType);
    }

    private void BuildIdleReticle(Transform parent)
    {
        var go = new GameObject("IdleCenterReticle", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        _idleReticleRect = go.GetComponent<RectTransform>();
        _idleReticleRect.anchorMin = new Vector2(0.5f, 0.5f);
        _idleReticleRect.anchorMax = new Vector2(0.5f, 0.5f);
        _idleReticleRect.sizeDelta = new Vector2(14f, 14f);

        _idleReticleImage = go.GetComponent<Image>();
        _idleReticleImage.sprite = _ringSprite;
        _idleReticleImage.color = IdleReticleColor;
        _idleReticleImage.raycastTarget = false;
    }

    private void BuildBottomEdgeBar(Transform parent)
    {
        _bottomBarRoot = new GameObject("BottomEdgePrompt", typeof(RectTransform), typeof(HorizontalLayoutGroup), typeof(ContentSizeFitter));
        _bottomBarRoot.transform.SetParent(parent, false);

        var barRect = _bottomBarRoot.GetComponent<RectTransform>();
        barRect.anchorMin = new Vector2(0.5f, 0f);
        barRect.anchorMax = new Vector2(0.5f, 0f);
        barRect.pivot = new Vector2(0.5f, 0f);
        barRect.anchoredPosition = new Vector2(0f, 18f);

        var hLayout = _bottomBarRoot.GetComponent<HorizontalLayoutGroup>();
        hLayout.spacing = 14f;
        hLayout.childAlignment = TextAnchor.MiddleCenter;
        hLayout.childControlWidth = false;
        hLayout.childControlHeight = false;
        hLayout.childForceExpandWidth = false;
        hLayout.childForceExpandHeight = false;

        var fitter = _bottomBarRoot.GetComponent<ContentSizeFitter>();
        fitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        // Native button prompt container
        var promptGo = new GameObject("NativeButtonPrompt", typeof(RectTransform), typeof(LayoutElement));
        promptGo.transform.SetParent(_bottomBarRoot.transform, false);
        _promptContainerRect = promptGo.GetComponent<RectTransform>();
        _promptContainerRect.sizeDelta = new Vector2(42f, 42f);
        _promptLayoutElement = promptGo.GetComponent<LayoutElement>();
        _promptLayoutElement.preferredWidth = 42f;
        _promptLayoutElement.preferredHeight = 42f;

        var btnImgGo = new GameObject("ButtonSprite", typeof(RectTransform), typeof(Image));
        btnImgGo.transform.SetParent(promptGo.transform, false);
        StretchFill(btnImgGo.GetComponent<RectTransform>(), 0f, 0f);
        _buttonImage = btnImgGo.GetComponent<Image>();
        _buttonImage.preserveAspect = true;
        _buttonImage.raycastTarget = false;

        var arcGo = new GameObject("HoldArc", typeof(RectTransform), typeof(Image));
        arcGo.transform.SetParent(promptGo.transform, false);
        var arcRect = arcGo.GetComponent<RectTransform>();
        arcRect.anchorMin = new Vector2(0.5f, 0.5f);
        arcRect.anchorMax = new Vector2(0.5f, 0.5f);
        arcRect.sizeDelta = new Vector2(56f, 56f);
        _holdArcImage = arcGo.GetComponent<Image>();
        _holdArcImage.sprite = _arcSprite;
        _holdArcImage.color = HoldArcColor;
        _holdArcImage.type = Image.Type.Filled;
        _holdArcImage.fillMethod = Image.FillMethod.Radial360;
        _holdArcImage.fillOrigin = (int)Image.Origin360.Top;
        _holdArcImage.fillClockwise = true;
        _holdArcImage.fillAmount = 0f;
        _holdArcImage.raycastTarget = false;
        _holdArcImage.enabled = false;

        var symTmpGo = new GameObject("KeySymbolTMP", typeof(RectTransform), typeof(TextMeshProUGUI));
        symTmpGo.transform.SetParent(promptGo.transform, false);
        StretchFill(symTmpGo.GetComponent<RectTransform>(), 4f, 2f);
        _buttonSymbolTmp = symTmpGo.GetComponent<TextMeshProUGUI>();
        _buttonSymbolTmp.alignment = TextAlignmentOptions.Center;
        _buttonSymbolTmp.color = BoneWhite;
        _buttonSymbolTmp.fontSize = 16f;
        _buttonSymbolTmp.enableAutoSizing = true;
        _buttonSymbolTmp.fontSizeMin = 10f;
        _buttonSymbolTmp.fontSizeMax = 17f;
        _buttonSymbolTmp.raycastTarget = false;

        var symFbGo = new GameObject("KeySymbolFallback", typeof(RectTransform), typeof(Text));
        symFbGo.transform.SetParent(promptGo.transform, false);
        StretchFill(symFbGo.GetComponent<RectTransform>(), 4f, 2f);
        _buttonSymbolFallback = symFbGo.GetComponent<Text>();
        _buttonSymbolFallback.font = _fallbackFont;
        _buttonSymbolFallback.fontSize = 14;
        _buttonSymbolFallback.fontStyle = FontStyle.Bold;
        _buttonSymbolFallback.alignment = TextAnchor.MiddleCenter;
        _buttonSymbolFallback.color = BoneWhite;
        _buttonSymbolFallback.raycastTarget = false;

        // Destination title matching top-left "Map" header style
        var tmpGo = new GameObject("DestinationTitleTMP", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(ContentSizeFitter));
        tmpGo.transform.SetParent(_bottomBarRoot.transform, false);
        _labelTmp = tmpGo.GetComponent<TextMeshProUGUI>();
        _labelTmp.alignment = TextAlignmentOptions.MidlineLeft;
        _labelTmp.color = _headerColor;
        _labelTmp.fontSize = _headerFontSize;
        _labelTmp.enableWordWrapping = false;
        _labelTmp.raycastTarget = false;
        var tmpFitter = tmpGo.GetComponent<ContentSizeFitter>();
        tmpFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        tmpFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

        var fbGo = new GameObject("DestinationTitleFallback", typeof(RectTransform), typeof(Text), typeof(ContentSizeFitter));
        fbGo.transform.SetParent(_bottomBarRoot.transform, false);
        _labelFallback = fbGo.GetComponent<Text>();
        _labelFallback.font = _fallbackFont;
        _labelFallback.fontSize = Mathf.RoundToInt(_headerFontSize);
        _labelFallback.alignment = TextAnchor.MiddleLeft;
        _labelFallback.horizontalOverflow = HorizontalWrapMode.Overflow;
        _labelFallback.verticalOverflow = VerticalWrapMode.Overflow;
        _labelFallback.color = _headerColor;
        _labelFallback.raycastTarget = false;
        var fbShadow = fbGo.AddComponent<Shadow>();
        fbShadow.effectColor = ShadowColor;
        fbShadow.effectDistance = new Vector2(1.5f, -1.5f);
        var fbFitter = fbGo.GetComponent<ContentSizeFitter>();
        fbFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
        fbFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
    }

    private void ApplyNativeAssetsToWidgets()
    {
        bool useHeaderTmp = _headerFont != null;
        if (_labelTmp != null)
        {
            _labelTmp.gameObject.SetActive(useHeaderTmp);
            if (useHeaderTmp)
            {
                _labelTmp.font = _headerFont;
                if (_headerMaterial != null)
                {
                    _labelTmp.fontSharedMaterial = _headerMaterial;
                }

                _labelTmp.fontSize = _headerFontSize;
                _labelTmp.fontStyle = _headerFontStyle;
                _labelTmp.characterSpacing = _headerCharacterSpacing;
                _labelTmp.color = _headerColor;
            }
        }

        if (_labelFallback != null)
        {
            _labelFallback.gameObject.SetActive(!useHeaderTmp);
            _labelFallback.fontSize = Mathf.RoundToInt(_headerFontSize);
        }

        bool useKeyTmp = _keyFont != null;
        if (_buttonSymbolTmp != null)
        {
            _buttonSymbolTmp.gameObject.SetActive(useKeyTmp);
            if (useKeyTmp)
            {
                _buttonSymbolTmp.font = _keyFont;
                if (_keyMaterial != null)
                {
                    _buttonSymbolTmp.fontSharedMaterial = _keyMaterial;
                }
            }
        }

        if (_buttonSymbolFallback != null)
        {
            _buttonSymbolFallback.gameObject.SetActive(!useKeyTmp);
        }
    }

    private void SetLabelText(string text, Color color)
    {
        if (_headerFont != null && _labelTmp != null)
        {
            _labelTmp.text = text;
            _labelTmp.color = color;
        }
        else if (_labelFallback != null)
        {
            _labelFallback.text = text;
            _labelFallback.color = color;
        }
    }

    private void SetSymbolText(string symbol, ButtonSkinType skinType)
    {
        bool visible = !string.IsNullOrEmpty(symbol);
        if (_keyFont != null && _buttonSymbolTmp != null)
        {
            _buttonSymbolTmp.gameObject.SetActive(visible);
            if (visible)
            {
                _buttonSymbolTmp.text = symbol;
                _buttonSymbolTmp.fontSizeMax = skinType == ButtonSkinType.WIDE ? 15f : 17f;
            }

            if (_buttonSymbolFallback != null)
            {
                _buttonSymbolFallback.gameObject.SetActive(false);
            }
        }
        else if (_buttonSymbolFallback != null)
        {
            _buttonSymbolFallback.gameObject.SetActive(visible);
            if (visible)
            {
                _buttonSymbolFallback.text = symbol;
            }

            if (_buttonSymbolTmp != null)
            {
                _buttonSymbolTmp.gameObject.SetActive(false);
            }
        }
    }

    private static float ComputeReferenceFontSize(TextMeshPro sourceTitle)
    {
        var hudCam = GameCameras.instance != null ? GameCameras.instance.hudCamera : null;
        if (hudCam != null && hudCam.orthographic && hudCam.orthographicSize > 0.01f)
        {
            // World-space TMPro scales fontSize by 0.1 world units per point at unit transform scale.
            float worldHeightScale = Mathf.Abs(sourceTitle.transform.lossyScale.y);
            if (worldHeightScale > 0.001f)
            {
                float pixelsPerWorldUnit = ReferenceHeight / (2f * hudCam.orthographicSize);
                float computed = sourceTitle.fontSize * 0.1f * worldHeightScale * pixelsPerWorldUnit;
                return Mathf.Clamp(computed, 28f, 72f);
            }
        }

        return 44f;
    }

    private Vector2 ScreenToCanvasPos(Vector2 screenPos)
    {
        if (_canvasRect == null)
        {
            return Vector2.zero;
        }

        Rect rect = _canvasRect.rect;
        float nx = Screen.width > 0 ? screenPos.x / Screen.width : 0.5f;
        float ny = Screen.height > 0 ? screenPos.y / Screen.height : 0.5f;
        return new Vector2((nx - 0.5f) * rect.width, (ny - 0.5f) * rect.height);
    }

    private static void StretchFill(RectTransform rt, float padX, float padY)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = new Vector2(padX, padY);
        rt.offsetMax = new Vector2(-padX, -padY);
    }

    private static Sprite BuildRingSprite(int size, float innerRadius, float outerRadius)
    {
        var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false);
        tex.wrapMode = TextureWrapMode.Clamp;
        tex.filterMode = FilterMode.Bilinear;

        float center = (size - 1) * 0.5f;
        var pixels = new Color[size * size];

        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                float dist = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                float outerAlpha = Mathf.Clamp01(outerRadius + 1.2f - dist);
                float innerAlpha = Mathf.Clamp01(dist - (innerRadius - 1.2f));
                float alpha = Mathf.Min(outerAlpha, innerAlpha);
                pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
            }
        }

        tex.SetPixels(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), 100f);
    }

    private static void DestroyGeneratedSprite(ref Sprite? sprite)
    {
        if (sprite != null)
        {
            if (sprite.texture != null)
            {
                Object.Destroy(sprite.texture);
            }

            Object.Destroy(sprite);
            sprite = null;
        }
    }
}
