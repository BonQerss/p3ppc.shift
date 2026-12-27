using Reloaded.Hooks.Definitions.X64;
using System.Diagnostics;
using IReloadedHooks = Reloaded.Hooks.ReloadedII.Interfaces.IReloadedHooks;

namespace p3ppc.shift;

internal enum PartyMember : short
{
    MaleProtag = 1,
    Yukari = 2,
    Aigis = 3,
    Mitsuru = 4,
    Junpei = 5,
    Fuuka = 6,
    Akihiko = 7,
    Ken = 8,
    Shinjiro = 9,
    Koromaru = 10,
    FemaleProtag = 99,
}

internal static unsafe class Native
{
    // Battle manager
    internal const int BattleManagerFlagsOffset = 0x0C;
    internal const uint CloseCommandMenuFlag = 0x4000;
    internal const uint AnalysisShowingFlag = 0x20000;
    // Holding the Analysis key only opens it while this is set.
    internal const uint AnalysisAllowedFlag = 0x10000000;
    // No action starts while this is set; scripted battle scenes use it the same way.
    internal const uint HoldTurnStartFlag = 0x80000;
    internal const int SchedulerFlagsOffset = 0x378;
    internal const ushort SchedulerWakeFlag = 0x8;
    // Counts every turn started this battle, One Mores included.
    internal const int TurnCountOffset = 0x37C;
    // Zero-terminated; the head is the actor whose turn it is.
    internal const int TurnOrderOffset = 0x388;
    internal const int TurnOrderCapacity = 12;
    // One More turns waiting to run. These go before the turn order, and the scheduler starts
    // each one in its queued state with the extra turn flag set.
    internal const int ExtraTurnsOffset = 0x3E8;
    internal const int ExtraTurnsCapacity = 12;

    // Battle action
    internal const int ActionStateOffset = 0x0C;
    internal const int ActionControlStateOffset = 0x18;
    internal const int ActionQueuedStateOffset = 0x1A;
    internal const int ActionFlagsOffset = 0x1C;
    internal const ushort ExtraTurnFlag = 0x4;
    internal const ushort OneMoreFlag = 0x8;
    internal const ushort PersonaSwitchedFlag = 0x400;
    internal const int ActionActiveOffset = 0x1E;
    internal const int ActionUnitOffset = 0x38;
    internal const int ActionCommandOffset = 0xAC;
    internal const int ActionCommandArgOffset = 0xAE;
    internal const int ActionTargetListOffset = 0xE8;
    internal const int ActionPreviousOffset = 0x568;
    internal const int ActionNextOffset = 0x570;

    internal const ushort IdleState = 1;
    internal const ushort TurnStartState = 2;
    internal const ushort OneMoreState = 4;
    internal const ushort CommandState = 5;
    internal const ushort AiTurnState = 8;
    internal const ushort StatusCheckState = 0xB;
    internal const ushort AttackState = 0xD;
    // Three pointers per state; the second is its update function.
    internal const int StateTableStride = 0x18;
    internal const ushort FinishedState = 0x22;

    // Target list inside each action: 12 action pointers, then these.
    internal const int TargetCountOffset = 0x68;
    internal const int TargetSelectedOffset = 0x6A;
    internal const int TargetDirtyOffset = 0x6C;
    internal const int TargetListSize = 0x70;
    internal const int TargetListCapacity = 12;

    // Battle unit
    internal const int UnitStateOffset = 0x9C;
    internal const uint UnitGuardingFlag = 0x1;
    internal const int UnitSideOffset = 0xA2;
    internal const int UnitMemberOffset = 0xA4;
    internal const int UnitTargetFlagsOffset = 0xC78;
    internal const uint UnitHighlightFlag = 0x200;
    internal const int UnitBattleInfoOffset = 0xCE0;
    internal const int BattleInfoHpOffset = 0x08;
    internal const int BattleInfoControlOffset = 0x10;
    // Every ailment bit, the same mask the game checks before playing a member's idle motions.
    internal const uint AilmentMask = 0xFFFFF;
    internal const byte DirectCommandsControl = 4;

