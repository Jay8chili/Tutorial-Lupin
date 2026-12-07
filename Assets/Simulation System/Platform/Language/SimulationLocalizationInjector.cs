using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using LightSide;
using SimulationSystem.V02.Utility;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;

/// <summary>
/// Localizes one loaded simulation bundle from its own pre-fetched language
/// pack (see ContentManager / LocalizationDownloader.DownloadSimulationLanguageAsset),
/// using the registry-based JSON SceneToSpanishJson exports - see
/// SimulationLocalizationData.cs for the exact shape.
///
/// Object_GUID / InteractionGameObjectGUID are plain ids ("01", "02", ...)
/// resolved through this scene's LocalizationObjectRegistry: a serialized
/// GameObject reference the editor tool assigns once, which survives the
/// scene -> AssetBundle -> runtime pipeline unmodified, unlike a computed
/// identity (GlobalObjectId, instance ID) which cannot be recomputed at
/// runtime at all.
///
/// Fully self-contained: does not read or write LocalizationManager's
/// text/audio package - that stays reserved for the platform UI's own
/// LocalizedText-driven content. Untranslated fields are simply left as
/// whatever the bundle authored, so a missing pack or a partial translation
/// never blanks anything.
///
/// Call CaptureAndInject() once after the bundle's scene has loaded (see
/// SimulationManager.Start()).
/// </summary>
public class SimulationLocalizationInjector : MonoBehaviour
{
    [Tooltip("Log every id in the pack that has no matching registry entry, and every audio file that's missing.")]
    [SerializeField] private bool logMissingEntries = false;

    // DIAGNOSTIC. Defaults on because SimulationManager AddComponent()s this at
    // runtime, so there is no Inspector to switch it on. Prints, per entry, the
    // id, the object the registry resolved it to, the text that object had, and
    // the text being written. If the "was:" column does not read as the English
    // source of the "now:" column, the pack's ids and the scene's registry are
    // out of step - the pack was exported from a different scan than the one
    // saved into this bundle. Turn off once the pipeline is verified.
    [Tooltip("Log id -> object -> old text -> new text for every entry applied.")]
    [SerializeField] private bool verboseInjectionLog = true;

    [Header("Auto-size")]
    [Tooltip("Shrink injected labels to fit when the translation is longer than the authored text. " +
             "Each label keeps its own authored size as the ceiling and never grows past it.")]
    [SerializeField] private bool autoSizeInjectedText = true;

    [Tooltip("How far a label may shrink, as a fraction of its authored size. 0.5 = down to half.")]
    [Range(0.1f, 1f)]
    [SerializeField] private float minFontSizeRatio = 0.5f;

    /// <summary>
    /// Raised once every state has its translated text and audio assigned - or once the
    /// injector has given up (no bundle code, no pack, bad JSON, no registry). SimulationManager
    /// waits on this before showing the intro / mode panel / starting, so the first thing the
    /// player sees is already in the chosen language. Always raised exactly once per
    /// CaptureAndInject, on every exit path, so nothing waiting on it can hang.
    /// </summary>
    public static event Action AllStatesLanguagesAssigned;

    private bool captured;

    /// <summary>Call once after the bundle's scene has loaded. Safe to call more than once - only the first call does anything.</summary>
    public void CaptureAndInject()
    {
        if (captured) return;
        captured = true;

        StartCoroutine(InjectAndNotify());
    }

    private IEnumerator InjectAndNotify()
    {
        // StartCoroutine runs the first segment synchronously, inside the caller's Start -
        // before SimulationManager has had a chance to subscribe. Step off that frame so the
        // event can never fire ahead of its listener on a fast early exit.
        yield return null;

        try
        {
            yield return InjectRoutine();
        }
        finally
        {
            AllStatesLanguagesAssigned?.Invoke();
        }
    }

