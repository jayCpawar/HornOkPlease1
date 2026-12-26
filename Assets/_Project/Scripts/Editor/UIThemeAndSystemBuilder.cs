using System.IO;
using KalyanRush.Presentation;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.UI;

namespace KalyanRush.Editor
{
    /// <summary>
    /// Phase 1 Single-Source-of-Truth Design System builder.
    /// Generates static WebGL-safe TMP SDF fonts (Exo 2 & Chakra Petch), anti-aliased
    /// angled dark-glass sprites, UIThemeConfig.asset, and 7 reusable base UI prefabs.
    /// </summary>
    public static class UIThemeAndSystemBuilder
    {
        private const string FontSourceDir = "Assets/_Project/Art/Fonts";
        private const string TmpFontDir = "Assets/_Project/Art/Fonts/TMP";
        private const string SpriteDir = "Assets/_Project/Art/UI/DesignSystem";
        private const string ConfigDir = "Assets/_Project/Configs/UI";
        private const string ThemeAssetPath = ConfigDir + "/UIThemeConfig.asset";
        private const string BasePrefabDir = "Assets/_Project/Prefabs/UI/Base";

        // Exact 5 swatches sampled from Image 1
        public static readonly Color ElectricCyan = new Color32(0x00, 0xE5, 0xFF, 0xFF);   // #00E5FF
        public static readonly Color FieryOrange = new Color32(0xFF, 0x6B, 0x1A, 0xFF);    // #FF6B1A
        public static readonly Color MetallicGold = new Color32(0xF5, 0xB8, 0x2E, 0xFF);   // #F5B82E
        public static readonly Color WarmSandCream = new Color32(0xE6, 0xD5, 0xB8, 0xFF);  // #E6D5B8
        public static readonly Color DarkCharcoal = new Color32(0x2D, 0x32, 0x3A, 0xFF);   // #2D323A

        private const string PrepopulateChars =
            " !\"#$%&'()*+,-./0123456789:;<=>?@" +
            "ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`" +
            "abcdefghijklmnopqrstuvwxyz{|}~•°—–×+";