    // Target marker drawn over each unit.
    internal const int UnitMarkerOffset = 0xCB8;
    internal const int MarkerKindOffset = 0x00;
    internal const int MarkerStateOffset = 0x02;
    internal const int MarkerProgressOffset = 0x04;
    internal const int MarkerAuxOffset = 0x0C;
    internal const int MarkerOriginOffset = 0x10;
    internal const int MarkerFlagsOffset = 0x18;
    internal const int MarkerSize = 0x1A;

    // Battle panel task args
    internal const int TaskArgsOffset = 0x48;
    internal const int TurnArgsMainMenuOffset = 0x198;
    internal const int TurnArgsActionOffset = 0xC48;
    internal const int TurnArgsTargetModeOffset = 0x14D4;
    internal const uint ManualTargetModeFlag = 0x1;

    // Target controller in the panel args. The game runs it every frame while it's active,
    // which gives the vanilla cursor, name label, sounds and navigation.
    internal const int TargetControllerOffset = 0x1270;
    internal const int ControllerFlagsOffset = 0x00;
    internal const int ControllerStateOffset = 0x02;
    internal const int ControllerDelayOffset = 0x04;
    internal const int ControllerCasterOffset = 0x08;
    internal const int ControllerPreviousOffset = 0x10;
    internal const int ControllerListOffset = 0x18;
    internal const int ControllerSkillOffset = 0x20;
    internal const int ControllerNamePanelOffset = 0x28;
    internal const int ControllerSize = 0x30;
    internal const ushort ControllerOneSideFlag = 0x2;
    internal const ushort ControllerActive = 0;
    internal const ushort ControllerConfirmed = 1;
    internal const ushort ControllerIdle = 3;

    // Battle command menu
    internal const int MenuSelectedOffset = 0x04;
    internal const int MenuOptionCount = 7;
    internal const ushort MenuResultNone = 0;
    internal const ushort MenuResultBack = 1;
    internal const ushort MenuResultConfirm = 2;

    // Battle task
    internal const int TaskDependencyTypeOffset = 0x00;
    internal const int TaskDependencyIdOffset = 0x08;
    internal const int TaskDelayOffset = 0x48;
    internal const int TaskOwnerOffset = 0x60;
    internal const int TaskUpdateOffset = 0x70;
    internal const byte WaitForTaskGone = 4;

    internal const ushort CommandCameraId = 0x21;
    // Follows whichever entry is selected in the subject's target list.
    internal const ushort TargetCameraId = 0x22;
    internal const ushort AnalysisCameraId = 0x28;
    internal const ushort VictoryPoseId = 0x14;

    internal const ushort PlayerPartyList = 0;
    internal const int CancelSound = 2;

    internal static GetPartyUnitDelegate? GetPartyUnit;
    internal static CreateCameraTaskDelegate? CreateCameraTask;
    internal static CreateMotionTaskDelegate? CreateMotionTask;
    internal static PlaySoundEffectDelegate? PlaySoundEffect;
    internal static HasStatusDelegate? HasStatus;
    private static EnqueueTaskDelegate? _enqueueTask;

    private static IReloadedHooks _hooks = null!;
    private static nint _battleManagerSlot;
    private static nint _commandStateUpdate;
    private static bool _stateFunctionsSearched;
    private static nint _moduleStart;
    private static nint _moduleEnd;

    internal static nint BattleManager => _battleManagerSlot != 0 ? ReadPtr(_battleManagerSlot) : 0;

