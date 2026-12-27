using System.Runtime.InteropServices;
using static p3ppc.shift.Native;

namespace p3ppc.shift;

internal unsafe partial class Shift
{
    // Battle task delays, roughly 30 a second. The pose hold is about the length of the victory pose.
    private const float DonorShotDelay = 40.0f;
    private const float PoseHoldDelay = 50.0f;
    private const float SceneTimeout = 300.0f;

    private nint _sceneManager;
    private nint _sceneDonorAction;
    private readonly byte[] _sceneDonorTargets = new byte[TargetListSize];

    // The scene's safety timeout while it's still queued. The next turn waits for every queued
    // battle task, so it's cut short once the scene ends on time.
    private nint _timeoutTask;

    private bool _holdingTurnStart;
    private nint _holdManager;

    // Front shot of the donor, then the camera moves to the recipient as they strike their victory
    // pose, then their turn starts. It's one target camera on the donor with their target list set
    // to [donor, recipient]: the camera reframes when the selection changes, just like scrolling in
    // the picker, so a timed task only has to select the recipient.
    private void PlayHandOffScene(nint manager, nint donorAction, nint recipientAction, nint recipientUnit)
    {
        if (!_config.ShiftCamera)
        {
            return;
        }

        if (!_config.ShiftPresentation)
        {
            QueueCamera(recipientAction, CommandCameraId);
            return;
        }

        FindStateFunctions(_setActionStateAddress);

        ulong owner = ReadU64(recipientAction);
        nint camera = PrepareCameraTask(donorAction, TargetCameraId, owner);
        nint focusRecipient = PrepareCameraTask(recipientAction, CommandCameraId, owner);
        nint endShot = PrepareCameraTask(recipientAction, CommandCameraId, owner);
        nint end = PrepareCameraTask(recipientAction, CommandCameraId, owner);
        nint timeout = PrepareCameraTask(recipientAction, CommandCameraId, owner);
        if (camera == 0 || focusRecipient == 0 || endShot == 0 || end == 0 || timeout == 0)
        {
            QueueCamera(recipientAction, CommandCameraId);
            return;
        }

        SetSceneTargetList(manager, donorAction, recipientAction);
        EnqueueTask(camera);

        WritePtr(focusRecipient + TaskUpdateOffset, (nint)(delegate* unmanaged<nint, long>)&OnFocusRecipient);
        WriteFloat(focusRecipient + TaskDelayOffset, DonorShotDelay);
        ulong focusId = EnqueueTask(focusRecipient);

        // Motion tasks finish as soon as the pose starts, so the pose only needs to start with
        // the camera move. The end shot below gives it time to play.
        nint pose = CreateMotionTask != null ? CreateMotionTask(recipientUnit, VictoryPoseId, 0, 1.0f, 0) : 0;
        if (pose != 0)
        {
            SetTaskDependency(pose, focusId);
            WriteU64(pose + TaskOwnerOffset, owner);
            EnqueueTask(pose);
        }

        // Ending on the recipient's command camera also takes the camera off the donor's
        // target list before it's restored.
        WriteFloat(endShot + TaskDelayOffset, DonorShotDelay + PoseHoldDelay);
        ulong endShotId = EnqueueTask(endShot);

        HoldTurnStart(manager);

        nint onSceneEnd = (nint)(delegate* unmanaged<nint, long>)&OnSceneEnd;
        WritePtr(end + TaskUpdateOffset, onSceneEnd);
        SetTaskDependency(end, endShotId);
        EnqueueTask(end);

        WritePtr(timeout + TaskUpdateOffset, (nint)(delegate* unmanaged<nint, long>)&OnSceneTimeout);
        WriteFloat(timeout + TaskDelayOffset, SceneTimeout);
        EnqueueTask(timeout);
        _timeoutTask = timeout;

        Utils.LogDebug("Hand-off scene started.");
    }

    private void SetSceneTargetList(nint manager, nint donorAction, nint recipientAction)
    {
        nint list = donorAction + ActionTargetListOffset;
        CopyFrom(list, _sceneDonorTargets);
        _sceneManager = manager;
        _sceneDonorAction = donorAction;

        Clear(list, TargetListSize);
        WritePtr(list, donorAction);
        WritePtr(list + sizeof(long), recipientAction);
        WriteU16(list + TargetCountOffset, 2);
        WriteU16(list + TargetSelectedOffset, 0);
        WriteByte(list + TargetDirtyOffset, 1);
    }