        [MenuItem("Tools/Kalyan Rush/UI/1. Build Design System (Phase 1)")]
        public static void BuildDesignSystem()
        {
            EnsureFolder(TmpFontDir);
            EnsureFolder(SpriteDir);
            EnsureFolder(ConfigDir);
            EnsureFolder(BasePrefabDir);

            // 1. Static WebGL-safe TMP SDF Font Assets
            TMP_FontAsset exoBold = BuildStaticTmpFont($"{FontSourceDir}/Exo2-Variable.ttf", $"{TmpFontDir}/Exo2_Bold_SDF.asset", 72);
            TMP_FontAsset exoItalic = BuildStaticTmpFont($"{FontSourceDir}/Exo2-ItalicVariable.ttf", $"{TmpFontDir}/Exo2_Italic_SDF.asset", 72);
            TMP_FontAsset chakraBold = BuildStaticTmpFont($"{FontSourceDir}/ChakraPetch-Bold.ttf", $"{TmpFontDir}/ChakraPetch_Bold_SDF.asset", 72);
            TMP_FontAsset chakraMedium = BuildStaticTmpFont($"{FontSourceDir}/ChakraPetch-Medium.ttf", $"{TmpFontDir}/ChakraPetch_Medium_SDF.asset", 64);

            // 2. Anti-aliased procedural dark-glass & glowing rim sprites
            Sprite panelCyan = SaveAngledPanelSprite("AngledPanel_DarkGlass_Cyan.png", 256, 128, 20f, new Color32(0x2D, 0x32, 0x3A, 0xC8), ElectricCyan, 3.0f, 8.0f, new Vector4(36, 18, 36, 18));
            Sprite panelGold = SaveAngledPanelSprite("AngledPanel_DarkGlass_Gold.png", 256, 128, 20f, new Color32(0x2D, 0x32, 0x3A, 0xD4), MetallicGold, 3.2f, 9.0f, new Vector4(36, 18, 36, 18));
            Sprite panelOrange = SaveAngledPanelSprite("AngledPanel_DarkGlass_Orange.png", 256, 128, 20f, new Color32(0x2D, 0x32, 0x3A, 0xDC), FieryOrange, 3.2f, 9.5f, new Vector4(36, 18, 36, 18));
            Sprite panelNeutral = SaveAngledPanelSprite("AngledPanel_DarkGlass_Neutral.png", 256, 128, 18f, new Color32(0x2D, 0x32, 0x3A, 0xB8), new Color32(0xE6, 0xD5, 0xB8, 0x80), 2.0f, 4.0f, new Vector4(34, 16, 34, 16));
            Sprite pillSelectedCyan = SaveAngledPanelSprite("AngledPill_Selected_Cyan.png", 220, 92, 16f, new Color32(0x00, 0xE5, 0xFF, 0x52), ElectricCyan, 3.5f, 10.0f, new Vector4(30, 14, 30, 14));
            Sprite btnGold = SaveAngledPanelSprite("AngledButton_GoldPrimary.png", 280, 96, 20f, new Color32(0x3B, 0x30, 0x1A, 0xE8), MetallicGold, 4.0f, 11.0f, new Vector4(36, 16, 36, 16));
            Sprite btnCyan = SaveAngledPanelSprite("AngledButton_CyanSecondary.png", 280, 96, 20f, new Color32(0x1B, 0x30, 0x38, 0xDC), ElectricCyan, 3.2f, 9.0f, new Vector4(36, 16, 36, 16));
            Sprite barTrack = SaveAngledPanelSprite("Bar_Track_DarkGlass.png", 160, 36, 8f, new Color32(0x18, 0x1B, 0x21, 0xD8), new Color32(0x00, 0xE5, 0xFF, 0x55), 1.5f, 2.5f, new Vector4(18, 6, 18, 6));
            Sprite barFill = SaveAngledPanelSprite("Bar_Fill_White.png", 160, 36, 8f, Color.white, Color.white, 0.0f, 0.0f, new Vector4(14, 4, 14, 4));
            Sprite gaugeBacking = SaveSpeedGaugeBackingSprite("SpeedGauge_DialBacking.png", 256);
            Sprite gaugeArc = SaveRadialArcSprite("SpeedGauge_ArcFill.png", 256, 0.37f, 0.455f);
            Sprite minimapRing = SaveMinimapRingSprite("Minimap_CyanRing.png", 256);

            // 3. UIThemeConfig.asset (Single Source of Truth)
            UIThemeConfigSO theme = AssetDatabase.LoadAssetAtPath<UIThemeConfigSO>(ThemeAssetPath);
            if (theme == null)
            {
                theme = ScriptableObject.CreateInstance<UIThemeConfigSO>();
                AssetDatabase.CreateAsset(theme, ThemeAssetPath);
            }

            SerializedObject so = new SerializedObject(theme);
            so.FindProperty("_electricCyan").colorValue = ElectricCyan;
            so.FindProperty("_fieryOrange").colorValue = FieryOrange;
            so.FindProperty("_metallicGold").colorValue = MetallicGold;
            so.FindProperty("_warmSandCream").colorValue = WarmSandCream;
            so.FindProperty("_darkCharcoal").colorValue = DarkCharcoal;
            so.FindProperty("_glassPanelFill").colorValue = new Color32(0x2D, 0x32, 0x3A, 0xCC);
            so.FindProperty("_glassBackdropFill").colorValue = new Color32(0x16, 0x1A, 0x20, 0xB8);
            so.FindProperty("_selectedCyanFill").colorValue = new Color32(0x00, 0xE5, 0xFF, 0x42);
            so.FindProperty("_disabledSlateFill").colorValue = new Color32(0x2D, 0x32, 0x3A, 0x73);
            so.FindProperty("_exo2BoldFont").objectReferenceValue = exoBold;
            so.FindProperty("_exo2ItalicFont").objectReferenceValue = exoItalic;
            so.FindProperty("_chakraPetchBoldFont").objectReferenceValue = chakraBold;
            so.FindProperty("_chakraPetchMediumFont").objectReferenceValue = chakraMedium;
            so.FindProperty("_angledPanelCyan").objectReferenceValue = panelCyan;
            so.FindProperty("_angledPanelGold").objectReferenceValue = panelGold;
            so.FindProperty("_angledPanelOrange").objectReferenceValue = panelOrange;
            so.FindProperty("_angledPanelNeutral").objectReferenceValue = panelNeutral;
            so.FindProperty("_angledPillSelectedCyan").objectReferenceValue = pillSelectedCyan;
            so.FindProperty("_buttonPrimaryGold").objectReferenceValue = btnGold;
            so.FindProperty("_buttonSecondaryCyan").objectReferenceValue = btnCyan;
            so.FindProperty("_speedGaugeDialBacking").objectReferenceValue = gaugeBacking;
            so.FindProperty("_speedGaugeArcFill").objectReferenceValue = gaugeArc;
            so.FindProperty("_minimapCyanRing").objectReferenceValue = minimapRing;
            so.FindProperty("_barTrackDarkGlass").objectReferenceValue = barTrack;
            so.FindProperty("_barFillWhite").objectReferenceValue = barFill;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(theme);

            // 4. Build the 7 reusable base prefabs under Assets/_Project/Prefabs/UI/Base/
            SavePanelPrefab("UI_AngledGlassPanel.prefab", panelCyan, new Vector2(420, 180));
            SaveButtonPrefab("UI_ButtonPrimaryGold.prefab", btnGold, exoItalic, WarmSandCream, MetallicGold, "START GAME", new Vector2(300, 74), 28);
            SaveButtonPrefab("UI_ButtonSecondaryCyan.prefab", btnCyan, exoItalic, WarmSandCream, ElectricCyan, "SECONDARY", new Vector2(260, 64), 24);
            SaveButtonPrefab("UI_LapSelectorPill.prefab", panelNeutral, exoItalic, WarmSandCream, ElectricCyan, "3 LAPS", new Vector2(128, 52), 20);
            SaveBadgePrefab("UI_HudBadgeFrame.prefab", panelCyan, chakraBold, WarmSandCream, "LAP 1/3", new Vector2(180, 64), 26);
            SaveBarPrefab("UI_BoostProgressBar.prefab", barTrack, barFill, ElectricCyan, new Vector2(280, 20));
            SaveTogglePrefab("UI_ToggleRow.prefab", panelNeutral, exoBold, chakraBold, WarmSandCream, ElectricCyan, new Vector2(360, 56));

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[UIThemeAndSystemBuilder] Phase 1 Design System built: 4 TMP SDF fonts, 12 sprites, UIThemeConfig.asset, 7 base prefabs.");
        }

