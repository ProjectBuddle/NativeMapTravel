using NativeMapTravel.Discovery;
using NativeMapTravel.Guards;
using NativeMapTravel.Input;
using UnityEngine;
using UnityEngine.UI;

namespace NativeMapTravel.UI;

internal sealed class MapWarpOverlay
{
    private const float ReferenceWidth = 1920f;
    private const float ReferenceHeight = 1080f;

    private static readonly Color PanelBgColor = new(0.08f, 0.07f, 0.09f, 0.90f);
    private static readonly Color PanelBorderColor = new(0.76f, 0.67f, 0.52f, 0.72f);
    private static readonly Color TitleColor = new(0.96f, 0.93f, 0.87f, 1f);
    private static readonly Color AreaColor = new(0.76f, 0.71f, 0.63f, 0.95f);
    private static readonly Color AccentColor = new(0.84f, 0.24f, 0.29f, 1f);
    private static readonly Color BlockedColor = new(0.90f, 0.43f, 0.43f, 1f);
    private static readonly Color ReticleIdleColor = new(0.95f, 0.91f, 0.84f, 0.35f);
    private static readonly Color ReticleSnapColor = new(0.96f, 0.82f, 0.56f, 0.95f);
    private static readonly Color BadgeBgColor = new(0.20f, 0.17f, 0.21f, 0.95f);

    private GameObject? _root;
    private RectTransform? _canvasRect;
    private RectTransform? _reticleRect;
    private Image? _reticleRingImage;
    private Image? _reticleProgressImage;

    private GameObject? _tooltipRoot;
    private RectTransform? _tooltipRect;
    private Text? _titleText;
    private Text? _areaText;
    private GameObject? _promptRow;
    private Image? _buttonSpriteImage;
    private Text? _buttonSpriteOverlayText;
    private GameObject? _buttonBadgeRoot;
    private Text? _buttonBadgeText;
    private Text? _actionLabelText;
    private Image? _progressBarBg;
    private Image? _progressBarFill;
    private Text? _blockedText;

    private Sprite? _ringSprite;
    private Sprite? _solidSprite;
    private Font? _uiFont;

