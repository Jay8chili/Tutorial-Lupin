using LightSide;
using SimulationSystem.V02.Utility;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;

public class ResizeImageToTMP : MonoBehaviour
{
    public UniText tmp;
    [Tooltip("Legacy TMP label. Used only when the UniText label above is empty.")]
    public TMP_Text tmpText;
    public RectTransform imageRect;
    public float padding = 0.02f; // world units

    public ResizeImageMode resizeImageMode;
    void Start()
    {
        TextCompat.ResolveUniText(ref tmp, tmpText);

        //Resize();
        ChangeResizeImageMode();
    }

    private void ResizeWidth()
    {
        //tmp.ForceMeshUpdate();
        float width = TextCompat.GetPreferredWidth(tmp, tmpText);

        imageRect.sizeDelta = new Vector2(width + padding, imageRect.sizeDelta.y);
    }

    private void ResizeHeight()
    {
        //tmp.ForceMeshUpdate();
        float height = TextCompat.GetPreferredHeight(tmp, tmpText);
        imageRect.sizeDelta = new Vector2(imageRect.sizeDelta.x, height + padding);
    }

    public void ChangeResizeImageMode()
    {
        if (imageRect == null || !TextCompat.HasTarget(tmp, tmpText)) return;

        switch (resizeImageMode)
        {
            case ResizeImageMode.Width:

                ResizeWidth();
                break;
            case ResizeImageMode.Height:

                ResizeHeight();
                break;
            default:
                break;
        }
    }
}

public enum ResizeImageMode
{
    Width,
    Height,
}
