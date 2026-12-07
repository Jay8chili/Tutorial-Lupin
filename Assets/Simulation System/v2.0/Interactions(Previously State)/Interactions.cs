using System;
using UnityEngine;
using System.Collections;
using UnityEngine.Events;
using UnityEngine.Serialization;
using SimulationSystem.V02.Simulation.Managers;


public abstract class Interactions : MonoBehaviour
{
    #region properties
    public float Time;
    protected Timer InteractionTimer;
    public float elapsedTime;

    protected bool IsStarted;
    protected bool IsOngoing;
    protected bool IsSuspended;
    protected bool IsCompleted;

    /// <summary>
    /// True while the player is actively performing this interaction — gazing at the
    /// object, holding the grab, and so on. Distinct from <c>canInteract</c>, which
    /// only means "allowed to". Public so AssessmentManager can tell an interaction
    /// the player has already engaged from one that has merely been made available.
    /// </summary>
    public bool IsEngaged => IsStarted || IsOngoing;

    protected Coroutine activeCoroutine;

    // FormerlySerializedAs keeps existing scene/prefab data that was saved when this was a
    // plain public field named "canInteract" — renaming the backing field without this would
    // silently reset every already-authored canInteract value back to false.
    [SerializeField, FormerlySerializedAs("canInteract")]
    private bool _canInteract = false;

    /// <summary>
    /// Single choke point for every "canInteract" read/write in the codebase (SimulationManager,
    /// DetectInteraction, AssessmentManager, MoveToHelper, etc. all assign this directly).
    /// Routing every assignment through here — rather than trusting each call site to also
    /// toggle a collider — is what makes GrabInteraction's collider-follows-canInteract behavior
    /// foolproof: it cannot get out of sync no matter which system flips the flag.
    /// </summary>
    public bool canInteract
    {
        get => _canInteract;
        set
        {
            if (_canInteract == value) return;
            _canInteract = value;
            OnCanInteractChanged(value);
        }
    }

    /// <summary>Override to react whenever canInteract actually changes value (not re-set to the same value).</summary>
    protected virtual void OnCanInteractChanged(bool value) { }
    #endregion

    #region Radial UI
    [Header("Radial Progress UI")]
    // Base returns null — subclasses override to expose their radialUI reference
    protected virtual RadialInteractionUI RadialUI => null;
    #endregion

    #region Highlight

    [Header("Interaction Highlight")]
    [Tooltip("Show a progress fill + outline effect while this interaction is active.")]
    public bool enableHighlight = false;

    [Tooltip("Renderer to highlight. If empty, uses the Renderer on this GameObject.")]
    public Renderer highlightTarget;

    [Tooltip("Material using Bot/Interaction shader. Auto-created if left empty.")]
    public Material highlightMaterial;

    private static readonly int ID_Progress = Shader.PropertyToID("_Progress");
    private static readonly int ID_Visible = Shader.PropertyToID("_Visible");

    private Renderer _highlightRenderer;
    private MaterialPropertyBlock _highlightBlock;
    private Material[] _originalMaterials;
    private Material[] _highlightMaterials;
    private bool _highlightReady = false;

    private void SetupHighlight()
    {
        if (!enableHighlight) return;

        _highlightRenderer = highlightTarget != null
            ? highlightTarget
            : GetComponent<Renderer>();

        if (_highlightRenderer == null)
        {
            enableHighlight = false;
            return;
        }

        if (highlightMaterial == null)
        {
            var shader = Shader.Find("Bot/InteractionForTransparentMat");
            if (shader == null)
            {
                enableHighlight = false;
                return;
            }
            highlightMaterial = new Material(shader);
        }

        _highlightBlock = new MaterialPropertyBlock();
        _originalMaterials = _highlightRenderer.sharedMaterials;

        // One extra slot — the single combined material handles both outline and progress.
        _highlightMaterials = new Material[_originalMaterials.Length + 1];
        _originalMaterials.CopyTo(_highlightMaterials, 0);
        _highlightMaterials[_highlightMaterials.Length - 1] = highlightMaterial;

        // Add the slot permanently so HideHighlight/ShowHighlight only toggle
        // _Visible and _Progress — the slot itself never gets removed.
        _highlightRenderer.materials = _highlightMaterials;

        _highlightReady = true;

        // Start fully hidden
        SetProgressAndVisibility(0f, false);
    }