    private bool IsSceneInBattle() => _sceneDonorAction != 0 && BattleManager == _sceneManager;

    private void FocusSceneRecipient()
    {
        if (!IsSceneInBattle())
        {
            return;
        }

        nint list = _sceneDonorAction + ActionTargetListOffset;
        WriteU16(list + TargetSelectedOffset, 1);
        WriteByte(list + TargetDirtyOffset, (byte)(ReadByte(list + TargetDirtyOffset) | 1));
    }

    // Puts the donor's target list back, then lets the next turn start. Safe to call twice.
    // Only restore the list once the target camera has stopped reading it; left alone, it
    // just holds [donor, recipient], which are both still valid actions.
    private void FinishScene(string reason, bool restoreList = true)
    {
        if (restoreList && IsSceneInBattle())
        {
            CopyTo(_sceneDonorTargets, _sceneDonorAction + ActionTargetListOffset);
        }

        _sceneManager = 0;
        _sceneDonorAction = 0;

        if (!_holdingTurnStart)
        {
            return;
        }

        nint manager = BattleManager;
        if (manager != 0 && manager == _holdManager)
        {
            WriteU32(manager + BattleManagerFlagsOffset, ReadU32(manager + BattleManagerFlagsOffset) & ~HoldTurnStartFlag);
        }
        _holdingTurnStart = false;
        _holdManager = 0;
        Utils.LogDebug($"Hand-off scene ended ({reason}).");
    }

    private void EndSceneOnTime()
    {
        FinishScene("finished");

        // Still queued, since it only clears this field when it runs. With no delay left it runs
        // on the next tick and does nothing.
        if (_timeoutTask != 0)
        {
            WriteFloat(_timeoutTask + TaskDelayOffset, 0);
            _timeoutTask = 0;
        }
    }

    [UnmanagedCallersOnly]
    private static long OnSceneTimeout(nint args)
    {
        try
        {
            if (_instance != null)
            {
                _instance._timeoutTask = 0;
                _instance.FinishScene("timed out");
            }
        }
        catch (Exception exception)
        {
            Utils.LogError("Failed to end the hand-off scene.", exception);
        }
        return 1;
    }

    // If another scene already holds turn start, it stays theirs to release.
    private void HoldTurnStart(nint manager)
    {
        uint flags = ReadU32(manager + BattleManagerFlagsOffset);
        if ((flags & HoldTurnStartFlag) != 0)
        {
            return;
        }

        WriteU32(manager + BattleManagerFlagsOffset, flags | HoldTurnStartFlag);
        _holdManager = manager;
        _holdingTurnStart = true;
    }

    // Battle task updates get the task's args and return 1 when done.
    [UnmanagedCallersOnly]
    private static long OnFocusRecipient(nint args)
    {
        try
        {
            _instance?.FocusSceneRecipient();
        }
        catch (Exception exception)
        {
            Utils.LogError("Failed to move the hand-off camera.", exception);
        }
        return 1;
    }

    [UnmanagedCallersOnly]
    private static long OnSceneEnd(nint args)
    {
        try
        {
            _instance?.EndSceneOnTime();
        }
        catch (Exception exception)
        {
            Utils.LogError("Failed to end the hand-off scene.", exception);
        }
        return 1;
    }

    // Queued the same way the game queues its own camera changes.
    private void QueueCamera(nint subjectAction, ushort cameraId)
    {
        if (!_config.ShiftCamera)
        {
            return;
        }

        nint task = PrepareCameraTask(subjectAction, cameraId, subjectAction != 0 ? ReadU64(subjectAction) : 0);
        if (task != 0)
        {
            EnqueueTask(task);
        }
    }

    // The game tags each action's tasks with the action's first qword as the owner.
    private static nint PrepareCameraTask(nint subjectAction, ushort cameraId, ulong owner)
    {
        if (!HasCameraTasks || subjectAction == 0 || !IsPartyUnit(ReadPtr(subjectAction + ActionUnitOffset)))
        {
            return 0;
        }

        nint task = CreateCameraTask!(subjectAction, cameraId);
        if (task != 0)
        {
            WriteU64(task + TaskOwnerOffset, owner);
        }
        return task;
    }

    // Holds the task back until the given task is gone.
    private static void SetTaskDependency(nint task, ulong taskId)
    {
        WriteByte(task + TaskDependencyTypeOffset, WaitForTaskGone);
        WriteU64(task + TaskDependencyIdOffset, taskId);
    }
}
