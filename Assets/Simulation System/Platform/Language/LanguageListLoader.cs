using System.Collections;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Fetches the language list and hands it to the selector.
/// Response shape: { "default_language": "en", "languages": ["en","es"] }
///
/// If the request fails the app still runs: no buttons appear, and everything
/// stays in the authored default language.
/// </summary>
public class LanguageListLoader : MonoBehaviour
{
    [SerializeField] private int timeoutSeconds = 15;
    [SerializeField] private LanguageSelector selector;

    private NewAPICollections collections;
    private void Start()
    {
        collections = NewAPIManager.Instance.GetAPICollections();

    }
    public void ListLanguages() {
        // Start() runs once, but this component survives scene loads, so a caller
        // after the first scene change can arrive before/without it having run.
        if (collections == null) collections = NewAPIManager.Instance.GetAPICollections();
        if (collections == null)
        {
            Debug.LogWarning("[LanguageListLoader] No API collections - cannot fetch the language list.");
            return;
        }

        StartCoroutine(NewAPIManager.Instance.GetWebRequest(collections.GetLanguages(), false, (res) =>
        {
            LanguageList(res);
        }));
    }

    private void LanguageList(string response)
    {
        if (!TryParseLanguageList(response, out LanguageListResponse result)) return;

        LanguageSelector target = ResolveSelector();
        if (target != null) target.Build(result);
        else Debug.LogWarning("[LanguageListLoader] No LanguageSelector in the loaded scene - no language buttons.");
    }

    /// <summary>
    /// Parses the language list, tolerating anything the endpoint might actually
    /// return.
    ///
    /// JsonUtility can only deserialize a JSON OBJECT: a bare array
    /// (["en","es"]), an empty body, or an HTML error page all throw
    /// "JSON must represent an object type". That exception escapes through the
    /// web callback and takes the rest of NewAPIManager.ProcessResponse with it,
    /// so one bad language response breaks unrelated work. A failed language
    /// fetch must degrade to "no buttons, authored language" instead.
    /// </summary>
    private static bool TryParseLanguageList(string response, out LanguageListResponse result)
    {
        result = default;

        string trimmed = response == null ? string.Empty : response.Trim();
        if (trimmed.Length == 0)
        {
            Debug.LogWarning("[LanguageListLoader] Empty language-list response.");
            return false;
        }

        // A top-level array carries the codes but no default_language. Wrapping it
        // into the expected object shape lets the normal path handle it; the
        // default is simply left alone, and SetDefaultLanguage ignores blanks.
        string json = trimmed[0] == '['
            ? "{\"languages\":" + trimmed + "}"
            : trimmed;

        if (json[0] != '{')
        {
            Debug.LogWarning($"[LanguageListLoader] Language-list response is not JSON: {Truncate(trimmed)}");
            return false;
        }

        try
        {
            result = JsonUtility.FromJson<LanguageListResponse>(json);
        }
        catch (System.Exception e)
        {
            Debug.LogWarning($"[LanguageListLoader] Could not parse the language list ({e.Message}): {Truncate(trimmed)}");
            return false;
        }

        // JsonUtility fills unmatched fields with defaults rather than failing, so
        // a well-formed object of the WRONG shape parses "successfully" into an
        // empty list. Worth saying so the endpoint gets checked - but still hand
        // it to Build(), which treats an empty list as "use the default".
        if (result.languages == null || result.languages.Count == 0)
            Debug.LogWarning($"[LanguageListLoader] Language list has no 'languages' entries - " +
                             $"is this the right endpoint? Response: {Truncate(trimmed)}");

        return true;
    }

    private static string Truncate(string value) =>
        value.Length <= 300 ? value : value.Substring(0, 300) + "...";

    /// <summary>
    /// The selector for the CURRENTLY loaded scene.
    ///
    /// This component sits on the DontDestroyOnLoad LocalizationManager, but
    /// `selector` is a reference into the home scene. Loading a simulation
    /// destroys that scene, so the field is left pointing at a destroyed object -
    /// which compares equal to null in Unity, silently skipping Build() and
    /// leaving the home scene with no language buttons on the way back. Re-find
    /// it whenever that has happened.
    /// </summary>
    private LanguageSelector ResolveSelector()
    {
        if (selector == null)
            selector = FindFirstObjectByType<LanguageSelector>(FindObjectsInactive.Include);

        return selector;
    }
}