        private static TMP_FontAsset BuildStaticTmpFont(string ttfPath, string assetPath, int samplingSize)
        {
            Font srcFont = AssetDatabase.LoadAssetAtPath<Font>(ttfPath);
            if (srcFont == null)
            {
                Debug.LogError($"[UIThemeAndSystemBuilder] Source font missing: {ttfPath}");
                return null;
            }

            if (AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(assetPath) != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }

            TMP_FontAsset fontAsset = TMP_FontAsset.CreateFontAsset(
                srcFont,
                samplingSize,
                7,
                GlyphRenderMode.SDFAA,
                1024,
                1024,
                AtlasPopulationMode.Dynamic,
                enableMultiAtlasSupport: false);

            fontAsset.name = Path.GetFileNameWithoutExtension(assetPath);
            fontAsset.TryAddCharacters(PrepopulateChars, out _);
            fontAsset.atlasPopulationMode = AtlasPopulationMode.Static;

            AssetDatabase.CreateAsset(fontAsset, assetPath);
            if (fontAsset.atlasTexture != null)
            {
                fontAsset.atlasTexture.name = fontAsset.name + " Atlas";
                AssetDatabase.AddObjectToAsset(fontAsset.atlasTexture, fontAsset);
            }
            if (fontAsset.material != null)
            {
                fontAsset.material.name = fontAsset.name + " Material";
                Shader mobileSdf = Shader.Find("TextMeshPro/Mobile/Distance Field");
                if (mobileSdf != null) fontAsset.material.shader = mobileSdf;
                AssetDatabase.AddObjectToAsset(fontAsset.material, fontAsset);
            }
            EditorUtility.SetDirty(fontAsset);
            return fontAsset;
        }

