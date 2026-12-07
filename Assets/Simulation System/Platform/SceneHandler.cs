using System;
using System.Collections;
using System.Reflection;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using UnityEngine.XR.ARFoundation;

namespace Platform
{
    public class SceneHandler : MonoBehaviour
    {
        public static SceneHandler Instance;
        // public RenderTexture RenderTexCam;
        public UnityEvent onMainScene;
        public UnityEvent onSimulationScene, OnSimulationLaunchclicked, OnModuleSelected;
        private bool _sceneChanged;
        private bool _isSceneChanging;

        /// <summary>True on the copy that loads with a re-entered home scene, which must not survive.</summary>
        private bool _isDuplicate;


        private void Awake()
        {
            if (Instance == null)
            {
                Instance = this;
                DontDestroyOnLoad(this);
            }
            else
            {
                // Duplicate - the home scene reloaded. NOT destroyed here; see Start.
                _isDuplicate = true;
            }

            onSimulationScene = new UnityEvent();
            onMainScene = new UnityEvent();

        }

        public void Start()
        {
            if (_isDuplicate)
            {
                DetachSubsystemsFromDuplicate();
                Destroy(gameObject);
                return;
            }

            SceneManager.sceneLoaded += ChangedActiveScene;
        }

        /// <summary>
        /// Cuts the duplicate's AR Foundation managers loose from the XR subsystems
        /// before the duplicate is destroyed.
        ///
        /// "AR Session" is a child of this object, so the persistent SceneHandler
        /// keeps a persistent ARSession - but every home reload spawns a second
        /// SceneHandler with a second ARSession child. That duplicate's OnEnable
        /// runs at scene activation and binds it to the SHARED, already-running
        /// XRSessionSubsystem (SubsystemLifecycleManager.TryStartSubsystem does so
        /// synchronously). Destroying the duplicate then fires its OnDisable, which
        /// calls subsystem.Stop() - ending the OpenXR session out from under the
        /// persistent ARSession, which still believes it is running and never
        /// calls Start again. Oculus's plugin restarts a stopped session by itself,
        /// so on Quest this was a one-second blink; the VIVE runtime waits for a
        /// Start that never comes, so on Focus 3 the session parked in READY with
        /// no HMD and no controllers on every return home.
        ///
        /// SubsystemLifecycleManager.subsystem has a private setter, so the
        /// backing field is cleared by reflection. With it null, OnDisable's
        /// subsystem?.Stop() is a no-op and the duplicate dies quietly. Done in
        /// Start rather than Awake because OnEnable - where the binding happens -
        /// has not necessarily run for the children yet during Awake.
        /// </summary>
        private void DetachSubsystemsFromDuplicate()
        {
            MonoBehaviour[] behaviours = GetComponentsInChildren<MonoBehaviour>(true);

            for (int i = 0; i < behaviours.Length; i++)
            {
                MonoBehaviour mb = behaviours[i];
                if (mb == null) continue;

                for (Type t = mb.GetType(); t != null; t = t.BaseType)
                {
                    if (!t.IsGenericType || t.GetGenericTypeDefinition() != typeof(SubsystemLifecycleManager<,,>))
                        continue;

                    FieldInfo backing = t.GetField("<subsystem>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (backing != null) backing.SetValue(mb, null);
                    else Debug.LogWarning($"[SceneHandler] Could not detach '{mb.GetType().Name}' from its subsystem - AR Foundation layout changed?");

                    break;
                }
            }
        }

        public IEnumerator ReloadScene(float time)
        {
            yield return new WaitForSeconds(time);
            SceneManager.LoadScene(SceneManager.GetActiveScene().name, LoadSceneMode.Single);
        }

        private void ChangedActiveScene(Scene current, LoadSceneMode mode)
        {
            _sceneChanged = true;
            string currentName = current.name;
            if (currentName != "MainScene")
            {
                onSimulationScene?.Invoke();
            }

            if (currentName == "MainScene")
            {
                onMainScene?.Invoke();
                // GameManager.Instance.SetOVRRig(true);
            }
        }

        private void Update() 
        {   
        }

        public void ChangeScene(string scene)
        {   
            if(_isSceneChanging == false)
                StartCoroutine(FadeSceneChange(scene));
        }

        public void SetSceneID(string id)
        {
            ChangeScene(string.Concat("Simulation_", id));
        }

        private IEnumerator FadeSceneChange(string scene)
        {
            _isSceneChanging = true;
            //OVRScreenFade.instance.fadeTime = 1f;
            //OVRScreenFade.instance.FadeOut();
            yield return new WaitForSeconds(1f);
            SceneManager.LoadSceneAsync(scene);
            yield return new WaitUntil(() => _sceneChanged == true);
            yield return new WaitForSeconds(1f);
            //OVRScreenFade.instance.FadeIn();
            // if(scene == "HomeScene") GameObject.Find("LoginCanvas").SetActive(false);
            // sceneChanged = false;
            //
            // if(fade)
            // {
            //     fade.fadeTime = 0.5f;
            //     fade.FadeIn();
            // }

            _isSceneChanging = false;
        }
    }
}