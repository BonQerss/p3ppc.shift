using static p3ppc.shift.Native;

namespace p3ppc.shift;

internal unsafe partial class Shift
{
    // The skill the vanilla Attack target select hands the controller.
    private const ushort CursorSkillId = 1;

    private static readonly PartyMember[] CandidateMembers =
    {
        PartyMember.MaleProtag, PartyMember.Yukari, PartyMember.Aigis, PartyMember.Mitsuru, PartyMember.Junpei,
        PartyMember.Akihiko, PartyMember.Ken, PartyMember.Shinjiro, PartyMember.Koromaru, PartyMember.FemaleProtag,
    };

    private bool _pickerOpen;
    private nint _pickerDonorUnit;
    private int _savedMenuSelection;

    private readonly List<nint> _candidates = new();
    private readonly Dictionary<nint, nint> _candidateActions = new();
    private int _selectedIndex;
    private nint _highlightedUnit;

    // Target controller the picker is running, or 0 when it's on the manual highlight.
    private nint _nativeCursor;
    private readonly byte[] _savedController = new byte[ControllerSize];

    private readonly byte[] _savedTargetList = new byte[TargetListSize];
    private nint _savedTargetListOwner;
    private readonly Dictionary<nint, byte[]> _savedMarkers = new();
    private readonly Dictionary<nint, uint> _savedHighlightFlags = new();

    // Battle manager whose Analysis key the picker turned off, or 0.
    private nint _analysisHiddenManager;

    private void OpenPicker()
    {
        if (_mainMenu == 0 || GetPartyUnit == null)
        {
            return;
        }

        nint donorUnit = ReadPtr(_currentAction + ActionUnitOffset);
        if (!IsLivingPartyUnit(donorUnit))
        {
            return;
        }

        _pickerDonorUnit = donorUnit;
        BuildCandidateList();
        if (_candidates.Count == 0)
        {
            Utils.LogDebug("No one else in the party can take the turn.");
            _pickerDonorUnit = 0;
            return;
        }

        SaveTargetList();
        SaveTargetMarkers();
        _savedMenuSelection = ReadI32(_mainMenu + MenuSelectedOffset);
        _selectedIndex = 0;
        _highlightedUnit = 0;
        _pickerOpen = true;
        HideAnalysis();

        WriteCandidateTargetList();
        if (!TryStartNativeCursor())
        {
            SetManualTargetMode(true);
            UpdateManualHighlight();
        }

        // The target camera follows the selected entry of the donor's target list.
        QueueCamera(_currentAction, TargetCameraId);

        string candidates = string.Join(", ", _candidates.Select(GetMemberName));
        Utils.LogDebug($"Shift picker opened for {GetMemberName(donorUnit)} ({(_nativeCursor != 0 ? "native cursor" : "manual highlight")}): {candidates}.");
    }

    private void BuildCandidateList()
    {
        _candidates.Clear();
        _candidateActions.Clear();

        foreach (PartyMember member in CandidateMembers)
        {
            if (_candidates.Count >= TargetListCapacity)
            {
                break;
            }

            nint unit = GetPartyUnit!(PlayerPartyList, (short)member);
            if (unit == 0 || unit == _pickerDonorUnit || !IsLivingPartyUnit(unit) || _candidates.Contains(unit))
            {
                continue;
            }

            nint action = FindUnitAction(unit);
            if (action != 0)
            {
                _candidates.Add(unit);
                _candidateActions[unit] = action;
            }
        }
    }

    private void WriteCandidateTargetList()
    {
        nint list = _currentAction + ActionTargetListOffset;
        Clear(list, TargetListSize);
        for (int i = 0; i < _candidates.Count; i++)
        {
            WritePtr(list + i * sizeof(long), _candidateActions[_candidates[i]]);
        }
        WriteU16(list + TargetCountOffset, (ushort)_candidates.Count);
        WriteU16(list + TargetSelectedOffset, 0);
        WriteByte(list + TargetDirtyOffset, 1);
    }

