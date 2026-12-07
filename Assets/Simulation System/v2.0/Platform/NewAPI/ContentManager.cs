
using LightSide;
using SimulationSystem.V02.Utility;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

public class ContentManager : MonoBehaviour
{
    public enum SimType
    {
        oculus,
        xri,
        version2
    };

    private int userId;
    [SerializeField] private SimType simType;
    [SerializeField] private TextMeshProUGUI userName;
    [SerializeField] private UniText userNameUni;
    [SerializeField] private List<GameObject> contentUIList = new();
    [SerializeField] private List<Button> sideBarButtonList = new();

    [SerializeField] private Color selectedColor, defaultColor;

    // Module Section Ref
    [SerializeField] private Transform moduleParent;
    [SerializeField] private GameObject modulePrefab;

    // Simulation Section Ref
    [SerializeField] private Transform simulationParent;
    [SerializeField] private GameObject simulationPrefab;

    // Leaderboard Section Ref
    [SerializeField] private Transform leaderboardParent;
    [SerializeField] private GameObject leaderboardPrefab;

    // User Progress Section Ref
    [SerializeField] private Transform progressCardParent;
    [SerializeField] private GameObject progressCardPrefab;
    [SerializeField] private ProgressDataContainer overallDataContainer;

    private NewAPICollections collections;

    private string modulefilter;

    private void Start()
    {
        foreach (Button button in sideBarButtonList)
        {
            button.onClick.AddListener(() =>
            {
                SideBarButtonDefault();
                button.GetComponent<Image>().color = selectedColor;
            });
        }
        if (simType == SimType.oculus)
        {
            modulefilter = "oculus";
        }
        else if (simType == SimType.xri)
        {
            modulefilter = "xri";
        }
        else
        {
            modulefilter = "2.0";
        }
    }

    private void SideBarButtonDefault()
    {
        foreach (Button button in sideBarButtonList)
        {
            button.GetComponent<Image>().color = defaultColor;
        }
    } 
    public void UpdateUserName()
    {
        collections = NewAPIManager.Instance.GetAPICollections();
        TextCompat.ResolveUniText(ref userNameUni, userName);
        TextCompat.SetText(userNameUni, userName,LocalizationManager.Instance.GetText("ContentManager_Hello") + PlatformGameManager.Instance.GetUserName());
        userId = PlatformGameManager.Instance.GetUserID();
        LoadModuleList();

    }

    public void DisableAlltheUI()
    {
        foreach (GameObject go in contentUIList)
        {
            go.SetActive(false);
        }
    }
    public void EnableUI(int index)
    {
        if(contentUIList.Count > index)
        {
            contentUIList[index].SetActive(true);
        }
    }

    //Modules
    private void LoadModuleList()
    {
        StartCoroutine(NewAPIManager.Instance.GetWebRequest(collections.GetModules(userId.ToString()), false, (res) =>
        {
            ProcessModules(res);
        }));
    }

