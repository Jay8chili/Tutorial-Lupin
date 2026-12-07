using System;
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

public class NewAPIManager : MonoBehaviour
{
    public static NewAPIManager Instance { get; private set; }

    private enum ENV
    {
        production,
        staging,
        dev
    }

    [SerializeField] private ENV env;

    private NewAPICollections collections;

    // Tokens are stored here.
    private string deviceAuthToken = string.Empty;
    private string userAuthToken = string.Empty;
    private string orgId = string.Empty;

    private void Awake()
    {
        if (Instance == null)
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
        }
        else
        {
            Destroy(gameObject);
        }
    }

    public NewAPICollections GetAPICollections()
    {
        // Use the enum string value directly
        collections ??= new NewAPICollections(env.ToString());
        return collections;
    }

    public void SetDeviceAuth(string deviceAuthCode, int orgId)
    {
        this.deviceAuthToken=deviceAuthCode;
        this.orgId = orgId.ToString();
    }
    public void SetUserAuth(string code)
    {
        this.userAuthToken=code;
    }
    public IEnumerator GetWebRequest(string url, bool is_device_auth, Action<string> callback, bool is_auth_required = true,string platform="")
    {
        using UnityWebRequest uwr = UnityWebRequest.Get(url);
        if (is_auth_required)
        {
            string token = is_device_auth ? deviceAuthToken : userAuthToken;
            if (is_device_auth)
            {
                uwr.SetRequestHeader("device_code", token);
            }
            else
            {
                uwr.SetRequestHeader("Authorization", "Bearer " + token);
            }

            if (!string.IsNullOrEmpty(platform))
            {
                uwr.SetRequestHeader("platform", platform);
            }
            uwr.SetRequestHeader("org_id", orgId);
        }


        yield return uwr.SendWebRequest();

        ProcessResponse(uwr, url, callback);
    }

    public IEnumerator PostWebRequest(string url, string jsonString, Action<string> callback, bool is_auth_required = true)
    {
        // Use 'using' to ensure UnityWebRequest is disposed correctly
        using UnityWebRequest uwr = new(url, UnityWebRequest.kHttpVerbPOST);
        byte[] jsonToSend = Encoding.UTF8.GetBytes(jsonString);
        uwr.uploadHandler = new UploadHandlerRaw(jsonToSend);
        uwr.downloadHandler = new DownloadHandlerBuffer();

        uwr.SetRequestHeader("Content-Type", "application/json");

        if (is_auth_required)
        {
            uwr.SetRequestHeader("Authorization", "Bearer " + userAuthToken);
            uwr.SetRequestHeader("org_id", orgId);
        }

        yield return uwr.SendWebRequest();

        ProcessResponse(uwr, url, callback);
    }
    public IEnumerator PostWebRequestWithStatus(string url, string jsonString, Action<long, string> callback, bool is_auth_required = true)
    {
        using UnityWebRequest uwr = new(url, UnityWebRequest.kHttpVerbPOST);
        uwr.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(jsonString));
        uwr.downloadHandler = new DownloadHandlerBuffer();
        uwr.SetRequestHeader("Content-Type", "application/json");
        if (is_auth_required)
        {
            uwr.SetRequestHeader("Authorization", "Bearer " + userAuthToken);
            uwr.SetRequestHeader("org_id", orgId);
        }

        yield return uwr.SendWebRequest();

        long code = uwr.responseCode;           // 0 = no connection
        if (code != 200 && code != 429)
            CheckResponseCode(url, code);       // keep the existing toasts for real errors

        callback?.Invoke(code, uwr.downloadHandler?.text);
    }
    private void ProcessResponse(UnityWebRequest uwr, string url, Action<string> callback)
    {
        if (uwr.result == UnityWebRequest.Result.ConnectionError || uwr.result == UnityWebRequest.Result.ProtocolError)
        {
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.failure, "Check Your Internet Connection");
        }

        string responseString = uwr.downloadHandler.text;
        long responseCode = uwr.responseCode;

        if (uwr.result == UnityWebRequest.Result.Success)
        {
        }
        else
        {
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.failure, "Response Error");
        }

        if (CheckResponseCode(url, responseCode))
        {
            callback?.Invoke(responseString);
        }
    }

    public bool CheckResponseCode(string url, long code)
    {
        if (code == 200) return true;


        if (code >= 400 && code < 500)
        {
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.failure, "Invalid Auth");
        }
        else if (code >= 500 && code < 600)
        {
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.failure, "Server Error");
        }
        else
        {
            MessageHandleManager.Instance.ShowMessage(MessageHandleManager.OperationStatus.failure, "Check Your Internet Connection");
        }
        return false;
    }

    //Texture Downloader
    public IEnumerator DownloadTexture(string url,Image img,Sprite failOverSprite)
    {
        using UnityWebRequest request = UnityWebRequestTexture.GetTexture(url);
        yield return request.SendWebRequest();

        if (request.result != UnityWebRequest.Result.Success)
        {
            img.sprite = failOverSprite;
        }
        else
        {
            // Get downloaded texture
            Texture2D texture = DownloadHandlerTexture.GetContent(request);

            // Convert Texture2D → Sprite
            Sprite sprite = ConvertToSprite(texture);
            img.sprite = sprite;

        }
    }

    Sprite ConvertToSprite(Texture2D texture)
    {
        return Sprite.Create(
            texture,
            new Rect(0, 0, texture.width, texture.height),
            new Vector2(0.5f, 0.5f) // Pivot center
        );
    }

    public IEnumerator AssetBundleDownloader(string url,string uuid,Action<string,string,string,string> callback)
    {
        yield return null;
        using UnityWebRequest request = UnityWebRequest.Get(url);
        string filename = GetFileNameFromURL(url);
        string filepath = Path.Combine(Application.persistentDataPath, filename);
        request.downloadHandler = new DownloadHandlerFile(filepath);

        var operation = request.SendWebRequest();

        while (!operation.isDone)
        {
            ProgressBarManager.Instance.UpdateProgressBar(request.downloadProgress);
            yield return null;
        }

        yield return null;

        if (request.result == UnityWebRequest.Result.Success)
        {
            ProgressBarManager.Instance.CloseProgress();
            callback(filename, uuid, filepath, "Success");
        }
        else
        {
            ProgressBarManager.Instance.CloseProgress("Failed");
            callback(filename, uuid, filepath, "Failed");
        }

    }

    private string GetFileNameFromURL(string url)
    {
        Uri uri = new(url);

        // Get last segment of path
        string fileName =
            Path.GetFileName(uri.LocalPath);

        return fileName;
    }
}