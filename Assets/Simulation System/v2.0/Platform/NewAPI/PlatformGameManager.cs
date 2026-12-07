
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Inputs;
using UnityEngine.XR.Management;

public class PlatformGameManager : MonoBehaviour
{
    public static PlatformGameManager Instance;

    [SerializeField] private string orgName;
    [SerializeField] private string siteName;
    [SerializeField] private int orgId;

    [SerializeField] private int userId;
    [SerializeField] private string userName;

    [SerializeField] private int deviceId;

    [SerializeField] private bool isLoggedIn;

    [SerializeField] private UnityEvent onRestart, onReturn; 

    private HintVRControls _controls;

    private void Awake()
    {
        if(Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(this.gameObject);
        }
        else
        {
            Destroy(this.gameObject);
        }

    }

    private void Start()
    {
        // First scene is already loaded, so sceneLoaded will not fire for it.
        DisableLabelRaycastsUnderSelectables();
        SceneManager.sceneLoaded += (_, __) => DisableLabelRaycastsUnderSelectables();

        _controls = new HintVRControls();
        _controls.Enable();
        _controls.Player.MenuButton.performed += ctx =>
        {

            if (SceneManager.GetActiveScene().name != "MainScene")
            {
                SceneManager.LoadSceneAsync("MainScene");
            }

        };
        onReturn.AddListener(SwitchToHome);
        onRestart.AddListener(ReloadScene);

        // DIAGNOSTIC baseline: the device list on a fresh launch, before any
        // simulation has run, to compare against the after-return dump.
        StartCoroutine(LogXRStateAfter("first launch, 3s in", 3f));



    }

    /// <summary>
    /// Turns off Raycast Target on every UniText that sits under a Selectable
    /// (Button, InputField, Toggle...), in every scene as it loads.
    ///
    /// UniText implements IPointerClickHandler (for hyperlinks) but NOT
    /// IPointerDownHandler. XRI's UIInputModule resolves the press target and
    /// the click target separately: the press bubbles past the label to the
    /// Button (no down handler on the label), but the click stops AT the label
    /// (it has a click handler). The two differ, so the module never delivers
    /// the click - a Button with a UniText label only works when pressed on
    /// the bare edge outside its text. Since the TMP -> UniText migration this
    /// affects every labelled control in the project; the Device Pairing
    /// Register button is just where it was first noticed.
    ///
    /// A label on a control has no reason to catch rays - the control's own
    /// graphic does that - so this is safe to apply blanket. Standalone UniTexts
    /// (not under a Selectable) are left alone in case one relies on link clicks.
    /// </summary>
    private static void DisableLabelRaycastsUnderSelectables()
    {
        var labels = FindObjectsByType<LightSide.UniText>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        int fixedCount = 0;

        for (int i = 0; i < labels.Length; i++)
        {
            var label = labels[i];
            if (!label.raycastTarget) continue;
            if (label.GetComponentInParent<UnityEngine.UI.Selectable>(true) == null) continue;

            label.raycastTarget = false;
            fixedCount++;
        }

        if (fixedCount > 0)
            Debug.Log($"[PlatformGameManager] Disabled Raycast Target on {fixedCount} UniText label(s) under Selectables.");
    }

    private void Update()
    {
        if (Keyboard.current.zKey.wasPressedThisFrame)
        {
            SwitchToHome();
        }
    }
    public void SetOrgDetails(string orgName, string siteName, int orgId,string deviceAuth)
    {
        this.orgName = orgName;
        this.siteName = siteName;
        this.orgId = orgId;
        NewAPIManager.Instance.SetDeviceAuth(deviceAuth,orgId);
    }

    public void SetUserDetails(string name, string auth,int userId)
    {
        this.userName = name;
        this.userId = userId;
        NewAPIManager.Instance.SetUserAuth(auth);
    }

    public string GetOrgName()
    {
        return this.orgName;
    }

    public string GetSiteName() 
    { 
        return this.siteName;
    }
    public int GetOrgId()
    {
        return this.orgId;
    }
    
