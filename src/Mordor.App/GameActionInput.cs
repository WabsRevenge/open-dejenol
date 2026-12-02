using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Avalonia.Input;

namespace Mordor.App;

internal enum GameAction
{
    MoveForward,
    TurnLeft,
    TurnRight,
    TurnAround,
    TakeStairs,
    OpenChest,
    Fight,
    StopCombat,
    OpenAutomap,
    CastSpells,
    PickupBody,
    DropBody,
    Defend,
    DefendOrDrop,
    SelectNextCharacter,
    ExitToMainMenu,
}

internal static class KeyboardGameActions
{
    public static bool TryMap(KeyEventArgs e, out GameAction action)
    {
        action = e.Key switch
        {
            Key.Up => GameAction.MoveForward,
            Key.Left => GameAction.TurnLeft,
            Key.Right => GameAction.TurnRight,
            Key.Down => GameAction.TurnAround,
            Key.T when e.KeyModifiers == KeyModifiers.None => GameAction.TakeStairs,
            Key.O when e.KeyModifiers == KeyModifiers.None => GameAction.OpenChest,
            Key.F when e.KeyModifiers == KeyModifiers.None => GameAction.Fight,
            Key.Space when e.KeyModifiers == KeyModifiers.None => GameAction.StopCombat,
            Key.F8 when e.KeyModifiers == KeyModifiers.None => GameAction.OpenAutomap,
            Key.C when e.KeyModifiers == KeyModifiers.None => GameAction.CastSpells,
            Key.P when e.KeyModifiers == KeyModifiers.None => GameAction.PickupBody,
            Key.L when e.KeyModifiers == KeyModifiers.None => GameAction.DropBody,
            Key.D when e.KeyModifiers == KeyModifiers.None => GameAction.DefendOrDrop,
            Key.N when e.KeyModifiers == KeyModifiers.None => GameAction.SelectNextCharacter,
            Key.Q when e.KeyModifiers == KeyModifiers.None => GameAction.ExitToMainMenu,
            _ => (GameAction)(-1),
        };
        return (int)action >= 0;
    }
}

internal enum SdlGamepadButton
{
    South = 0,
    East = 1,
    West = 2,
    North = 3,
    Back = 4,
    Guide = 5,
    Start = 6,
    LeftStick = 7,
    RightStick = 8,
    LeftShoulder = 9,
    RightShoulder = 10,
    DpadUp = 11,
    DpadDown = 12,
    DpadLeft = 13,
    DpadRight = 14,
    Misc1 = 15,
    RightPaddle1 = 16,
    LeftPaddle1 = 17,
    RightPaddle2 = 18,
    LeftPaddle2 = 19,
    Touchpad = 20,
    Misc2 = 21,
    Misc3 = 22,
    Misc4 = 23,
    Misc5 = 24,
    Misc6 = 25,
    Count = 26,
}

internal enum SdlGamepadAxis
{
    LeftX = 0,
    LeftY = 1,
}

/// <summary>Reads the first SDL-mapped gamepad and reports logical actions, never keyboard events.</summary>
internal sealed class GamepadInput : IDisposable
{
    private const string Lib = "SDL3";
    private const uint InitGamepad = 0x00002000;
    private const int DeadZone = 16000;
    private static readonly GameAction[] RepeatingActions =
    {
        GameAction.MoveForward, GameAction.TurnLeft, GameAction.TurnRight, GameAction.TurnAround,
    };

    private readonly HashSet<GameAction> _previous = new();
    private readonly Dictionary<GameAction, DateTime> _repeatAt = new();
    private IntPtr _gamepad;
    private uint _instanceId;
    private bool _disposed;

    public string? Error { get; private set; }

    public static bool TryInitialize(out string? error)
    {
        try
        {
            if (!SDL_InitSubSystem(InitGamepad))
            {
                error = Marshal.PtrToStringUTF8(SDL_GetError()) ?? "SDL could not initialize gamepad support.";
                return false;
            }
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            error = ex.Message;
            return false;
        }
    }