    // Sets the controller up the way the game's own target select does.
    private bool TryStartNativeCursor()
    {
        nint args = _currentTask != 0 ? ReadPtr(_currentTask + TaskArgsOffset) : 0;
        if (args == 0)
        {
            return false;
        }

        // Leave it alone if something else is targeting or this panel has no name label.
        nint controller = args + TargetControllerOffset;
        if (ReadU16(controller + ControllerStateOffset) == ControllerActive || ReadPtr(controller + ControllerNamePanelOffset) == 0)
        {
            Utils.LogDebug("The native cursor is busy, using the manual highlight.");
            return false;
        }

        CopyFrom(controller, _savedController);

        foreach (nint unit in _candidates)
        {
            WriteU16(unit + UnitMarkerOffset + MarkerKindOffset, 0);
            WriteU16(unit + UnitMarkerOffset + MarkerStateOffset, 0);
        }

        WriteU16(controller + ControllerFlagsOffset, (ushort)(ReadU16(controller + ControllerFlagsOffset) | ControllerOneSideFlag));
        WritePtr(controller + ControllerCasterOffset, _currentAction);
        WritePtr(controller + ControllerPreviousOffset, 0);
        WritePtr(controller + ControllerListOffset, _currentAction + ActionTargetListOffset);
        WriteU16(controller + ControllerSkillOffset, CursorSkillId);
        WriteU16(controller + ControllerDelayOffset, 1);

        // Armed last, since the game starts reading the rest as soon as it's active.
        WriteU16(controller + ControllerStateOffset, ControllerActive);

        _nativeCursor = controller;
        return true;
    }

    private void CheckNativeCursor()
    {
        ushort state = ReadU16(_nativeCursor + ControllerStateOffset);
        nint list = _currentAction + ActionTargetListOffset;
        int selected = ReadU16(list + TargetSelectedOffset);

        if (state == ControllerActive)
        {
            _selectedIndex = Math.Clamp(selected, 0, _candidates.Count - 1);
            return;
        }

        nint action = selected < _candidates.Count ? ReadPtr(list + selected * sizeof(long)) : 0;
        nint unit = action != 0 ? ReadPtr(action + ActionUnitOffset) : 0;

        // Like P3R: they stay selectable, but picking them just plays the cancel sound.
        if (state == ControllerConfirmed && IsBlockedRecipient(unit))
        {
            PlaySoundEffect?.Invoke(0, 0, 0, CancelSound);
            ResumeNativeCursor();
            return;
        }

        StopNativeCursor();

        if (state == ControllerConfirmed && IsValidRecipient(unit))
        {
            ApplyShift(unit);
        }
        else
        {
            CancelPicker(log: true, restoreCamera: true);
        }
    }

    // Confirming hid the name label; marking the list dirty brings it back on the same target.
    private void ResumeNativeCursor()
    {
        nint list = _currentAction + ActionTargetListOffset;
        WriteByte(list + TargetDirtyOffset, (byte)(ReadByte(list + TargetDirtyOffset) | 1));
        WriteU16(_nativeCursor + ControllerDelayOffset, 1);
        WriteU16(_nativeCursor + ControllerStateOffset, ControllerActive);
    }

    // Anyone who already Shifted in this chain, or who has an ailment, can't take the One More.
    private bool IsBlockedRecipient(nint unit) => HasAilment(unit) || (_candidateActions.TryGetValue(unit, out nint action) && _shiftChain.Contains(action));

    private static bool HasAilment(nint unit)
    {
        nint battleInfo = unit != 0 ? ReadPtr(unit + UnitBattleInfoOffset) : 0;
        return HasStatus != null && battleInfo != 0 && HasStatus(battleInfo, AilmentMask) != 0;
    }

    // Holding the Analysis key under the picker swaps in its own camera, then the command camera,
    // which leaves the picker's markers drawn against the wrong view. This runs every frame before
    // the command menu checks that key.
    private void HideAnalysis()
    {
        nint manager = BattleManager;
        uint flags = manager != 0 ? ReadU32(manager + BattleManagerFlagsOffset) : 0;
        if ((flags & AnalysisAllowedFlag) != 0)
        {
            WriteU32(manager + BattleManagerFlagsOffset, flags & ~AnalysisAllowedFlag);
            _analysisHiddenManager = manager;
        }
    }