    internal static void Initialise(IReloadedHooks hooks)
    {
        _hooks = hooks;
        using (var process = Process.GetCurrentProcess())
        {
            _moduleStart = process.MainModule!.BaseAddress;
            _moduleEnd = _moduleStart + process.MainModule.ModuleMemorySize;
        }

        Utils.SigScan("48 89 5C 24 ?? 57 48 83 EC 20 0F B7 D9 0F B7 FA 48 8D 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 8B 05 ?? ?? ?? ??", "GetPartyUnit", address =>
        {
            GetPartyUnit = hooks.CreateWrapper<GetPartyUnitDelegate>(address, out _);
            _battleManagerSlot = (nint)Utils.GetGlobalAddress(address + 31);
        });

        // Matched partway into the command menu update so a hook on its start doesn't break the scan.
        Utils.SigScan("E8 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ?? 48 8B 89 F0 14 00 00 E8 ?? ?? ?? ?? 83 BB 24 05 00 00 01 75 ?? F3 0F 10 83 20 05 00 00", "CommandStateUpdate", address =>
        {
            _commandStateUpdate = address - 21;
            FindCameraTaskFunctions(address);
        });
    }

    internal static ulong EnqueueTask(nint task) => _enqueueTask!(task, 0);

    internal static bool HasCameraTasks => CreateCameraTask != null && _enqueueTask != null;

    // The command menu update queues the command, target and Analysis cameras as
    // `mov edx, id`, a call that creates the task, then a call (or tail jump) that queues it.
    // Only trust a create/queue pair that at least two of those sites agree on.
    private static void FindCameraTaskFunctions(nint start)
    {
        var pairs = new List<(nint Create, nint Enqueue)>();
        for (int i = 0; i < 0x400; i++)
        {
            nint at = start + i;
            if (ReadByte(at) != 0xBA)
            {
                continue;
            }

            int id = ReadI32(at + 1);
            if (id != CommandCameraId && id != TargetCameraId && id != AnalysisCameraId)
            {
                continue;
            }

            nint create = FindNextCall(at + 5, 16, allowJump: false);
            nint enqueue = create != 0 ? FindNextCall(create + 5, 40, allowJump: true) : 0;
            if (enqueue != 0)
            {
                pairs.Add((GetCallTarget(create), GetCallTarget(enqueue)));
            }
        }

        foreach (var pair in pairs)
        {
            if (pairs.Count(other => other == pair) < 2)
            {
                continue;
            }

            CreateCameraTask = _hooks.CreateWrapper<CreateCameraTaskDelegate>(pair.Create, out _);
            _enqueueTask = _hooks.CreateWrapper<EnqueueTaskDelegate>(pair.Enqueue, out _);
            Utils.LogDebug($"Found the camera task functions at 0x{(nuint)pair.Create:X} and 0x{(nuint)pair.Enqueue:X}.");
            return;
        }

        Utils.LogError("Couldn't find the battle camera functions, so the Shift camera and hand-off scene are off.");
    }

    // The battle menu input only calls the debugger check and PlaySoundEffect(0, 0, 0, sound), so a
    // call right after ecx, edx and r8d are zeroed is the sound function. Two call sites have to agree.
    internal static void FindSoundFunction(nint battleMenuInput)
    {
        var targets = new List<nint>();
        for (int i = 16; i < 0x4E0; i++)
        {
            nint at = battleMenuInput + i;
            if (ReadByte(at) == 0xE8 && ZeroesFirstThreeArgs(at - 16, 16))
            {
                targets.Add(GetCallTarget(at));
            }
        }

        nint sound = targets.FirstOrDefault(target => IsInMainModule(target, 5) && targets.Count(other => other == target) >= 2);
        if (sound == 0)
        {
            Utils.LogError("Couldn't find the sound function, so blocked picks won't play the cancel sound.");
            return;
        }

        PlaySoundEffect = _hooks.CreateWrapper<PlaySoundEffectDelegate>(sound, out _);
        Utils.LogDebug($"Found the sound function at 0x{(nuint)sound:X}.");
    }

    // xor ecx, ecx / xor edx, edx / xor r8d, r8d, in either encoding.
    private static bool ZeroesFirstThreeArgs(nint start, int length)
    {
        bool ecx = false, edx = false, r8d = false;
        for (int i = 0; i < length - 1; i++)
        {
            byte op = ReadByte(start + i);
            byte modrm = ReadByte(start + i + 1);
            bool xor = op == 0x31 || op == 0x33;
            ecx |= xor && modrm == 0xC9;
            edx |= xor && modrm == 0xD2;
            r8d |= op == 0x45 && (modrm == 0x31 || modrm == 0x33) && i + 2 < length && ReadByte(start + i + 2) == 0xC0;
        }
        return ecx && edx && r8d;
    }

