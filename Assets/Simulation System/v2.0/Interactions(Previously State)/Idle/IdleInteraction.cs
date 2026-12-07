using System.Collections;
using UnityEngine;

public class IdleInteraction : Interactions
{
    public bool resetTimer;

    [Tooltip("If true, this interaction will not complete on its own — " +
             "call Advance() from an external script or UnityEvent to move to the next step.")]
    public bool waitForManualAdvance = false;

    // Called by a UnityEvent, button, or any external script to complete
    // this interaction when waitForManualAdvance is true.
    public void Advance()
    {
        if (!waitForManualAdvance) return;
        OnInteractionComplete();
    }

    public override void StartInteraction()
    {
        IsStarted = true;
        base.StartInteraction();
        OnInteractionStart();
    }

    public override void OnInteractionStart()
    {
        base.OnInteractionStart();
        StartCoroutine(ExecuteInteraction());
    }

    public override void OnInteractionUpdate()
    {
        base.OnInteractionUpdate();
    }

    public override void OnInteractionSuspend()
    {
        base.OnInteractionSuspend();
        StopTimer(resetTimer);
    }

    public override void OnInteractionComplete()
    {
        base.OnInteractionComplete();
        StopCoroutine(ExecuteInteraction());
    }

    // An idle step is a self-running wait with no player input to re-engage it, so unlike the
    // base behaviour (suspend, player re-engages) it freezes its elapsed time on pause and
    // picks up where it left off on resume.
    private bool _timerFrozenByPause;

    public override void OnSimulationPaused()
    {
        if (!IsEngaged || IsCompleted || waitForManualAdvance) return;
        _timerFrozenByPause = true;
        StopTimer(false);   // keep elapsed time
    }

    public override void OnSimulationResumed()
    {
        if (!_timerFrozenByPause) return;
        _timerFrozenByPause = false;
        if (!IsCompleted) StartTimer();
    }

    protected override IEnumerator ExecuteInteraction()
    {
        // When waiting for manual advance, skip the timer entirely and
        // just loop until Advance() triggers OnInteractionComplete.
        if (waitForManualAdvance)
        {
            while (!IsCompleted)
            {
                OnInteractionUpdate();
                yield return null;
            }
            yield break;
        }

        StartTimer();

        if (canInteract)
        {
            if (IsCompleted)
            {
                OnInteractionComplete();
            }

            while (!IsCompleted)
            {
                OnInteractionUpdate();
                yield return null;
            }
        }
    }
}