    private IEnumerator InjectRoutine()
    {
        string bundleCode = AssetBundleManager.Instance != null ? AssetBundleManager.Instance.CurrentBundleCode : null;
        if (string.IsNullOrEmpty(bundleCode))
        {
            Debug.LogWarning("[SimulationLocalizationInjector] No current bundle code - skipping.");
            yield break;
        }

        string languageCode = LocalizationManager.Instance.CurrentLanguage;
        string extractRoot = LocalizationDownloader.GetSimulationExtractRoot(bundleCode, languageCode);
        string jsonPath = Path.Combine(extractRoot, "localization.json");

        // The bundle loads the instant Launch is pressed and the pack download
        // runs alongside it, so on a headset this scene is usually up before the
        // zip has finished arriving. "Not there yet" is not "not there": while
        // the downloader still has this pack in flight, wait for it. The
        // simulation keeps running in the meantime (SimulationManager does not
        // block on injection); whatever has not been read yet gets the
        // translation once the pack lands.
        if (!File.Exists(jsonPath))
        {
            LocalizationDownloader downloader = LocalizationDownloader.Instance;
            float waited = 0f;
            const float maxWait = 90f;   // Well past any sane pack download; a stuck request times out sooner anyway.

            while (downloader != null && downloader.IsSimulationPackInFlight(bundleCode, languageCode) && waited < maxWait)
            {
                yield return new WaitForSecondsRealtime(0.25f);
                waited += 0.25f;
            }

            if (waited > 0f)
                Debug.Log($"[SimulationLocalizationInjector] Waited {waited:0.0}s for the language pack.");
        }

        if (!File.Exists(jsonPath))
        {
            Debug.LogWarning($"[SimulationLocalizationInjector] No pre-fetched pack at '{jsonPath}' - using authored content.");
            yield break;
        }

        SimulationLocalizationRoot root;
        try
        {
            root = JsonUtility.FromJson<SimulationLocalizationRoot>(File.ReadAllText(jsonPath));
        }
        catch (Exception e)
        {
            Debug.LogWarning($"[SimulationLocalizationInjector] Could not parse '{jsonPath}': {e.Message}");
            yield break;
        }

        List<GameObjectLocalizationEntry> entries = root?.localization_json?.GameObjects;
        if (entries == null)
        {
            Debug.LogWarning($"[SimulationLocalizationInjector] '{jsonPath}' has no GameObjects.");
            yield break;
        }

        LocalizationObjectRegistry registry = LocalizationObjectRegistry.Instance;
        if (registry == null)
        {
            Debug.LogWarning("[SimulationLocalizationInjector] No LocalizationObjectRegistry in this scene - cannot resolve ids.");
            yield break;
        }

        string audioFolder = Path.Combine(extractRoot, "Audio");

        int states = 0, labels = 0, interactions = 0;

        for (int i = 0; i < entries.Count; i++)
        {
            GameObjectLocalizationEntry entry = entries[i];
            if (entry == null || string.IsNullOrEmpty(entry.Object_GUID)) continue;

            // All text for this entry is written inside a try/catch (InjectEntryText has
            // no yields, so that is legal here). An iterator that throws out of MoveNext
            // is simply abandoned - the finally in InjectAndNotify never runs - so one bad
            // entry used to mean AllStatesLanguagesAssigned never fired and SimulationManager
            // never showed the mode panel. Now it costs that one entry.
            SimulationState state = null;
            try
            {
                state = InjectEntryText(entry, registry, ref states, ref labels, ref interactions);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[SimulationLocalizationInjector] Entry '{entry.Object_GUID}' failed and was skipped: {e}");
                continue;
            }

            // Audio only for a step that is part of this run - SimulationManager.Start
            // builds its state list from activeInHierarchy children only, so nothing
            // will ever play a disabled step's clips. Decoding them anyway cost a web
            // request and a full decode per clip for narration no one hears.
            if (state == null) continue;

            if (state.gameObject.activeInHierarchy)
            {
                yield return LoadAudioIfPresent(audioFolder, entry.AudioFile, clip => state.promptAudio = clip);
                yield return LoadAudioIfPresent(audioFolder, entry.PrePromptAudioFile, clip => state.prePromptAudio = clip);
                yield return LoadAudioIfPresent(audioFolder, entry.PostPromptAudioFile, clip => state.postPromptAudio = clip);
            }
            else if (verboseInjectionLog)
            {
                Debug.Log($"[Inject] id '{entry.Object_GUID}' is a DISABLED step - skipping its audio.");
            }
        }

        Debug.Log($"[SimulationLocalizationInjector] Injected {states} states, {labels} labels, " +
                  $"{interactions} interactions ({languageCode}).");
    }

