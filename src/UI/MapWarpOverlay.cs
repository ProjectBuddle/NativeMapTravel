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

    private static readonly FieldInfo? MapManagerKeyTextField = AccessTools.Field(typeof(InventoryMapManager), "keyText");
    private static readonly FieldInfo? MapManagerMarkerMenuField = AccessTools.Field(typeof(InventoryMapManager), "mapMarkerMenu");

    private static readonly Color BoneWhite = new(0.95f, 0.92f, 0.86f, 0.96f);
    private static readonly Color IdleReticleColor = new(0.95f, 0.92f, 0.86f, 0.28f);
    private static readonly Color SnapReticleColor = new(0.96f, 0.91f, 0.80f, 0.85f);
    private static readonly Color HoldArcColor = new(0.98f, 0.95f, 0.89f, 0.98f);
    private static readonly Color BlockedColor = new(0.84f, 0.36f, 0.38f, 0.88f);
    private static readonly Color LabelShadowColor = new(0.04f, 0.03f, 0.05f, 0.85f);

    private GameObject? _root;
    private RectTransform? _canvasRect;

    private RectTransform? _reticleRect;
    private Image? _reticleImage;
    private Image? _holdArcImage;

    private RectTransform? _promptGroupRect;
    private Image? _buttonImage;
    private TextMeshProUGUI? _buttonSymbolTmp;
    private Text? _buttonSymbolFallback;

    private RectTransform? _labelRect;
    private TextMeshProUGUI? _labelTmp;
    private Text? _labelFallback;

    private TMP_FontAsset? _nativeFont;
    private Material? _nativeFontMaterial;
    private Sprite? _nativeCursorSprite;
    private Sprite? _ringSprite;
    private Sprite? _thinArcSprite;
    private Font? _fallbackFont;
    private bool _triedNativeBind;

    public void BindNativeAssets(InventoryMapManager? mapManager)
    {
        if (_triedNativeBind && _nativeFont != null)
        {
            return;
        }

        if (mapManager == null)
        {
            return;
        }

        _triedNativeBind = true;

        var keyText = MapManagerKeyTextField?.GetValue(mapManager) as TMP_Text;
        if (keyText != null && keyText.font != null)
        {
            _nativeFont = keyText.font;
            _nativeFontMaterial = keyText.fontSharedMaterial;
        }
        else
        {
            var anyTmp = mapManager.GetComponentInChildren<TMP_Text>(includeInactive: true);
            if (anyTmp != null && anyTmp.font != null)
            {
                _nativeFont = anyTmp.font;
                _nativeFontMaterial = anyTmp.fontSharedMaterial;
            }
        }

        var markerMenu = MapManagerMarkerMenuField?.GetValue(mapManager) as MapMarkerMenu;
        if (markerMenu != null && markerMenu.placementCursor != null)
        {
            var sr = markerMenu.placementCursor.GetComponentInChildren<SpriteRenderer>(includeInactive: true);
            if (sr != null && sr.sprite != null)
            {
                _nativeCursorSprite = sr.sprite;
            }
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
        _ringSprite = BuildRingSprite(96, 40f, 44f);
        _thinArcSprite = BuildRingSprite(96, 37f, 45f);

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

        BuildReticle(_root.transform);
        BuildNativeButtonPrompt(_root.transform);
        BuildMinimalLabel(_root.transform);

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

        if (_reticleRect != null && _reticleImage != null && _holdArcImage != null)
        {
            bool visible = showReticle || hasTarget;
            _reticleRect.gameObject.SetActive(visible);

            if (visible)
            {
                Vector2 targetPos = hasTarget ? pinScreenPos : reticleScreenPos;
                _reticleRect.anchoredPosition = ScreenToCanvasPos(targetPos);

                if (hasTarget)
                {
                    _reticleImage.sprite = _nativeCursorSprite != null ? _nativeCursorSprite : _ringSprite;
                    _reticleRect.sizeDelta = _nativeCursorSprite != null ? new Vector2(54f, 54f) : new Vector2(48f, 48f);
                    _reticleImage.color = eligibility.Allowed ? SnapReticleColor : BlockedColor;
                }
                else
                {
                    _reticleImage.sprite = _ringSprite;
                    _reticleRect.sizeDelta = new Vector2(18f, 18f);
                    _reticleImage.color = IdleReticleColor;
                }

                bool showArc = hasTarget && eligibility.Allowed && holdProgress > 0.005f;
                _holdArcImage.enabled = showArc;
                _holdArcImage.fillAmount = Mathf.Clamp01(holdProgress);
                _holdArcImage.color = HoldArcColor;
            }
        }

        UpdateButtonPrompt(hasTarget && eligibility.Allowed, pinScreenPos, glyph, holdProgress);
        UpdateFloatingLabel(hasTarget, hoveredTarget, pinScreenPos, eligibility);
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
        DestroyGeneratedSprite(ref _thinArcSprite);
    }

    private void UpdateButtonPrompt(bool show, Vector2 pinScreenPos, PromptGlyphInfo glyph, float holdProgress)
    {
        if (_promptGroupRect == null || _buttonImage == null)
        {
            return;
        }

        bool hasNativeAsset = glyph.NativeSprite != null;
        _promptGroupRect.gameObject.SetActive(show && hasNativeAsset);
        if (!show || !hasNativeAsset)
        {
            return;
        }

        _buttonImage.sprite = glyph.NativeSprite;
        _buttonImage.color = BoneWhite;

        Vector2 size = glyph.SkinType switch
        {
            ButtonSkinType.WIDE => new Vector2(68f, 34f),
            ButtonSkinType.BLANK => new Vector2(58f, 32f),
            ButtonSkinType.SQUARE => new Vector2(38f, 38f),
            _ => new Vector2(36f, 36f)
        };
        _promptGroupRect.sizeDelta = size;

        // Slight scale pulse while holding.
        float scale = 1f + Mathf.Clamp01(holdProgress) * 0.08f;
        _promptGroupRect.localScale = new Vector3(scale, scale, 1f);

        bool hasSymbol = !string.IsNullOrEmpty(glyph.NativeSymbol);
        SetSymbolText(hasSymbol ? glyph.NativeSymbol : string.Empty, glyph.SkinType);

        Vector2 canvasPin = ScreenToCanvasPos(pinScreenPos);
        Vector2 halfCanvas = _canvasRect != null ? _canvasRect.rect.size * 0.5f : new Vector2(960f, 540f);
        float yOffset = -48f;
        if (canvasPin.y + yOffset < -halfCanvas.y + 42f)
        {
            yOffset = 48f;
        }

        float clampedX = Mathf.Clamp(canvasPin.x, -halfCanvas.x + 56f, halfCanvas.x - 56f);
        _promptGroupRect.anchoredPosition = new Vector2(clampedX, canvasPin.y + yOffset);
    }

    private void UpdateFloatingLabel(bool hasTarget, WarpTarget? target, Vector2 pinScreenPos, EligibilityResult eligibility)
    {
        if (_labelRect == null)
        {
            return;
        }

        if (!hasTarget || target == null)
        {
            _labelRect.gameObject.SetActive(false);
            return;
        }

        string text = eligibility.Allowed
            ? target.DisplayName
            : (string.IsNullOrEmpty(eligibility.Reason) ? "Cannot warp here" : eligibility.Reason);

        if (string.IsNullOrWhiteSpace(text))
        {
            _labelRect.gameObject.SetActive(false);
            return;
        }

        _labelRect.gameObject.SetActive(true);
        Color color = eligibility.Allowed ? BoneWhite : BlockedColor;
        SetLabelText(text, color);

        Vector2 canvasPin = ScreenToCanvasPos(pinScreenPos);
        Vector2 halfCanvas = _canvasRect != null ? _canvasRect.rect.size * 0.5f : new Vector2(960f, 540f);

        float yOffset = eligibility.Allowed ? 44f : -44f;
        if (canvasPin.y + yOffset > halfCanvas.y - 42f)
        {
            yOffset = -84f;
        }
        else if (canvasPin.y + yOffset < -halfCanvas.y + 42f)
        {
            yOffset = 44f;
        }

        float clampedX = Mathf.Clamp(canvasPin.x, -halfCanvas.x + 180f, halfCanvas.x - 180f);
        _labelRect.anchoredPosition = new Vector2(clampedX, canvasPin.y + yOffset);
    }

    private void BuildReticle(Transform parent)
    {
        var reticleGo = new GameObject("PinReticle", typeof(RectTransform), typeof(Image));
        reticleGo.transform.SetParent(parent, false);
        _reticleRect = reticleGo.GetComponent<RectTransform>();
        _reticleRect.anchorMin = new Vector2(0.5f, 0.5f);
        _reticleRect.anchorMax = new Vector2(0.5f, 0.5f);
        _reticleRect.sizeDelta = new Vector2(48f, 48f);

        _reticleImage = reticleGo.GetComponent<Image>();
        _reticleImage.sprite = _ringSprite;
        _reticleImage.preserveAspect = true;
        _reticleImage.color = IdleReticleColor;
        _reticleImage.raycastTarget = false;

        var arcGo = new GameObject("HoldArc", typeof(RectTransform), typeof(Image));
        arcGo.transform.SetParent(reticleGo.transform, false);
        var arcRect = arcGo.GetComponent<RectTransform>();
        arcRect.anchorMin = Vector2.zero;
        arcRect.anchorMax = Vector2.one;
        arcRect.offsetMin = new Vector2(-7f, -7f);
        arcRect.offsetMax = new Vector2(7f, 7f);

        _holdArcImage = arcGo.GetComponent<Image>();
        _holdArcImage.sprite = _thinArcSprite;
        _holdArcImage.color = HoldArcColor;
        _holdArcImage.type = Image.Type.Filled;
        _holdArcImage.fillMethod = Image.FillMethod.Radial360;
        _holdArcImage.fillOrigin = (int)Image.Origin360.Top;
        _holdArcImage.fillClockwise = true;
        _holdArcImage.fillAmount = 0f;
        _holdArcImage.raycastTarget = false;
        _holdArcImage.enabled = false;
    }

    private void BuildNativeButtonPrompt(Transform parent)
    {
        var promptGo = new GameObject("NativeButtonPrompt", typeof(RectTransform), typeof(Image));
        promptGo.transform.SetParent(parent, false);
        _promptGroupRect = promptGo.GetComponent<RectTransform>();
        _promptGroupRect.anchorMin = new Vector2(0.5f, 0.5f);
        _promptGroupRect.anchorMax = new Vector2(0.5f, 0.5f);
        _promptGroupRect.sizeDelta = new Vector2(36f, 36f);

        _buttonImage = promptGo.GetComponent<Image>();
        _buttonImage.preserveAspect = true;
        _buttonImage.raycastTarget = false;

        var shadow = promptGo.AddComponent<Shadow>();
        shadow.effectColor = LabelShadowColor;
        shadow.effectDistance = new Vector2(0f, -2f);

        var symTmpGo = new GameObject("KeySymbolTMP", typeof(RectTransform), typeof(TextMeshProUGUI));
        symTmpGo.transform.SetParent(promptGo.transform, false);
        StretchFill(symTmpGo.GetComponent<RectTransform>(), 4f, 2f);
        _buttonSymbolTmp = symTmpGo.GetComponent<TextMeshProUGUI>();
        _buttonSymbolTmp.alignment = TextAlignmentOptions.Center;
        _buttonSymbolTmp.color = BoneWhite;
        _buttonSymbolTmp.fontSize = 15f;
        _buttonSymbolTmp.enableAutoSizing = true;
        _buttonSymbolTmp.fontSizeMin = 10f;
        _buttonSymbolTmp.fontSizeMax = 16f;
        _buttonSymbolTmp.raycastTarget = false;

        var symFbGo = new GameObject("KeySymbolFallback", typeof(RectTransform), typeof(Text));
        symFbGo.transform.SetParent(promptGo.transform, false);
        StretchFill(symFbGo.GetComponent<RectTransform>(), 4f, 2f);
        _buttonSymbolFallback = symFbGo.GetComponent<Text>();
        _buttonSymbolFallback.font = _fallbackFont;
        _buttonSymbolFallback.fontSize = 13;
        _buttonSymbolFallback.fontStyle = FontStyle.Bold;
        _buttonSymbolFallback.alignment = TextAnchor.MiddleCenter;
        _buttonSymbolFallback.color = BoneWhite;
        _buttonSymbolFallback.raycastTarget = false;
    }

    private void BuildMinimalLabel(Transform parent)
    {
        var labelGo = new GameObject("DestinationLabel", typeof(RectTransform));
        labelGo.transform.SetParent(parent, false);
        _labelRect = labelGo.GetComponent<RectTransform>();
        _labelRect.anchorMin = new Vector2(0.5f, 0.5f);
        _labelRect.anchorMax = new Vector2(0.5f, 0.5f);
        _labelRect.sizeDelta = new Vector2(420f, 34f);

        var tmpGo = new GameObject("LabelTMP", typeof(RectTransform), typeof(TextMeshProUGUI));
        tmpGo.transform.SetParent(labelGo.transform, false);
        StretchFill(tmpGo.GetComponent<RectTransform>(), 0f, 0f);
        _labelTmp = tmpGo.GetComponent<TextMeshProUGUI>();
        _labelTmp.alignment = TextAlignmentOptions.Center;
        _labelTmp.color = BoneWhite;
        _labelTmp.fontSize = 21f;
        _labelTmp.enableWordWrapping = false;
        _labelTmp.raycastTarget = false;

        var fbGo = new GameObject("LabelFallback", typeof(RectTransform), typeof(Text));
        fbGo.transform.SetParent(labelGo.transform, false);
        StretchFill(fbGo.GetComponent<RectTransform>(), 0f, 0f);
        _labelFallback = fbGo.GetComponent<Text>();
        _labelFallback.font = _fallbackFont;
        _labelFallback.fontSize = 19;
        _labelFallback.alignment = TextAnchor.MiddleCenter;
        _labelFallback.horizontalOverflow = HorizontalWrapMode.Overflow;
        _labelFallback.verticalOverflow = VerticalWrapMode.Overflow;
        _labelFallback.color = BoneWhite;
        _labelFallback.raycastTarget = false;

        var shadow = fbGo.AddComponent<Shadow>();
        shadow.effectColor = LabelShadowColor;
        shadow.effectDistance = new Vector2(1.5f, -1.5f);
    }

    private void ApplyNativeAssetsToWidgets()
    {
        bool useTmp = _nativeFont != null;

        if (_labelTmp != null)
        {
            _labelTmp.gameObject.SetActive(useTmp);
            if (useTmp)
            {
                _labelTmp.font = _nativeFont;
                if (_nativeFontMaterial != null)
                {
                    _labelTmp.fontSharedMaterial = _nativeFontMaterial;
                }
            }
        }

        if (_labelFallback != null)
        {
            _labelFallback.gameObject.SetActive(!useTmp);
        }

        if (_buttonSymbolTmp != null)
        {
            _buttonSymbolTmp.gameObject.SetActive(useTmp);
            if (useTmp)
            {
                _buttonSymbolTmp.font = _nativeFont;
                if (_nativeFontMaterial != null)
                {
                    _buttonSymbolTmp.fontSharedMaterial = _nativeFontMaterial;
                }
            }
        }

        if (_buttonSymbolFallback != null)
        {
            _buttonSymbolFallback.gameObject.SetActive(!useTmp);
        }
    }

    private void SetLabelText(string text, Color color)
    {
        if (_nativeFont != null && _labelTmp != null)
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
        if (_nativeFont != null && _buttonSymbolTmp != null)
        {
            _buttonSymbolTmp.gameObject.SetActive(visible);
            if (visible)
            {
                _buttonSymbolTmp.text = symbol;
                _buttonSymbolTmp.fontSizeMax = skinType == ButtonSkinType.WIDE ? 14f : 16f;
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