    public void EnsureCreated()
    {
        if (_root != null)
        {
            return;
        }

        _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                  ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
        _ringSprite = BuildRingSprite(96, 36f, 44f);
        _solidSprite = BuildSolidSprite();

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
        BuildTooltip(_root.transform);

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
        if (_reticleRect != null && _reticleRingImage != null && _reticleProgressImage != null)
        {
            bool visible = showReticle || hasTarget;
            _reticleRect.gameObject.SetActive(visible);
            if (visible)
            {
                Vector2 targetScreenPos = hasTarget ? pinScreenPos : reticleScreenPos;
                _reticleRect.anchoredPosition = ScreenToCanvasPos(targetScreenPos);
                float size = hasTarget ? 60f : 34f;
                _reticleRect.sizeDelta = new Vector2(size, size);
                _reticleRingImage.color = hasTarget
                    ? (eligibility.Allowed ? ReticleSnapColor : BlockedColor)
                    : ReticleIdleColor;

                _reticleProgressImage.enabled = hasTarget && eligibility.Allowed && holdProgress > 0.005f;
                _reticleProgressImage.fillAmount = Mathf.Clamp01(holdProgress);
            }
        }

        if (_tooltipRoot == null || _tooltipRect == null)
        {
            return;
        }

        if (!hasTarget)
        {
            _tooltipRoot.SetActive(false);
            return;
        }

        _tooltipRoot.SetActive(true);

        if (_titleText != null)
        {
            _titleText.text = hoveredTarget!.DisplayName;
        }

        if (_areaText != null)
        {
            bool showArea = !string.IsNullOrWhiteSpace(hoveredTarget!.AreaName) &&
                            !string.Equals(hoveredTarget.AreaName, hoveredTarget.DisplayName, System.StringComparison.OrdinalIgnoreCase);
            _areaText.gameObject.SetActive(showArea);
            _areaText.text = hoveredTarget.AreaName;
        }

        if (eligibility.Allowed)
        {
            _promptRow?.SetActive(true);
            if (_blockedText != null)
            {
                _blockedText.gameObject.SetActive(false);
            }

            bool useNativeSprite = glyph.NativeSprite != null && !glyph.IsMouse;
            if (_buttonSpriteImage != null)
            {
                _buttonSpriteImage.gameObject.SetActive(useNativeSprite);
                if (useNativeSprite)
                {
                    _buttonSpriteImage.sprite = glyph.NativeSprite;
                    var spriteRect = _buttonSpriteImage.rectTransform;
                    bool hasSymbol = !string.IsNullOrEmpty(glyph.NativeSymbol);
                    spriteRect.sizeDelta = hasSymbol ? new Vector2(56f, 28f) : new Vector2(28f, 28f);

                    if (_buttonSpriteOverlayText != null)
                    {
                        _buttonSpriteOverlayText.gameObject.SetActive(hasSymbol);
                        _buttonSpriteOverlayText.text = glyph.NativeSymbol;
                    }
                }
            }

            if (_buttonBadgeRoot != null && _buttonBadgeText != null)
            {
                _buttonBadgeRoot.SetActive(!useNativeSprite);
                _buttonBadgeText.text = glyph.TextBadge;
            }

            if (_actionLabelText != null)
            {
                _actionLabelText.text = holdProgress > 0.01f ? "Traveling..." : "Hold to Travel";
            }

            if (_progressBarBg != null && _progressBarFill != null)
            {
                _progressBarBg.gameObject.SetActive(true);
                _progressBarFill.fillAmount = Mathf.Clamp01(holdProgress);
            }
        }
        else
        {
            _promptRow?.SetActive(false);
            if (_progressBarBg != null)
            {
                _progressBarBg.gameObject.SetActive(false);
            }

            if (_blockedText != null)
            {
                _blockedText.gameObject.SetActive(true);
                _blockedText.text = string.IsNullOrEmpty(eligibility.Reason) ? "Cannot warp here" : eligibility.Reason;
            }
        }

        PositionTooltipNearPin(pinScreenPos);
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

        if (_ringSprite != null)
        {
            Object.Destroy(_ringSprite.texture);
            Object.Destroy(_ringSprite);
            _ringSprite = null;
        }

        if (_solidSprite != null)
        {
            Object.Destroy(_solidSprite.texture);
            Object.Destroy(_solidSprite);
            _solidSprite = null;
        }
    }