    /// <summary>
    /// Writes every text field of one pack entry (state prompts, generic label, nested
    /// UIInteractions). Returns the SimulationState it resolved to, if any, so the caller
    /// can load that step's audio. Deliberately yield-free so it can run under try/catch.
    /// </summary>
    private SimulationState InjectEntryText(GameObjectLocalizationEntry entry, LocalizationObjectRegistry registry,
                                            ref int states, ref int labels, ref int interactions)
    {
        SimulationState state = null;

        if (!registry.TryGetObject(entry.Object_GUID, out GameObject go) || go == null)
        {
            if (logMissingEntries)
                Debug.Log($"[SimulationLocalizationInjector] No object registered for id '{entry.Object_GUID}'.");
        }
        else
        {
            state = go.GetComponent<SimulationState>();
            if (state != null)
            {
                if (verboseInjectionLog)
                    Debug.Log($"[Inject] id '{entry.Object_GUID}' -> STATE '{Path_(go)}'\n" +
                              $"    was: \"{Trim_(state.promptText)}\"\n" +
                              $"    now: \"{Trim_(entry.MainText)}\"");

                if (!string.IsNullOrEmpty(entry.MainText)) state.promptText = entry.MainText;
                if (!string.IsNullOrEmpty(entry.PrePromptText)) state.prePromptText = entry.PrePromptText;
                if (!string.IsNullOrEmpty(entry.PostPromptText)) state.postPromptText = entry.PostPromptText;

                // The prompt strings above are not labels - AssistantManager renders
                // them into this state's static UI slots later. Auto-sizing is
                // one-time setup on those labels, so do it here while we already
                // have the state in hand.
                if (autoSizeInjectedText)
                {
                    TextCompat.EnableAutoSize(state.promptStaticUITextUni, state.promptStaticUIText, minFontSizeRatio);
                    TextCompat.EnableAutoSize(state.clauseStaticUITextUni, state.clauseStaticUIText, minFontSizeRatio);
                }

                states++;
            }
            else if (ApplyGenericLabel(go, entry.Object_GUID, entry.MainText))
            {
                labels++;
            }
        }

        if (entry.UIInteractions == null) return state;

        for (int u = 0; u < entry.UIInteractions.Count; u++)
        {
            UIInteractionLocalizationEntry uiEntry = entry.UIInteractions[u];
            if (uiEntry == null || string.IsNullOrEmpty(uiEntry.InteractionGameObjectGUID)) continue;

            if (!registry.TryGetObject(uiEntry.InteractionGameObjectGUID, out GameObject interactionGo) || interactionGo == null)
            {
                if (logMissingEntries)
                    Debug.Log($"[SimulationLocalizationInjector] No object registered for interaction id '{uiEntry.InteractionGameObjectGUID}'.");
                continue;
            }

            UIInteraction interaction = interactionGo.GetComponent<UIInteraction>();

            if (interaction == null && verboseInjectionLog)
                Debug.LogWarning($"[Inject] interaction id '{uiEntry.InteractionGameObjectGUID}' resolved to " +
                                 $"'{Path_(interactionGo)}', which has NO UIInteraction component.");

            if (interaction == null || string.IsNullOrEmpty(uiEntry.UITextField)) continue;

            if (verboseInjectionLog)
                Debug.Log($"[Inject] id '{uiEntry.InteractionGameObjectGUID}' -> UIINTERACTION '{Path_(interactionGo)}'\n" +
                          $"    was: \"{Trim_(interaction.content)}\"\n" +
                          $"    now: \"{Trim_(uiEntry.UITextField)}\"");

            // BOTH targets, deliberately. A UIInteraction has two independent
            // text sources and which one is read depends on its mode:
            //   - scene-authored panel  -> the uiText/uiTextUni label
            //   - bot-handled (IsBotHandled) -> the plain `content` string,
            //     passed to AssistantManager.TriggerBotUI; the label is null
            //     in this mode and never read.
            // Writing only the label left every bot-handled step in the
            // authored language.
            interaction.content = uiEntry.UITextField;

            if (TextCompat.HasTarget(interaction.uiTextUni, interaction.uiText))
            {
                TextCompat.SetText(interaction.uiTextUni, interaction.uiText, uiEntry.UITextField);

                if (autoSizeInjectedText)
                    TextCompat.EnableAutoSize(interaction.uiTextUni, interaction.uiText, minFontSizeRatio);
            }

            interactions++;
        }

        return state;
    }