    public string GetUserName()
    {
        return this.userName;
    }
    public int GetUserID()
    {
        return this.userId;
    }

    public void SetDeviceID(int id)
    {
        deviceId = id;
    }

    public int GetDeviceID()
    {
        return deviceId;
    }

    public void SetIsLoggedIn(bool loggedIn)
    {
        isLoggedIn = loggedIn;
    }

    public bool GetIsLoggedIn()
    {
        return isLoggedIn;
    }

    /// <summary>True while a home-scene load has been started and not yet completed.</summary>
    private bool _homeLoadInFlight;

    private void SwitchToHome()
    {
        // Idempotent. TriggerOnReturn fires twice per press (the diagnostic dumps
        // showed every after-return block duplicated, 160 ms apart), which loaded
        // the home scene twice back-to-back. That is what killed the controllers:
        // the home scene carries an AR Foundation ARSession, which owns the
        // XRSessionSubsystem - the OpenXR session itself on VIVE. Two loads in a
        // row means the SECOND scene's ARSession starts the subsystem, then the
        // FIRST scene's ARSession is torn down and destroys it out from under the
        // second. The session dies, the HMD and both controllers are removed from
        // the Input System, and nothing restarts them because the surviving
        // ARSession believes it is still running. A single load never hits this.
        if (_homeLoadInFlight)
        {
            Debug.Log("[PlatformGameManager] Home load already in flight - ignoring duplicate return.");
            return;
        }

        AsyncOperation load = SceneManager.LoadSceneAsync("MainScene_MixedRelality");
        if (load == null) return;

        _homeLoadInFlight = true;
        load.completed += _ => _homeLoadInFlight = false;

        // Re-apply the language the user already chose, once the home scene exists.
        // The old code called SetLanguage with the language that was already
        // current - which early-outs and does nothing - and did it beside the load
        // rather than after it, so the language was never re-applied on the way
        // home. The code itself survives the trip (LocalizationManager is
        // DontDestroyOnLoad and also persists it to PlayerPrefs), so this only has
        // to re-install the package and raise OnLanguageChanged; every
        // LocalizedText updates from that.
        //
        // The picker's BUTTONS are scene objects, so they died with the old home
        // scene and only LanguageSelector.Build() recreates them - which only the
        // language-list fetch calls. Re-applying the language alone refreshes
        // existing labels but leaves the picker empty, so both are needed.
        load.completed += _ => StartCoroutine(ReapplyLanguageAfterDelay(1f));
    }

    /// <summary>
    /// Re-applies the language a beat after the home scene loads.
    ///
    /// load.completed fires as soon as the scene is active, which is not the same
    /// as its UI being ready - panels that spawn or enable their labels over the
    /// following frames would miss an event raised on that first frame. Waiting
    /// lets them subscribe first.
    ///
    /// Realtime, so a lingering timeScale of 0 from a paused simulation cannot
    /// stall it forever.
    /// </summary>
    private IEnumerator ReapplyLanguageAfterDelay(float seconds)
    {
        // One frame, so the outgoing simulation scene's objects have finished
        // their OnDisable/OnDestroy before we undo what they did to shared input.
        yield return null;
        ReenableXRInput();

        // Session recovery runs on its own, in parallel, starting NOW. It used to
        // sit at the end of this chain behind the language delay and its own
        // grace period, so a dead session was not even checked for ~3 s after
        // the load - all of it visible to the user as controllers missing.
        StartCoroutine(EnsureXRSessionAlive());

        // Apply the language NOW, on the first frame the scene's labels exist.
        // Waiting the full delay before the first apply meant every label sat in
        // authored text for a second and then switched - a visible flicker on
        // every return. The picker fetch is kicked off here too: it is
        // asynchronous and only gets slower by waiting.
        LocalizationManager.Instance.RefreshLanguageList();
        LocalizationManager.Instance.ReapplyCurrentLanguage();

        yield return new WaitForSecondsRealtime(seconds);

        // Second pass for anything that subscribed late - panels that spawn or
        // enable their labels over the frames after load. Idempotent for
        // everything the first pass already handled.
        LocalizationManager.Instance.ReapplyCurrentLanguage();

        // Second sample, once everything has had a second to settle - shows
        // whether the state right after the load was transient or is stuck.
        LogXRState("1s after load");
    }