    private void ProcessModules(string res)
    {
        if (string.IsNullOrEmpty(res)) return;
        foreach(Transform go in moduleParent)
        {
            Destroy(go.gameObject);
        }
        string trimmed = res.Trim();
        ModulesResponse parsed = trimmed.StartsWith("[")
            ? new ModulesResponse { modules = JsonUtility.FromJson<ModuleList>("{\"modules\":" + trimmed + "}").modules }
            : JsonUtility.FromJson<ModulesResponse>(trimmed);

        if (parsed.cooldown != null) CooldownState.Store(parsed.cooldown);
        var modules = parsed.modules ?? new List<Module>();
        // ...then loop `modules` exactly as the existing foreach over response.modules does
        //ModuleList response =JsonUtility.FromJson<ModuleList>(wrappedJson);
        if (modules.Count > 0)
        {
            Debug.Log("[Modules] : " + res);
            foreach (Module module in modules)
            {
                if (!string.IsNullOrEmpty(module.type) && module.type != modulefilter)
                {
                    continue;
                }
                GameObject mod = Instantiate(modulePrefab,moduleParent);
                mod.GetComponent<DataContainer>().SetDetails(module.module_id, module.title, module.description, 
                    module.course_img, ((data) =>
                {
                    
                    LoadSimulationList(data.GetID());

                }));
            }
        }
    }
    private void LoadSimulationList(string module)
    {
        string platform;
#if UNITY_EDITOR || UNITY_STANDALONE_WIN
        platform = "windows";
#else
        platform ="android";
#endif
        Debug.Log("Language Code " + LocalizationManager.Instance.CurrentLanguage);
        StartCoroutine(NewAPIManager.Instance.GetWebRequest(collections.GetSimulations(module, LocalizationManager.Instance.CurrentLanguage), false, (res) =>
        {
            Debug.Log("[Simulation] : " +res);
            ProcessSimulations(res);
        },true, platform));
    }
    /// <summary>
    /// Downloads and extracts this simulation's language pack for the active
    /// language, if it has one. Localization is strictly optional: no downloader
    /// in the scene, no lang_asset_path, or a pack for a different language all
    /// just mean the simulation runs in its authored language.
    /// </summary>
    private static void PrefetchLanguagePack(Simulation sim)
    {
        if (LocalizationDownloader.Instance == null) return;
        if (string.IsNullOrEmpty(sim.lang_asset_path)) return;
        if (!string.Equals(sim.lang_asset_code, LocalizationManager.Instance.CurrentLanguage, StringComparison.OrdinalIgnoreCase)) return;

        LocalizationDownloader.Instance.DownloadSimulationLanguageAsset(sim.lang_asset_path, sim.bundle_code, sim.lang_asset_code);
    }