    public IReadOnlyList<GameAction> Poll()
    {
        if (_disposed) return Array.Empty<GameAction>();
        try
        {
            SDL_PumpEvents();
            EnsureConnectedGamepad();
            if (_gamepad == IntPtr.Zero) return UpdateActions(new HashSet<GameAction>());

            var active = new HashSet<GameAction>();
            AddButton(active, SdlGamepadButton.DpadUp, GameAction.MoveForward);
            AddButton(active, SdlGamepadButton.DpadRight, GameAction.TurnRight);
            AddButton(active, SdlGamepadButton.DpadDown, GameAction.TurnAround);
            AddButton(active, SdlGamepadButton.DpadLeft, GameAction.TurnLeft);
            AddButton(active, SdlGamepadButton.South, GameAction.OpenChest);
            AddButton(active, SdlGamepadButton.East, GameAction.StopCombat);
            AddButton(active, SdlGamepadButton.West, GameAction.Fight);
            AddButton(active, SdlGamepadButton.North, GameAction.CastSpells);
            bool back = SDL_GetGamepadButton(_gamepad, SdlGamepadButton.Back);
            bool start = SDL_GetGamepadButton(_gamepad, SdlGamepadButton.Start);
            if (back && start) active.Add(GameAction.ExitToMainMenu);
            else
            {
                if (back) active.Add(GameAction.DropBody);
                if (start) active.Add(GameAction.OpenAutomap);
            }
            AddButton(active, SdlGamepadButton.LeftStick, GameAction.Defend);
            AddButton(active, SdlGamepadButton.RightStick, GameAction.SelectNextCharacter);
            AddButton(active, SdlGamepadButton.LeftShoulder, GameAction.PickupBody);
            AddButton(active, SdlGamepadButton.RightShoulder, GameAction.TakeStairs);

            short x = SDL_GetGamepadAxis(_gamepad, SdlGamepadAxis.LeftX);
            short y = SDL_GetGamepadAxis(_gamepad, SdlGamepadAxis.LeftY);
            if (x <= -DeadZone) active.Add(GameAction.TurnLeft);
            if (x >= DeadZone) active.Add(GameAction.TurnRight);
            if (y <= -DeadZone) active.Add(GameAction.MoveForward);
            if (y >= DeadZone) active.Add(GameAction.TurnAround);
            Error = null;
            return UpdateActions(active);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            Error = ex.Message;
            CloseGamepad();
            return Array.Empty<GameAction>();
        }
    }

    private void EnsureConnectedGamepad()
    {
        int count;
        IntPtr ids = SDL_GetGamepads(out count);
        if (ids == IntPtr.Zero)
        {
            if (_gamepad != IntPtr.Zero) CloseGamepad();
            return;
        }

        try
        {
            if (count <= 0)
            {
                if (_gamepad != IntPtr.Zero) CloseGamepad();
                return;
            }
            uint first = unchecked((uint)Marshal.ReadInt32(ids));
            bool found = false;
            for (int i = 0; i < count; i++)
                if (unchecked((uint)Marshal.ReadInt32(ids, i * sizeof(uint))) == _instanceId)
                {
                    found = true;
                    break;
                }
            if (_gamepad != IntPtr.Zero && (!found || first != _instanceId)) CloseGamepad();
            if (_gamepad == IntPtr.Zero)
            {
                _gamepad = SDL_OpenGamepad(first);
                if (_gamepad != IntPtr.Zero) _instanceId = first;
                else Error = Marshal.PtrToStringUTF8(SDL_GetError()) ?? "SDL could not open the connected gamepad.";
            }
        }
        finally { SDL_free(ids); }
    }

    private void AddButton(HashSet<GameAction> active, SdlGamepadButton button, GameAction action)
    {
        if (SDL_GetGamepadButton(_gamepad, button)) active.Add(action);
    }

    private IReadOnlyList<GameAction> UpdateActions(HashSet<GameAction> active)
    {
        var now = DateTime.UtcNow;
        var pressed = new List<GameAction>();
        foreach (GameAction action in Enum.GetValues<GameAction>())
        {
            if (!active.Contains(action)) continue;
            bool repeat = Array.IndexOf(RepeatingActions, action) >= 0;
            if (!_previous.Contains(action) || repeat && _repeatAt.TryGetValue(action, out DateTime next) && now >= next)
            {
                pressed.Add(action);
                _repeatAt[action] = now + (repeat && !_previous.Contains(action)
                    ? TimeSpan.FromMilliseconds(325)
                    : TimeSpan.FromMilliseconds(140));
            }
        }
        foreach (GameAction action in _previous)
            if (!active.Contains(action)) _repeatAt.Remove(action);
        _previous.Clear();
        _previous.UnionWith(active);
        return pressed;
    }

    private void CloseGamepad()
    {
        if (_gamepad != IntPtr.Zero) SDL_CloseGamepad(_gamepad);
        _gamepad = IntPtr.Zero;
        _previous.Clear();
        _repeatAt.Clear();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        CloseGamepad();
    }

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_InitSubSystem(uint flags);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_PumpEvents();

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_GetGamepads(out int count);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_free(IntPtr memory);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_OpenGamepad(uint instanceId);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern void SDL_CloseGamepad(IntPtr gamepad);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool SDL_GetGamepadButton(IntPtr gamepad, SdlGamepadButton button);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern short SDL_GetGamepadAxis(IntPtr gamepad, SdlGamepadAxis axis);

    [DllImport(Lib, CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr SDL_GetError();
}
