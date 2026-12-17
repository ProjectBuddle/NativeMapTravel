using System;
using GlobalEnums;
using InControl;
using NativeMapTravel.Config;
using UnityEngine;

namespace NativeMapTravel.Input;

internal readonly struct PromptGlyphInfo
{
    public string TextBadge { get; }
    public Sprite? NativeSprite { get; }
    public string NativeSymbol { get; }
    public bool IsMouse { get; }

    public PromptGlyphInfo(string textBadge, Sprite? nativeSprite, string nativeSymbol, bool isMouse)
    {
        TextBadge = textBadge;
        NativeSprite = nativeSprite;
        NativeSymbol = nativeSymbol;
        IsMouse = isMouse;
    }
}

internal sealed class WarpInputTracker
{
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
            if (stick.sqrMagnitude > 0.02f)
            {
                _usingMouseCursor = false;
            }

            if (IsControllerWarpButtonPressed(inputHandler) || IsKeyboardWarpKeyPressed())
            {
                _usingMouseCursor = false;
            }
        }
    }

    public bool IsInOpenGracePeriod => _mapOpenGraceTimer > 0f;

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
        if (IsUsingMouseCursor)
        {
            return new PromptGlyphInfo("LMB", null, string.Empty, isMouse: true);
        }

        bool isKeyboard = inputHandler != null &&
                          inputHandler.lastActiveController == BindingSourceType.KeyBindingSource;

        if (isKeyboard)
        {
            Sprite? sprite = null;
            string symbol = string.Empty;
            var key = _config.KeyboardKey.Value;

            if (key == KeyCode.Return || key == KeyCode.Space)
            {
                TryGetNativeSkin(HeroActionButton.MENU_SUBMIT, out sprite, out symbol);
            }

            return new PromptGlyphInfo(FormatKeyCode(key), sprite, symbol, isMouse: false);
        }

        var control = _config.ControllerButton.Value;
        GamepadType padType = GetActiveGamepadType(inputHandler);

        Sprite? padSprite = null;
        string padSymbol = string.Empty;
        if (control == InputControlType.Action1)
        {
            TryGetNativeSkin(HeroActionButton.MENU_SUBMIT, out padSprite, out padSymbol);
        }

        string label = FormatGamepadButton(control, padType);
        return new PromptGlyphInfo(label, padSprite, padSymbol, isMouse: false);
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

    private static void TryGetNativeSkin(HeroActionButton action, out Sprite? sprite, out string symbol)
    {
        sprite = null;
        symbol = string.Empty;

        try
        {
            var ui = UIManager.instance;
            var skins = ui != null ? ui.uiButtonSkins : null;
            if (skins == null)
            {
                return;
            }

            var skin = skins.GetButtonSkinFor(action);
            if (skin != null)
            {
                sprite = skin.sprite;
                symbol = skin.symbol ?? string.Empty;
            }
        }
        catch
        {
            // Fall back cleanly to text badge.
        }
    }

    private static GamepadType GetActiveGamepadType(InputHandler? inputHandler)
    {
        if (inputHandler == null)
        {
            return GamepadType.XBOX_ONE;
        }

        if (inputHandler.ActiveGamepadAlias != GamepadType.NONE && inputHandler.ActiveGamepadAlias != GamepadType.UNKNOWN)
        {
            return inputHandler.ActiveGamepadAlias;
        }

        return inputHandler.activeGamepadType;
    }

    private static string FormatGamepadButton(InputControlType control, GamepadType padType)
    {
        bool isPlayStation = padType == GamepadType.PS4 || padType == GamepadType.PS5 ||
                             padType == GamepadType.PS3_WIN || padType == GamepadType.PS_VITA;
        bool isSwitch = padType == GamepadType.SWITCH_JOYCON_DUAL || padType == GamepadType.SWITCH_PRO_CONTROLLER ||
                        padType == GamepadType.WII_U_GAMEPAD || padType == GamepadType.WII_U_PRO_CONTROLLER ||
                        padType.ToString().IndexOf("SWITCH", StringComparison.OrdinalIgnoreCase) >= 0;

        return control switch
        {
            InputControlType.Action1 => isPlayStation ? "Cross" : isSwitch ? "B" : "A",
            InputControlType.Action2 => isPlayStation ? "Circle" : isSwitch ? "A" : "B",
            InputControlType.Action3 => isPlayStation ? "Square" : isSwitch ? "Y" : "X",
            InputControlType.Action4 => isPlayStation ? "Triangle" : isSwitch ? "X" : "Y",
            InputControlType.LeftBumper => isPlayStation ? "L1" : isSwitch ? "L" : "LB",
            InputControlType.RightBumper => isPlayStation ? "R1" : isSwitch ? "R" : "RB",
            InputControlType.LeftTrigger => isPlayStation ? "L2" : isSwitch ? "ZL" : "LT",
            InputControlType.RightTrigger => isPlayStation ? "R2" : isSwitch ? "ZR" : "RT",
            _ => control.ToString()
        };
    }

    private static string FormatKeyCode(KeyCode key)
    {
        return key switch
        {
            KeyCode.Return => "Enter",
            KeyCode.Space => "Space",
            KeyCode.LeftShift or KeyCode.RightShift => "Shift",
            KeyCode.LeftControl or KeyCode.RightControl => "Ctrl",
            KeyCode.LeftAlt or KeyCode.RightAlt => "Alt",
            _ => key.ToString()
        };
    }
}
