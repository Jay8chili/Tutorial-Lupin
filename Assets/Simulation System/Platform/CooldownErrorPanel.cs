using System;
using LightSide;
using UnityEngine;

public class CooldownErrorPanel : MonoBehaviour
{
    [SerializeField] private GameObject root;
    [SerializeField] private UniText messageText;
    [SerializeField] private UniText availableAtText;
    [SerializeField] private UniText countdownText;
    [SerializeField] private CustomButton okButton;
    [SerializeField] private CustomButton homeButton;
    [SerializeField] private float distanceFromHead = 1.2f;

    private DateTimeOffset? _unlockLocal;
    private Action _onOk, _onHome;

    private void Awake()
    {
        okButton.OnButtonClicked.AddListener(() => Close(_onOk));
        homeButton.OnButtonClicked.AddListener(() => Close(_onHome));
        root.SetActive(false);
    }

    public void Show(string serverMessage, string rule, DateTimeOffset? unlockLocal, Action onOk, Action onHome)
    {
        _onOk = onOk; _onHome = onHome;
        _unlockLocal = unlockLocal;

        messageText.Text = BuildMessage(rule, serverMessage);
        availableAtText.Text = unlockLocal != null
            ? $"{LocalizationManager.Instance.GetText("Cooldown_AvailableAt", "Available at")} {CooldownTime.FormatLocal(unlockLocal.Value)}"
            : string.Empty;

        PlaceInFrontOfHead();
        root.SetActive(true);
        Refresh();
    }

    private void Update()
    {
        if (root.activeSelf) Refresh();
    }

    private void Refresh()
    {
        TimeSpan left = CooldownTime.RemainingUntil(_unlockLocal);   // recomputed against local clock every frame
        countdownText.Text = left > TimeSpan.Zero
            ? $"{LocalizationManager.Instance.GetText("Cooldown_In", "in")} {CooldownTime.FormatRemaining(left)}"
            : LocalizationManager.Instance.GetText("Cooldown_AvailableNow", "Available now");
    }

    private string BuildMessage(string rule, string fallback)
    {
        // Localised per rule; the server message is English-only, so it is the fallback.
        string key = rule switch
        {
            "guided_time" => "Cooldown_Guided",
            "assessment_time" => "Cooldown_AssessmentAfterGuided",
            "reassessment_time" => "Cooldown_Reassessment",
            _ => null
        };
        return key != null ? LocalizationManager.Instance.GetText(key, fallback) : fallback;
    }

    private void PlaceInFrontOfHead()
    {
        var cam = Camera.main; if (cam == null) return;
        Vector3 fwd = Vector3.ProjectOnPlane(cam.transform.forward, Vector3.up).normalized;
        transform.position = cam.transform.position + fwd * distanceFromHead;
        transform.rotation = Quaternion.LookRotation(fwd);
    }

    private void Close(Action next) { root.SetActive(false); next?.Invoke(); }
}