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
    private const float PinFleurHalfGap = 52f;
    private const float PinFleurScale = 0.70f;
    private const float FleurHideDuration = 0.25f;

    private static readonly int ShowTriggerHash = Animator.StringToHash("show");
    private static readonly int HideTriggerHash = Animator.StringToHash("hide");

    private static readonly FieldInfo? PaneListTitleTextField = AccessTools.Field(typeof(InventoryPaneList), "currentPaneText");
    private static readonly FieldInfo? MapManagerKeyTextField = AccessTools.Field(typeof(InventoryMapManager), "keyText");

    private static readonly Color BoneWhite = new(0.95f, 0.92f, 0.86f, 0.98f);
    private static readonly Color HoldArcColor = new(0.98f, 0.95f, 0.89f, 0.98f);
    private static readonly Color BlockedColor = new(0.84f, 0.36f, 0.38f, 0.92f);
    private static readonly Color ShadowColor = new(0.04f, 0.03f, 0.05f, 0.82f);

    private GameObject? _root;
    private RectTransform? _canvasRect;

    // Cloned native MenuSelectable left/right cursor fleurs flanking the hovered map pin.
    private RectTransform? _pinFleurGroup;
    private Animator? _leftFleurAnimator;
    private Animator? _rightFleurAnimator;
    private Image[] _fleurImages = System.Array.Empty<Image>();
    private string? _activeFleurTargetId;
    private bool _fleursVisible;
    private float _fleurHideTimer;
    private Vector2 _lastFleurScreenPos;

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
    private Material? _headerCleanMaterial;
    private Color _headerColor = BoneWhite;
    private float _headerCharacterSpacing;
    private float _headerFontSize = 44f;

    private TMP_FontAsset? _keyFont;
    private Material? _keyCleanMaterial;

    private Sprite? _arcSprite;
    private Font? _fallbackFont;
    private bool _boundNativeAssets;
    private bool _fleursCloned;

    public void BindNativeAssets(InventoryMapManager? mapManager)
    {
        if (mapManager != null && (!_boundNativeAssets || _headerFont == null))
        {
            var paneList = mapManager.GetComponentInParent<InventoryPaneList>();
            var titleTmp = paneList != null ? PaneListTitleTextField?.GetValue(paneList) as TextMeshPro : null;
            if (titleTmp != null && titleTmp.font != null)
            {
                _headerFont = titleTmp.font;
                _headerCleanMaterial = CreateCleanSdfMaterial(_headerFont);
                _headerColor = titleTmp.color.a > 0.1f ? titleTmp.color : BoneWhite;
                _headerCharacterSpacing = titleTmp.characterSpacing;
                _headerFontSize = ComputeReferenceFontSize(titleTmp);
                _boundNativeAssets = true;
            }

            var keyText = MapManagerKeyTextField?.GetValue(mapManager) as TMP_Text;
            if (keyText != null && keyText.font != null)
            {
                _keyFont = keyText.font;
                _keyCleanMaterial = CreateCleanSdfMaterial(_keyFont);
                if (_headerFont == null)
                {
                    _headerFont = keyText.font;
                    _headerCleanMaterial = CreateCleanSdfMaterial(_headerFont);
                    _boundNativeAssets = true;
                }
            }

            if (_keyFont == null)
            {
                _keyFont = _headerFont;
                _keyCleanMaterial = _headerCleanMaterial;
            }

            ApplyNativeAssetsToWidgets();
        }

        if (!_fleursCloned && _root != null)
        {
            TryCloneNativeMenuFleurs();
        }
    }

    public void EnsureCreated()
    {
        if (_root != null)
        {
            return;
        }

        _fallbackFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf")
                        ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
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

        BuildPinFleurContainer(_root.transform);
        BuildBottomEdgeBar(_root.transform);

        TryCloneNativeMenuFleurs();
        ApplyNativeAssetsToWidgets();
        Hide();
    }

    public void UpdateView(
        WarpTarget? hoveredTarget,
        Vector2 pinScreenPos,
        EligibilityResult eligibility,
        PromptGlyphInfo glyph,
        float holdProgress,
        float unscaledDeltaTime)
    {
        EnsureCreated();
        if (_root == null || _canvasRect == null)
        {
            return;
        }

        if (!_fleursCloned)
        {
            TryCloneNativeMenuFleurs();
        }

        bool hasTarget = hoveredTarget != null;

        if (!_root.activeSelf && (hasTarget || _fleurHideTimer > 0f))
        {
            _root.SetActive(true);
        }

        UpdatePinFleurs(hoveredTarget, pinScreenPos, eligibility, unscaledDeltaTime);

        if (_bottomBarRoot == null)
        {
            return;
        }

        if (!hasTarget || hoveredTarget == null)
        {
            _bottomBarRoot.SetActive(false);
            if (_fleurHideTimer <= 0f && _root.activeSelf)
            {
                _root.SetActive(false);
            }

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
        _activeFleurTargetId = null;
        _fleursVisible = false;
        _fleurHideTimer = 0f;

        if (_pinFleurGroup != null && _pinFleurGroup.gameObject.activeSelf)
        {
            _pinFleurGroup.gameObject.SetActive(false);
        }

        if (_bottomBarRoot != null && _bottomBarRoot.activeSelf)
        {
            _bottomBarRoot.SetActive(false);
        }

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

        _pinFleurGroup = null;
        _leftFleurAnimator = null;
        _rightFleurAnimator = null;
        _fleurImages = System.Array.Empty<Image>();
        _fleursCloned = false;

        if (_keyCleanMaterial != null && _keyCleanMaterial != _headerCleanMaterial)
        {
            Object.Destroy(_keyCleanMaterial);
        }

        if (_headerCleanMaterial != null)
        {
            Object.Destroy(_headerCleanMaterial);
        }

        _headerCleanMaterial = null;
        _keyCleanMaterial = null;

        DestroyGeneratedSprite(ref _arcSprite);
    }

    private void UpdatePinFleurs(WarpTarget? hoveredTarget, Vector2 pinScreenPos, EligibilityResult eligibility, float dt)
    {
        if (_pinFleurGroup == null || _leftFleurAnimator == null || _rightFleurAnimator == null)
        {
            return;
        }

        if (hoveredTarget != null)
        {
            _lastFleurScreenPos = pinScreenPos;
            _fleurHideTimer = 0f;
            _pinFleurGroup.anchoredPosition = ScreenToCanvasPos(pinScreenPos);

            Color tint = eligibility.Allowed ? Color.white : BlockedColor;
            for (int i = 0; i < _fleurImages.Length; i++)
            {
                if (_fleurImages[i] != null)
                {
                    _fleurImages[i].color = tint;
                }
            }

            bool targetChanged = !string.Equals(_activeFleurTargetId, hoveredTarget.Id, System.StringComparison.Ordinal);
            if (!_fleursVisible || targetChanged)
            {
                _activeFleurTargetId = hoveredTarget.Id;
                _fleursVisible = true;

                if (!_pinFleurGroup.gameObject.activeSelf)
                {
                    _pinFleurGroup.gameObject.SetActive(true);
                }

                TriggerFleursShow();
                PlayNativeSelectSound();
            }
        }
        else if (_fleursVisible)
        {
            _fleursVisible = false;
            _activeFleurTargetId = null;
            _fleurHideTimer = FleurHideDuration;
            TriggerFleursHide();
        }
        else if (_fleurHideTimer > 0f)
        {
            _pinFleurGroup.anchoredPosition = ScreenToCanvasPos(_lastFleurScreenPos);
            _fleurHideTimer -= dt;
            if (_fleurHideTimer <= 0f)
            {
                _fleurHideTimer = 0f;
                _pinFleurGroup.gameObject.SetActive(false);
            }
        }
        else if (_pinFleurGroup.gameObject.activeSelf)
        {
            _pinFleurGroup.gameObject.SetActive(false);
        }
    }

    private void TriggerFleursShow()
    {
        if (_leftFleurAnimator != null)
        {
            _leftFleurAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
            _leftFleurAnimator.Rebind();
            _leftFleurAnimator.ResetTrigger(HideTriggerHash);
            _leftFleurAnimator.SetTrigger(ShowTriggerHash);
        }

        if (_rightFleurAnimator != null)
        {
            _rightFleurAnimator.updateMode = AnimatorUpdateMode.UnscaledTime;
            _rightFleurAnimator.Rebind();
            _rightFleurAnimator.ResetTrigger(HideTriggerHash);
            _rightFleurAnimator.SetTrigger(ShowTriggerHash);
        }
    }

    private void TriggerFleursHide()
    {
        if (_leftFleurAnimator != null)
        {
            _leftFleurAnimator.ResetTrigger(ShowTriggerHash);
            _leftFleurAnimator.SetTrigger(HideTriggerHash);
        }

        if (_rightFleurAnimator != null)
        {
            _rightFleurAnimator.ResetTrigger(ShowTriggerHash);
            _rightFleurAnimator.SetTrigger(HideTriggerHash);
        }
    }

    private static void PlayNativeSelectSound()
    {
        try
        {
            var ui = UIManager.instance;
            if (ui != null && ui.uiAudioPlayer != null)
            {
                ui.uiAudioPlayer.PlaySelect();
            }
        }
        catch
        {
            // Audio player may not be ready in early scenes.
        }
    }

    private void TryCloneNativeMenuFleurs()
    {
        if (_fleursCloned || _pinFleurGroup == null)
        {
            return;
        }

        var template = FindMenuSelectableWithFleurs();
        if (template == null || template.leftCursor == null || template.rightCursor == null)
        {
            return;
        }

        _leftFleurAnimator = CloneFleurCursor(template.leftCursor, _pinFleurGroup, -PinFleurHalfGap, "LeftFleur");
        _rightFleurAnimator = CloneFleurCursor(template.rightCursor, _pinFleurGroup, PinFleurHalfGap, "RightFleur");

        if (_leftFleurAnimator != null && _rightFleurAnimator != null)
        {
            _fleurImages = _pinFleurGroup.GetComponentsInChildren<Image>(includeInactive: true);
            for (int i = 0; i < _fleurImages.Length; i++)
            {
                _fleurImages[i].raycastTarget = false;
            }

            _fleursCloned = true;
            _pinFleurGroup.gameObject.SetActive(false);
        }
    }

    private static MenuSelectable? FindMenuSelectableWithFleurs()
    {
        var ui = UIManager.instance;
        if (ui != null)
        {
            MenuSelectable? found = FindInRoot(ui.pauseMenuScreen != null ? ui.pauseMenuScreen.gameObject : null)
                                    ?? FindInRoot(ui.optionsMenuScreen != null ? ui.optionsMenuScreen.gameObject : null)
                                    ?? FindInRoot(ui.gameOptionsMenuScreen != null ? ui.gameOptionsMenuScreen.gameObject : null)
                                    ?? FindInRoot(ui.mainMenuScreen != null ? ui.mainMenuScreen.gameObject : null);
            if (found != null)
            {
                return found;
            }
        }

        var all = Object.FindObjectsByType<MenuSelectable>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < all.Length; i++)
        {
            var candidate = all[i];
            if (candidate != null && candidate.leftCursor != null && candidate.rightCursor != null)
            {
                return candidate;
            }
        }

        return null;
    }

    private static MenuSelectable? FindInRoot(GameObject? root)
    {
        if (root == null)
        {
            return null;
        }

        var items = root.GetComponentsInChildren<MenuSelectable>(includeInactive: true);
        for (int i = 0; i < items.Length; i++)
        {
            if (items[i] != null && items[i].leftCursor != null && items[i].rightCursor != null)
            {
                return items[i];
            }
        }

        return null;
    }

    private static Animator? CloneFleurCursor(Animator source, RectTransform parent, float xOffset, string name)
    {
        var clone = Object.Instantiate(source.gameObject, parent, worldPositionStays: false);
        clone.name = name;
        clone.SetActive(true);

        var le = clone.GetComponent<LayoutElement>();
        if (le != null)
        {
            Object.Destroy(le);
        }

        var rt = clone.GetComponent<RectTransform>();
        if (rt != null)
        {
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(xOffset, 0f);
            Vector3 srcScale = source.transform.localScale;
            rt.localScale = new Vector3(srcScale.x * PinFleurScale, srcScale.y * PinFleurScale, 1f);
            rt.localRotation = source.transform.localRotation;
        }

        var anim = clone.GetComponent<Animator>();
        if (anim != null)
        {
            anim.updateMode = AnimatorUpdateMode.UnscaledTime;
            anim.enabled = true;
        }

        return anim;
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

    private void BuildPinFleurContainer(Transform parent)
    {
        var go = new GameObject("PinHoverFleurs", typeof(RectTransform));
        go.transform.SetParent(parent, false);
        _pinFleurGroup = go.GetComponent<RectTransform>();
        _pinFleurGroup.anchorMin = new Vector2(0.5f, 0.5f);
        _pinFleurGroup.anchorMax = new Vector2(0.5f, 0.5f);
        _pinFleurGroup.pivot = new Vector2(0.5f, 0.5f);
        _pinFleurGroup.sizeDelta = new Vector2(120f, 60f);
        go.SetActive(false);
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
        _buttonSymbolTmp.fontStyle = FontStyles.Normal;
        _buttonSymbolTmp.extraPadding = true;
        _buttonSymbolTmp.richText = false;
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

        var tmpGo = new GameObject("DestinationTitleTMP", typeof(RectTransform), typeof(TextMeshProUGUI), typeof(ContentSizeFitter));
        tmpGo.transform.SetParent(_bottomBarRoot.transform, false);
        _labelTmp = tmpGo.GetComponent<TextMeshProUGUI>();
        _labelTmp.alignment = TextAlignmentOptions.MidlineLeft;
        _labelTmp.color = _headerColor;
        _labelTmp.fontSize = _headerFontSize;
        _labelTmp.fontStyle = FontStyles.Normal;
        _labelTmp.extraPadding = true;
        _labelTmp.richText = false;
        _labelTmp.enableKerning = true;
        _labelTmp.enableWordWrapping = false;
        _labelTmp.overflowMode = TextOverflowModes.Overflow;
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
                if (_headerCleanMaterial != null)
                {
                    _labelTmp.fontSharedMaterial = _headerCleanMaterial;
                }

                _labelTmp.fontSize = _headerFontSize;
                _labelTmp.fontStyle = FontStyles.Normal;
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
                if (_keyCleanMaterial != null)
                {
                    _buttonSymbolTmp.fontSharedMaterial = _keyCleanMaterial;
                }
            }
        }

        if (_buttonSymbolFallback != null)
        {
            _buttonSymbolFallback.gameObject.SetActive(!useKeyTmp);
        }
    }

    private static Material? CreateCleanSdfMaterial(TMP_FontAsset? fontAsset)
    {
        if (fontAsset == null || fontAsset.material == null)
        {
            return null;
        }

        // Clone the font asset's base SDF material and strip world-space underlay/outline/face-texture
        // presets that cause dark blotches inside dense glyph strokes on ScreenSpaceOverlay canvases.
        var mat = new Material(fontAsset.material);
        mat.DisableKeyword("OUTLINE_ON");
        mat.DisableKeyword("UNDERLAY_ON");
        mat.DisableKeyword("UNDERLAY_INNER");
        mat.DisableKeyword(ShaderUtilities.Keyword_Bevel);
        mat.DisableKeyword(ShaderUtilities.Keyword_Glow);

        if (mat.HasProperty(ShaderUtilities.ID_FaceTex))
        {
            mat.SetTexture(ShaderUtilities.ID_FaceTex, null);
        }

        if (mat.HasProperty(ShaderUtilities.ID_FaceColor))
        {
            mat.SetColor(ShaderUtilities.ID_FaceColor, Color.white);
        }

        if (mat.HasProperty(ShaderUtilities.ID_FaceDilate))
        {
            mat.SetFloat(ShaderUtilities.ID_FaceDilate, 0f);
        }

        if (mat.HasProperty(ShaderUtilities.ID_OutlineWidth))
        {
            mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0f);
        }

        if (mat.HasProperty(ShaderUtilities.ID_OutlineSoftness))
        {
            mat.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0f);
        }

        return mat;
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
