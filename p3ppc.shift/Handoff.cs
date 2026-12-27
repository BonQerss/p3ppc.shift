using static p3ppc.shift.Native;

namespace p3ppc.shift;

internal unsafe partial class Shift
{
    private const int MaxActionListLength = 64;

    private nint _retiringDonor;
    private nint _retireManager;
    private int _retireTurnCount;

    // The donor's One More goes to the recipient, like Shift in P3R. The recipient keeps their own
    // turn, so if they were next they go again straight after. A One More turn doesn't count as a
    // turn, so buffs don't tick down and turn-start effects don't fire.
    private void ApplyShift(nint recipientUnit)
    {
        nint manager = BattleManager;
        nint donorAction = _currentAction;
        nint recipientAction = _candidateActions.TryGetValue(recipientUnit, out nint action) ? action : 0;
        int slot = FindExtraTurnIndex(manager, donorAction);
        if (slot < 0)
        {
            slot = FindExtraTurnIndex(manager, 0);
        }

        string? reject = null;
        if (!IsValidRecipient(recipientUnit))
        {
            reject = "they can't take a turn right now";
        }
        else if (manager == 0 || _currentTask == 0 || _setActionState == null)
        {
            reject = "the battle isn't ready";
        }
        else if (recipientAction == 0 || recipientAction == donorAction)
        {
            reject = "their battle action couldn't be found";
        }
        else if (HasAilment(recipientUnit) || HasAilment(ReadPtr(donorAction + ActionUnitOffset)))
        {
            reject = "someone has an ailment";
        }
        else if (ReadU16(recipientAction + ActionStateOffset) != IdleState)
        {
            reject = "they're busy";
        }
        else if (FindExtraTurnIndex(manager, recipientAction) >= 0)
        {
            reject = "they already have a One More waiting";
        }
        else if (slot < 0)
        {
            reject = "there's no room for another One More";
        }

        if (reject != null)
        {
            Utils.LogWarning($"Couldn't Shift to {GetMemberName(recipientUnit)}: {reject}.");
            CancelPicker(log: false, restoreCamera: true);
            return;
        }

        LogTurnOrder(manager, "before Shift");
        ReleasePicker();

        // The donor's turn is over, but they stay at the front while the One Mores play out, the
        // same as during any One More, and RetireDonor moves them back afterwards. A donor
        // passing on someone else's Shift still has their own turn to come.
        if (donorAction != _lastRecipient && ReadPtr(manager + TurnOrderOffset) == donorAction)
        {
            _retiringDonor = donorAction;
            _retireManager = manager;
            _retireTurnCount = ReadI32(manager + TurnCountOffset);
        }

        ushort donorFlags = ReadU16(donorAction + ActionFlagsOffset);
        GiveOneMore(recipientAction, recipientUnit);
        WritePtr(manager + ExtraTurnsOffset + slot * sizeof(long), recipientAction);

        WriteU16(donorAction + ActionFlagsOffset, (ushort)(donorFlags & ~(OneMoreFlag | ExtraTurnFlag)));
        WriteU16(donorAction + ActionQueuedStateOffset, 0);
        WriteU16(donorAction + ActionCommandOffset, 0);
        WriteU16(donorAction + ActionCommandArgOffset, 0);
        CloseCommandMenu(manager);

        // The scene holds turn start before the scheduler is woken, so the recipient can't start mid-scene.
        PlayHandOffScene(manager, donorAction, recipientAction, recipientUnit);
        WriteU16(manager + SchedulerFlagsOffset, (ushort)(ReadU16(manager + SchedulerFlagsOffset) | SchedulerWakeFlag));
        _setActionState!(donorAction, FinishedState);
        LogTurnOrder(manager, "after Shift");

        _shiftChain.Add(donorAction);
        _lastRecipient = recipientAction;
        _pendingOneMoreAction = recipientAction;
        _oneMoreActive = false;
        ResetPicker();
        Utils.Log($"{GetActionName(donorAction)} Shifted to {GetMemberName(recipientUnit)}.");

        // The scheduler owns the recipient now, so this turn's menu is no longer touched.
        _currentAction = 0;
        _mainMenu = 0;
    }

