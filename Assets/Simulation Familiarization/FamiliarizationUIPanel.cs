using LightSide;
using SimulationSystem.V02.Utility;
using TMPro;
using UnityEngine;

public class FamiliarizationUIPanel : MonoBehaviour
{
    [Header("Text References")]
    public UniText nameLabel;
    public UniText descriptionLabel;

    [Tooltip("Legacy TMP name label. Used only when the UniText Name Label above is empty.")]
    public TMP_Text nameLabelTMP;

    [Tooltip("Legacy TMP description label. Used only when the UniText Description Label above is empty.")]
    public TMP_Text descriptionLabelTMP;

    [Header("Visibility Control")]
    [Tooltip("Untick to hide the description panel (name + text) for this step.")]
    public bool showDescriptionUI = true;

    [Tooltip("Untick to hide the video panel for this step.")]
    public bool showVideoUI = true;

    [Tooltip("The description panel child GO to show/hide. " +
             "Must be assigned for showDescriptionUI to work.")]
    public GameObject descriptionPanelGO;

    [Tooltip("The video panel child GO to show/hide. " +
             "Must be assigned for showVideoUI to work.")]
    public GameObject videoPanelGO;

    private void Awake()
    {
        TextCompat.ResolveUniText(ref nameLabel, nameLabelTMP);
        TextCompat.ResolveUniText(ref descriptionLabel, descriptionLabelTMP);

        // A panel that is also a UIInteraction (e.g. Familiarization_UIWithConfirm) must stay
        // active so UIInteraction.Start wires its button — it is hidden by alpha instead and
        // UIInteraction fades it in/out, same as the Static_UI_Interaction prefab.
        if (GetComponent<UIInteraction>() != null)
        {
            var canvasGroup = GetComponent<CanvasGroup>();
            if (canvasGroup != null) canvasGroup.alpha = 0f;
            return;
        }

        gameObject.SetActive(false);
    }

    public void Show(string name, string description)
    {
        gameObject.SetActive(true);
        ApplyContent(name, description);
    }

    /// <summary>
    /// Writes labels and applies the description/video visibility toggles without
    /// touching the panel's own active state — used when something else (AssistantManager
    /// static prompt, UIInteraction) pops the panel in and out.
    /// </summary>
    public void ApplyContent(string name, string description)
    {
        // ── Description panel ─────────────────────────────────────────────
        if (descriptionPanelGO != null)
            descriptionPanelGO.SetActive(showDescriptionUI);

        if (showDescriptionUI)
            SetLabels(name, description);

        // ── Video panel ───────────────────────────────────────────────────
        // showVideoUI = false hides the panel GO immediately.
        // If true, FamiliarizationVideoPanel.Play controls it.
        if (videoPanelGO != null && !showVideoUI)
            videoPanelGO.SetActive(false);
    }

    /// <summary>Writes both labels through TextCompat (UniText first, TMP fallback).</summary>
    public void SetLabels(string name, string description)
    {
        TextCompat.SetText(nameLabel, nameLabelTMP, name);
        TextCompat.SetText(descriptionLabel, descriptionLabelTMP, description);
    }

    public void Hide()
    {
        gameObject.SetActive(false);
    }
}