    /// <summary>Applies MainText to a non-step object's own label component. Returns false if there's nothing to write to, or nothing to write.</summary>
    private bool ApplyGenericLabel(GameObject go, string id, string mainText)
    {
        if (string.IsNullOrEmpty(mainText)) return false;

        UniText uni = go.GetComponent<UniText>();
        TMP_Text tmp = uni == null ? go.GetComponent<TMP_Text>() : null;

        if (!TextCompat.HasTarget(uni, tmp))
        {
            if (verboseInjectionLog)
                Debug.LogWarning($"[Inject] id '{id}' resolved to '{Path_(go)}', which has NO UniText/TMP_Text. " +
                                 $"Wanted to write \"{Trim_(mainText)}\".");
            return false;
        }

        if (verboseInjectionLog)
            Debug.Log($"[Inject] id '{id}' -> LABEL '{Path_(go)}'\n" +
                      $"    was: \"{Trim_(TextCompat.GetText(uni, tmp))}\"\n" +
                      $"    now: \"{Trim_(mainText)}\"");

        TextCompat.SetText(uni, tmp, mainText);

        if (autoSizeInjectedText)
            TextCompat.EnableAutoSize(uni, tmp, minFontSizeRatio);

        return true;
    }

    /// <summary>Full hierarchy path, so an ambiguous name like "Label" still identifies one object.</summary>
    private static string Path_(GameObject go)
    {
        if (go == null) return "<null>";

        string path = go.name;
        for (Transform t = go.transform.parent; t != null; t = t.parent)
            path = t.name + "/" + path;

        return path;
    }

    /// <summary>One-line, length-capped, so a long prompt does not swamp the console.</summary>
    private static string Trim_(string value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        value = value.Replace("\r", " ").Replace("\n", " ");
        return value.Length <= 70 ? value : value.Substring(0, 70) + "...";
    }

    private IEnumerator LoadAudioIfPresent(string audioFolder, string fileName, Action<AudioClip> assign)
    {
        if (string.IsNullOrEmpty(fileName)) yield break;

        string fullPath = Path.Combine(audioFolder, fileName);
        if (!File.Exists(fullPath))
        {
            if (logMissingEntries || verboseInjectionLog)
                Debug.LogWarning($"[Inject] Missing audio file '{fullPath}'.");
            yield break;
        }

        AudioType audioType = ResolveAudioType(fullPath);
        if (audioType == AudioType.UNKNOWN)
        {
            if (logMissingEntries || verboseInjectionLog)
                Debug.LogWarning($"[Inject] Unsupported extension on '{fileName}' (.wav/.ogg/.mp3).");
            yield break;
        }

        // Local files still go through UnityWebRequest - it is the only
        // supported runtime path to an AudioClip outside Resources.
        string uri = new Uri(fullPath).AbsoluteUri;

        using (UnityWebRequest request = UnityWebRequestMultimedia.GetAudioClip(uri, audioType))
        {
            // streamAudio MUST stay false. A streamed clip keeps reading through
            // its request's download handler, but this `using` disposes the
            // request the moment the clip is handed over. The clip survives, is
            // non-null, reports a length, and assigns cleanly - it just plays
            // silence. These are short narration files, so decoding them fully
            // up front is the right trade.
            if (request.downloadHandler is DownloadHandlerAudioClip handler)
                handler.streamAudio = false;

            yield return request.SendWebRequest();

            if (request.result != UnityWebRequest.Result.Success)
            {
                Debug.LogWarning($"[Inject] Failed to load '{fileName}': {request.error}");
                yield break;
            }

            AudioClip clip = DownloadHandlerAudioClip.GetContent(request);
            if (clip == null)
            {
                Debug.LogWarning($"[Inject] '{fileName}' decoded to a null clip.");
                yield break;
            }

            clip.name = Path.GetFileNameWithoutExtension(fileName);
            assign(clip);

            if (verboseInjectionLog)
                Debug.Log($"[Inject] AUDIO '{fileName}' -> {clip.length:0.00}s, " +
                          $"{clip.samples} samples, state={clip.loadState}");
        }
    }

    private static AudioType ResolveAudioType(string path)
    {
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".wav": return AudioType.WAV;
            case ".ogg": return AudioType.OGGVORBIS;
            case ".mp3": return AudioType.MPEG;
            default: return AudioType.UNKNOWN;
        }
    }
}
