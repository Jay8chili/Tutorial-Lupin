using LightSide;
using SimulationSystem.V02.Utility;
using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class NewLoginManager : MonoBehaviour
{
    [SerializeField] private TextMeshProUGUI welcomeText;
    [SerializeField] private UniText welcomeTextUni;
    [SerializeField] private TMP_InputField loginPinInput;
    [SerializeField] private Button submitButton;
    [SerializeField] private Animator loginPageAnimation;

    [SerializeField] private UnityEvent onLoginSucess;
    
    private NewAPICollections collections;

    /// <summary>Set once the returning user has been auto-logged in, so later triggers don't repeat it.</summary>
    private bool autoLoginDone;

    /// <summary>True once a language has been picked during this visit to the scene.</summary>
    private bool languageChosen;


    private void Start()
    {
        collections = NewAPIManager.Instance.GetAPICollections();
        submitButton.onClick.AddListener(LoginWithPin);
        TextCompat.ResolveUniText(ref welcomeTextUni, welcomeText);

        // Returning user (isLoggedIn is a runtime flag that starts false, so this
        // is only ever the way back from a simulation): the PIN page has no role
        // this visit, so make it invisible. The scene's events still call ScaleUp
        // on it - validation does so AFTER SetPlatformName, a language pick does
        // so BEFORE - and no timing of a ScaleDown wins against both; scale is
        // simply the wrong channel. A CanvasGroup at alpha 0 hides the panel at
        // any scale. Runs in Start, before the first frame renders.
        //
        // NOT SetActive(false): this component lives on that same panel, so
        // deactivating it would disable this script - no coroutines, and the
        // LanguageChosen subscription dropped in OnDisable - and the auto-login
        // would never fire.
        if (PlatformGameManager.Instance.GetIsLoggedIn())
            HideLoginPanel();
    }

    private void HideLoginPanel()
    {
        if (loginPageAnimation == null) return;

        GameObject panel = loginPageAnimation.gameObject;
        CanvasGroup group = panel.GetComponent<CanvasGroup>();
        if (group == null) group = panel.AddComponent<CanvasGroup>();

        group.alpha = 0f;
        group.interactable = false;
        group.blocksRaycasts = false;
    }

    private void OnEnable() => LanguageSelector.LanguageChosen += OnLanguageChosen;
    private void OnDisable() => LanguageSelector.LanguageChosen -= OnLanguageChosen;

    private void OnLanguageChosen() => languageChosen = true;

    /// <summary>
    /// Called from two Inspector-wired events:
    ///
    ///   OnValidateSuccess   (device validation, every scene start)
    ///                       -> ScaleDown(Pairing) -> HERE -> ScaleUp(Login) -> ScaleUp(Language)
    ///   OnLanguageSelected  (user picked a language)
    ///                       -> ScaleUp(Login) -> HERE -> ScaleDown(Language)
    ///
    /// For a returning user the flow is: language panel first, then straight to
    /// home. After validation nothing is done here - the login panel is inactive
    /// (see Start), so only the language panel is left up. After a language
    /// pick the auto-login runs: home comes up, and the event's own ScaleDown
    /// takes the language panel away. Without this distinction, auto-logging in
    /// at validation time left the language and home panels up together.
    /// </summary>
    public void SetPlatformName()
    {
        TextCompat.SetText(welcomeTextUni, welcomeText, LocalizationManager.Instance.GetText("NewLoginManager_WelcomeTo") + PlatformGameManager.Instance.GetOrgName() + ", " + PlatformGameManager.Instance.GetSiteName());

        if (PlatformGameManager.Instance.GetIsLoggedIn())
        {
            if (languageChosen) AutoLogin();
            return;
        }

        StartCoroutine(AnimateLoginpage(0.5f));
    }

    /// <summary>
    /// Completes login for a user who already is. Idempotent, since onLoginSucess
    /// kicks off ContentManager.UpdateUserName -> LoadModuleList, which must not
    /// run twice.
    /// </summary>
    private void AutoLogin()
    {
        if (autoLoginDone) return;
        autoLoginDone = true;

        MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.success, LocalizationManager.Instance.GetText("NewLoginManager_AutoLogin"));
        onLoginSucess?.Invoke();
    }

    /// <summary>First-time intro: pause, then animate the PIN page in. Never runs for a returning user.</summary>
    IEnumerator AnimateLoginpage(float delay=0f)
    {
        yield return new WaitForSeconds(delay);
        loginPageAnimation.enabled = true;
    }

    private void LoginWithPin()
    {
        if(loginPinInput.text.Length != 6)
        {
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.failure, LocalizationManager.Instance.GetText("NewLoginManager_InvalidCode"));
            return;
        }
        string url = collections.PinLogin(loginPinInput.text);
        StartCoroutine(NewAPIManager.Instance.GetWebRequest(url, true, (res) =>
        {
            ProcessLogin(res);
        }));
    }

    private void ProcessLogin(string res)
    {
        if (string.IsNullOrEmpty(res)) return;

        try
        {
            LoginData response = JsonUtility.FromJson<LoginData>(res);
            PlatformGameManager.Instance.SetUserDetails(response.name, response.user_auth_code, response.user_id);
            PlatformGameManager.Instance.SetIsLoggedIn(true);
            onLoginSucess?.Invoke();
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.success, LocalizationManager.Instance.GetText("NewLoginManager_LoginSucessfully"));
        }
        catch (Exception e)
        {
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.failure, LocalizationManager.Instance.GetText("NewLoginManager_FailedToLogin"));

        }
    }

}

[Serializable]
public class LoginData
{
    public string user_auth_code;
    public string name;
    public int user_id;
}
