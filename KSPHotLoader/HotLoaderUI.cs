using System;
using System.IO;
using KSP.UI.Screens;
using UnityEngine;

namespace KSPHotLoader
{
    public class HotLoaderUI : MonoBehaviour
    {
        private const int WINDOW_ID = 847291;
        private bool visible = false;
        private Rect windowRect = new Rect(40f, 120f, 380f, 140f);
        private ApplicationLauncherButton toolbarButton;
        private Texture2D iconTexture;

        public void Start()
        {
            GameEvents.onGUIApplicationLauncherReady.Add(OnAppLauncherReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Add(OnAppLauncherDestroyed);

            if (ApplicationLauncher.Ready)
            {
                OnAppLauncherReady();
            }
        }

        public void OnDestroy()
        {
            GameEvents.onGUIApplicationLauncherReady.Remove(OnAppLauncherReady);
            GameEvents.onGUIApplicationLauncherDestroyed.Remove(OnAppLauncherDestroyed);
            RemoveToolbarButton();
            if (iconTexture != null)
            {
                Destroy(iconTexture);
                iconTexture = null;
            }
        }

        public void Update()
        {
            HotLoaderManager mgr = HotLoaderManager.Instance;
            if (mgr == null)
            {
                return;
            }
            if ((Input.GetKey(KeyCode.RightShift) || Input.GetKey(KeyCode.LeftAlt)) && Input.GetKeyDown(mgr.ToggleKey))
            {
                mgr.ReloadConfigAndMods();
            }
        }

        public void OnGUI()
        {
            if (!visible || HotLoaderManager.Instance == null)
            {
                return;
            }

            GUI.skin = HighLogic.Skin;
            windowRect = GUILayout.Window(WINDOW_ID, windowRect, DrawWindow, "KSP HotLoader", GUILayout.Width(380f));
            windowRect.x = Mathf.Clamp(windowRect.x, 0f, Mathf.Max(0f, Screen.width - windowRect.width));
            windowRect.y = Mathf.Clamp(windowRect.y, 0f, Mathf.Max(0f, Screen.height - windowRect.height));
        }

        private void DrawWindow(int id)
        {
            HotLoaderManager mgr = HotLoaderManager.Instance;

            GUILayout.BeginVertical();

            if (mgr.Mods.Count == 0)
            {
                GUILayout.Label("No mods configured in GameData/KSPHotLoader/HotReload.cfg");
            }
            else
            {
                foreach (HotModEntry mod in mgr.Mods)
                {
                    GUILayout.BeginHorizontal();
                    GUI.enabled = !mod.IsReloading;
                    if (GUILayout.Button("Reload", GUILayout.Width(64f)))
                    {
                        mgr.ReloadMod(mod);
                    }
                    GUI.enabled = true;

                    GUILayout.Label("<b>" + mod.Name + "</b>", GUILayout.Width(130f));
                    string statusColor = string.IsNullOrEmpty(mod.LastError) ? "#B8F2A6" : "#FF7777";
                    GUILayout.Label("<color=" + statusColor + ">" + mod.LastStatus + "</color>");
                    GUILayout.EndHorizontal();

                    if (!string.IsNullOrEmpty(mod.LastError))
                    {
                        GUILayout.Label("<color=#FF7777><size=11>" + mod.LastError + "</size></color>");
                    }
                }
            }

            GUILayout.Space(6f);
            GUILayout.BeginHorizontal();
            bool newAuto = GUILayout.Toggle(mgr.AutoReload, " Auto-Reload on file change");
            if (newAuto != mgr.AutoReload)
            {
                mgr.AutoReload = newAuto;
                mgr.SaveConfig();
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(4f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Reload All (RShift+" + mgr.ToggleKey + ")"))
            {
                mgr.ReloadConfigAndMods();
            }
            if (GUILayout.Button("Close", GUILayout.Width(70f)))
            {
                visible = false;
                SyncToolbarToggle();
            }
            GUILayout.EndHorizontal();

            GUILayout.EndVertical();
            GUI.DragWindow();
        }

        private void OnAppLauncherReady()
        {
            if (toolbarButton != null || ApplicationLauncher.Instance == null)
            {
                return;
            }

            if (iconTexture == null)
            {
                iconTexture = LoadToolbarIconTexture();
            }

            toolbarButton = ApplicationLauncher.Instance.AddModApplication(
                () => { visible = true; },
                () => { visible = false; },
                null,
                null,
                null,
                null,
                ApplicationLauncher.AppScenes.SPACECENTER |
                ApplicationLauncher.AppScenes.VAB |
                ApplicationLauncher.AppScenes.SPH |
                ApplicationLauncher.AppScenes.FLIGHT |
                ApplicationLauncher.AppScenes.TRACKSTATION,
                iconTexture
            );
        }

        private void OnAppLauncherDestroyed()
        {
            RemoveToolbarButton();
        }

        private void RemoveToolbarButton()
        {
            if (toolbarButton != null && ApplicationLauncher.Instance != null)
            {
                ApplicationLauncher.Instance.RemoveModApplication(toolbarButton);
            }
            toolbarButton = null;
        }

        private void SyncToolbarToggle()
        {
            if (toolbarButton == null)
            {
                return;
            }
            if (visible)
            {
                toolbarButton.SetTrue(false);
            }
            else
            {
                toolbarButton.SetFalse(false);
            }
        }

        private static Texture2D LoadToolbarIconTexture()
        {
            try
            {
                string iconPath = Path.Combine(KSPUtil.ApplicationRootPath, "GameData/KSPHotLoader/Textures/icon.png");
                if (File.Exists(iconPath))
                {
                    byte[] bytes = File.ReadAllBytes(iconPath);
                    Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                    if (ImageConversion.LoadImage(tex, bytes, false))
                    {
                        tex.filterMode = FilterMode.Bilinear;
                        tex.wrapMode = TextureWrapMode.Clamp;
                        return tex;
                    }
                    Destroy(tex);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KSPHotLoader] Could not load toolbar icon PNG, using fallback: " + ex.Message);
            }
            return BuildIconTexture();
        }

        private static Texture2D BuildIconTexture()
        {
            const int size = 38;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            Color bg = new Color(0.12f, 0.16f, 0.22f, 0.95f);
            Color border = new Color(0.25f, 0.85f, 0.95f, 1f);
            Color fg = new Color(0.45f, 1.0f, 0.55f, 1f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool isBorder = (x <= 1 || y <= 1 || x >= size - 2 || y >= size - 2);
                    tex.SetPixel(x, y, isBorder ? border : bg);
                }
            }

            // Simple crisp "HR" bitmap (drawn top-down in texture coordinates)
            string[] glyph = new string[]
            {
                "##...##..#####..",
                "##...##..##..##.",
                "##...##..##..##.",
                "#######..#####..",
                "##...##..##.##..",
                "##...##..##..##.",
                "##...##..##..##."
            };
            int scale = 2;
            int startX = (size - glyph[0].Length * scale) / 2;
            int startY = (size - glyph.Length * scale) / 2;
            for (int r = 0; r < glyph.Length; r++)
            {
                for (int c = 0; c < glyph[r].Length; c++)
                {
                    if (glyph[r][c] == '#')
                    {
                        int flippedR = glyph.Length - 1 - r;
                        for (int dy = 0; dy < scale; dy++)
                        {
                            for (int dx = 0; dx < scale; dx++)
                            {
                                tex.SetPixel(startX + c * scale + dx, startY + flippedR * scale + dy, fg);
                            }
                        }
                    }
                }
            }

            tex.Apply();
            return tex;
        }
    }
}