    /// <summary>
    /// Forces an XR loader restart if the OpenXR session is dead.
    ///
    /// The session log showed the runtime ending the session (STOPPING -> IDLE,
    /// which removes the HMD and controllers from the Input System) and
    /// signalling READY two seconds later - but Unity's OpenXR plugin only
    /// re-begins a session on an app-resume event, so with no Android pause the
    /// session sat in READY for over five minutes. A power-button sleep/wake is
    /// what finally fixed it in testing: that is an app pause/resume, which
    /// triggers the plugin's full restart. This does the same thing in code.
    ///
    /// Detection is "no HMD device registered": the headset is the one device
    /// that exists whenever a session is running. Waits a moment first so a
    /// session that is merely slow to resume is not restarted needlessly, and
    /// does nothing at all on a healthy return.
    /// </summary>
    private static IEnumerator EnsureXRSessionAlive()
    {
        // Short grace only. A session the plugin IS going to resume re-registers
        // the HMD within a few frames of READY; one it is not going to resume
        // never will, however long we wait. So a long grace bought nothing and
        // was paid for on every dead-session return.
        yield return new WaitForSecondsRealtime(0.5f);
        if (HasHmdDevice()) yield break;

        XRManagerSettings manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
        if (manager == null)
        {
            Debug.LogWarning("[PlatformGameManager] No HMD device and no XR manager - cannot restart the XR session.");
            yield break;
        }

        Debug.LogWarning("[PlatformGameManager] No HMD device after the home load - the OpenXR session is not running. Restarting the XR loader.");

        // Blank the view for the duration. While XR is down, Unity renders the
        // scene flat to the Android surface, and the headset shows that as a 2D
        // panel - the pairing screen, or whatever else is up. Black instead.
        //
        // The camera stays ENABLED and draws black; it is not disabled. The
        // OpenXR session only advances out of READY while frames are submitted,
        // and a disabled camera submits none - it would stall the restart.
        Camera view = Camera.main;
        int savedMask = 0;
        CameraClearFlags savedClear = CameraClearFlags.Skybox;
        Color savedBackground = Color.black;
        if (view != null)
        {
            savedMask = view.cullingMask;
            savedClear = view.clearFlags;
            savedBackground = view.backgroundColor;

            view.cullingMask = 0;
            view.clearFlags = CameraClearFlags.SolidColor;
            view.backgroundColor = Color.black;
        }

        try
        {
            if (manager.activeLoader != null)
            {
                manager.StopSubsystems();
                manager.DeinitializeLoader();
            }

            yield return manager.InitializeLoader();

            if (manager.activeLoader == null)
            {
                Debug.LogError("[PlatformGameManager] XR loader failed to initialize on restart.");
                yield break;
            }

            manager.StartSubsystems();

            // Give the session time to reach FOCUSED and re-register its devices.
            yield return new WaitForSecondsRealtime(2f);
            ReenableXRInput();
            LogXRState("after XR restart");
        }
        finally
        {
            // Camera.main may resolve to a different object after the loader
            // cycles, so restore the one we changed, not a fresh lookup.
            if (view != null)
            {
                view.cullingMask = savedMask;
                view.clearFlags = savedClear;
                view.backgroundColor = savedBackground;
            }
        }
    }

    private static bool HasHmdDevice()
    {
        var devices = InputSystem.devices;
        for (int i = 0; i < devices.Count; i++)
            if (devices[i] is UnityEngine.InputSystem.XR.XRHMD) return true;

        return false;
    }