    protected virtual void OnRendererReady(Renderer renderer) { }

    private void SetProgressAndVisibility(float progress, bool outlineVisible)
    {
        if (!_highlightReady || _highlightRenderer == null) return;
        _highlightRenderer.GetPropertyBlock(_highlightBlock);
        _highlightBlock.SetFloat(ID_Progress, Mathf.Clamp01(progress));
        _highlightBlock.SetFloat(ID_Visible, outlineVisible ? 1f : 0f);
        _highlightRenderer.SetPropertyBlock(_highlightBlock);
    }

    private void SetHighlightProgress(float progress)
    {
        if (!enableHighlight || !_highlightReady || _highlightRenderer == null) return;
        _highlightRenderer.GetPropertyBlock(_highlightBlock);
        _highlightBlock.SetFloat(ID_Progress, Mathf.Clamp01(progress));
        _highlightRenderer.SetPropertyBlock(_highlightBlock);
    }

    // ShowHighlight / HideHighlight now just toggle _Visible and reset _Progress.
    // The material slot stays in the array permanently.
    private void ShowHighlight()
    {
        if (!enableHighlight || !_highlightReady) return;
        SetProgressAndVisibility(0f, true);    // progress starts at 0, overlay visible
    }

    private void HideHighlight()
    {
        if (!_highlightReady) return;
        SetProgressAndVisibility(0f, false);   // both off
    }

    #endregion

    // Outline is now handled by the combined shader via _Visible.
    // Subclasses no longer need a separate material slot — this base
    // implementation drives _Visible on the shared highlight material.
    protected virtual void SetOutlineVisible(bool visible)
    {
        if (!enableHighlight || !_highlightReady || _highlightRenderer == null) return;
        _highlightRenderer.GetPropertyBlock(_highlightBlock);
        _highlightBlock.SetFloat(ID_Visible, visible ? 1f : 0f);
        _highlightRenderer.SetPropertyBlock(_highlightBlock);
    }




    // ── Activation Events ─────────────────────────────────────────────────────
    // Called externally to activate / deactivate this interaction.
    // Distinct from the lifecycle events below which fire during the interaction itself.

    [Header("Activation")]
    [Tooltip("Invoke to activate this interaction (calls StartInteraction).")]
    public UnityEvent OnActivateInteraction;

    [Tooltip("Invoke to deactivate this interaction (calls StopInteraction).")]
    public UnityEvent OnDeactivateInteraction;

    // OnActivateInteraction / OnDeactivateInteraction are for external Inspector hooks only.
    // SimulationState calls StartInteraction() / StopInteraction() directly via virtual dispatch,
    // so no runtime listener is needed here. Adding one would cause a double-call.
    private void SetupActivationEvents() { }

    // ── Lifecycle Events (fired by the interaction itself) ────────────────────
    #region UnityEvents
    public UnityEvent OnInteractionStartedEvent;
    public UnityEvent<float> OnInteractionOngoingEvent;
    public UnityEvent OnInteractionSuspendedEvent;
    public UnityEvent OnInteractionCompletedEvent;

    protected Action OnInteractionTimerStartedEvent;
    protected Action OnInteractionTimerEndedEvent;
    /*
 * make Wrong Ineraction events
    public UnityEvent OnInteractionStartedEvent;
    public UnityEvent<float> OnInteractionOngoingEvent;
    public UnityEvent OnInteractionSuspendedEvent;
    public UnityEvent OnInteractionCompletedEvent;*/
    #endregion