    private void ProcessSimulations(string res)
    {
        DisableAlltheUI();
        EnableUI(1);
        if (string.IsNullOrEmpty(res)) return;
        foreach (Transform go in simulationParent)
        {
            Destroy(go.gameObject);
        }
        string wrappedJson = "{\"simulations\":" + res + "}";
        SimulationList response = JsonUtility.FromJson<SimulationList>(wrappedJson);
        if (response.simulations.Count > 0)
        {
            foreach (Simulation sim in response.simulations)
            {
                GameObject mod = Instantiate(simulationPrefab, simulationParent);
                string existingBundle = AssetBundleManager.Instance.DownloadValidator(sim.bundle_code, sim.bundle_uuid);
                if (!string.IsNullOrEmpty(existingBundle))
                {
                    mod.GetComponent<DataContainer>().UpdateButton(LocalizationManager.Instance.GetText("ContentManager_Launch"));
                    string path = Path.Combine(Application.persistentDataPath, sim.bundle_code);
                    mod.GetComponent<DataContainer>().UpdateLocalPath(path);

                    // Pre-fetch the language pack NOW, while the user is still looking at
                    // the list, so Launch never has to wait for it. Bundles being
                    // downloaded fetch theirs alongside the bundle (see the download
                    // branch below); this covers bundles that were already on disk - a
                    // previous session, or the language changed since they were fetched.
                    // The list itself is requested per language, so this re-runs on a
                    // language switch. A cached, current pack returns instantly.
                    PrefetchLanguagePack(sim);
                }
                else
                {
                    mod.GetComponent<DataContainer>().UpdateButton(LocalizationManager.Instance.GetText("ContentManager_Download"));
                }

                mod.GetComponent<DataContainer>().SetDetailsForSim(sim.id, sim.sim_name, sim.description, sim.attempts.guided_completed_count, sim.attempts.assessment_completed_count, sim.attempts.assessment_passed_count, sim.attempts.guided_required, sim.attempts.assessment_required, sim.attempts.is_completed,
                    sim.sim_icon, (data =>
                    {
                        // Per-card, read from this card's OWN state. This used to test a
                        // single `downloadStatus` field shared by the whole ContentManager
                        // and assigned inside the loop above, so every card ended up seeing
                        // whatever the LAST simulation set - clicking a card that was never
                        // downloaded could take the Launch path and call LoadAssetBundle("")
                        // ("Unable to open archive file:"). The local path is set only when
                        // the bundle actually exists on disk (above, or by
                        // AssetBundleManager.DownloadAssetBundle's success callback).
                        bool isDownloaded = !string.IsNullOrEmpty(data.GetLocalBundlePath());

                        if (isDownloaded)
                        {
                            if (!ProgressBarManager.Instance.IsProgressBarAvailable())
                            {
                                string progName = LocalizationManager.Instance.GetText("ContentManager_Launching") + " " + data.GetCardName();
                                ProgressBarManager.Instance.UpdateProgressBar(0, progName, LocalizationManager.Instance.GetText("ContentManager_Launching"));
                                // Load Assetbundle from the Disk
                                data.UpdateButton(LocalizationManager.Instance.GetText("ContentManager_Launching"));
                                SessionManager.Instance.SetActiveSimulationID(data.GetSimulationID());

                                // Ensure this simulation's language asset is downloaded/cached before the
                                // bundle loads. SimulationLocalizationInjector reads it directly from disk
                                // once the bundle's own scene is running (see SimulationManager.Start()) -
                                // nothing here touches LocalizationManager, so the platform UI's own text
                                // is never disturbed while still browsing.
                                //
                                // Null-guarded because localization is strictly optional: no downloader
                                // in the scene, no lang_asset_path, or a different active language all
                                // just mean the simulation runs in its authored language. None of them
                                // may block the bundle from launching.
                                if (LocalizationDownloader.Instance != null &&
                                    !string.IsNullOrEmpty(sim.lang_asset_path) &&
                                    string.Equals(sim.lang_asset_code, LocalizationManager.Instance.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                                {
                                    LocalizationDownloader.Instance.DownloadSimulationLanguageAsset(sim.lang_asset_path, sim.bundle_code, sim.lang_asset_code);
                                }

                                AssetBundleManager.Instance.LoadAssetBundle(data.GetLocalBundlePath(),data.GetBundleCode());
                            }
                            else
                            {
                                MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.hint, LocalizationManager.Instance.GetText("ContentManager_WaitResponse"));
                            }
                            
                        }
                        else
                        {
                            if (!ProgressBarManager.Instance.IsProgressBarAvailable())
                            {
                                string progName = LocalizationManager.Instance.GetText("ContentManager_Downloading") + data.GetCardName();
                                ProgressBarManager.Instance.UpdateProgressBar(0, progName, LocalizationManager.Instance.GetText("ContentManager_Downloading"));
                                // Load Assetbundle from the Disk
                                data.UpdateButton(LocalizationManager.Instance.GetText("ContentManager_Downloading"));
                                AssetBundleManager.Instance.DownloadAssetBundle(sim.bundle_path, sim.bundle_uuid, data);
                                // Pre-fetch this simulation's language asset alongside the bundle, if it
                                // targets the currently active language. Download+extract only - it is
                                // not loaded into LocalizationManager until Launch (see above).
                                // Null-guarded: localization is strictly optional. No downloader
                                // in the scene, no lang_asset_path, or a different language all
                                // just mean the simulation runs in its authored language - none
                                // of them may block the bundle from launching.
                                if (LocalizationDownloader.Instance != null &&
                                    !string.IsNullOrEmpty(sim.lang_asset_path) &&
                                    string.Equals(sim.lang_asset_code, LocalizationManager.Instance.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                                {
                                    LocalizationDownloader.Instance.DownloadSimulationLanguageAsset(sim.lang_asset_path, sim.bundle_code, sim.lang_asset_code);
                                }
                            }
                            else
                            {
                                MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.hint, LocalizationManager.Instance.GetText("ContentManager_WaitResponse"));
                            }
                            
                        }

                    }),sim.bundle_code,sim.bundle_path,sim.bundle_uuid,true);
            }
        }
    }

    public void LoadLeaderboard()
    {
        StartCoroutine(NewAPIManager.Instance.GetWebRequest(collections.GetLeaderboard(), false, (res) =>
        {
            ProcessLeaderBoard(res);
        }));
    }

    private void ProcessLeaderBoard(string res)
    {
        if (string.IsNullOrEmpty(res)) return;
        foreach (Transform go in leaderboardParent)
        {
            Destroy(go.gameObject);
        }
        string wrappedJson = "{\"leaderboards\":" + res + "}";
        LeaderboardList response = JsonUtility.FromJson<LeaderboardList>(wrappedJson);

        if (response.leaderboards.Count > 0) 
        {

            foreach(Leaderboard leaderboard in response.leaderboards)
            {

                GameObject leaderboartTile = Instantiate(leaderboardPrefab,leaderboardParent);
                LeaderBoardCard card = leaderboartTile.GetComponent<LeaderBoardCard>();

                string playerName= leaderboard.name;
                if (card != null) 
                {
                    if(leaderboard.id == PlatformGameManager.Instance.GetUserID())
                    {
                        playerName = "You";
                    }
                    card.SetRankDetails(playerName, leaderboard.rank, leaderboard.exp);
                }
            }
        }
    }

    public void LoadUserProgress()
    {
        StartCoroutine(NewAPIManager.Instance.GetWebRequest(collections.GetuserProgress(), false, (res) =>
        {
            ProcessUserProgress(res);
        }));
    }

    private void ProcessUserProgress(string res)
    {
        if (string.IsNullOrEmpty(res)) return;
        foreach (Transform go in progressCardParent)
        {
            Destroy(go.gameObject);
        }
        UserProgress response = JsonUtility.FromJson<UserProgress>(res);

        if (response != null) 
        {
            overallDataContainer.SetData(response.summary.total_attempts, response.summary.guided_attempts, response.summary.assessment_attempts,
                response.summary.total_score, response.summary.total_time_spent);

            if(response.simulations.Count > 0)
            {
                foreach(var  sim in response.simulations)
                {
                    GameObject go = Instantiate(progressCardPrefab, progressCardParent);
                    ProgressDataContainer card = go.GetComponent<ProgressDataContainer>();
                    card.SetData(sim.total_attempts,sim.guided_attempts,sim.assessment_attempts,sim.total_score,sim.total_time_spent,sim.simulation_name);
                }
            }
        }
    }
}


// Module Classes
[Serializable]
public class Module
{
    public int module_id;
    public string title;
    public string description;
    public string type;
    public string course_img;
}
[Serializable]
public class CooldownRule
{
    public bool is_locked;
    public string unlock_at;          // ISO-8601 UTC, e.g. "2026-09-30T14:00:00.000Z"; null = unlocked
    public int remaining_seconds;     // server's value at response time (fallback only)
}

[Serializable]
public class CooldownInfo
{
    public string last_guided_completed_at;      // UTC, null if none
    public string last_assessment_completed_at;  // UTC, null if none
    public CooldownRule guided;
    public CooldownRule assessment;
    public CooldownRule reassessment;
}

[Serializable]
public class ModulesResponse
{
    public CooldownInfo cooldown;
    public List<Module> modules;
}

[Serializable]
public class SessionCooldownResponse   // 429 body
{
    public string message;
    public string cooldown_rule;          // guided_time | assessment_time | reassessment_time
    public long cooldown_remaining_ms;
    public string next_available_at;      // UTC
    public CooldownInfo cooldown;
}
[Serializable]
public class ModuleList
{
    public List<Module> modules;
}

// Simulation Classes
[Serializable]
public class Simulation
{
    public int id;
    public string sim_name;
    public string sim_icon;
    public string description;
    public Attempts attempts;
    public string bundle_code;
    public string bundle_path;
    public string bundle_uuid;
    public string lang_asset_path;
    public string lang_asset_code;
}
[Serializable]
public class Attempts
{
    public int guided_completed_count;
    public int assessment_completed_count;
    public int assessment_passed_count;
    public int guided_required;
    public int assessment_required;
    public bool is_completed;
}
[Serializable]
public class SimulationList
{
    public List<Simulation> simulations;
}

// Leadeboard Classes
[Serializable]
public class Leaderboard
{
    public int id;
    public string name;
    public int exp;
    public int rank;
}

[Serializable]
public class LeaderboardList
{
    public List<Leaderboard> leaderboards;
}

// User Progress Classes

[Serializable]
public class Summary
{
    public int total_attempts;
    public int guided_attempts;
    public int assessment_attempts;
    public float total_score;
    public int total_time_spent;
}

[Serializable]
public class SimulationProgress:Summary
{
    public int simulation_id;
    public string simulation_name;
}

[Serializable]
public class UserProgress
{
    public Summary summary;
    public List<SimulationProgress> simulations;
}
