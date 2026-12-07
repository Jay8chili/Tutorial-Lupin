using LightSide;
using SimulationSystem.V02.Utility;
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class DataContainer : MonoBehaviour
{
    [SerializeField] private int id;
    [SerializeField] private TextMeshProUGUI cardName;
    [SerializeField] private UniText cardNameUni;
    [SerializeField] private TextMeshProUGUI description;
    [SerializeField] private UniText descriptionUni;
    [Header("Simulation attempts (simulation cards only - hidden on module cards)")]
    [Tooltip("'Guided Panel' - the whole guided block.")]
    [SerializeField] private GameObject guidedPanel;
    [Tooltip("Label inside Guided Panel ('GuidedCompleted') - shows the 'Guided Completed' text.")]
    [SerializeField] private TextMeshProUGUI guidedCompletedCount;
    [SerializeField] private UniText guidedCompletedCountUni;
    [Tooltip("Guided Panel/Check Panel/Text (TMP) - shows the completed count.")]
    [SerializeField] private TextMeshProUGUI guidedCountText;
    [SerializeField] private UniText guidedCountTextUni;
    [Tooltip("Guided Panel/Check Panel/CheckMark - shown once guided completed >= guided required.")]
    [SerializeField] private GameObject guidedCheckMark;

    [Tooltip("'Assessment Passed' - the whole assessment block.")]
    [SerializeField] private GameObject assessmentPanel;
    [Tooltip("Label inside the assessment panel ('AssessmentPassed') - shows the 'Assessment Passed' text.")]
    [SerializeField] private TextMeshProUGUI assessmentPassedCount;
    [SerializeField] private UniText assessmentPassedCountUni;
    [Tooltip("Assessment Passed/Check Panel/Text (TMP) - shows the passed count.")]
    [SerializeField] private TextMeshProUGUI assessmentCountText;
    [SerializeField] private UniText assessmentCountTextUni;
    [Tooltip("Assessment Passed/Check Panel/CheckMark - shown once assessment passed >= assessment required.")]
    [SerializeField] private GameObject assessmentCheckMark;

    [Tooltip("Check Panel backgrounds. Left empty, each is taken from its CheckMark's parent.")]
    [SerializeField] private Image guidedCheckPanel;
    [SerializeField] private Image assessmentCheckPanel;
    [Tooltip("Check Panel colour while the required count is NOT reached. Alpha is ignored - the panel keeps its authored transparency.")]
    [SerializeField] private Color notReachedColor = new Color(0.86f, 0.2f, 0.2f, 1f);
    [Space]

    // Authored (reached) Check Panel colours, captured once so red can be undone.
    private Color _guidedPanelColor, _assessmentPanelColor;
    [SerializeField] private Image icon;
    [SerializeField] private Sprite defaultIcon;
    [SerializeField] private Button selectButton;
    [SerializeField] private TextMeshProUGUI buttonText;
    [SerializeField] private UniText buttonTextUni;

    private void Awake()
    {
        TextCompat.ResolveUniText(ref cardNameUni, cardName);
        TextCompat.ResolveUniText(ref descriptionUni, description);
        TextCompat.ResolveUniText(ref buttonTextUni, buttonText);
        TextCompat.ResolveUniText(ref guidedCompletedCountUni, guidedCompletedCount);
        TextCompat.ResolveUniText(ref assessmentPassedCountUni, assessmentPassedCount);
        TextCompat.ResolveUniText(ref guidedCountTextUni, guidedCountText);
        TextCompat.ResolveUniText(ref assessmentCountTextUni, assessmentCountText);
        EnsureCheckPanels();
    }

    private bool _checkPanelsReady;

    /// <summary>
    /// Resolves the Check Panel images and records their authored colours - once, and on
    /// first use rather than only in Awake: a card instantiated under an INACTIVE parent
    /// does not run Awake until that parent is shown, which is after SetDetailsForSim has
    /// already coloured it. Recording then would capture our own red as "authored".
    /// </summary>
    private void EnsureCheckPanels()
    {
        if (_checkPanelsReady) return;
        _checkPanelsReady = true;

        if (guidedCheckPanel == null && guidedCheckMark != null)
            guidedCheckPanel = guidedCheckMark.transform.parent.GetComponent<Image>();
        if (assessmentCheckPanel == null && assessmentCheckMark != null)
            assessmentCheckPanel = assessmentCheckMark.transform.parent.GetComponent<Image>();

        if (guidedCheckPanel != null) _guidedPanelColor = guidedCheckPanel.color;
        if (assessmentCheckPanel != null) _assessmentPanelColor = assessmentCheckPanel.color;
    }

    /// <summary>Authored colour when reached, red (keeping the authored alpha) when not.</summary>
    private void SetCheckPanelColor(Image panel, Color authored, bool reached)
    {
        if (panel == null) return;
        Color red = notReachedColor;
        red.a = authored.a;
        panel.color = reached ? authored : red;
    }

    /// <summary>The attempt panels belong to simulation cards only; module cards share this prefab.</summary>
    private void SetAttemptPanelsVisible(bool visible)
    {
        if (guidedPanel != null) guidedPanel.SetActive(visible);
        if (assessmentPanel != null) assessmentPanel.SetActive(visible);
    }

    private void SetAttempts(int guidedCompleted, int guidedRequired, int assessmentPassed, int assessmentRequired)
    {
        EnsureCheckPanels();
        SetAttemptPanelsVisible(true);

        Debug.Log($"[DataContainer] '{GetCardName()}' attempts: guided {guidedCompleted}/{guidedRequired}, " +
                  $"assessment {assessmentPassed}/{assessmentRequired}");

        TextCompat.SetText(guidedCompletedCountUni, guidedCompletedCount,
            LocalizationManager.Instance.GetTextBySource("Guided Completed"));
        bool guidedReached = guidedCompleted >= guidedRequired;
        TextCompat.SetText(guidedCountTextUni, guidedCountText, $"{guidedCompleted}/{guidedRequired}");
        if (guidedCheckMark != null) guidedCheckMark.SetActive(guidedReached);
        SetCheckPanelColor(guidedCheckPanel, _guidedPanelColor, guidedReached);

        TextCompat.SetText(assessmentPassedCountUni, assessmentPassedCount,
            LocalizationManager.Instance.GetTextBySource("Assessment Passed"));
        bool assessmentReached = assessmentPassed >= assessmentRequired;
        TextCompat.SetText(assessmentCountTextUni, assessmentCountText, $"{assessmentPassed}/{assessmentRequired}");
        if (assessmentCheckMark != null) assessmentCheckMark.SetActive(assessmentReached);
        SetCheckPanelColor(assessmentCheckPanel, _assessmentPanelColor, assessmentReached);
    }

    private string bundleCode;
    private string bundleUrl;
    private string bundleUUID;
    private string localPath;

    public void SetDetails(int id, string cardName, string descption, string iconUrl, 
        Action<DataContainer> onClickAction,string code=null,string url=null,string uuid=null,bool bundleData=false)
    {
        this.id = id;
        SetAttemptPanelsVisible(false);   // module cards (and sim cards without attempts) show no attempt panels
        TextCompat.SetText(cardNameUni, this.cardName, LocalizationManager.Instance.GetTextBySource(cardName));
        TextCompat.SetText(descriptionUni, this.description, LocalizationManager.Instance.GetTextBySource(descption));
        if (iconUrl != null)
        {
            StartCoroutine(NewAPIManager.Instance.DownloadTexture(iconUrl, icon, defaultIcon));

        }
        else
        {
            this.icon.sprite = defaultIcon;
        }

        if (bundleData)
        {
            bundleCode = code;
            bundleUrl = url;
            bundleUUID = uuid;
        }
        var text = selectButton.GetComponentInChildren<UniText>().Text;
        selectButton.GetComponentInChildren<UniText>().Text = LocalizationManager.Instance.GetTextBySource(text);
        this.selectButton.onClick.AddListener(() => {
            onClickAction(this);
            
        });
    }
    public void SetDetailsForSim(int id, string cardName, string descption, int guided_completed_count, int assessment_completed_count, int assessment_passed_count, int guided_required,int assessment_required, bool is_completed, string iconUrl,
        Action<DataContainer> onClickAction, string code = null, string url = null, string uuid = null, bool bundleData = false)
    {
        this.id = id;
        TextCompat.SetText(cardNameUni, this.cardName, LocalizationManager.Instance.GetTextBySource(cardName));
        TextCompat.SetText(descriptionUni, this.description, LocalizationManager.Instance.GetTextBySource(descption));

        // Label in its own field, the number in Check Panel/Text (TMP), and the
        // CheckMark only once the organisation's required count is reached.
        SetAttempts(guided_completed_count, guided_required, assessment_passed_count, assessment_required);

        if(is_completed == true)
        {
            selectButton.image.color = Color.green;
        }
        if (iconUrl != null)
        {
            StartCoroutine(NewAPIManager.Instance.DownloadTexture(iconUrl, icon, defaultIcon));

        }
        else
        {
            this.icon.sprite = defaultIcon;
        }

        if (bundleData)
        {
            bundleCode = code;
            bundleUrl = url;
            bundleUUID = uuid;
        }
        var text = selectButton.GetComponentInChildren<UniText>().Text;
        selectButton.GetComponentInChildren<UniText>().Text = LocalizationManager.Instance.GetTextBySource(text);
        this.selectButton.onClick.AddListener(() => {
            onClickAction(this);

        });
    }
    public string GetBundleCode()
    {
        return this.bundleCode;
    }
    public string GetBundleURL() 
    {
        return this.bundleUrl;
    }
    public string GetBundleUUID() 
    { 
        return this.bundleUUID;
    }
    public string GetID()
    {
        return this.id.ToString();
    }

    public int GetSimulationID()
    {
        return this.id;
    }

    public void UpdateButton(string val)
    {
        TextCompat.SetText(buttonTextUni, buttonText, val);
    }

    public void UpdateLocalPath(string path)
    {
        localPath = path;
    }

    public string GetButtonText()
    {
        return TextCompat.GetText(buttonTextUni, buttonText);
    }

    public string GetLocalBundlePath()
    {
        return localPath;
    }

    public string GetCardName()
    {
        return TextCompat.GetText(cardNameUni, cardName);
    }
}