    // Searched on first use since it needs both the action state function and the command menu
    // update. The action state table is found through the former and checked against the latter,
    // then a couple of state updates are searched for the functions they call.
    internal static void FindStateFunctions(nint setActionState)
    {
        if (_stateFunctionsSearched)
        {
            return;
        }
        _stateFunctionsSearched = true;

        nint table = FindActionStateTable(setActionState);
        if (table == 0)
        {
            Utils.LogError("Couldn't find the action state table, so the victory pose and ailment checks are off.");
            return;
        }

        FindStatusCheck(ReadPtr(table + StatusCheckState * StateTableStride + 8));
        FindMotionTask(ReadPtr(table + AttackState * StateTableStride + 8));
    }

    private static nint FindActionStateTable(nint setActionState)
    {
        if (setActionState == 0 || _commandStateUpdate == 0)
        {
            return 0;
        }

        for (int i = 0; i < 0x60; i++)
        {
            nint at = setActionState + i;
            byte rex = ReadByte(at);
            if ((rex != 0x48 && rex != 0x4C) || ReadByte(at + 1) != 0x8D || (ReadByte(at + 2) & 0xC7) != 0x05)
            {
                continue;
            }

            nint candidate = at + 7 + ReadI32(at + 3);
            if (IsInMainModule(candidate, 0x40 * StateTableStride) && ReadPtr(candidate + CommandState * StateTableStride + 8) == _commandStateUpdate)
            {
                return candidate;
            }
        }
        return 0;
    }

    // That state's update asks HasStatus(battleInfo, 0x100000), so the call right after
    // `mov edx, 0x100000` is the status check.
    private static void FindStatusCheck(nint update)
    {
        for (int i = 0; IsInMainModule(update, 0x500) && i < 0x500; i++)
        {
            nint at = update + i;
            if (ReadByte(at) != 0xBA || ReadI32(at + 1) != 0x100000)
            {
                continue;
            }

            nint call = FindNextCall(at + 5, 16, allowJump: false);
            nint target = call != 0 ? GetCallTarget(call) : 0;
            if (IsInMainModule(target, 5))
            {
                HasStatus = _hooks.CreateWrapper<HasStatusDelegate>(target, out _);
                Utils.LogDebug($"Found the status check at 0x{(nuint)target:X}.");
                return;
            }
        }

        Utils.LogError("Couldn't find the status check, so members with ailments aren't blocked from Shifting.");
    }

    private static void FindMotionTask(nint attackUpdate)
    {
        if (!IsInMainModule(attackUpdate, 0x800))
        {
            Utils.LogError("Couldn't find the attack state update, so the victory pose is off.");
            return;
        }

        // The constructor is behind a jmp thunk, so check each called thunk's target.
        for (int i = 0; i < 0x800; i++)
        {
            nint at = attackUpdate + i;
            if (ReadByte(at) != 0xE8)
            {
                continue;
            }

            nint thunk = GetCallTarget(at);
            if (!IsInMainModule(thunk, 5) || ReadByte(thunk) != 0xE9)
            {
                continue;
            }

            nint body = GetCallTarget(thunk);
            if (IsInMainModule(body, 0x200) && IsMotionTaskConstructor(body))
            {
                CreateMotionTask = _hooks.CreateWrapper<CreateMotionTaskDelegate>(thunk, out _);
                Utils.LogDebug($"Found the motion task constructor at 0x{(nuint)thunk:X}.");
                return;
            }
        }

        Utils.LogError("Couldn't find the motion task constructor, so the victory pose is off.");
    }

