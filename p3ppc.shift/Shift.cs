using p3ppc.InputLibrary.Interfaces;
using p3ppc.shift.Configuration;
using Reloaded.Hooks.Definitions;
using Reloaded.Mod.Interfaces;
using static p3ppc.shift.Native;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;

namespace p3ppc.shift;

// On a One More command turn, the Shift button opens a party-only target picker. Confirming hands the
// One More to that member, like Shift in P3R. Their own turn stays where it was.
internal unsafe partial class Shift
{
    // Native task callbacks are static, so they reach the instance through this.
    private static Shift? _instance;

    private IHook<CheckOneMoreDelegate>? _checkOneMoreHook;
    private IHook<InitBattleTurnDelegate>? _initBattleTurnHook;
    private IHook<GetBattleMenuInputDelegate>? _battleMenuInputHook;
    private IHook<SetActionStateDelegate>? _setActionStateHook;
    private SetActionStateDelegate? _setActionState;
    private nint _setActionStateAddress;

    private Config _config;

    private nint _pendingOneMoreAction;
    private bool _oneMoreActive;
    private nint _currentTask;
    private nint _currentAction;
    private nint _mainMenu;

    private IInputHook? _input;
    private int _keyboard;
    private int _controller;
    private long _menuSeenAt;
    private long _shiftPressedAt;

    // Everyone who has Shifted in the current chain. They can't be Shifted to again.
    private readonly List<nint> _shiftChain = new();
    private nint _lastRecipient;

    internal Shift(IReloadedHooks hooks, IModLoader modLoader, Config config)
    {
        _instance = this;
        _config = config;

        if (modLoader.GetController<IInputHook>()?.TryGetTarget(out var input) == true)
        {
            _input = input;
            _input.OnInput += OnInput;
        }
        else
        {
            Utils.LogError("P3P Input Library isn't loaded, so Shift can't be used.");
        }

        Utils.SigScan("48 89 5C 24 ?? 57 48 83 EC 20 48 89 CF 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 8B 47 ??", "CheckOneMore", address =>
        {
            _checkOneMoreHook = hooks.CreateHook<CheckOneMoreDelegate>(CheckOneMore, address).Activate();
        });

        Utils.SigScan("48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 57 48 83 EC 60 48 8B 05 ?? ?? ?? ?? 48 31 E0 48 89 44 24 ?? 48 89 CB", "InitBattleTurn", address =>
        {
            _initBattleTurnHook = hooks.CreateHook<InitBattleTurnDelegate>(InitBattleTurn, address).Activate();
        });

        Utils.SigScan("40 53 57 48 83 EC 48", "GetBattleMenuInput", address =>
        {
            FindSoundFunction(address);
            _battleMenuInputHook = hooks.CreateHook<GetBattleMenuInputDelegate>(GetBattleMenuInput, address).Activate();
        });

        Utils.SigScan("48 89 5C 24 ?? 57 48 83 EC 20 48 8B F9 0F B7 DA 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 0F B7 47 ??", "SetActionState", address =>
        {
            _setActionStateAddress = address;
            _setActionState = hooks.CreateWrapper<SetActionStateDelegate>(address, out _);
            _setActionStateHook = hooks.CreateHook<SetActionStateDelegate>(SetActionState, address).Activate();
        });
    }

    internal void UpdateConfig(Config config)
    {
        _config = config;
        if (config.Enabled)
        {
            return;
        }

        CancelPicker(log: false);
        FinishScene("Shift was turned off", restoreList: false);
        _shiftChain.Clear();
        _lastRecipient = 0;
        _pendingOneMoreAction = 0;
        _oneMoreActive = false;
    }