    #region Override Methods

    public virtual void OnEnable()
    {
        InteractionTimer.OnTimerStart += OnInteractionTimerStart;
        InteractionTimer.OnTimerEnd += OnInteractionTimerEnd;
        InteractionTimer.OnTimerRunning += GetElapsedTimeValue;
    }

    public virtual void OnDisable()
    {
        InteractionTimer.OnTimerStart -= OnInteractionTimerStart;
        InteractionTimer.OnTimerEnd -= OnInteractionTimerEnd;
        InteractionTimer.OnTimerRunning -= GetElapsedTimeValue;

        // InteractionTimer now runs its wait loop as a coroutine on this MonoBehaviour, and Unity
        // silently kills any running coroutine the instant its host is disabled — without letting
        // it reach its own cleanup code. Explicitly stopping here guarantees _isRunning is reset
        // to false, so a later re-enable can never find the timer permanently stuck "running".
        InteractionTimer?.StopTimer(true);
    }

    public virtual void Awake()
    {
        InteractionTimer = new(Time, this);
        SetupHighlight();
        SetupActivationEvents();
    }

    public virtual void Start() { }
    public virtual void Update() { }

    public virtual void StartInteraction()
    {
        canInteract = true;
        SetOutlineVisible(true);

        RadialUI?.Show();   // Shows the radial UI if this interaction has one assigned
    }

    public virtual void StopInteraction()
    {
        if (this is GrabInteraction && this.GetComponent<GrabInteraction>().DontReleaseOnStateEnd)
        {
            //do nothing ig
            RadialUI?.Hide();   // Hides the radial UI if this interaction has one assigned

        }
        else
        {
            canInteract = false;
            RadialUI?.Hide();   // Hides the radial UI if this interaction has one assigned

        }
    }

    public virtual void StartTimer()
    {
        InteractionTimer.StartTimer();
    }

    public virtual void StopTimer(bool resetTimer)
    {
        InteractionTimer.StopTimer(resetTimer);
    }

    private void GetElapsedTimeValue(float TimerValue)
    {
        elapsedTime = TimerValue;

        // TimerValue is already normalized 0..1 by Timer.UpdateTimer via InverseLerp
        if (enableHighlight && _highlightReady)
            SetHighlightProgress(elapsedTime);

        RadialUI?.SetProgress(elapsedTime);     // Updates the radial UI 

        OnInteractionUpdate();
        OnInteractionOngoingEvent?.Invoke(TimerValue);
    }

    public virtual void OnInteractionTimerEnd()
    {
        OnInteractionComplete();
    }

    public virtual void OnInteractionTimerStart() { }

    #endregion


    #region Abstract Methods
    protected abstract IEnumerator ExecuteInteraction();
    #endregion


    #region Interaction Logic

    public virtual void OnInteractionStart()
    {
        if (IsStarted) return;

        IsOngoing = false;
        IsCompleted = false;
        IsSuspended = false;
        IsStarted = true;

        ShowHighlight();
        SetOutlineVisible(false);   // outline off while actively interacting

        RadialUI?.Show();    // re-assert here — counteracts any Hide() that snuck in

        SoundManager.PlayInteractionStart();

        //RadialUI?.Show();   // Shows the radial UI if this interaction has one assigned

        OnInteractionStartedEvent?.Invoke();
    }

    public virtual void OnInteractionUpdate()
    {
        IsSuspended = false;
        IsStarted = false;
        IsCompleted = false;
        IsOngoing = true;

        SoundManager.PlayInteractionOngoing();
    }

