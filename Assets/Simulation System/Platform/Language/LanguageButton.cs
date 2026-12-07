using LightSide;   // UniText
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Sits on the language button prefab. The prefab knows nothing about which
/// language it represents until LanguageSelector calls Setup() after Instantiate.
///
/// Prefab contents: Button + a child UniText + this script.
/// Do NOT add a LocalizedText to the label - a language name should read in its
/// own language ("Espanol", not "Spanish"), so it is never translated.
///
/// Because UniText is a MaskableGraphic, it can serve as the Button's target
/// graphic directly if you want the tint transition to hit the text itself.
/// </summary>
public class LanguageButton : MonoBehaviour
{
    [SerializeField] private Button button;
    [SerializeField] private UniText label;

    [Tooltip("Optional. Enabled only on the button for the active language.")]
    [SerializeField] private GameObject selectedIndicator;

    private string languageCode;
    private LanguageSelector selector;

    public string LanguageCode => languageCode;

    private void Awake()
    {
        if (button == null) button = GetComponent<Button>();
        if (label == null) label = GetComponentInChildren<UniText>();

        // The indicator must be a CHILD, never this object itself. The prefab had
        // it pointing at the button's own root, so SetSelected(false) deactivated
        // every non-active language's button outright - the picker showed exactly
        // one button, the selected one. Treat that assignment as "no indicator"
        // rather than let it hide the button.
        if (selectedIndicator == gameObject)
        {
            Debug.LogWarning($"[LanguageButton] selectedIndicator on '{name}' points at the button itself - ignoring it. " +
                             "Assign a child object (highlight, underline, checkmark) instead.", this);
            selectedIndicator = null;
        }
    }

    /// <summary>Binds this instance to one language code.</summary>
    public void Setup(string code, string displayName, LanguageSelector selector)
    {
        languageCode = code;
        this.selector = selector;

        // UniText shapes this through HarfBuzz, so endonyms in Arabic, Hindi,
        // Japanese etc. render correctly with no per-language font juggling.
        if (label != null)
        {
            label.Text = displayName;

            // UniText implements IPointerClickHandler, so a raycast-targeting
            // label captures the click instead of the Button under it and XRI
            // never delivers it (press target != click target). Spawned at
            // runtime, so the scene-load pass in PlatformGameManager misses it.
            label.raycastTarget = false;
        }
        
        if (button != null)
        {
            // An instantiated prefab carries any listeners wired on the source
            // asset in the inspector - clear before adding to avoid doubles.
            button.onClick.RemoveAllListeners();
            button.onClick.AddListener(HandleClick);
        }
    }

    private void HandleClick()
    {
        if (selector != null) selector.SelectLanguage(languageCode);
    }

    /// <summary>Called on every button whenever the active language changes.</summary>
    public void SetSelected(bool isSelected)
    {
        if (selectedIndicator != null) selectedIndicator.SetActive(isSelected);

        // The button stays interactable either way. This used to disable the
        // active language's button, and with no selectedIndicator assigned on the
        // prefab that was the ONLY visible effect - so the picker looked like one
        // broken button rather than one chosen language. Re-clicking the active
        // language is already a no-op (SetLanguage early-outs on the same code),
        // so there is nothing to guard against.
    }
}