    // The attack state sets the One More flag on the action right after this returns non-zero.
    private uint CheckOneMore(nint action)
    {
        uint result = _checkOneMoreHook!.OriginalFunction(action);

        // Every attack runs this, so another action getting here means the game refused the pending One More.
        if (action != _pendingOneMoreAction)
        {
            _pendingOneMoreAction = 0;
        }

        if (!_config.Enabled || result == 0 || action == 0 || !IsPartyUnit(ReadPtr(action + ActionUnitOffset)))
        {
            return result;
        }

        _pendingOneMoreAction = action;
        Utils.LogDebug($"{GetActionName(action)} earned a One More.");
        return result;
    }

    private void InitBattleTurn(nint task, nint action)
    {
        ushort flags = action != 0 ? ReadU16(action + ActionFlagsOffset) : (ushort)0;
        bool isOneMore = action != 0 && (action == _pendingOneMoreAction || (flags & OneMoreFlag) != 0);

        // The chain carries on through the last recipient's bonus turns and ends with anyone else's turn.
        if (action != _lastRecipient || (flags & ExtraTurnFlag) == 0)
        {
            _shiftChain.Clear();
            _lastRecipient = 0;
        }

        // The game moved on while the picker was open.
        if (_pickerOpen)
        {
            if (action == _currentAction)
            {
                CancelPicker(log: false);
            }
            else
            {
                AbortPicker(samePanel: task == _currentTask);
            }
        }

        FinishScene("a turn started", restoreList: false);
        _initBattleTurnHook!.OriginalFunction(task, action);

        nint args = task != 0 ? ReadPtr(task + TaskArgsOffset) : 0;
        _currentTask = task;
        _currentAction = action;
        _mainMenu = args != 0 ? args + TurnArgsMainMenuOffset : 0;

        _oneMoreActive = isOneMore && action != 0 && IsPartyUnit(ReadPtr(action + ActionUnitOffset));
        if (_oneMoreActive)
        {
            _pendingOneMoreAction = 0;
            Utils.LogDebug($"{GetActionName(action)} is on a One More. Press {_config.ShiftButton} to Shift.");
        }
    }

    private ushort GetBattleMenuInput(nint menu, int flags)
    {
        if (!_config.Enabled)
        {
            return _battleMenuInputHook!.OriginalFunction(menu, flags);
        }

        // Only the command menu takes the press, or another menu polled in the same frame could use it up.
        bool shiftPressed = false;
        if (menu == _mainMenu && _mainMenu != 0)
        {
            long now = Environment.TickCount64;
            Volatile.Write(ref _menuSeenAt, now);
            shiftPressed = now - Interlocked.Exchange(ref _shiftPressedAt, 0) < 100;
        }

        if (_pickerOpen)
        {
            HideAnalysis();
            return HandlePickerInput(menu, flags, shiftPressed);
        }

        if (shiftPressed && CanOpenPicker())
        {
            // Like P3R, a member with an ailment can't Shift their One More away.
            FindStateFunctions(_setActionStateAddress);
            if (HasAilment(ReadPtr(_currentAction + ActionUnitOffset)))
            {
                PlaySoundEffect?.Invoke(0, 0, 0, CancelSound);
                return MenuResultNone;
            }

            OpenPicker();
            return MenuResultNone;
        }

        return _battleMenuInputHook!.OriginalFunction(menu, flags);
    }

    private void SetActionState(nint action, ushort state)
    {
        if (_retiringDonor != 0)
        {
            action = RetireDonor(action, state);
        }
        _setActionStateHook!.OriginalFunction(action, state);
    }

    private bool CanOpenPicker()
    {
        nint manager = BattleManager;
        if (_currentAction == 0 || manager == 0 || !IsPartyUnit(ReadPtr(_currentAction + ActionUnitOffset)))
        {
            return false;
        }

        // Its camera would take over the picker's.
        if ((ReadU32(manager + BattleManagerFlagsOffset) & AnalysisShowingFlag) != 0)
        {
            return false;
        }
        return _oneMoreActive || _pendingOneMoreAction == _currentAction || (ReadU16(_currentAction + ActionFlagsOffset) & OneMoreFlag) != 0;
    }