    // It allocates its task with (0x107, 0x18) and treats motions -4 and -5 specially.
    // Either pair is enough to recognise it.
    private static bool IsMotionTaskConstructor(nint body)
    {
        bool taskType = false, argsSize = false, minusFour = false, minusFive = false;
        for (int i = 0; i < 0x200 - 5; i++)
        {
            nint at = body + i;
            byte op = ReadByte(at);
            taskType |= op == 0xB9 && ReadI32(at + 1) == 0x107;
            argsSize |= op == 0xBA && ReadI32(at + 1) == 0x18;
            if (op == 0x83 && ReadByte(at + 1) >= 0xF8)
            {
                minusFour |= ReadByte(at + 2) == 0xFC;
                minusFive |= ReadByte(at + 2) == 0xFB;
            }
        }
        return (taskType && argsSize) || (minusFour && minusFive);
    }

    private static bool IsInMainModule(nint address, int length) => address >= _moduleStart && address + length <= _moduleEnd;

    private static nint FindNextCall(nint start, int range, bool allowJump)
    {
        for (int i = 0; i < range; i++)
        {
            byte op = ReadByte(start + i);
            if (op == 0xE8 || (allowJump && op == 0xE9))
            {
                return start + i;
            }
        }
        return 0;
    }

    private static nint GetCallTarget(nint instruction) => instruction + 5 + ReadI32(instruction + 1);

    internal static nint ReadPtr(nint address) => address == 0 ? 0 : *(nint*)address;
    internal static byte ReadByte(nint address) => *(byte*)address;
    internal static short ReadI16(nint address) => *(short*)address;
    internal static ushort ReadU16(nint address) => *(ushort*)address;
    internal static int ReadI32(nint address) => *(int*)address;
    internal static uint ReadU32(nint address) => *(uint*)address;
    internal static ulong ReadU64(nint address) => *(ulong*)address;

    internal static void WriteByte(nint address, byte value) => *(byte*)address = value;
    internal static void WriteU16(nint address, ushort value) => *(ushort*)address = value;
    internal static void WriteI32(nint address, int value) => *(int*)address = value;
    internal static void WriteU32(nint address, uint value) => *(uint*)address = value;
    internal static void WriteU64(nint address, ulong value) => *(ulong*)address = value;
    internal static void WriteFloat(nint address, float value) => *(float*)address = value;
    internal static void WritePtr(nint address, nint value) => *(nint*)address = value;

    internal static void CopyFrom(nint source, byte[] destination) => new Span<byte>((void*)source, destination.Length).CopyTo(destination);
    internal static void CopyTo(byte[] source, nint destination) => source.CopyTo(new Span<byte>((void*)destination, source.Length));
    internal static void Clear(nint address, int length) => new Span<byte>((void*)address, length).Clear();

    [Function(CallingConventions.Microsoft)]
    internal delegate uint CheckOneMoreDelegate(nint action);

    [Function(CallingConventions.Microsoft)]
    internal delegate void InitBattleTurnDelegate(nint task, nint action);

    [Function(CallingConventions.Microsoft)]
    internal delegate ushort GetBattleMenuInputDelegate(nint menu, int flags);

    [Function(CallingConventions.Microsoft)]
    internal delegate void SetActionStateDelegate(nint action, ushort state);

    [Function(CallingConventions.Microsoft)]
    internal delegate nint GetPartyUnitDelegate(ushort list, short member);

    [Function(CallingConventions.Microsoft)]
    internal delegate nint CreateCameraTaskDelegate(nint action, ushort cameraId);

    [Function(CallingConventions.Microsoft)]
    internal delegate ulong EnqueueTaskDelegate(nint task, byte queue);

    [Function(CallingConventions.Microsoft)]
    internal delegate void PlaySoundEffectDelegate(int arg1, int arg2, int arg3, int sound);

    [Function(CallingConventions.Microsoft)]
    internal delegate int HasStatusDelegate(nint battleInfo, uint mask);

    // The fifth argument (mode) goes on the stack.
    [Function(CallingConventions.Microsoft)]
    internal delegate nint CreateMotionTaskDelegate(nint unit, ushort motion, int arg, float speed, ushort mode);
}
