using System;
using System.Reflection;
using GlobalEnums;
using HarmonyLib;
using InControl;
using NativeMapTravel.Config;
using UnityEngine;

namespace NativeMapTravel.Input;

internal readonly struct PromptGlyphInfo
{
    public Sprite? NativeSprite { get; }
    public string NativeSymbol { get; }
    public ButtonSkinType SkinType { get; }
    public bool IsMouse { get; }

    public PromptGlyphInfo(Sprite? nativeSprite, string nativeSymbol, ButtonSkinType skinType, bool isMouse)
    {
        NativeSprite = nativeSprite;
        NativeSymbol = nativeSymbol;
        SkinType = skinType;
        IsMouse = isMouse;
    }
}

internal sealed class WarpInputTracker
{
    private static readonly MethodInfo? GetSkinByControlMethod =
        AccessTools.Method(typeof(UIButtonSkins), "GetButtonSkinFor", new[] { typeof(InputControlType) });

    private static readonly MethodInfo? GetSkinByStringMethod =
        AccessTools.Method(typeof(UIButtonSkins), "GetButtonSkinFor", new[] { typeof(string) });

    private readonly ModConfig _config;

    private Vector3 _lastMousePosition;
    private bool _hasMouseBaseline;
    private bool _usingMouseCursor;
    private float _mapOpenGraceTimer;

    public bool IsUsingMouseCursor => _config.EnableMouseSupport.Value && _usingMouseCursor;

    public WarpInputTracker(ModConfig config)
    {
        _config = config;
    }

    public void OnMapEntered()
    {
        _hasMouseBaseline = false;
        _usingMouseCursor = false;
        _mapOpenGraceTimer = 0.18f;
    }

    public void OnMapExited()
    {
        _usingMouseCursor = false;
        _mapOpenGraceTimer = 0f;
    }

    public void UpdateInputMode(InputHandler? inputHandler, float unscaledDeltaTime)
    {
        if (_mapOpenGraceTimer > 0f)
        {
            _mapOpenGraceTimer = Mathf.Max(0f, _mapOpenGraceTimer - unscaledDeltaTime);
        }

        if (!_config.EnableMouseSupport.Value)
        {
            _usingMouseCursor = false;
            return;
        }

        Vector3 mousePos = UnityEngine.Input.mousePosition;
        if (!_hasMouseBaseline)
        {
            _lastMousePosition = mousePos;
            _hasMouseBaseline = true;
        }
        else if ((mousePos - _lastMousePosition).sqrMagnitude > 16f)
        {
            _usingMouseCursor = true;
            _lastMousePosition = mousePos;
        }

        if (inputHandler != null)
        {
            Vector2 stick = inputHandler.GetSticksInput(out _);
            if (stick.sqrMagnitude > 0.02f || IsControllerWarpButtonPressed(inputHandler))
            {
                _usingMouseCursor = false;
            }
        }
    }

    public bool IsWarpButtonHeld(InputHandler? inputHandler)
    {
        if (_mapOpenGraceTimer > 0f)
        {
            return false;
        }

        if (IsControllerWarpButtonPressed(inputHandler))
        {
            return true;
        }

        if (IsKeyboardWarpKeyPressed())
        {
            return true;
        }

        if (IsUsingMouseCursor && UnityEngine.Input.GetMouseButton(0))
        {
            return true;
        }

        // Fallback for Silksong's native Submit binding (includes Jump/Confirm on keyboard and custom remaps)
        // when using default confirm config.
        if (inputHandler?.inputActions != null &&
            (_config.ControllerButton.Value == InputControlType.Action1 || _config.KeyboardKey.Value == KeyCode.Return))
        {
            if (inputHandler.inputActions.MenuSubmit.IsPressed)
            {
                return true;
            }

            if (Platform.Current != null &&
                Platform.Current.GetMenuAction(inputHandler.inputActions, ignoreAttack: true, isContinuous: true) == Platform.MenuActions.Submit)
            {
                return true;
            }
        }

        return false;
    }

    public bool DoesBindingConflictWithSubmit(InputHandler? inputHandler)
    {
        if (_config.ControllerButton.Value == InputControlType.Action1)
        {
            if (inputHandler == null || inputHandler.lastActiveController != BindingSourceType.KeyBindingSource)
            {
                return true;
            }
        }

        var key = _config.KeyboardKey.Value;
        return key == KeyCode.Return || key == KeyCode.Space || key == KeyCode.KeypadEnter;
    }