    private void RestoreAnalysis()
    {
        nint manager = BattleManager;
        if (_analysisHiddenManager != 0 && manager == _analysisHiddenManager)
        {
            WriteU32(manager + BattleManagerFlagsOffset, ReadU32(manager + BattleManagerFlagsOffset) | AnalysisAllowedFlag);
        }
        _analysisHiddenManager = 0;
    }

    // Puts the controller back as it was so the game stops reading the picker's list.
    private void StopNativeCursor()
    {
        if (_nativeCursor == 0)
        {
            return;
        }

        CopyTo(_savedController, _nativeCursor);
        if (ReadU16(_nativeCursor + ControllerStateOffset) == ControllerActive)
        {
            WriteU16(_nativeCursor + ControllerStateOffset, ControllerIdle);
        }
        _nativeCursor = 0;
    }

    private void StepSelection(int before, int after)
    {
        if (_candidates.Count <= 1)
        {
            return;
        }

        int forward = (after - before + MenuOptionCount) % MenuOptionCount;
        int step = forward != 0 && forward <= MenuOptionCount / 2 ? 1 : -1;
        _selectedIndex = (_selectedIndex + step + _candidates.Count) % _candidates.Count;
        UpdateManualHighlight();
    }

    private nint GetSelectedUnit() => _selectedIndex >= 0 && _selectedIndex < _candidates.Count ? _candidates[_selectedIndex] : 0;

    private void SetManualTargetMode(bool on)
    {
        nint args = _currentTask != 0 ? ReadPtr(_currentTask + TaskArgsOffset) : 0;
        if (args == 0)
        {
            return;
        }

        uint flags = ReadU32(args + TurnArgsTargetModeOffset);
        WriteU32(args + TurnArgsTargetModeOffset, on ? flags | ManualTargetModeFlag : flags & ~ManualTargetModeFlag);
    }

    // Same marker hand-off the game does between targets, plus its highlight on the selected member.
    private void UpdateManualHighlight()
    {
        if (_currentAction == 0 || _savedTargetListOwner != _currentAction || _candidates.Count == 0)
        {
            return;
        }

        nint list = _currentAction + ActionTargetListOffset;
        WriteU16(list + TargetSelectedOffset, (ushort)_selectedIndex);
        WriteByte(list + TargetDirtyOffset, (byte)(ReadByte(list + TargetDirtyOffset) | 1));

        nint selected = GetSelectedUnit();
        nint previous = _highlightedUnit;
        bool switched = previous != 0 && previous != selected && _savedMarkers.ContainsKey(previous) && _savedMarkers.ContainsKey(selected);
        ulong slideOrigin = switched ? ReadU64(previous + UnitMarkerOffset + MarkerOriginOffset) : 0;

        RestoreTargetMarkers();

        if (switched)
        {
            nint oldMarker = previous + UnitMarkerOffset;
            WriteU16(oldMarker + MarkerStateOffset, 3);
            WriteU16(oldMarker + MarkerFlagsOffset, (ushort)(ReadU16(oldMarker + MarkerFlagsOffset) & 0xFFFC));
            WriteI32(oldMarker + MarkerProgressOffset, 0);

            nint newMarker = selected + UnitMarkerOffset;
            WriteU16(newMarker + MarkerFlagsOffset, (ushort)((ReadU16(newMarker + MarkerFlagsOffset) & 0xFFF1) | 1));
            WriteI32(newMarker + MarkerProgressOffset, 0);
            WriteU16(newMarker + MarkerStateOffset, 2);
            WriteU64(newMarker + MarkerOriginOffset, slideOrigin);
        }

        foreach (nint unit in _candidates)
        {
            uint flags = ReadU32(unit + UnitTargetFlagsOffset) & ~UnitHighlightFlag;
            WriteU32(unit + UnitTargetFlagsOffset, unit == selected ? flags | UnitHighlightFlag : flags);
        }

        if (!switched && selected != 0)
        {
            nint marker = selected + UnitMarkerOffset;
            WriteI32(marker + MarkerProgressOffset, 0);
            WriteI32(marker + MarkerAuxOffset, 0);
            WriteU16(marker + MarkerStateOffset, 1);
        }

        _highlightedUnit = selected;
    }

