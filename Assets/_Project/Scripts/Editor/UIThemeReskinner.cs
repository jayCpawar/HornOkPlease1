using KalyanRush.Presentation;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Phase 2 & 3 Theme Integrator: applies UIThemeConfig.asset (5 exact sampled swatches,
    /// Exo 2 & Chakra Petch static SDF fonts, and angled dark-glass cyan/gold rim sprites)
    /// across Canvas_RacingUI, MinimapRoot (Canvas_HUD), and Canvas_TouchControls in 02_KalyanLoop.unity.
    /// </summary>
    public static class UIThemeReskinner
    {
        private const string ThemeAssetPath = "Assets/_Project/Configs/UI/UIThemeConfig.asset";

        [MenuItem("Tools/Kalyan Rush/UI/2. Apply Official Theme & Fonts to Scene")]
        public static void ApplyToActiveScene()
        {
            UIThemeConfigSO theme = AssetDatabase.LoadAssetAtPath<UIThemeConfigSO>(ThemeAssetPath);
            if (theme == null)
            {
                Debug.LogError($"[UIThemeReskinner] Missing {ThemeAssetPath}. Run Phase 1 first.");
                return;
            }

            int fontsReplaced = 0;
            int imagesStyled = 0;

            // 1. Canvas_RacingUI (Home, HUD, Pause, Victory)
            GameObject racingCanvasGo = GameObject.Find("Canvas_RacingUI");
            if (racingCanvasGo != null)
            {
                CanvasScaler scaler = racingCanvasGo.GetComponent<CanvasScaler>();
                if (scaler != null)
                {
                    scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
                    scaler.referenceResolution = new Vector2(1920f, 1080f);
                    scaler.matchWidthOrHeight = 0.5f;
                }

                // Style all TMP texts by semantic role (Exo 2 for display/buttons/headers, Chakra Petch for numeric/HUD)
                TMP_Text[] texts = racingCanvasGo.GetComponentsInChildren<TMP_Text>(true);
                foreach (TMP_Text t in texts)
                {
                    bool isNumericOrHud = IsNumericHudLabel(t.name);
                    if (isNumericOrHud)
                    {
                        t.font = t.name.Contains("Label") || t.name.Contains("Best") || t.name.Contains("Current")
                            ? theme.ChakraPetchMediumFont
                            : theme.ChakraPetchBoldFont;
                        t.fontStyle = FontStyles.Bold;
                    }
                    else
                    {
                        t.font = t.name.Contains("Title") || t.name.Contains("Banner") || t.name.Contains("Label") || t.name.Contains("Btn") || t.name.Contains("Start") || t.name.Contains("Header")
                            ? theme.Exo2ItalicFont
                            : theme.Exo2BoldFont;
                        t.fontStyle = FontStyles.Bold | (t.font == theme.Exo2ItalicFont ? FontStyles.Italic : FontStyles.Normal);
                    }

                    // High-contrast colour mapping locked to the 5 official swatches
                    string n = t.name.ToLowerInvariant();
                    if (n.Contains("title") || n.Contains("position") || n.Contains("rank") || n.Contains("banner"))
                    {
                        t.color = theme.MetallicGold;
                    }
                    else if (n.Contains("wrongway") || n.Contains("finallap"))
                    {
                        t.color = theme.FieryOrange;
                    }
                    else if (n.Contains("badge") || n.Contains("testmode") || n.Contains("subtitle"))
                    {
                        t.color = theme.ElectricCyan;
                    }
                    else
                    {
                        t.color = theme.WarmSandCream;
                    }

                    EditorUtility.SetDirty(t);
                    fontsReplaced++;
                }

                // Style all Images & Buttons with angled dark-glass cyan/gold rim sprites
                Image[] imgs = racingCanvasGo.GetComponentsInChildren<Image>(true);
                foreach (Image img in imgs)
                {
                    string n = img.name;
                    string nl = n.ToLowerInvariant();
                    bool isButton = img.GetComponent<Button>() != null;

                    if (nl.Contains("backdrop") || nl.Contains("dim") || n == "Panel_Pause")
                    {
                        img.color = theme.GlassBackdropFill;
                        EditorUtility.SetDirty(img);
                        continue;
                    }

                    if (nl.Contains("colorswatch"))
                    {
                        continue; // preserve AI archetype body colors!
                    }

                    if (nl.Contains("fill"))
                    {
                        img.sprite = theme.BarFillWhite;
                        img.type = Image.Type.Filled;
                        img.fillMethod = Image.FillMethod.Horizontal;
                        img.color = nl.Contains("boost") ? theme.MetallicGold : theme.ElectricCyan;
                        imagesStyled++;
                        EditorUtility.SetDirty(img);
                        continue;
                    }

                    if (nl.Contains("barbg") || nl.Contains("bartrack") || nl.Contains("track"))
                    {
                        img.sprite = theme.BarTrackDarkGlass;
                        img.type = Image.Type.Sliced;
                        img.color = Color.white;
                        imagesStyled++;
                        EditorUtility.SetDirty(img);
                        continue;
                    }

                    if (isButton)
                    {
                        Button btn = img.GetComponent<Button>();
                        bool primary = nl.Contains("start") || nl.Contains("raceagain") || nl.Contains("resume") || nl.Contains("play");
                        bool lapPill = nl.Contains("lap") && (nl.Contains("1") || nl.Contains("3") || nl.Contains("5"));

                        if (primary)
                        {
                            img.sprite = theme.ButtonPrimaryGold;
                            img.color = Color.white;
                        }
                        else if (lapPill)
                        {
                            img.sprite = nl.Contains("3") ? theme.AngledPillSelectedCyan : theme.AngledPanelNeutral;
                            img.color = Color.white;
                        }
                        else
                        {
                            img.sprite = theme.ButtonSecondaryCyan;
                            img.color = Color.white;
                        }
                        img.type = Image.Type.Sliced;

                        ColorBlock cb = btn.colors;
                        cb.normalColor = Color.white;
                        cb.highlightedColor = primary
                            ? Color.Lerp(Color.white, theme.MetallicGold, 0.28f)
                            : Color.Lerp(Color.white, theme.ElectricCyan, 0.28f);
                        cb.pressedColor = Color.Lerp(Color.white, theme.FieryOrange, 0.30f);
                        cb.selectedColor = Color.Lerp(Color.white, theme.ElectricCyan, 0.22f);
                        cb.disabledColor = new Color(0.45f, 0.48f, 0.52f, 0.45f);
                        btn.colors = cb;
                        EditorUtility.SetDirty(btn);
                        EditorUtility.SetDirty(img);
                        imagesStyled++;
                        continue;
                    }

                    if (nl.Contains("card") || nl.Contains("panel") || nl.Contains("box") || nl.Contains("badge") || nl.Contains("pill") || nl.Contains("row"))
                    {
                        if (nl.Contains("home") || nl.Contains("victory") || nl.Contains("position"))
                        {
                            img.sprite = theme.AngledPanelGold;
                        }
                        else if (nl.Contains("wrongway") || nl.Contains("finallap"))
                        {
                            img.sprite = theme.AngledPanelOrange;
                        }
                        else if (nl.Contains("row"))
                        {
                            img.sprite = theme.AngledPanelNeutral;
                        }
                        else
                        {
                            img.sprite = theme.AngledPanelCyan;
                        }
                        img.type = Image.Type.Sliced;
                        img.color = Color.white;
                        EditorUtility.SetDirty(img);
                        imagesStyled++;
                    }
                }
            }

            // 2. Style MinimapRoot ring & font inside Canvas_HUD (preserve all 16 live competitor markers!)
            GameObject minimapRoot = GameObject.Find("MinimapRoot");
            if (minimapRoot != null)
            {
                Transform ringT = minimapRoot.transform.Find("MinimapRing");
                if (ringT != null)
                {
                    Image ringImg = ringT.GetComponent<Image>();
                    if (ringImg != null)
                    {
                        ringImg.sprite = theme.MinimapCyanRing;
                        ringImg.color = Color.white;
                        ringImg.raycastTarget = false;
                        EditorUtility.SetDirty(ringImg);
                        imagesStyled++;
                    }
                }

                TMP_Text[] mmTexts = minimapRoot.GetComponentsInChildren<TMP_Text>(true);
                foreach (TMP_Text t in mmTexts)
                {
                    t.font = theme.ChakraPetchBoldFont;
                    t.color = theme.WarmSandCream;
                    EditorUtility.SetDirty(t);
                    fontsReplaced++;
                }
            }

            // 3. Hide legacy duplicate debug speedometer panel inside Canvas_HUD so HUD matches Image 2 cleanly
            GameObject hudCanvas = GameObject.Find("Canvas_HUD");
            if (hudCanvas != null)
            {
                foreach (Transform t in hudCanvas.GetComponentsInChildren<Transform>(true))
                {
                    if (t.name == "HUDPanel" || t.name == "DebugPanel" || t.name == "SpeedPanel")
                    {
                        t.gameObject.SetActive(false);
                        EditorUtility.SetDirty(t.gameObject);
                        Debug.Log($"[UIThemeReskinner] Disabled legacy duplicate panel '{t.name}' under Canvas_HUD.");
                    }
                }
            }

            // 4. Style mobile landscape touch controls (Canvas_TouchControls)
            GameObject touchCanvas = GameObject.Find("Canvas_TouchControls");
            if (touchCanvas != null)
            {
                foreach (TMP_Text t in touchCanvas.GetComponentsInChildren<TMP_Text>(true))
                {
                    t.font = theme.Exo2ItalicFont;
                    t.color = theme.WarmSandCream;
                    EditorUtility.SetDirty(t);
                    fontsReplaced++;
                }
                foreach (Image img in touchCanvas.GetComponentsInChildren<Image>(true))
                {
                    string nl = img.name.ToLowerInvariant();
                    if (nl.Contains("boost") || nl.Contains("forward"))
                    {
                        img.sprite = theme.AngledPanelGold;
                        img.type = Image.Type.Sliced;
                        img.color = new Color(1f, 1f, 1f, 0.86f);
                    }
                    else if (nl.Contains("drift") || nl.Contains("brake") || nl.Contains("back"))
                    {
                        img.sprite = theme.AngledPanelOrange;
                        img.type = Image.Type.Sliced;
                        img.color = new Color(1f, 1f, 1f, 0.86f);
                    }
                    else if (nl.Contains("left") || nl.Contains("right") || nl.Contains("steer"))
                    {
                        img.sprite = theme.AngledPanelCyan;
                        img.type = Image.Type.Sliced;
                        img.color = new Color(1f, 1f, 1f, 0.84f);
                    }
                    EditorUtility.SetDirty(img);
                    imagesStyled++;
                }
            }

            Scene scene = SceneManager.GetActiveScene();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            Debug.Log($"[UIThemeReskinner] Applied official Image 1/2 Design System to '{scene.name}': fontsReplaced={fontsReplaced}, imagesStyled={imagesStyled}.");
        }

        private static bool IsNumericHudLabel(string name)
        {
            string n = name.ToLowerInvariant();
            return n.Contains("speed") || n.Contains("lap") || n.Contains("timer") || n.Contains("time")
                || n.Contains("position") || n.Contains("rank") || n.Contains("countdown") || n.Contains("fps")
                || n.Contains("best") || n.Contains("value") || n.Contains("kmh");
        }
    }
}