    public PromptGlyphInfo ResolvePromptGlyph(InputHandler? inputHandler)
    {
        var ui = UIManager.instance;
        var skins = ui != null ? ui.uiButtonSkins : null;

        if (IsUsingMouseCursor)
        {
            var mouseSkin = InvokeSkinByString(skins, "LeftButton");
            if (mouseSkin != null && mouseSkin.sprite != null)
            {
                return new PromptGlyphInfo(mouseSkin.sprite, mouseSkin.symbol ?? string.Empty, mouseSkin.skinType, isMouse: true);
            }

            return new PromptGlyphInfo(skins != null ? skins.leftMouseButton : null, string.Empty, ButtonSkinType.SQUARE, isMouse: true);
        }

        bool isKeyboard = inputHandler != null &&
                          inputHandler.lastActiveController == BindingSourceType.KeyBindingSource;

        if (isKeyboard)
        {
            var key = _config.KeyboardKey.Value;
            var skin = InvokeSkinByString(skins, KeyCodeToButtonSkinName(key));
            if (skin != null && skin.sprite != null)
            {
                return new PromptGlyphInfo(skin.sprite, skin.symbol ?? string.Empty, skin.skinType, isMouse: false);
            }

            var fallback = skins != null ? skins.GetButtonSkinFor(HeroActionButton.MENU_SUBMIT) : null;
            if (fallback != null && fallback.sprite != null)
            {
                return new PromptGlyphInfo(fallback.sprite, fallback.symbol ?? string.Empty, fallback.skinType, isMouse: false);
            }

            return new PromptGlyphInfo(null, string.Empty, ButtonSkinType.BLANK, isMouse: false);
        }

        var control = _config.ControllerButton.Value;
        var padSkin = InvokeSkinByControl(skins, control);
        if (padSkin != null && padSkin.sprite != null)
        {
            return new PromptGlyphInfo(padSkin.sprite, padSkin.symbol ?? string.Empty, padSkin.skinType, isMouse: false);
        }

        var submitSkin = skins != null ? skins.GetButtonSkinFor(HeroActionButton.MENU_SUBMIT) : null;
        if (submitSkin != null && submitSkin.sprite != null)
        {
            return new PromptGlyphInfo(submitSkin.sprite, submitSkin.symbol ?? string.Empty, submitSkin.skinType, isMouse: false);
        }

        return new PromptGlyphInfo(null, string.Empty, ButtonSkinType.CONTROLLER, isMouse: false);
    }

    private bool IsControllerWarpButtonPressed(InputHandler? inputHandler)
    {
        var controlType = _config.ControllerButton.Value;
        if (controlType == InputControlType.None)
        {
            return false;
        }

        var device = inputHandler?.gameController;
        if (device != null && device.IsAttached && device.GetControl(controlType).IsPressed)
        {
            return true;
        }

        var active = InputManager.ActiveDevice;
        if (active != null && active.IsAttached && active.GetControl(controlType).IsPressed)
        {
            return true;
        }

        return false;
    }

    private bool IsKeyboardWarpKeyPressed()
    {
        var key = _config.KeyboardKey.Value;
        if (key == KeyCode.None)
        {
            return false;
        }

        if (UnityEngine.Input.GetKey(key))
        {
            return true;
        }

        return key == KeyCode.Return && UnityEngine.Input.GetKey(KeyCode.Space);
    }

    private static ButtonSkin? InvokeSkinByControl(UIButtonSkins? skins, InputControlType control)
    {
        if (skins == null || GetSkinByControlMethod == null)
        {
            return null;
        }

        try
        {
            return GetSkinByControlMethod.Invoke(skins, new object[] { control }) as ButtonSkin;
        }
        catch
        {
            return null;
        }
    }

    private static ButtonSkin? InvokeSkinByString(UIButtonSkins? skins, string keyName)
    {
        if (skins == null || GetSkinByStringMethod == null || string.IsNullOrEmpty(keyName))
        {
            return null;
        }

        try
        {
            return GetSkinByStringMethod.Invoke(skins, new object[] { keyName }) as ButtonSkin;
        }
        catch
        {
            return null;
        }
    }

    private static string KeyCodeToButtonSkinName(KeyCode key)
    {
        return key switch
        {
            KeyCode.Return => "Return",
            KeyCode.KeypadEnter => "PadEnter",
            KeyCode.Space => "Space",
            KeyCode.Alpha0 => "Key0",
            KeyCode.Alpha1 => "Key1",
            KeyCode.Alpha2 => "Key2",
            KeyCode.Alpha3 => "Key3",
            KeyCode.Alpha4 => "Key4",
            KeyCode.Alpha5 => "Key5",
            KeyCode.Alpha6 => "Key6",
            KeyCode.Alpha7 => "Key7",
            KeyCode.Alpha8 => "Key8",
            KeyCode.Alpha9 => "Key9",
            KeyCode.UpArrow => "UpArrow",
            KeyCode.DownArrow => "DownArrow",
            KeyCode.LeftArrow => "LeftArrow",
            KeyCode.RightArrow => "RightArrow",
            KeyCode.Mouse0 => "LeftButton",
            KeyCode.Mouse1 => "RightButton",
            KeyCode.Mouse2 => "MiddleButton",
            _ => key.ToString()
        };
    }
}