    private void PositionTooltipNearPin(Vector2 pinScreenPos)
    {
        if (_tooltipRect == null || _canvasRect == null)
        {
            return;
        }

        Vector2 canvasPos = ScreenToCanvasPos(pinScreenPos);
        Vector2 size = _tooltipRect.sizeDelta;
        Vector2 halfCanvas = _canvasRect.rect.size * 0.5f;

        float offsetY = 92f;
        float targetY = canvasPos.y + offsetY;
        if (targetY + size.y * 0.5f > halfCanvas.y - 36f)
        {
            targetY = canvasPos.y - offsetY;
        }

        float clampedX = Mathf.Clamp(canvasPos.x, -halfCanvas.x + size.x * 0.5f + 32f, halfCanvas.x - size.x * 0.5f - 32f);
        float clampedY = Mathf.Clamp(targetY, -halfCanvas.y + size.y * 0.5f + 32f, halfCanvas.y - size.y * 0.5f - 32f);
        _tooltipRect.anchoredPosition = new Vector2(clampedX, clampedY);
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

    private void BuildReticle(Transform parent)
    {
        var reticleGo = new GameObject("PinReticle", typeof(RectTransform), typeof(Image));
        reticleGo.transform.SetParent(parent, false);
        _reticleRect = reticleGo.GetComponent<RectTransform>();
        _reticleRect.anchorMin = new Vector2(0.5f, 0.5f);
        _reticleRect.anchorMax = new Vector2(0.5f, 0.5f);
        _reticleRect.sizeDelta = new Vector2(44f, 44f);

        _reticleRingImage = reticleGo.GetComponent<Image>();
        _reticleRingImage.sprite = _ringSprite;
        _reticleRingImage.color = ReticleIdleColor;
        _reticleRingImage.raycastTarget = false;

        var progressGo = new GameObject("HoldRing", typeof(RectTransform), typeof(Image));
        progressGo.transform.SetParent(reticleGo.transform, false);
        var pr = progressGo.GetComponent<RectTransform>();
        pr.anchorMin = Vector2.zero;
        pr.anchorMax = Vector2.one;
        pr.offsetMin = new Vector2(-6f, -6f);
        pr.offsetMax = new Vector2(6f, 6f);

        _reticleProgressImage = progressGo.GetComponent<Image>();
        _reticleProgressImage.sprite = _ringSprite;
        _reticleProgressImage.color = AccentColor;
        _reticleProgressImage.type = Image.Type.Filled;
        _reticleProgressImage.fillMethod = Image.FillMethod.Radial360;
        _reticleProgressImage.fillOrigin = (int)Image.Origin360.Top;
        _reticleProgressImage.fillClockwise = true;
        _reticleProgressImage.fillAmount = 0f;
        _reticleProgressImage.raycastTarget = false;
    }

    private void BuildTooltip(Transform parent)
    {
        _tooltipRoot = new GameObject("WarpTooltip", typeof(RectTransform), typeof(Image));
        _tooltipRoot.transform.SetParent(parent, false);
        _tooltipRect = _tooltipRoot.GetComponent<RectTransform>();
        _tooltipRect.anchorMin = new Vector2(0.5f, 0.5f);
        _tooltipRect.anchorMax = new Vector2(0.5f, 0.5f);
        _tooltipRect.sizeDelta = new Vector2(360f, 118f);

        var bg = _tooltipRoot.GetComponent<Image>();
        bg.sprite = _solidSprite;
        bg.color = PanelBgColor;
        bg.raycastTarget = false;

        var outline = _tooltipRoot.AddComponent<Outline>();
        outline.effectColor = PanelBorderColor;
        outline.effectDistance = new Vector2(1.5f, 1.5f);

        var layout = _tooltipRoot.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(18, 18, 12, 12);
        layout.spacing = 4f;
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        _titleText = CreateText(_tooltipRoot.transform, "Title", 22, FontStyle.Bold, TitleColor);
        _areaText = CreateText(_tooltipRoot.transform, "Area", 16, FontStyle.Normal, AreaColor);

        _promptRow = new GameObject("PromptRow", typeof(RectTransform), typeof(HorizontalLayoutGroup));
        _promptRow.transform.SetParent(_tooltipRoot.transform, false);
        var hLayout = _promptRow.GetComponent<HorizontalLayoutGroup>();
        hLayout.spacing = 8f;
        hLayout.childAlignment = TextAnchor.MiddleCenter;
        hLayout.childControlWidth = false;
        hLayout.childControlHeight = false;
        hLayout.childForceExpandWidth = false;
        hLayout.childForceExpandHeight = false;
        var rowLe = _promptRow.AddComponent<LayoutElement>();
        rowLe.preferredHeight = 30f;

        var spriteGo = new GameObject("ButtonSprite", typeof(RectTransform), typeof(Image));
        spriteGo.transform.SetParent(_promptRow.transform, false);
        var spriteRect = spriteGo.GetComponent<RectTransform>();
        spriteRect.sizeDelta = new Vector2(28f, 28f);
        _buttonSpriteImage = spriteGo.GetComponent<Image>();
        _buttonSpriteImage.preserveAspect = true;
        _buttonSpriteImage.raycastTarget = false;

        _buttonSpriteOverlayText = CreateText(spriteGo.transform, "SpriteSymbol", 13, FontStyle.Bold, TitleColor);
        var symRect = _buttonSpriteOverlayText.GetComponent<RectTransform>();
        symRect.anchorMin = Vector2.zero;
        symRect.anchorMax = Vector2.one;
        symRect.offsetMin = Vector2.zero;
        symRect.offsetMax = Vector2.zero;
        _buttonSpriteOverlayText.gameObject.SetActive(false);

        _buttonBadgeRoot = new GameObject("ButtonBadge", typeof(RectTransform), typeof(Image));
        _buttonBadgeRoot.transform.SetParent(_promptRow.transform, false);
        var badgeRect = _buttonBadgeRoot.GetComponent<RectTransform>();
        badgeRect.sizeDelta = new Vector2(68f, 26f);
        var badgeBg = _buttonBadgeRoot.GetComponent<Image>();
        badgeBg.sprite = _solidSprite;
        badgeBg.color = BadgeBgColor;
        badgeBg.raycastTarget = false;
        var badgeOutline = _buttonBadgeRoot.AddComponent<Outline>();
        badgeOutline.effectColor = PanelBorderColor;
        badgeOutline.effectDistance = new Vector2(1f, 1f);

        _buttonBadgeText = CreateText(_buttonBadgeRoot.transform, "BadgeLabel", 15, FontStyle.Bold, TitleColor);
        var badgeTextRect = _buttonBadgeText.GetComponent<RectTransform>();
        badgeTextRect.anchorMin = Vector2.zero;
        badgeTextRect.anchorMax = Vector2.one;
        badgeTextRect.offsetMin = Vector2.zero;
        badgeTextRect.offsetMax = Vector2.zero;

        _actionLabelText = CreateText(_promptRow.transform, "ActionLabel", 17, FontStyle.Normal, TitleColor);
        var actionRect = _actionLabelText.GetComponent<RectTransform>();
        actionRect.sizeDelta = new Vector2(140f, 26f);
        _actionLabelText.alignment = TextAnchor.MiddleLeft;

        var barBgGo = new GameObject("ProgressBarBg", typeof(RectTransform), typeof(Image));
        barBgGo.transform.SetParent(_tooltipRoot.transform, false);
        var barLe = barBgGo.AddComponent<LayoutElement>();
        barLe.preferredHeight = 6f;
        barLe.minHeight = 6f;
        _progressBarBg = barBgGo.GetComponent<Image>();
        _progressBarBg.sprite = _solidSprite;
        _progressBarBg.color = new Color(0.24f, 0.21f, 0.25f, 0.9f);
        _progressBarBg.raycastTarget = false;

        var barFillGo = new GameObject("ProgressBarFill", typeof(RectTransform), typeof(Image));
        barFillGo.transform.SetParent(barBgGo.transform, false);
        var fillRect = barFillGo.GetComponent<RectTransform>();
        fillRect.anchorMin = Vector2.zero;
        fillRect.anchorMax = Vector2.one;
        fillRect.offsetMin = Vector2.zero;
        fillRect.offsetMax = Vector2.zero;
        _progressBarFill = barFillGo.GetComponent<Image>();
        _progressBarFill.sprite = _solidSprite;
        _progressBarFill.color = AccentColor;
        _progressBarFill.type = Image.Type.Filled;
        _progressBarFill.fillMethod = Image.FillMethod.Horizontal;
        _progressBarFill.fillOrigin = (int)Image.OriginHorizontal.Left;
        _progressBarFill.fillAmount = 0f;
        _progressBarFill.raycastTarget = false;

        _blockedText = CreateText(_tooltipRoot.transform, "BlockedReason", 16, FontStyle.Italic, BlockedColor);
        _blockedText.gameObject.SetActive(false);
    }

    private Text CreateText(Transform parent, string name, int fontSize, FontStyle style, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Text));
        go.transform.SetParent(parent, false);
        var txt = go.GetComponent<Text>();
        txt.font = _uiFont;
        txt.fontSize = fontSize;
        txt.fontStyle = style;
        txt.color = color;
        txt.alignment = TextAnchor.MiddleCenter;
        txt.horizontalOverflow = HorizontalWrapMode.Overflow;
        txt.verticalOverflow = VerticalWrapMode.Overflow;
        txt.raycastTarget = false;
        return txt;
    }

    private static Sprite BuildSolidSprite()
    {
        var tex = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false);
        Color[] pixels = { Color.white, Color.white, Color.white, Color.white };
        tex.SetPixels(pixels);
        tex.Apply();
        return Sprite.Create(tex, new Rect(0, 0, 2, 2), new Vector2(0.5f, 0.5f), 100f);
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
}