    // Set up the way the game starts a One More: the scheduler sets the extra turn flag and
    // starts the action in its queued state.
    private static void GiveOneMore(nint action, nint unit)
    {
        ushort flags = (ushort)(ReadU16(action + ActionFlagsOffset) & ~(OneMoreFlag | ExtraTurnFlag));

        // A protagonist who switched Persona on their last turn can switch again.
        short member = ReadI16(unit + UnitMemberOffset);
        if (member == (short)PartyMember.MaleProtag || member == (short)PartyMember.FemaleProtag)
        {
            flags = (ushort)(flags & ~PersonaSwitchedFlag);
        }

        // The game only ever queues a One More on an action with this flag set. The donor may already
        // have lost theirs by now, so it's set here rather than copied over.
        WriteU16(action + ActionFlagsOffset, (ushort)(flags | OneMoreFlag));
        WriteU16(action + ActionControlStateOffset, IsDirectCommands(unit) ? CommandState : AiTurnState);
        WriteU16(action + ActionQueuedStateOffset, OneMoreState);
        WriteU16(action + ActionCommandOffset, 0);
        WriteU16(action + ActionCommandArgOffset, 0);

        // Acting ends their guard, the same as when the game starts an action.
        WriteU32(unit + UnitStateOffset, ReadU32(unit + UnitStateOffset) & ~UnitGuardingFlag);
    }

    // The protagonist is always on Direct Commands.
    private static bool IsDirectCommands(nint unit)
    {
        short member = ReadI16(unit + UnitMemberOffset);
        if (member == (short)PartyMember.MaleProtag || member == (short)PartyMember.FemaleProtag)
        {
            return true;
        }

        nint battleInfo = ReadPtr(unit + UnitBattleInfoOffset);
        return battleInfo != 0 && ReadByte(battleInfo + BattleInfoControlOffset) == DirectCommandsControl;
    }

    // Same writes the game makes when it closes the command menu.
    private void CloseCommandMenu(nint manager)
    {
        nint args = _currentTask != 0 ? ReadPtr(_currentTask + TaskArgsOffset) : 0;
        if (args == 0)
        {
            return;
        }

        WriteU16(args + TurnArgsMainMenuOffset, (ushort)(ReadU16(args + TurnArgsMainMenuOffset) | 4));
        WriteU32(manager + BattleManagerFlagsOffset, ReadU32(manager + BattleManagerFlagsOffset) | CloseCommandMenuFlag);
        WriteU32(args + 0xF0, ReadU32(args + 0xF0) & ~2u);
        WritePtr(args + TurnArgsActionOffset, 0);
        WriteU16(args + 0xE8, 0);
    }

    // Runs on every action state change while a donor is waiting to go to the back. Once the
    // last One More of the chain has finished, the donor's turn is over: they go to the back,
    // where the game would have put them if their own One More had played out. If that was
    // somehow missed and the game starts the donor's turn again, the next member starts instead.
    private nint RetireDonor(nint action, ushort state)
    {
        nint donor = _retiringDonor;
        nint manager = BattleManager;
        if (manager != _retireManager || ReadI32(manager + TurnCountOffset) < _retireTurnCount || ReadPtr(manager + TurnOrderOffset) != donor)
        {
            _retiringDonor = 0;
            return action;
        }

        if (action != donor)
        {
            if (ReadPtr(manager + ExtraTurnsOffset) == 0)
            {
                _retiringDonor = 0;
                SendToBackOfTurnOrder(manager, donor);
                LogTurnOrder(manager, "after the Shift chain");
            }
            return action;
        }

        if (state != TurnStartState)
        {
            return action;
        }

        _retiringDonor = 0;
        nint next = ReadPtr(manager + TurnOrderOffset + sizeof(long));
        if ((ReadU16(donor + ActionFlagsOffset) & ExtraTurnFlag) != 0 || next == 0 || ReadU16(next + ActionStateOffset) != IdleState)
        {
            return action;
        }

        SendToBackOfTurnOrder(manager, donor);

        // Same control state the game gives a turn as it starts it.
        nint unit = ReadPtr(next + ActionUnitOffset);
        bool direct = unit != 0 && ReadByte(unit + UnitSideOffset) == 0 && IsDirectCommands(unit);
        WriteU16(next + ActionControlStateOffset, direct ? CommandState : AiTurnState);

        Utils.LogDebug($"{GetActionName(donor)} already had their turn, so {GetActionName(next)} goes next.");
        LogTurnOrder(manager, "after the Shift chain");
        return next;
    }

