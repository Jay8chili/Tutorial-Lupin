using LightSide;
using TMPro;
using UnityEngine;

namespace SimulationSystem.V02.Utility
{
    /// <summary>
    /// Central switch for scripts that must drive either a UniText or a legacy
    /// TMP_Text label from the same call site during the UniText migration.
    /// UniText always wins when both are assigned.
    /// </summary>
    public static class TextCompat
    {
        /// <summary>Writes <paramref name="value"/> to whichever label is assigned.</summary>
        public static void SetText(UniText uniText, TMP_Text tmpText, string value)
        {
            // LocalizationManager.Instance spawns a GameObject when none exists — never
            // touch it at edit time (e.g. from wizards), or it leaks into the scene.
            if (Application.isPlaying)
            {
                string TrnaslatedValue = LocalizationManager.Instance.GetTextBySource(value);
            }
            if (uniText != null) { uniText.Text = value; return; }
            if (tmpText != null) tmpText.text = value;
        }

        /// <summary>Reads from whichever label is assigned, preferring UniText.</summary>
        public static string GetText(UniText uniText, TMP_Text tmpText)
        {
            if (uniText != null) return uniText.Text;
            if (tmpText != null) return tmpText.text;
            return string.Empty;
        }

        /// <summary>Preferred (content-fitting) width of whichever label is assigned, preferring UniText.</summary>
        public static float GetPreferredWidth(UniText uniText, TMP_Text tmpText)
        {
            if (uniText != null) return uniText.preferredWidth;
            if (tmpText != null) return tmpText.preferredWidth;
            return 0f;
        }

        /// <summary>Preferred (content-fitting) height of whichever label is assigned, preferring UniText.</summary>
        public static float GetPreferredHeight(UniText uniText, TMP_Text tmpText)
        {
            if (uniText != null) return uniText.preferredHeight;
            if (tmpText != null) return tmpText.preferredHeight;
            return 0f;
        }

        /// <summary>True if either label is assigned.</summary>
        public static bool HasTarget(UniText uniText, TMP_Text tmpText) => uniText != null || tmpText != null;

        /// <summary>Writes <paramref name="color"/> to whichever label is assigned.</summary>
        public static void SetColor(UniText uniText, TMP_Text tmpText, Color color)
        {
            if (uniText != null) { uniText.color = color; return; }
            if (tmpText != null) tmpText.color = color;
        }

        /// <summary>
        /// Turns on auto-sizing for whichever label is assigned, keeping the label's
        /// AUTHORED size as the ceiling and allowing it to shrink to
        /// <paramref name="minRatio"/> of that when the text no longer fits.
        ///
        /// Shrink-only on purpose: a translation is usually longer than the source
        /// (Spanish runs ~20-30% over English), so the useful behaviour is "never
        /// bigger than designed, smaller only as far as needed". Using a single
        /// project-wide min/max instead would flatten every label to the same size
        /// and throw away the per-panel sizing already authored in the scene.
        ///
        /// Safe to call repeatedly on the same label - see the TMP note below.
        /// </summary>
        public static void EnableAutoSize(UniText uniText, TMP_Text tmpText, float minRatio = 0.5f)
        {
            minRatio = Mathf.Clamp(minRatio, 0.1f, 1f);

            if (uniText != null)
            {
                // FontSize stays the authored value even while auto-sizing is on
                // (CurrentFontSize is the computed one), so re-reading it is stable.
                float max = uniText.AutoSize ? uniText.MaxFontSize : uniText.FontSize;

                uniText.MaxFontSize = max;
                uniText.MinFontSize = max * minRatio;
                uniText.AutoSize = true;
                return;
            }

            if (tmpText == null) return;

            // TMP OVERWRITES fontSize with the computed size once auto-sizing is on,
            // so on any later call the ceiling has to come back from fontSizeMax.
            // Reading fontSize again would ratchet the label smaller every single
            // time the text changed.
            float tmpMax = tmpText.enableAutoSizing ? tmpText.fontSizeMax : tmpText.fontSize;

            tmpText.fontSizeMax = tmpMax;
            tmpText.fontSizeMin = tmpMax * minRatio;
            tmpText.enableAutoSizing = true;
        }

        /// <summary>
        /// Fills in a missing UniText reference by looking on the same GameObject as
        /// the TMP_Text field, so existing Inspector-wired TMP_Text fields keep working
        /// while objects that only carry a UniText resolve automatically.
        /// </summary>
        public static void ResolveUniText(ref UniText uniText, TMP_Text tmpText)
        {
            if (uniText != null || tmpText == null) return;
            uniText = tmpText.GetComponent<UniText>();
        }
    }
}
