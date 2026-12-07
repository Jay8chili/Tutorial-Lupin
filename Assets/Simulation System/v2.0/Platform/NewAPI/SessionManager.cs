using JetBrains.Annotations;
using SimulationSystem.V0._1.UI;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.SocialPlatforms.Impl;
using UnityEngine.XR;
using static UnityEngine.Audio.ProcessorInstance;

public class SessionManager : MonoBehaviour
{
    public static SessionManager Instance;

    [SerializeField] private int activeSimulationID;
    [SerializeField] private int activeSessionID;
    [SerializeField] private UIAnimationHandler errorHandlerUI;
    [SerializeField] private CooldownErrorPanel cooldownPanel;

    private NewAPICollections collections;
    SessionStepUpdateRequest updateRequest = new();
    float elapsedTime = 0;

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
        collections = NewAPIManager.Instance.GetAPICollections();
    }
    private void Update()
    {
        elapsedTime += Time.deltaTime;
    }

   public void ResetElapsedTime()
    {
        elapsedTime = 0;
    }

    public int GetElapsedTime()
    {
        return ((int)elapsedTime);
    }
    public void SetActiveSimulationID(int activeSimulationID)
    {
        this.activeSimulationID = activeSimulationID;   
    }

    int GetBattery(XRNode node)
    {
        InputDevice device = InputDevices.GetDeviceAtXRNode(node);

        if (device.isValid &&
            device.TryGetFeatureValue(CommonUsages.batteryLevel, out float battery))
        {
            float percent = battery * 100f;
            return ((int)percent);
        }
        return 0;
    }

    public async void CreateSession(string simType, List<Step> steps,float maxScore,Action execution)
    {
        var activeroutine = StartCoroutine(DelayScaleup());
        SessionRequest request = new SessionRequest()
        {
            user = PlatformGameManager.Instance.GetUserID(),
            simulation_id = activeSimulationID,
            device_id = PlatformGameManager.Instance.GetDeviceID(),
            type = simType,
            device_log = new((int)SystemInfo.batteryLevel, GetBattery(XRNode.LeftHand), GetBattery(XRNode.RightHand)),
            steps = steps,
            max_score = (Mathf.Round(maxScore))
        };
        
        string requestJson = JsonUtility.ToJson(request);
        if (simType == "Assessment")
            Debug.Log($"[Assessment] Creating session — max_score={request.max_score}, steps={steps.Count}");
        StartCoroutine(NewAPIManager.Instance.PostWebRequestWithStatus(collections.GetSessionStart(), requestJson, (code, body) =>
        {
            StopCoroutine(activeroutine);       // never auto-reshow the mode panel; each branch decides

            if (code == 200)
            {
                SessionLogResponse response = JsonUtility.FromJson<SessionLogResponse>(body);
                activeSessionID = response.session_id;
                SimulationManager.Instance.AssignStepSessionID(response.steps);
                updateRequest.session_id = response.session_id;
                ResetElapsedTime();
                execution.Invoke();
                return;
            }

            if (code == 429)
            {
                SessionCooldownResponse cd = null;
                try { cd = JsonUtility.FromJson<SessionCooldownResponse>(body); } catch { }

                if (cd?.cooldown != null) CooldownState.Store(cd.cooldown);   // freshest numbers

                // UTC -> local. If next_available_at is missing, fall back to the server's own ms count.
                DateTimeOffset? unlockLocal = CooldownTime.ParseUtcToLocal(cd?.next_available_at);
                if (unlockLocal == null && cd != null && cd.cooldown_remaining_ms > 0)
                    unlockLocal = DateTimeOffset.Now.AddMilliseconds(cd.cooldown_remaining_ms);

                cooldownPanel.Show(cd?.message, cd?.cooldown_rule, unlockLocal,
                    onOk: () => SimulationManager.Instance.setModeUI.SetActive(true),
                    onHome: () => SimulationManager.Instance.ReturnToHome());
                return;
            }

            // Anything else: existing behaviour - error flash, then back to the mode panel.
            StartCoroutine(ScaleupAndDown());
            SimulationManager.Instance.setModeUI.SetActive(true);
        }));
    }

    public void UpdateSession(StepUpdate updateData)
    {
        ResetElapsedTime();
        StepUpdate SU = new StepUpdate(updateData.log_id, updateData.response, updateData.time_spent, updateData.score, updateData.error_message);
        updateRequest.steps.Add(SU);
        string requestJson = JsonUtility.ToJson(updateRequest);
        Debug.Log($"[Assessment] POST session update — session_id={updateRequest.session_id}, log_id={SU.log_id}, score={SU.score:F1}, batchedSteps={updateRequest.steps.Count}, body={requestJson}");
        StartCoroutine(NewAPIManager.Instance.PostWebRequest(collections.GetSessionUpdate(), requestJson,
            (res) =>
            {
                Debug.Log($"[Assessment] Session update acknowledged by backend — response={res}");
                updateRequest.steps.Clear();
            }));
    }

    public void EndSession()
    {
        SessionEnd request = new SessionEnd()
        {
            session_id = activeSessionID,
        };
        string requestJson = JsonUtility.ToJson(request);
        StartCoroutine(NewAPIManager.Instance.PostWebRequest(collections.GetSessionEnd(), requestJson,
            (res) =>
            {
                Debug.Log($"[Session] Session ended — session_id={activeSessionID}, response={res}");
                updateRequest.steps.Clear();
            }));
    }

    IEnumerator DelayScaleup()
    {
        yield return new WaitForSeconds(2f);
        SimulationManager.Instance.setModeUI.SetActive(true);
    }

    IEnumerator ScaleupAndDown(float delayTime=2f)
    {
        errorHandlerUI.ScaleUp();
        yield return new WaitForSeconds(delayTime);
        errorHandlerUI.ScaleDown();
    }
}




[Serializable]
public class SessionRequest
{
    public int user;
    public int simulation_id;
    public int device_id;
    public string type;
    public DeviceLog device_log;
    public List<Step> steps=new();
    public float max_score;
}

[Serializable]
public class DeviceLog
{
    public int device;
    public int left_controller;
    public int right_controller;

    public DeviceLog(int device, int left_controller, int right_controller)
    {
        this.device = device;
        this.left_controller = left_controller;
        this.right_controller = right_controller;
    }
}

[Serializable]
public class Step
{
    public string step_name;
    public string step_type;
    public int log_id;

    public Step(string step_name, string step_type, int log_id=0)
    {
        this.step_name = step_name; 
        this.step_type = step_type; 
        if(log_id != 0)
        {
            this.log_id = log_id;
        }
    }
}

[Serializable]
public class SessionLogResponse
{
    public int session_id;
    public string message;
    public List<Step> steps=new();
}

[Serializable]
public class SessionStepUpdateRequest
{
    public int session_id;
    public List<StepUpdate> steps=new();
}

[Serializable]
public class StepUpdate
{
    public int log_id;
    public int is_completed;   // 0 or 1
    public string response;
    public float time_spent;
    public string error_message;
    public float score;

    public StepUpdate(int log_id,string response,float time_spent,float score,string error_message="")
    {
        this.log_id=log_id;
        this.is_completed = 1;
        this.response=response;
        this.time_spent=time_spent;
        this.score=score;
        this.error_message=error_message;

    }
}

[Serializable]
public class SessionEnd
{
    public int session_id;
}