    private static void SendToBackOfTurnOrder(nint manager, nint action)
    {
        nint queue = manager + TurnOrderOffset;
        if (ReadPtr(queue) != action)
        {
            return;
        }

        int last = 0;
        while (last + 1 < TurnOrderCapacity && ReadPtr(queue + (last + 1) * sizeof(long)) != 0)
        {
            WritePtr(queue + last * sizeof(long), ReadPtr(queue + (last + 1) * sizeof(long)));
            last++;
        }
        WritePtr(queue + last * sizeof(long), action);
    }

    // action == 0 finds a free slot.
    private static int FindExtraTurnIndex(nint manager, nint action)
    {
        for (int i = 0; manager != 0 && i < ExtraTurnsCapacity; i++)
        {
            if (ReadPtr(manager + ExtraTurnsOffset + i * sizeof(long)) == action)
            {
                return i;
            }
        }
        return -1;
    }

    private static void LogTurnOrder(nint manager, string label)
    {
        if (!Utils.DebugEnabled || manager == 0)
        {
            return;
        }

        Utils.LogDebug($"Turn order {label}: {DescribeQueue(manager + TurnOrderOffset, TurnOrderCapacity)}. One Mores waiting: {DescribeQueue(manager + ExtraTurnsOffset, ExtraTurnsCapacity)}.");
    }

    private static string DescribeQueue(nint queue, int capacity)
    {
        var names = new List<string>();
        for (int i = 0; i < capacity; i++)
        {
            nint action = ReadPtr(queue + i * sizeof(long));
            if (action == 0)
            {
                break;
            }
            names.Add(GetActionName(action));
        }
        return names.Count > 0 ? string.Join(", ", names) : "none";
    }

    // Must be one of this picker's candidates and still in the battle.
    private bool IsValidRecipient(nint unit)
    {
        if (unit == 0 || unit == _pickerDonorUnit || !IsLivingPartyUnit(unit))
        {
            return false;
        }
        return _candidates.Contains(unit) && _candidateActions.TryGetValue(unit, out nint action) && IsActionInBattle(_currentAction, action);
    }

    private nint FindUnitAction(nint unit)
    {
        if (_currentAction == 0 || unit == 0)
        {
            return 0;
        }

        nint action = FindFirstAction(_currentAction);
        for (int i = 0; i < MaxActionListLength && action != 0; i++)
        {
            if ((ReadU16(action + ActionActiveOffset) & 1) != 0 && ReadPtr(action + ActionUnitOffset) == unit)
            {
                return action;
            }
            action = ReadPtr(action + ActionNextOffset);
        }
        return 0;
    }

    private static bool IsActionInBattle(nint knownAction, nint action)
    {
        if (knownAction == 0 || action == 0)
        {
            return false;
        }

        nint node = FindFirstAction(knownAction);
        for (int i = 0; i < MaxActionListLength && node != 0; i++)
        {
            if (node == action)
            {
                return true;
            }
            node = ReadPtr(node + ActionNextOffset);
        }
        return false;
    }

    private static nint FindFirstAction(nint action)
    {
        for (int i = 0; i < MaxActionListLength; i++)
        {
            nint previous = ReadPtr(action + ActionPreviousOffset);
            if (previous == 0)
            {
                break;
            }
            action = previous;
        }
        return action;
    }
}