        private static Sprite SaveAngledPanelSprite(
            string fileName,
            int w,
            int h,
            float skewPx,
            Color fillCol,
            Color rimCol,
            float borderPx,
            float glowPx,
            Vector4 border9Slice)
        {
            string path = $"{SpriteDir}/{fileName}";
            Texture2D tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            float pad = Mathf.Max(2f, glowPx + 2f);

            for (int y = 0; y < h; y++)
            {
                float ny = (y + 0.5f) / h; // 0 bottom .. 1 top
                float skewOffset = (ny - 0.5f) * skewPx * 2f;
                float leftEdge = pad + Mathf.Max(0f, skewPx) + skewOffset;
                float rightEdge = w - pad - Mathf.Max(0f, skewPx) + skewOffset;

                for (int x = 0; x < w; x++)
                {
                    float fx = x + 0.5f;
                    float fy = y + 0.5f;

                    float dx = Mathf.Max(leftEdge - fx, fx - rightEdge);
                    float dy = Mathf.Max(pad - fy, fy - (h - pad));
                    // Signed distance to skewed quad (negative = inside)
                    float insideDist = Mathf.Max(dx, dy);
                    float outsideDist = (dx > 0f && dy > 0f) ? Mathf.Sqrt(dx * dx + dy * dy) : Mathf.Max(0f, insideDist);
                    float sdf = insideDist > 0f ? outsideDist : insideDist;

                    Color c = Color.clear;
                    if (sdf < 0f)
                    {
                        float t = Mathf.Clamp01(-sdf / Mathf.Max(1f, borderPx));
                        // Subtle vertical glass gradient sheen
                        float sheen = Mathf.Lerp(0.84f, 1.14f, ny);
                        Color glass = new Color(
                            Mathf.Clamp01(fillCol.r * sheen),
                            Mathf.Clamp01(fillCol.g * sheen),
                            Mathf.Clamp01(fillCol.b * sheen),
                            fillCol.a);

                        if (borderPx > 0.01f && -sdf <= borderPx + 1.0f)
                        {
                            float edgeMask = Mathf.Clamp01((borderPx + 0.7f + sdf) / 1.4f);
                            c = Color.Lerp(glass, rimCol, edgeMask);
                        }
                        else
                        {
                            c = glass;
                        }
                        // Inner rim highlight for holographic depth
                        if (borderPx > 0.01f && -sdf > borderPx && -sdf < borderPx + 5.5f)
                        {
                            float innerGlow = 1f - Mathf.Clamp01((-sdf - borderPx) / 5.5f);
                            c = Color.Lerp(c, new Color(rimCol.r, rimCol.g, rimCol.b, Mathf.Max(c.a, rimCol.a)), innerGlow * 0.22f);
                        }
                        // Anti-alias outer edge
                        float alphaAA = Mathf.Clamp01(0.5f - sdf);
                        c.a *= alphaAA;
                    }
                    else if (glowPx > 0.01f && sdf < glowPx)
                    {
                        float g = 1f - sdf / glowPx;
                        g = g * g * 0.48f;
                        c = new Color(rimCol.r, rimCol.g, rimCol.b, rimCol.a * g);
                    }

                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return ConfigureSpriteImport(path, border9Slice);
        }

        private static Sprite SaveSpeedGaugeBackingSprite(string fileName, int size)
        {
            string path = $"{SpriteDir}/{fileName}";
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float cx = size * 0.5f;
            float cy = size * 0.5f;
            float maxR = size * 0.47f;
            float outerRimR = size * 0.455f;
            float innerTrackR = size * 0.37f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - cx;
                    float dy = y + 0.5f - cy;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    Color c = Color.clear;

                    if (r <= maxR)
                    {
                        float bgAlpha = Mathf.Clamp01((maxR - r) * 1.2f) * 0.80f;
                        c = new Color(DarkCharcoal.r * 0.62f, DarkCharcoal.g * 0.62f, DarkCharcoal.b * 0.65f, bgAlpha);

                        // Outer cyan holographic rim
                        float rimDist = Mathf.Abs(r - outerRimR);
                        if (rimDist < 4.5f)
                        {
                            float rim = Mathf.Clamp01(1f - rimDist / 4.5f);
                            c = Color.Lerp(c, ElectricCyan, rim * rim * 0.92f);
                            c.a = Mathf.Max(c.a, rim * 0.90f);
                        }

                        // Subtle inner dial track ring
                        float trDist = Mathf.Abs(r - (outerRimR + innerTrackR) * 0.5f);
                        float trHalfW = (outerRimR - innerTrackR) * 0.46f;
                        if (trDist <= trHalfW)
                        {
                            float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg; // -180..180
                            // Leave small bottom opening (-135..-45)
                            if (ang > -45f || ang < -135f)
                            {
                                c = Color.Lerp(c, new Color(0.08f, 0.11f, 0.15f, 0.85f), 0.55f);
                            }
                        }

                        // Crisp tick marks (0..8)
                        float tickOuter = innerTrackR - 2f;
                        float tickInner = innerTrackR - 12f;
                        if (r >= tickInner && r <= tickOuter)
                        {
                            float ang = Mathf.Atan2(dy, dx) * Mathf.Rad2Deg;
                            // Map 225 deg (bottom-left) clockwise to -45 deg (bottom-right)
                            float cw = Mathf.Repeat(225f - ang, 360f);
                            if (cw <= 270.5f)
                            {
                                float step = 270f / 16f;
                                float mod = Mathf.Abs(((cw + step * 0.5f) % step) - step * 0.5f);
                                bool major = Mathf.Abs(((cw + step) % (step * 2f)) - step) < 2.2f;
                                if (mod < (major ? 2.1f : 1.0f))
                                {
                                    Color tickCol = cw > 205f ? FieryOrange : WarmSandCream;
                                    c = Color.Lerp(c, tickCol, major ? 0.95f : 0.55f);
                                    c.a = Mathf.Max(c.a, major ? 0.95f : 0.6f);
                                }
                            }
                        }
                    }
                    else if (r < maxR + 8f)
                    {
                        float glow = 1f - (r - maxR) / 8f;
                        c = new Color(ElectricCyan.r, ElectricCyan.g, ElectricCyan.b, glow * glow * 0.42f);
                    }

                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return ConfigureSpriteImport(path, Vector4.zero);
        }

        private static Sprite SaveRadialArcSprite(string fileName, int size, float innerFrac, float outerFrac)
        {
            string path = $"{SpriteDir}/{fileName}";
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float cx = size * 0.5f;
            float cy = size * 0.5f;
            float rIn = size * innerFrac;
            float rOut = size * outerFrac;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - cx;
                    float dy = y + 0.5f - cy;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(Mathf.Min(r - rIn, rOut - r) + 0.6f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return ConfigureSpriteImport(path, Vector4.zero);
        }

        private static Sprite SaveMinimapRingSprite(string fileName, int size)
        {
            string path = $"{SpriteDir}/{fileName}";
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float cx = size * 0.5f;
            float cy = size * 0.5f;
            float ringR = size * 0.455f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - cx;
                    float dy = y + 0.5f - cy;
                    float r = Mathf.Sqrt(dx * dx + dy * dy);
                    float dist = Mathf.Abs(r - ringR);
                    Color c = Color.clear;
                    if (dist <= 3.2f)
                    {
                        float core = Mathf.Clamp01(1f - dist / 3.2f);
                        c = new Color(ElectricCyan.r, ElectricCyan.g, ElectricCyan.b, Mathf.Lerp(0.7f, 1f, core));
                    }
                    else if (dist <= 11f)
                    {
                        float glow = 1f - (dist - 3.2f) / 7.8f;
                        c = new Color(ElectricCyan.r, ElectricCyan.g, ElectricCyan.b, glow * glow * 0.50f);
                    }
                    tex.SetPixel(x, y, c);
                }
            }
            tex.Apply();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            return ConfigureSpriteImport(path, Vector4.zero);
        }

        private static Sprite ConfigureSpriteImport(string path, Vector4 border)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            TextureImporter ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti != null)
            {
                ti.textureType = TextureImporterType.Sprite;
                ti.spriteImportMode = SpriteImportMode.Single;
                ti.spriteBorder = border;
                ti.alphaIsTransparency = true;
                ti.mipmapEnabled = false;
                ti.maxTextureSize = 512;
                ti.filterMode = FilterMode.Bilinear;
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        private static void SavePanelPrefab(string fileName, Sprite sprite, Vector2 size)
        {
            GameObject go = new GameObject(Path.GetFileNameWithoutExtension(fileName), typeof(RectTransform), typeof(Image));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = size;
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.raycastTarget = false;
            SavePrefab(go, $"{BasePrefabDir}/{fileName}");
        }

        private static void SaveButtonPrefab(string fileName, Sprite sprite, TMP_FontAsset font, Color textCol, Color highlightCol, string label, Vector2 size, int fontSize)
        {
            GameObject go = new GameObject(Path.GetFileNameWithoutExtension(fileName), typeof(RectTransform), typeof(Image), typeof(Button));
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = size;
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Sliced;

            Button btn = go.GetComponent<Button>();
            ColorBlock cb = btn.colors;
            cb.normalColor = Color.white;
            cb.highlightedColor = Color.Lerp(Color.white, highlightCol, 0.25f);
            cb.pressedColor = Color.Lerp(Color.white, FieryOrange, 0.25f);
            cb.selectedColor = Color.Lerp(Color.white, highlightCol, 0.20f);
            cb.disabledColor = new Color(0.55f, 0.55f, 0.60f, 0.48f);
            btn.colors = cb;

            GameObject lbl = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            lbl.transform.SetParent(go.transform, false);
            RectTransform lrt = lbl.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(12, 4);
            lrt.offsetMax = new Vector2(-12, -4);
            TextMeshProUGUI tmp = lbl.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = label;
            tmp.fontSize = fontSize;
            tmp.fontStyle = FontStyles.Bold | FontStyles.Italic;
            tmp.color = textCol;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            SavePrefab(go, $"{BasePrefabDir}/{fileName}");
        }

        private static void SaveBadgePrefab(string fileName, Sprite sprite, TMP_FontAsset font, Color textCol, string text, Vector2 size, int fontSize)
        {
            GameObject go = new GameObject(Path.GetFileNameWithoutExtension(fileName), typeof(RectTransform), typeof(Image));
            go.GetComponent<RectTransform>().sizeDelta = size;
            Image img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.type = Image.Type.Sliced;
            img.raycastTarget = false;

            GameObject lbl = new GameObject("Value", typeof(RectTransform), typeof(TextMeshProUGUI));
            lbl.transform.SetParent(go.transform, false);
            RectTransform lrt = lbl.GetComponent<RectTransform>();
            lrt.anchorMin = Vector2.zero;
            lrt.anchorMax = Vector2.one;
            lrt.offsetMin = new Vector2(10, 4);
            lrt.offsetMax = new Vector2(-10, -4);
            TextMeshProUGUI tmp = lbl.GetComponent<TextMeshProUGUI>();
            tmp.font = font;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = textCol;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.raycastTarget = false;

            SavePrefab(go, $"{BasePrefabDir}/{fileName}");
        }

        private static void SaveBarPrefab(string fileName, Sprite track, Sprite fill, Color fillCol, Vector2 size)
        {
            GameObject go = new GameObject(Path.GetFileNameWithoutExtension(fileName), typeof(RectTransform), typeof(Image));
            go.GetComponent<RectTransform>().sizeDelta = size;
            Image bg = go.GetComponent<Image>();
            bg.sprite = track;
            bg.type = Image.Type.Sliced;
            bg.raycastTarget = false;

            GameObject fgo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fgo.transform.SetParent(go.transform, false);
            RectTransform frt = fgo.GetComponent<RectTransform>();
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = Vector2.one;
            frt.offsetMin = new Vector2(3, 3);
            frt.offsetMax = new Vector2(-3, -3);
            Image fi = fgo.GetComponent<Image>();
            fi.sprite = fill;
            fi.type = Image.Type.Filled;
            fi.fillMethod = Image.FillMethod.Horizontal;
            fi.fillAmount = 0.7f;
            fi.color = fillCol;
            fi.raycastTarget = false;

            SavePrefab(go, $"{BasePrefabDir}/{fileName}");
        }

        private static void SaveTogglePrefab(string fileName, Sprite bgSprite, TMP_FontAsset labelFont, TMP_FontAsset stateFont, Color textCol, Color accentCol, Vector2 size)
        {
            GameObject go = new GameObject(Path.GetFileNameWithoutExtension(fileName), typeof(RectTransform), typeof(Image), typeof(Toggle));
            go.GetComponent<RectTransform>().sizeDelta = size;
            Image bg = go.GetComponent<Image>();
            bg.sprite = bgSprite;
            bg.type = Image.Type.Sliced;

            GameObject lbl = new GameObject("Label", typeof(RectTransform), typeof(TextMeshProUGUI));
            lbl.transform.SetParent(go.transform, false);
            RectTransform lrt = lbl.GetComponent<RectTransform>();
            lrt.anchorMin = new Vector2(0f, 0f);
            lrt.anchorMax = new Vector2(0.7f, 1f);
            lrt.offsetMin = new Vector2(18, 0);
            lrt.offsetMax = Vector2.zero;
            TextMeshProUGUI tmp = lbl.GetComponent<TextMeshProUGUI>();
            tmp.font = labelFont;
            tmp.text = "OPTION";
            tmp.fontSize = 20;
            tmp.color = textCol;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;
            tmp.raycastTarget = false;

            GameObject stateGo = new GameObject("Check", typeof(RectTransform), typeof(TextMeshProUGUI));
            stateGo.transform.SetParent(go.transform, false);
            RectTransform srt = stateGo.GetComponent<RectTransform>();
            srt.anchorMin = new Vector2(0.7f, 0f);
            srt.anchorMax = new Vector2(1f, 1f);
            srt.offsetMin = Vector2.zero;
            srt.offsetMax = new Vector2(-18, 0);
            TextMeshProUGUI st = stateGo.GetComponent<TextMeshProUGUI>();
            st.font = stateFont;
            st.text = "ON";
            st.fontSize = 20;
            st.color = accentCol;
            st.alignment = TextAlignmentOptions.MidlineRight;
            st.raycastTarget = false;

            SavePrefab(go, $"{BasePrefabDir}/{fileName}");
        }

        private static void SavePrefab(GameObject go, string path)
        {
            PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
        }

        private static void EnsureFolder(string assetPath)
        {
            if (AssetDatabase.IsValidFolder(assetPath)) return;
            Directory.CreateDirectory(assetPath);
            AssetDatabase.Refresh();
        }
    }
}