    /// <summary>
    /// Re-enables the XR input action assets after a Single-mode scene load.
    ///
    /// Both the home scene's rig and a simulation bundle's rig reference the same
    /// "XRI Default Input Actions" asset, and XRI's readers and InputActionManager
    /// DISABLE their actions in OnDisable. During the load, the new rig enables
    /// the shared actions first and the old rig is torn down afterwards - which
    /// disables them again, out from under the new rig. With nothing enabled
    /// there is no tracking, so XRInputModalityManager shows neither controllers
    /// nor hands. First launch is fine because there is no old rig to tear down.
    ///
    /// InputActionManager.EnableInput is the official re-enable; calling it on an
    /// already-enabled asset is a no-op.
    /// </summary>
    private static void ReenableXRInput()
    {
        InputActionManager[] managers = FindObjectsByType<InputActionManager>(
            FindObjectsInactive.Include, FindObjectsSortMode.None);

        for (int i = 0; i < managers.Length; i++)
            managers[i].EnableInput();

        Debug.Log($"[PlatformGameManager] Re-enabled XR input via {managers.Length} InputActionManager(s).");
        LogXRState("after re-enable");
    }

    private static IEnumerator LogXRStateAfter(string when, float seconds)
    {
        yield return new WaitForSecondsRealtime(seconds);
        LogXRState(when);
    }

    /// <summary>
    /// DIAGNOSTIC. One-shot dump of everything that decides whether controllers
    /// and hands are visible: how many rigs and cameras exist, whether the input
    /// action assets are enabled, and which XR devices the Input System can see
    /// and whether they are tracking. Remove once the return-home path is verified.
    /// </summary>
    private static void LogXRState(string when)
    {
        // One Debug.Log PER LINE, each carrying the tag. Android logcat splits a
        // multi-line message into separate entries, and only the first keeps the
        // text a grep for "XRState" matches - every device line was being dropped
        // from the filtered output.
        string tag = $"[XRState:{when}]";

        Debug.Log($"{tag} scene '{SceneManager.GetActiveScene().name}', timeScale={Time.timeScale}");

        var origins = FindObjectsByType<Unity.XR.CoreUtils.XROrigin>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Debug.Log($"{tag} XROrigins: {origins.Length}");
        for (int i = 0; i < origins.Length; i++)
            Debug.Log($"{tag}   rig '{origins[i].name}' active={origins[i].gameObject.activeInHierarchy} camera={(origins[i].Camera != null ? origins[i].Camera.name : "<none>")}");

        Debug.Log($"{tag} Cameras: {Camera.allCamerasCount} (main='{(Camera.main != null ? Camera.main.name : "<none>")}')");

        var managers = FindObjectsByType<InputActionManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        for (int i = 0; i < managers.Length; i++)
        {
            var assets = managers[i].actionAssets;
            for (int a = 0; a < assets.Count; a++)
                if (assets[a] != null)
                    Debug.Log($"{tag} ActionAsset '{assets[a].name}' enabled={assets[a].enabled}");
        }

        var devices = InputSystem.devices;
        Debug.Log($"{tag} Input devices: {devices.Count}");
        for (int i = 0; i < devices.Count; i++)
        {
            var d = devices[i];
            var tracked = d as TrackedDevice;
            string tracking = tracked != null ? $"isTracked={tracked.isTracked.ReadValue()} state={tracked.trackingState.ReadValue()}" : "";
            Debug.Log($"{tag}   dev {d.displayName} [{d.layout}] type={d.GetType().Name} usages=({string.Join(",", d.usages)}) added={d.added} {tracking}");
        }
    }

    private bool _reloadInFlight;

    private void ReloadScene()
    {
        // Same guard as SwitchToHome - a doubled restart press would reload the
        // bundle scene twice back-to-back.
        if (_reloadInFlight) return;

        AsyncOperation load = SceneManager.LoadSceneAsync(SceneManager.GetActiveScene().name);
        if (load == null) return;

        _reloadInFlight = true;
        load.completed += _ => _reloadInFlight = false;
    }

    public void TriggerOnReturn()
    {
        onReturn?.Invoke();
    }

    public void TriggerOnRestart()
    {
        onRestart?.Invoke(); 
    }
}