    private void RefreshCandidates()
    {
        RestoreTargetMarkers();
        BuildCandidateList();
        if (_candidates.Count == 0)
        {
            CancelPicker(log: true, restoreCamera: true);
            return;
        }

        _selectedIndex = Math.Clamp(_selectedIndex, 0, _candidates.Count - 1);
        _highlightedUnit = 0;
        SaveTargetMarkers();
        WriteCandidateTargetList();
        UpdateManualHighlight();
    }

    private void SaveTargetList()
    {
        CopyFrom(_currentAction + ActionTargetListOffset, _savedTargetList);
        _savedTargetListOwner = _currentAction;
    }

    private void SaveTargetMarkers()
    {
        _savedMarkers.Clear();
        _savedHighlightFlags.Clear();
        foreach (nint unit in _candidates)
        {
            byte[] marker = new byte[MarkerSize];
            CopyFrom(unit + UnitMarkerOffset, marker);
            _savedMarkers[unit] = marker;
            _savedHighlightFlags[unit] = ReadU32(unit + UnitTargetFlagsOffset);
        }
    }

    // The units come from the current party and stay valid while the picker is open.
    private void RestoreTargetMarkers()
    {
        foreach ((nint unit, byte[] marker) in _savedMarkers)
        {
            CopyTo(marker, unit + UnitMarkerOffset);
            if (_savedHighlightFlags.TryGetValue(unit, out uint flags))
            {
                WriteU32(unit + UnitTargetFlagsOffset, flags);
            }
        }
    }

    // Only restored through an action that's still in the battle.
    private void RestoreTargetList()
    {
        if (_savedTargetListOwner != 0 && _currentAction != 0 && IsActionInBattle(_currentAction, _savedTargetListOwner))
        {
            CopyTo(_savedTargetList, _savedTargetListOwner + ActionTargetListOffset);
        }
        _savedTargetListOwner = 0;
    }

    private void ResetPicker()
    {
        _pickerOpen = false;
        _pickerDonorUnit = 0;
        _highlightedUnit = 0;
        _candidates.Clear();
        _candidateActions.Clear();
        _selectedIndex = 0;
    }

    // Hands everything the picker touched back to the game, controller first.
    private void ReleasePicker()
    {
        StopNativeCursor();
        SetManualTargetMode(false);
        RestoreAnalysis();
        RestoreTargetMarkers();
        RestoreTargetList();
        _savedMarkers.Clear();
        _savedHighlightFlags.Clear();
    }

    private void CancelPicker(bool log, bool restoreCamera = false)
    {
        if (!_pickerOpen && _savedTargetListOwner == 0 && _savedMarkers.Count == 0)
        {
            return;
        }

        // Same camera the game uses when the command wheel comes back from Analysis.
        if (restoreCamera && _pickerOpen)
        {
            QueueCamera(_currentAction, CommandCameraId);
        }

        ReleasePicker();
        ResetPicker();
        if (_mainMenu != 0)
        {
            WriteI32(_mainMenu + MenuSelectedOffset, _savedMenuSelection);
        }

        if (log)
        {
            Utils.LogDebug("Shift picker closed.");
        }
    }

    // A different turn started under the picker, so the saved pointers can't be trusted.
    // The battle panel lives for the whole battle, so its controller is only released
    // when the new turn is still on that panel.
    private void AbortPicker(bool samePanel)
    {
        Utils.LogDebug("A new turn started while the picker was open.");
        if (samePanel)
        {
            StopNativeCursor();
            SetManualTargetMode(false);
        }
        RestoreAnalysis();

        _nativeCursor = 0;
        ResetPicker();
        _savedTargetListOwner = 0;
        _savedMarkers.Clear();
        _savedHighlightFlags.Clear();
    }
}
