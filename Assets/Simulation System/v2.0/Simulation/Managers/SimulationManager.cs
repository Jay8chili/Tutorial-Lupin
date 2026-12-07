using SimulationSystem.V02.Simulation.Managers;
using SimulationSystem.V02.StateInteractions;
using System;
using System.CodeDom.Compiler;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class SimulationManager : MonoBehaviour
{
    public bool ByPassSimulationApiLogs = false;
    public bool ShowBot = true;
    [Tooltip("Assign state GameObjects (in order). Each state GameObject should have a State component.")]
    public List<GameObject> states;

    private int currentIndex = -1;
    public SimulationState currentState { get; private set; }

    public static SimulationManager Instance;

    public GameObject setModeUI;
    public GameObject simulationCompletedPanel;

    [Tooltip("Button on the Simulation Complete panel that returns to the platform home scene. " +
             "Leave empty to auto-find the first CustomButton (or UI Button) under that panel. " +
             "Only needed if the panel has more than one button and the wrong one gets picked.")]
    public GameObject returnToHomeButton;

    [HideInInspector] public SimulationMode simulationMode { get; private set; }

    [Header("Grab Settings")]
    [Tooltip("Global grab behaviour. Individual GrabInteraction objects can override this.")]
    public GrabBehaviour grabBehaviour = GrabBehaviour.GrabWithPinch;

    [Tooltip("Legacy: hold the trigger to hold the object, release the trigger to drop it.\n" +
             "Toggle: press the trigger once to grab, releasing it does nothing — press again to release.\n" +
             "Proximity-grabbed objects are unaffected by this setting either way.")]
    public GrabTriggerMechanism grabTriggerMechanism = GrabTriggerMechanism.Legacy;

    // ── Intro ─────────────────────────────────────────────────────────────
    [Header("Intro Settings")]
    [Tooltip("Panel to show during the intro. Starts inactive; hidden automatically when audio ends.")]
    public GameObject introPanel;

    [Tooltip("Audio clip to play during the intro. If null, intro phase is skipped.")]
    public AudioClip introClip;

    [Tooltip("None = full flow (intro → setMode → simulation).\n" +
             "SkipIntro = skip intro, show setModeUI directly.\n" +
             "SkipAll = skip intro and setMode, start simulation immediately.")]
    public StartupOverride startupOverride = StartupOverride.None;

    [Header("Simulation Events")]
    public UnityEvent SimulationIntroStarted;
    public UnityEvent SimulationIntroCompleted;
    public UnityEvent SimulationStart;
    public UnityEvent SimulationEnd;
    public UnityEvent SimulationPaused;
    public UnityEvent SimulationResumed;

    // ── Pause State ───────────────────────────────────────────────────────
    private bool _isPaused;
    public bool isPaused => _isPaused;

    private Dictionary<Interactions, bool> _pausedInteractFlags = new Dictionary<Interactions, bool>();


    private void Awake()
    {
        setModeUI.SetActive(false);



        if (Instance != null)
        {


            // Destroy(gameObject);
        }


        Instance = this;
    }



    private void Start()
    {
        states.Clear();

        for (int i = 0; i < gameObject.transform.childCount; i++)
        {
            if (transform.GetChild(i).gameObject.activeInHierarchy &&
                transform.GetChild(i).gameObject.GetComponent<SimulationState>() != null)
            {
                states.Add(transform.GetChild(i).gameObject);
            }
        }

        // Overwrite each state's authored prompt text/audio with the active
        // language's translations, if a per-simulation language pack was pre-fetched
        // (ContentManager.DownloadSimulationLanguageAsset) before this bundle's scene
        // was activated. Auto-attached since bundle scenes don't author this
        // component themselves. No-op in the default/authored language.
        if (!LocalizationManager.Instance.IsDefaultLanguage)
        {
            SimulationLocalizationInjector injector = GetComponent<SimulationLocalizationInjector>();
            if (injector == null) injector = gameObject.AddComponent<SimulationLocalizationInjector>();
            injector.CaptureAndInject();
        }

        // Wait for the injector only when it is actually running. The injector is only
        // created above for a non-default language; in the default language nothing would
        // ever raise AllStatesLanguagesAssigned, so subscribing there left the mode panel /
        // intro / start waiting forever. (LocalizationManager.Instance is never null - its
        // getter creates one - so it was not a usable condition.)
        bool waitForLanguage = !ByPassSimulationApiLogs && !LocalizationManager.Instance.IsDefaultLanguage;

        Action onLanguageReady = startupOverride switch
        {
            StartupOverride.SkipAll => StartSimulationAfterLanguageIsInected,
            StartupOverride.SkipIntro => ShowSetMode,
            _ => ShowIntro,
        };

        if (!waitForLanguage)
        {
            onLanguageReady();
            return;
        }

        SimulationLocalizationInjector.AllStatesLanguagesAssigned += onLanguageReady;

        // Safety net: if the event never arrives (pack still downloading past the
        // deadline, an exception the injector could not contain, anything else), show
        // the panel anyway in the authored language rather than nothing. The handlers
        // are one-shot, so if the event does arrive first this is a harmless no-op.
        StartCoroutine(LanguageReadyFallback(onLanguageReady, 10f));
        if(setModeUI == null)
        {
            SetMode(0);
        }
    }

    private IEnumerator LanguageReadyFallback(Action onLanguageReady, float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);

        if (_languageHandled) yield break;

        Debug.LogWarning($"[SimulationManager] Language pack not ready after {seconds:0}s - continuing with authored content.");
        onLanguageReady();
    }

    // Set by whichever of the three handlers runs first; guards the fallback above.
    private bool _languageHandled;

    private void OnDestroy()
    {
        // AllStatesLanguagesAssigned is STATIC, so it outlives this scene. Without this,
        // every return-home-and-relaunch left the previous (destroyed) manager's handler
        // on it: the next launch fired that dead handler first, which threw on its
        // destroyed setModeUI and could stop the live handler from ever running.
        UnsubscribeLanguageHandlers();
    }

    private void UnsubscribeLanguageHandlers()
    {
        _languageHandled = true;
        SimulationLocalizationInjector.AllStatesLanguagesAssigned -= StartSimulationAfterLanguageIsInected;
        SimulationLocalizationInjector.AllStatesLanguagesAssigned -= ShowSetMode;
        SimulationLocalizationInjector.AllStatesLanguagesAssigned -= ShowIntro;
    }

    /// <summary>
    /// For Guided Assessment Panel
    /// </summary>
    /// <returns></returns>

    private void ShowSetMode()
    {
        UnsubscribeLanguageHandlers();   // one-shot
        setModeUI.SetActive(true);
    }

    // ─────────────────────────────────────────────
    // MODE BUTTON LOCK
    // ─────────────────────────────────────────────
    // The mode buttons are CustomButtons inside the bundle's mode panel; they only react
    // through their trigger Collider. For the first few seconds after the panel appears
    // every button is locked (collider off) and dimmed (CanvasGroup alpha), so a hand
    // already near the panel can't pick a mode by accident. After that every button is
    // usable - cooldown is NOT applied here on purpose: pressing a mode that is in
    // cooldown lets the server refuse it (429) and SessionManager shows the cooldown
    // panel with the reason and unlock time. Runs from the platform's code, so it works
    // for already-built bundles without a rebuild.

    [Tooltip("Seconds the mode buttons stay locked after the mode panel appears.")]
    [SerializeField] private float modeButtonsLockSeconds = 2f;

    [Tooltip("Alpha the mode buttons are dimmed to while locked.")]
    [Range(0f, 1f)]
    [SerializeField] private float modeButtonsLockedAlpha = 0.4f;

    private bool _modeUIWasActive;
    private float _modeIntroLockUntil;      // realtime; every button locked before this
    private bool _modeIntroLockApplied;
    private readonly List<CustomButton> _modeButtons = new List<CustomButton>();
    private readonly Dictionary<CanvasGroup, float> _authoredModeAlpha = new Dictionary<CanvasGroup, float>();

    private void LateUpdate()
    {
        // Watch the panel rather than hooking each caller: it is shown by ShowSetMode,
        // by SessionManager after a failed/refused session start, and possibly by
        // Inspector events inside a bundle.
        bool active = setModeUI != null && setModeUI.activeInHierarchy;

        if (active && !_modeUIWasActive)    // panel just appeared: lock everything
        {
            CacheModeButtons();
            _modeIntroLockUntil = Time.realtimeSinceStartup + modeButtonsLockSeconds;
            SetAllModeButtonsUsable(false);
            _modeIntroLockApplied = true;
        }

        // Realtime, so a paused timescale cannot leave the buttons locked forever.
        if (active && _modeIntroLockApplied && Time.realtimeSinceStartup >= _modeIntroLockUntil)
        {
            SetAllModeButtonsUsable(true);
            _modeIntroLockApplied = false;
        }

        // Panel hidden mid-lock: put the bundle's buttons back exactly as authored.
        if (!active && _modeUIWasActive && _modeIntroLockApplied)
        {
            SetAllModeButtonsUsable(true);
            _modeIntroLockApplied = false;
        }

        _modeUIWasActive = active;
    }

    private void CacheModeButtons()
    {
        _modeButtons.Clear();

        foreach (var b in setModeUI.GetComponentsInChildren<CustomButton>(true))
        {
            if (b == null) continue;
            _modeButtons.Add(b);

            var group = b.GetComponent<CanvasGroup>();
            if (group == null) group = b.gameObject.AddComponent<CanvasGroup>();

            // First sighting only, so a re-shown panel never records our own dimmed alpha as "authored".
            if (!_authoredModeAlpha.ContainsKey(group)) _authoredModeAlpha[group] = group.alpha;
        }
    }

    private void SetAllModeButtonsUsable(bool usable)
    {
        foreach (var b in _modeButtons)
            if (b != null) SetModeButtonUsable(b, usable);
    }

    private void SetModeButtonUsable(CustomButton button, bool usable)
    {
        var col = button.GetComponent<Collider>();
        if (col != null && col.enabled != usable) col.enabled = usable;

        var group = button.GetComponent<CanvasGroup>();
        if (group != null && _authoredModeAlpha.TryGetValue(group, out float authored))
            group.alpha = usable ? authored : modeButtonsLockedAlpha;
    }

    private void ShowIntro()
    {
        UnsubscribeLanguageHandlers();
        StartCoroutine(IntroRoutine());
    }

    private void StartSimulationAfterLanguageIsInected()
    {
        UnsubscribeLanguageHandlers();
        StartSimulation();
    }
    // ─────────────────────────────────────────────
    // INTRO
    // ─────────────────────────────────────────────

    private IEnumerator IntroRoutine()
    {
        if (introClip != null)
        {
            if (introPanel != null)
                introPanel.SetActive(true);

            SimulationIntroStarted?.Invoke();

            // yield return on the IEnumerator directly — Unity waits frame-by-frame
            // until the audio finishes and SoundManager clears the clip
            yield return StartCoroutine(SoundManager.PlayIntroCoroutine(introClip));

            if (introPanel != null)
                introPanel.SetActive(false);

            SimulationIntroCompleted?.Invoke();
        }

        // Intro done (or skipped) — now show the mode selection


    }

    // ─────────────────────────────────────────────
    // PAUSE / RESUME / PLAY
    // ─────────────────────────────────────────────
    [ContextMenu("SelectAssessmentMode")]
    public void SelectAssessment()
    {
        SetMode(1);
    }


    [ContextMenu("AutoCompleteInteraction")]
    public void AutoCompleteInteraction()
    {



        Debug.Log($"[SimulationManager] Auto-complete interaction '{currentState.currentInteraction.name}' in state '{currentState.name}'.");
        currentState.currentInteraction.OnInteractionCompletedEvent?.Invoke();


    }

    public IEnumerator PlayAllSteps()
    {
        int indexxx= 0; 
        while (true) { 
        

            indexxx++;
            yield return new WaitForSeconds(1f);
            if (indexxx == states.Count - 1)
            {
                break;
            }
            AutoCompleteStep();
        }
    }

    [ContextMenu("AutoCompleteAllSteps")]
    public void AutoCompleteAllSteps()
    {
        StartCoroutine(nameof(PlayAllSteps));
    }

    [ContextMenu("AutoCompleteStep")]
    public void AutoCompleteStep()
    {
        currentState.CompleteState();

    }
    [ContextMenu("TakeHint")]
    public void TakeHint()
    {
        AssessmentManager.Instance.OnHintClicked();
    }

    [ContextMenu("CheckCurrentScoreStatus")]
    public void CheckCurrentScoreStatus()
    {

    }
    /// <summary>
    /// Pause the entire simulation. All interactions in the current state
    /// have canInteract set to false. Flags are snapshot so ResumeSimulation
    /// can restore them exactly.
    /// </summary>
    public void PauseSimulation()
    {
        if (_isPaused) return;
        _isPaused = true;

        _pausedInteractFlags.Clear();

        if (currentState != null)
        {
            foreach (var interaction in currentState.listOfInteractions)
            {
                if (interaction == null) continue;
                _pausedInteractFlags[interaction] = interaction.canInteract;

                // Halt an in-flight timer BEFORE clearing canInteract - the flag only blocks
                // new input, so an ongoing gaze/detect/hold/idle would otherwise keep counting
                // and complete mid-hint. Must come first: Gaze's suspend is gated on canInteract.
                interaction.OnSimulationPaused();
                interaction.canInteract = false;

                // A detect step's grabbable is NOT in listOfInteractions -
                // DetectInteraction arms it from ObjectsToBeDetectedList - so the
                // loop above left its grab collider live through the pause, and
                // the player could pick the object back up mid-hint. Pause those
                // grabs too, snapshotted the same way so Resume restores them.
                if (interaction is DetectInteraction detect && detect.ObjectsToBeDetectedList != null)
                {
                    foreach (var obj in detect.ObjectsToBeDetectedList)
                    {
                        var grab = obj != null ? obj.GetComponent<GrabInteraction>() : null;
                        if (grab == null || _pausedInteractFlags.ContainsKey(grab)) continue;

                        _pausedInteractFlags[grab] = grab.canInteract;
                        grab.canInteract = false;
                    }
                }
            }
        }

        SimulationPaused?.Invoke();


    }

    /// <summary>
    /// Resume from a paused state. Restores canInteract flags to exactly
    /// what they were before PauseSimulation was called.
    /// </summary>
    public void ResumeSimulation()
    {
        if (!_isPaused) return;
        _isPaused = false;

        // Restore from the snapshot itself, not from listOfInteractions: the snapshot
        // also holds detect-object grabs that are not in the list (see Pause).
        foreach (var kvp in _pausedInteractFlags)
        {
            if (kvp.Key == null) continue;
            kvp.Key.canInteract = kvp.Value;
            kvp.Key.OnSimulationResumed();   // e.g. Idle un-freezes its timer
        }

        _pausedInteractFlags.Clear();

        SimulationResumed?.Invoke();
    }

    /// <summary>
    /// Convenience alias — resumes from pause if paused, otherwise no-op.
    /// Wire to a "Play" button.
    /// </summary>
    public void PlaySimulation()
    {
        ResumeSimulation();
    }

    /// <summary>
    /// Toggle between paused and playing.
    /// Wire to a single pause/play toggle button.
    /// </summary>
    public void TogglePause()
    {
        if (_isPaused)
            ResumeSimulation();
        else
            PauseSimulation();
    }

    // ─────────────────────────────────────────────
    // EXISTING API
    // ─────────────────────────────────────────────

    public void PauseCurrentState()
    {
        foreach (var interaction in currentState.listOfInteractions)
        {
            interaction.canInteract = false;
        }
    }

    public void RestartCurrentState()
    {
        _isPaused = false;
        _pausedInteractFlags.Clear();
        MoveToState(currentIndex, isRestart: true);
    }

    /// <summary>
    /// Restarts only the interaction currently running in the current state — reverts its
    /// object(s)/hooked scripts back to how they were right before this interaction began,
    /// then restarts it, without touching any earlier interaction in this same step.
    /// </summary>
    public void RestartCurrentInteraction()
    {
        currentState?.RestartCurrentInteraction();
    }

    public void MoveToNextState()
    {
        _isPaused = false;
        _pausedInteractFlags.Clear();


        MoveToState(currentIndex + 1);


    }
    public float GetAssessmentFinalScore(int index)
    {

        if (SimulationManager.Instance.states[index - 1].GetComponent<AssessmentController>())
        {
            return SimulationManager.Instance.states[index - 1].GetComponent<AssessmentController>().GetFinalScoreForState(index);
        }
        else
        {
            return 0;
        }
    }

    public float GetElaspsedTime()
    {
        if(ByPassSimulationApiLogs)
        {
            return 0;
        }
        else
        {
            return SessionManager.Instance.GetElapsedTime();
        }
    }
    public void MoveToState(int index) => MoveToState(index, isRestart: false);

    private void MoveToState(int index, bool isRestart)
    {
        // Before the current state changes to the next state, log the completed
        // state's score and time spent to SessionManager (assessment mode only).
        // Skipped on restart — index == currentIndex there, so this would otherwise
        // re-log the PREVIOUS state's (states[index - 1]) score on every restart.
        if (!isRestart && index > 0)
        {
            if (simulationMode == SimulationMode.Assessment)
            {
                float scoreForStep = GetAssessmentFinalScore(index);
                string stepMessage = AssessmentManager.Instance != null
                    ? AssessmentManager.Instance.GetStepMessage(index, "")
                    : "";
                StepUpdate data = new StepUpdate(currentState.sessionLogID, "Done", GetElaspsedTime(), scoreForStep, stepMessage);
                Debug.Log($"[Assessment] Sending step score to backend — state index {index - 1} ('{currentState.name}'), sessionLogID {currentState.sessionLogID}: score={scoreForStep:F1}, error_message='{stepMessage}'");
                if (!ByPassSimulationApiLogs)
                {
                    SessionManager.Instance.UpdateSession(data);
                }
            }
            else if (simulationMode == SimulationMode.Guided)
            {
                // Guided mode has no scoring — just tell the backend the step finished so it
                // isn't left sitting at "Pending" forever.
                StepUpdate data = new StepUpdate(currentState.sessionLogID, "Done", GetElaspsedTime(), 0f);
                Debug.Log($"[Guided] Sending step completion to backend — state index {index - 1} ('{currentState.name}'), sessionLogID {currentState.sessionLogID}");
                if (!ByPassSimulationApiLogs)
                {
                    SessionManager.Instance.UpdateSession(data);
                }
            }
        }


        if (states == null || states.Count == 0)
            return;

        _isPaused = false;
        _pausedInteractFlags.Clear();

        StopCurrent();
        if (index >= states.Count)
        {
            SoundManager.PlaySimulationEnd();

            AssessmentManager.Instance?.CloseSession(); // if AssessmentManager exists in the scene, close the session
            
            if(! ByPassSimulationApiLogs)
            { 
                SessionManager.Instance.EndSession();
            }

            SimulationEnd?.Invoke();
            simulationCompletedPanel.SetActive(true);

            // Wired here rather than in the Inspector: the panel lives inside the
            // AssetBundle scene, so nothing in the platform project can reference its
            // button at author time. Done on show (not in Start) so it also covers a
            // panel that gets swapped or re-instantiated during the run.
            WireReturnToHomeButton();
        }
        if (index < 0 || index >= states.Count)
        {
            currentIndex = index;
            currentState = null;
            return;
        }

        GameObject go = states[index];
        if (go == null)
            return;

        currentIndex = index;
        go.SetActive(true);

        currentState = go.GetComponent<SimulationState>();
        if (currentState != null)
        {

            currentState.StartState(this, isRestart);
            if (!ByPassSimulationApiLogs)
            {
                SessionManager.Instance.ResetElapsedTime();
            }
        }
    }

    // ─────────────────────────────────────────────
    // RETURN TO HOME
    // ─────────────────────────────────────────────

    /// <summary>
    /// Leaves the simulation and loads the platform's home scene. Public so it can
    /// also be driven from an Inspector UnityEvent or any other script, not just the
    /// Simulation Complete panel's button.
    /// </summary>
    public void ReturnToHome()
    {
        // PlatformGameManager is DontDestroyOnLoad and owns the home-scene load, so it
        // is still alive here even though this scene came from an AssetBundle. It is
        // absent when a bundle scene is play-tested directly in the authoring project,
        // hence the guard.
        if (PlatformGameManager.Instance != null)
        {
            PlatformGameManager.Instance.TriggerOnReturn();
            return;
        }

        Debug.LogWarning("[SimulationManager] No PlatformGameManager - can't return home. " +
                         "Expected when play-testing a bundle scene outside the platform app.");
    }

    /// <summary>
    /// Hooks the Simulation Complete panel's button up to <see cref="ReturnToHome"/>.
    /// Handles either button type: CustomButton (the VR touch/hold button used through
    /// most of the simulation UI) or a plain UnityEngine.UI.Button.
    /// </summary>
    private void WireReturnToHomeButton()
    {
        GameObject root = returnToHomeButton != null ? returnToHomeButton : simulationCompletedPanel;
        if (root == null) return;

        // includeInactive: the panel was only just enabled, and child buttons are
        // often authored disabled until shown.
        CustomButton custom = returnToHomeButton != null
            ? returnToHomeButton.GetComponent<CustomButton>()
            : root.GetComponentInChildren<CustomButton>(true);

        if (custom != null)
        {
            // Remove first: MoveToState can reach the completion branch more than once
            // across a restart, and AddListener does not de-duplicate - without this the
            // handler would stack up and fire repeatedly.
            custom.OnButtonClicked.RemoveListener(ReturnToHome);
            custom.OnButtonClicked.AddListener(ReturnToHome);
            return;
        }

        Button uiButton = returnToHomeButton != null
            ? returnToHomeButton.GetComponent<Button>()
            : root.GetComponentInChildren<Button>(true);

        if (uiButton != null)
        {
            uiButton.onClick.RemoveListener(ReturnToHome);
            uiButton.onClick.AddListener(ReturnToHome);
            return;
        }

        Debug.LogWarning($"[SimulationManager] No CustomButton or Button found under '{root.name}' " +
                         "- the Simulation Complete panel has no way back to home.");
    }

    private void StopCurrent()
    {
        if (currentState != null)
        {
            currentState.StopState();
            if (currentState.gameObject != null)
                currentState.gameObject.SetActive(false);

            currentState = null;
        }
    }

    public void NotifyStateComplete(SimulationState state)
    {
        if (state != currentState)
            return;


        // Allow PartsIdentificationManager to intercept in Free Roam
        if (PartsIdentificationManager.Instance != null &&
            PartsIdentificationManager.Instance.TryInterceptStateComplete(currentIndex))
            return;

        MoveToNextState();
    }

    public void SetMode(int value)
    {
        float maxScore = 0f;
        List<Step> steps = new List<Step>();

        if (value == 0)
            SetSimulationType(SimulationMode.Guided);
        else if (value == 1)
            SetSimulationType(SimulationMode.Assessment);
        else if (value == 2)
            SetSimulationType(SimulationMode.FreeRoam); ;

        setModeUI.SetActive(false);

        string mode;
        foreach (var states in states)
        {
            Step step = new(states.GetComponent<SimulationState>().promptText, GetStateTypeString(states.GetComponent<SimulationState>()));
            steps.Add(step);
            if (value == 1)
            {
                foreach (var a in states.GetComponent<AssessmentController>().interactionConfigs)
                {
                    // Only count configs with an assigned interaction — matches
                    // AssessmentManager.BeginState(), which skips unassigned slots.
                    // Counting unassigned slots here would make this upfront total
                    // drift from the sum of per-state scores sent during the session.
                    if (a.interaction == null) continue;
                    maxScore += a.maxScore;
                }
            }
        }
        if (value == 1)
            Debug.Log($"[Assessment] Session max score computed: {maxScore:F1} across {states.Count} states.");

        if (value == 1)
        {
            mode = "Assessment";
        }
        else
        {
            mode = "Guided";
        }
        if (!ByPassSimulationApiLogs)
        {
            SessionManager.Instance.CreateSession(mode, steps, maxScore, () =>
            {
                StartSession();
            });

        }

        else
        {
            StartSession();
        }

    }
    private string GetStateTypeString(SimulationState state)
    {
        //Check the edge case of if prompt state type is considered only if AutoProgress boolean is True in State
        if (state.listOfInteractions.Count <= 0)
        {
            return "Prompt";
        }
        else
        {
            switch (state.listOfInteractions[0])
            {
                case GrabInteraction:
                    return "Grab";
                    break;
                case DetectInteraction:
                    if (state.listOfInteractions[0].GetComponent<DetectInteraction>().ObjectsToBeDetectedList[0].GetComponent<GrabInteraction>())
                    {
                        return "Detect With Grab";

                    }
                    else
                    {
                        return "Detect With Hand";
                    }
                case UIInteraction:
                    return "Ui";
                    break;
                case GazeInteraction:
                    return "Gaze";
                    break;
                case IdleInteraction:
                    return "Idle";
                    break;
                default:
                    return "Prompt";
            }
        }
    }
    public void AssignStepSessionID(List<Step> steps)
    {
        for (int i = 0; i < steps.Count; i++)
        {
            states[i].GetComponent<SimulationState>().sessionLogID = steps[i].log_id;
        }
    }
    private async void StartSession()
    {
        await Task.Delay(2000);
        setModeUI.SetActive(false);


        //ConfigureScenarioSteps();

        StartSimulation();
    }
    private void StartSimulation()
    {
        /* Platform.APICollection.LogEvent("simulation_start", new Dictionary<string, object>
         {
             { "simulation_mode", simulationMode.ToString() }
         });*/
        currentState = states[0].GetComponent<SimulationState>();
        MoveToState(0);

        AssessmentManager.Instance?.BeginSession(); // if AssessmentManager exists in the scene, start the session

        //Sfx
        SoundManager.PlaySimulationStart();

        //event
        SimulationStart?.Invoke();
    }

    private void SetSimulationType(SimulationMode mode)
    {
        simulationMode = mode;
        if (simulationMode == SimulationMode.Assessment)
            Debug.Log("[Assessment] Simulation mode set to Assessment — score tracking is now active.");
    }
}

public enum SimulationMode
{
    Guided,
    Assessment,
    FreeRoam
}

public enum GrabBehaviour
{
    Default,
    GrabWithPinch,
    GrabWithoutPinch
}

public enum GrabTriggerMechanism
{
    Legacy,
    Toggle
}

public enum StartupOverride
{
    None,
    SkipIntro,
    SkipAll
}