    private ushort HandlePickerInput(nint menu, int flags, bool shiftPressed)
    {
        if (menu != _mainMenu)
        {
            Utils.LogDebug("Another menu took input while the picker was open.");
            CancelPicker(log: true);
            return _battleMenuInputHook!.OriginalFunction(menu, flags);
        }

        // The game's target controller handles input itself; only its result matters here.
        if (_nativeCursor != 0)
        {
            CheckNativeCursor();
            return MenuResultNone;
        }

        if (shiftPressed)
        {
            CancelPicker(log: true, restoreCamera: true);
            return MenuResultNone;
        }

        // Left and right turn the command wheel. Treat that as a step through the
        // candidates, then put the wheel back.
        int before = ReadI32(menu + MenuSelectedOffset);
        ushort result = _battleMenuInputHook!.OriginalFunction(menu, flags);
        int after = ReadI32(menu + MenuSelectedOffset);
        if (after != before)
        {
            StepSelection(before, after);
        }
        WriteI32(menu + MenuSelectedOffset, _savedMenuSelection);

        if (result == MenuResultBack)
        {
            CancelPicker(log: true, restoreCamera: true);
        }
        else if (result == MenuResultConfirm)
        {
            nint selected = GetSelectedUnit();
            if (IsBlockedRecipient(selected))
            {
                PlaySoundEffect?.Invoke(0, 0, 0, CancelSound);
            }
            else if (IsValidRecipient(selected))
            {
                ApplyShift(selected);
            }
            else
            {
                RefreshCandidates();
            }
        }

        return MenuResultNone;
    }

    // Input Library calls this while the game reads the pad, so a consumed button never reaches the game
    private void OnInput(int input, bool risingEdge, bool keyboard)
    {
        ref int last = ref keyboard ? ref _keyboard : ref _controller;
        int pressed = input & ~last;
        last = input;

        int button = (int)_config.ShiftButton;
        // The command menu runs every frame, so a gap means it isn't up
        if (!_config.Enabled || (pressed & button) == 0 || _mainMenu == 0 || Environment.TickCount64 - Volatile.Read(ref _menuSeenAt) > 50)
        {
            return;
        }

        if (_pickerOpen || CanOpenPicker())
        {
            _input!.Consume(button);
            Volatile.Write(ref _shiftPressedAt, Environment.TickCount64);
        }
    }

    private static bool IsPartyUnit(nint unit)
    {
        if (unit == 0 || ReadByte(unit + UnitSideOffset) != 0)
        {
            return false;
        }

        short member = ReadI16(unit + UnitMemberOffset);
        return member == (short)PartyMember.MaleProtag || member == (short)PartyMember.FemaleProtag || (member >= (short)PartyMember.Yukari && member <= (short)PartyMember.Koromaru);
    }

    private static bool IsLivingPartyUnit(nint unit)
    {
        if (!IsPartyUnit(unit))
        {
            return false;
        }

        nint battleInfo = ReadPtr(unit + UnitBattleInfoOffset);
        return battleInfo != 0 && ReadI16(battleInfo + BattleInfoHpOffset) > 0;
    }

    private static string GetActionName(nint action) => GetMemberName(action != 0 ? ReadPtr(action + ActionUnitOffset) : 0);

    private static string GetMemberName(nint unit)
    {
        if (unit == 0)
        {
            return "Unknown";
        }
        if (ReadByte(unit + UnitSideOffset) != 0)
        {
            return "Enemy";
        }

        short member = ReadI16(unit + UnitMemberOffset);
        return member switch
        {
            (short)PartyMember.MaleProtag => "Protagonist",
            (short)PartyMember.FemaleProtag => "Protagonist",
            >= (short)PartyMember.Yukari and <= (short)PartyMember.Koromaru => ((PartyMember)member).ToString(),
            _ => $"Member {member}",
        };
    }
}