    public virtual void OnInteractionComplete()
    {
        // FIX: Guard against double-completion. If already completed,
        // don't re-fire events or re-stop coroutines.
        if (IsCompleted) return;

        IsSuspended = false;
        IsStarted = false;
        IsOngoing = false;
        IsCompleted = true;

        SetHighlightProgress(1f);
        HideHighlight();
        SetOutlineVisible(false);


        SoundManager.PlayInteractionComplete();


        OnInteractionCompletedEvent?.Invoke();

        if (activeCoroutine != null)
        {
            StopCoroutine(activeCoroutine);
            activeCoroutine = null;
        }

        RadialUI?.SetProgress(1f);  // Ensure radial UI shows full progress at completion           
        RadialUI?.Hide();   // Hides the radial UI at the end of the interaction
    }

    public virtual void OnInteractionSuspend()
    {
        if (IsSuspended) return;

        // FIX: Once an interaction is completed, a late suspend (e.g. player
        // releasing the grabbed object after the timer already finished)
        // must NOT overwrite the IsCompleted flag. Without this guard the
        // WaitUntil(() => HasInteractionEnded()) in SimulationState never
        // sees true, and the state machine gets permanently stuck.
        if (IsCompleted) return;

        IsOngoing = false;
        IsStarted = false;
        IsCompleted = false;
        IsSuspended = true;

        HideHighlight();
        SetOutlineVisible(true);    // outline shows when interaction is suspended

        SoundManager.PlayInteractionSuspend();

        OnInteractionSuspendedEvent?.Invoke();
    }

    #endregion


    #region Return Current Interaction State

    public bool HasInteractionStarted() => IsStarted;
    public bool HasInteractionEnded() => IsCompleted;
    public bool HasInteractioncancelled() => IsSuspended;
    public bool IsInteractionBeingPerformed() => IsOngoing;

    #endregion


    public virtual void ResetInteraction()
    {
        IsStarted = false;
        IsOngoing = false;
        IsSuspended = false;
        IsCompleted = false;
        elapsedTime = 0f;

        HideHighlight();
        SetHighlightProgress(0f);
        SetOutlineVisible(false);

        if (activeCoroutine != null)
        {
            StopCoroutine(activeCoroutine);
            activeCoroutine = null;
        }

        if (InteractionTimer != null)
            StopTimer(true);

        // Only hide radial UI if interaction is not active
        // ResetInteraction fires during state setup AFTER StartInteraction
        // which would wipe the Show() call
        if (!canInteract)
            RadialUI?.Hide();
        else
            RadialUI?.SetProgress(0f);  // just reset progress, keep it visible
    }

    // ── Simulation pause hooks ───────────────────────────────────────────
    // canInteract = false only blocks NEW input (trigger enters, pinches, gaze frames). An
    // interaction the player is already mid-way through keeps its InteractionTimer coroutine
    // running, so a gaze/detect/hold would quietly complete during a hint prompt. SimulationManager
    // calls these around the canInteract flip so the timer actually halts.

    /// <summary>
    /// Called by SimulationManager.PauseSimulation BEFORE canInteract is cleared. Default: an
    /// engaged interaction is suspended (subclasses stop their timer, honouring resetTimer), so
    /// the player re-engages after the prompt. Override for interactions that must resume instead.
    /// </summary>
    public virtual void OnSimulationPaused()
    {
        if (IsEngaged) OnInteractionSuspend();
    }

    /// <summary>Called by SimulationManager.ResumeSimulation AFTER canInteract is restored.</summary>
    public virtual void OnSimulationResumed() { }

    public void SetRadialUIVisible(bool visible)
    {
        if (visible) RadialUI?.Show();
        else RadialUI?.Hide();
    }

    // ── Step Save State ─────────────────────────────────────────────────
    // Captured right before this interaction's own turn (and once up-front for the whole
    // state) so RestartCurrentInteraction / RestartCurrentState can put things back exactly
    // as they were. No-op by default — override in interactions that move objects or hold
    // state worth undoing (see GrabInteraction, DetectInteraction).

    public virtual void CaptureStepState() { }
    public virtual void RestoreStepState() { }
}
