extern alias Cecil;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Cecil::Mono.Cecil;
using UnityEngine;

namespace KSPHotLoader
{
    public class HotModEntry
    {
        public string Name;
        public string RelativeDllPath;
        public string FullDllPath;
        public Assembly LoadedAssembly;
        public GameObject OnceHost;
        public GameObject SceneHost;
        public int Revision;
        public DateTime LastWriteUtc;
        public DateTime PendingWriteUtc;
        public long PendingFileSize;
        public bool HasPendingChange;
        public bool IsReloading;
        public string LastStatus = "Not loaded";
        public string LastError = null;
        public DateTime LastLoadLocal;
    }

    [KSPAddon(KSPAddon.Startup.MainMenu, true)]
    public class HotLoaderManager : MonoBehaviour
    {
        public static HotLoaderManager Instance { get; private set; }

        private const string CFG_REL_PATH = "GameData/KSPHotLoader/HotReload.cfg";
        private const float WATCH_INTERVAL = 0.6f;

        public readonly List<HotModEntry> Mods = new List<HotModEntry>();
        public bool AutoReload = true;
        public KeyCode ToggleKey = KeyCode.F10;

        private float nextWatchTime = 0f;
        private HotLoaderUI ui;

        public void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }
            Instance = this;
            DontDestroyOnLoad(gameObject);

            LoadConfig();
            ui = gameObject.AddComponent<HotLoaderUI>();
        }

        public void Start()
        {
            GameEvents.onLevelWasLoadedGUIReady.Add(OnSceneLoaded);
            foreach (HotModEntry mod in Mods)
            {
                StartCoroutine(LoadModCoroutine(mod, isInitialLoad: true));
            }
        }

        public void OnDestroy()
        {
            GameEvents.onLevelWasLoadedGUIReady.Remove(OnSceneLoaded);
            if (Instance == this)
            {
                Instance = null;
            }
        }

        public void Update()
        {
            if (!AutoReload || Time.unscaledTime < nextWatchTime)
            {
                return;
            }
            nextWatchTime = Time.unscaledTime + WATCH_INTERVAL;

            foreach (HotModEntry mod in Mods)
            {
                if (mod.IsReloading || !File.Exists(mod.FullDllPath))
                {
                    continue;
                }

                try
                {
                    FileInfo fi = new FileInfo(mod.FullDllPath);
                    DateTime writeUtc = fi.LastWriteTimeUtc;
                    long size = fi.Length;
                    if (size <= 0)
                    {
                        continue;
                    }

                    if (writeUtc != mod.LastWriteUtc)
                    {
                        // Wait one watch interval with stable timestamp & size so we never read a partially written DLL.
                        if (mod.HasPendingChange && mod.PendingWriteUtc == writeUtc && mod.PendingFileSize == size)
                        {
                            mod.HasPendingChange = false;
                            ReloadMod(mod);
                        }
                        else
                        {
                            mod.HasPendingChange = true;
                            mod.PendingWriteUtc = writeUtc;
                            mod.PendingFileSize = size;
                        }
                    }
                    else
                    {
                        mod.HasPendingChange = false;
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning("[KSPHotLoader] File watch error for " + mod.Name + ": " + ex.Message);
                }
            }
        }

        public void ReloadConfigAndMods()
        {
            foreach (HotModEntry mod in Mods)
            {
                if (!mod.IsReloading)
                {
                    ReloadMod(mod);
                }
            }
        }

        public void ReloadMod(HotModEntry mod)
        {
            if (mod == null || mod.IsReloading)
            {
                return;
            }
            StartCoroutine(ReloadModCoroutine(mod));
        }

        public void SaveConfig()
        {
            try
            {
                string cfgPath = Path.Combine(KSPUtil.ApplicationRootPath, CFG_REL_PATH);
                ConfigNode root = new ConfigNode();
                ConfigNode hr = root.AddNode("HOT_RELOAD");
                hr.AddValue("autoReload", AutoReload.ToString());
                hr.AddValue("toggleKey", ToggleKey.ToString());
                foreach (HotModEntry mod in Mods)
                {
                    ConfigNode m = hr.AddNode("MOD");
                    m.AddValue("name", mod.Name);
                    m.AddValue("dllPath", mod.RelativeDllPath);
                }
                Directory.CreateDirectory(Path.GetDirectoryName(cfgPath));
                root.Save(cfgPath);
            }
            catch (Exception ex)
            {
                Debug.LogError("[KSPHotLoader] Failed to save config: " + ex);
            }
        }

        private void LoadConfig()
        {
            Mods.Clear();
            string cfgPath = Path.Combine(KSPUtil.ApplicationRootPath, CFG_REL_PATH);
            if (!File.Exists(cfgPath))
            {
                Debug.LogWarning("[KSPHotLoader] Config not found at " + cfgPath);
                return;
            }

            try
            {
                ConfigNode root = ConfigNode.Load(cfgPath);
                ConfigNode hr = root != null ? root.GetNode("HOT_RELOAD") : null;
                if (hr == null)
                {
                    return;
                }

                if (bool.TryParse(hr.GetValue("autoReload"), out bool autoVal))
                {
                    AutoReload = autoVal;
                }
                string keyStr = hr.GetValue("toggleKey");
                if (!string.IsNullOrEmpty(keyStr) && Enum.TryParse(keyStr, true, out KeyCode parsedKey))
                {
                    ToggleKey = parsedKey;
                }

                foreach (ConfigNode modNode in hr.GetNodes("MOD"))
                {
                    string name = modNode.GetValue("name");
                    string dllPath = modNode.GetValue("dllPath");
                    if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dllPath))
                    {
                        continue;
                    }
                    string fullPath = Path.IsPathRooted(dllPath)
                        ? dllPath
                        : Path.Combine(KSPUtil.ApplicationRootPath, dllPath);

                    Mods.Add(new HotModEntry
                    {
                        Name = name,
                        RelativeDllPath = dllPath,
                        FullDllPath = fullPath
                    });
                }

                Debug.Log("[KSPHotLoader] Configured " + Mods.Count + " hot-reloadable mod(s). AutoReload=" + AutoReload);
            }
            catch (Exception ex)
            {
                Debug.LogError("[KSPHotLoader] Failed to load config: " + ex);
            }
        }

        private void OnSceneLoaded(GameScenes scene)
        {
            foreach (HotModEntry mod in Mods)
            {
                if (mod.LoadedAssembly == null || mod.IsReloading)
                {
                    continue;
                }
                SpawnSceneAddons(mod, scene);
            }
        }

        private IEnumerator ReloadModCoroutine(HotModEntry mod)
        {
            mod.IsReloading = true;
            mod.LastError = null;
            mod.LastStatus = "Reloading...";

            // 1. Cleanly dismiss any open PopupDialogs held by the old mod's components
            DismissPopupDialogsOnHost(mod.SceneHost);
            DismissPopupDialogsOnHost(mod.OnceHost);

            // 2. Automatically unpatch any Harmony patches belonging to the old assembly
            if (mod.LoadedAssembly != null)
            {
                UnpatchHarmonyForAssembly(mod.LoadedAssembly);
            }

            // 3. Destroy old host GameObjects (triggers OnDisable + OnDestroy cleanly)
            if (mod.SceneHost != null)
            {
                Destroy(mod.SceneHost);
                mod.SceneHost = null;
            }
            if (mod.OnceHost != null)
            {
                Destroy(mod.OnceHost);
                mod.OnceHost = null;
            }

            // Wait one frame so Unity finishes all OnDestroy callbacks cleanly
            yield return null;

            yield return StartCoroutine(LoadModCoroutine(mod, isInitialLoad: false));
        }

        private IEnumerator LoadModCoroutine(HotModEntry mod, bool isInitialLoad)
        {
            mod.IsReloading = true;
            mod.LastError = null;

            if (!File.Exists(mod.FullDllPath))
            {
                mod.LastError = "File not found: " + mod.RelativeDllPath;
                mod.LastStatus = "Missing";
                mod.IsReloading = false;
                Debug.LogError("[KSPHotLoader] " + mod.LastError);
                yield break;
            }

            Assembly asm;
            int nextRev = mod.Revision + 1;
            try
            {
                FileInfo fi = new FileInfo(mod.FullDllPath);
                byte[] rawBytes = File.ReadAllBytes(mod.FullDllPath);
                byte[] patchedBytes = PatchAssemblyIdentity(rawBytes, nextRev, mod.FullDllPath);
                asm = Assembly.Load(patchedBytes);
                mod.LoadedAssembly = asm;
                mod.LastWriteUtc = fi.LastWriteTimeUtc;
                mod.Revision = nextRev;
                mod.LastLoadLocal = DateTime.Now;
                Debug.Log("[KSPHotLoader] Loaded assembly " + asm.FullName + " (MVID=" + asm.ManifestModule.ModuleVersionId + ")");
            }
            catch (Exception ex)
            {
                mod.LastError = ex.Message;
                mod.LastStatus = "Load error";
                mod.IsReloading = false;
                Debug.LogError("[KSPHotLoader] Failed to load " + mod.Name + ": " + ex);
                yield break;
            }

            // 1. Spawn once=true bootstrap addons (Instantly, MainMenu, EveryScene)
            SpawnOnceAddons(mod);

            // Wait one frame so bootstrap Start() methods (like RegisterToolbar.Start) run before scene Awake()
            yield return null;

            // 2. Spawn scene-specific addons for the current scene
            SpawnSceneAddons(mod, HighLogic.LoadedScene);

            mod.LastStatus = "r" + mod.Revision + " · " + mod.LastLoadLocal.ToString("HH:mm:ss");
            mod.IsReloading = false;

            string msg = "[HotLoader] " + (isInitialLoad ? "Loaded " : "Reloaded ") + mod.Name + " (r" + mod.Revision + ")";
            Debug.Log(msg);
            if (!isInitialLoad)
            {
                ScreenMessages.PostScreenMessage(msg, 3.5f, ScreenMessageStyle.UPPER_CENTER);
            }
        }

        private void SpawnOnceAddons(HotModEntry mod)
        {
            if (mod.LoadedAssembly == null)
            {
                return;
            }

            if (mod.OnceHost != null)
            {
                Destroy(mod.OnceHost);
            }

            GameObject host = new GameObject("KSPHotLoader_Once_" + mod.Name + "_r" + mod.Revision);
            DontDestroyOnLoad(host);
            mod.OnceHost = host;

            foreach (var pair in GetAddonTypes(mod))
            {
                KSPAddon attr = pair.Value;
                if (!attr.once)
                {
                    continue;
                }
                if (attr.startup == KSPAddon.Startup.Instantly ||
                    attr.startup == KSPAddon.Startup.MainMenu ||
                    attr.startup == KSPAddon.Startup.EveryScene ||
                    MatchesScene(attr.startup, HighLogic.LoadedScene))
                {
                    try
                    {
                        host.AddComponent(pair.Key);
                        Debug.Log("[KSPHotLoader] [" + mod.Name + " r" + mod.Revision + "] +OnceAddon " + pair.Key.Name);
                    }
                    catch (Exception ex)
                    {
                        Debug.LogError("[KSPHotLoader] Error adding once addon " + pair.Key.FullName + ": " + ex);
                    }
                }
            }
        }

        private void SpawnSceneAddons(HotModEntry mod, GameScenes scene)
        {
            if (mod.LoadedAssembly == null)
            {
                return;
            }

            if (mod.SceneHost != null)
            {
                Destroy(mod.SceneHost);
                mod.SceneHost = null;
            }

            List<Type> matching = new List<Type>();
            foreach (var pair in GetAddonTypes(mod))
            {
                if (pair.Value.once)
                {
                    continue;
                }
                if (MatchesScene(pair.Value.startup, scene))
                {
                    matching.Add(pair.Key);
                }
            }

            if (matching.Count == 0)
            {
                return;
            }

            GameObject host = new GameObject("KSPHotLoader_Scene_" + mod.Name + "_r" + mod.Revision);
            mod.SceneHost = host;

            foreach (Type t in matching)
            {
                try
                {
                    host.AddComponent(t);
                    Debug.Log("[KSPHotLoader] [" + mod.Name + " r" + mod.Revision + "] +SceneAddon " + t.Name + " (" + scene + ")");
                }
                catch (Exception ex)
                {
                    Debug.LogError("[KSPHotLoader] Error adding scene addon " + t.FullName + ": " + ex);
                }
            }
        }

        private static byte[] PatchAssemblyIdentity(byte[] rawBytes, int nextRevision, string dllPath)
        {
            var resolver = new DefaultAssemblyResolver();
            var addedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            Action<string> addDir = (dir) =>
            {
                if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir) && addedDirs.Add(dir))
                {
                    resolver.AddSearchDirectory(dir);
                }
            };

            try
            {
                addDir(Path.GetDirectoryName(typeof(Part).Assembly.Location));
            }
            catch { }

            addDir(Path.GetDirectoryName(dllPath));

            if (AssemblyLoader.loadedAssemblies != null)
            {
                foreach (var loaded in AssemblyLoader.loadedAssemblies)
                {
                    if (loaded != null && !string.IsNullOrEmpty(loaded.path))
                    {
                        addDir(Path.GetDirectoryName(loaded.path));
                    }
                }
            }

            var readerParams = new ReaderParameters { AssemblyResolver = resolver };
            using (var inStream = new MemoryStream(rawBytes))
            using (var outStream = new MemoryStream())
            {
                AssemblyDefinition asmDef = AssemblyDefinition.ReadAssembly(inStream, readerParams);
                string newName = asmDef.Name.Name + "_hot" + nextRevision;
                asmDef.Name.Name = newName;
                asmDef.MainModule.Name = newName + ".dll";
                asmDef.MainModule.Mvid = Guid.NewGuid();
                asmDef.Write(outStream);
                return outStream.ToArray();
            }
        }

        private static List<KeyValuePair<Type, KSPAddon>> GetAddonTypes(HotModEntry mod)
        {
            Assembly asm = mod.LoadedAssembly;
            List<KeyValuePair<Type, KSPAddon>> result = new List<KeyValuePair<Type, KSPAddon>>();
            Type[] types;
            try
            {
                types = asm.GetTypes();
            }
            catch (ReflectionTypeLoadException rtle)
            {
                types = rtle.Types.Where(t => t != null).ToArray();
                string firstErr = (rtle.LoaderExceptions != null && rtle.LoaderExceptions.Length > 0 && rtle.LoaderExceptions[0] != null)
                    ? rtle.LoaderExceptions[0].Message
                    : rtle.Message;
                mod.LastError = "TypeLoad: " + firstErr;
                Debug.LogError("[KSPHotLoader] ReflectionTypeLoadException in " + mod.Name + ": " + firstErr);
            }

            foreach (Type t in types)
            {
                if (t == null || t.IsAbstract || !typeof(MonoBehaviour).IsAssignableFrom(t))
                {
                    continue;
                }
                KSPAddon attr = t.GetCustomAttribute<KSPAddon>(false);
                if (attr != null)
                {
                    result.Add(new KeyValuePair<Type, KSPAddon>(t, attr));
                }
            }
            return result;
        }

        private static bool MatchesScene(KSPAddon.Startup startup, GameScenes scene)
        {
            switch (startup)
            {
                case KSPAddon.Startup.EveryScene:
                    return true;
                case KSPAddon.Startup.Instantly:
                    return scene == GameScenes.LOADING || scene == GameScenes.MAINMENU;
                case KSPAddon.Startup.MainMenu:
                    return scene == GameScenes.MAINMENU;
                case KSPAddon.Startup.Settings:
                    return scene == GameScenes.SETTINGS;
                case KSPAddon.Startup.Credits:
                    return scene == GameScenes.CREDITS;
                case KSPAddon.Startup.SpaceCentre:
                    return scene == GameScenes.SPACECENTER;
                case KSPAddon.Startup.TrackingStation:
                    return scene == GameScenes.TRACKSTATION;
                case KSPAddon.Startup.Flight:
                    return scene == GameScenes.FLIGHT;
                case KSPAddon.Startup.EditorAny:
                    return scene == GameScenes.EDITOR;
                case KSPAddon.Startup.FlightAndEditor:
                    return scene == GameScenes.FLIGHT || scene == GameScenes.EDITOR;
                case KSPAddon.Startup.FlightAndKSC:
                    return scene == GameScenes.FLIGHT || scene == GameScenes.SPACECENTER;
                case KSPAddon.Startup.FlightEditorAndKSC:
                    return scene == GameScenes.FLIGHT || scene == GameScenes.EDITOR || scene == GameScenes.SPACECENTER;
                case KSPAddon.Startup.AllGameScenes:
                    return scene == GameScenes.SPACECENTER || scene == GameScenes.EDITOR ||
                           scene == GameScenes.FLIGHT || scene == GameScenes.TRACKSTATION;
                default:
                    return false;
            }
        }

        private static void DismissPopupDialogsOnHost(GameObject host)
        {
            if (host == null)
            {
                return;
            }

            foreach (MonoBehaviour mb in host.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null)
                {
                    continue;
                }
                Type t = mb.GetType();
                while (t != null && t != typeof(MonoBehaviour) && t != typeof(object))
                {
                    foreach (FieldInfo fi in t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly))
                    {
                        if (typeof(PopupDialog).IsAssignableFrom(fi.FieldType))
                        {
                            try
                            {
                                PopupDialog pd = fi.GetValue(mb) as PopupDialog;
                                if (pd != null)
                                {
                                    pd.Dismiss();
                                    fi.SetValue(mb, null);
                                }
                            }
                            catch { }
                        }
                    }
                    t = t.BaseType;
                }
            }
        }

        private static void UnpatchHarmonyForAssembly(Assembly oldAsm)
        {
            try
            {
                HashSet<string> ownersToUnpatch = new HashSet<string>();
                foreach (MethodBase method in Harmony.GetAllPatchedMethods().ToList())
                {
                    Patches info = Harmony.GetPatchInfo(method);
                    if (info == null)
                    {
                        continue;
                    }
                    CollectOwners(info.Prefixes, oldAsm, ownersToUnpatch);
                    CollectOwners(info.Postfixes, oldAsm, ownersToUnpatch);
                    CollectOwners(info.Transpilers, oldAsm, ownersToUnpatch);
                    CollectOwners(info.Finalizers, oldAsm, ownersToUnpatch);
                }

                foreach (string owner in ownersToUnpatch)
                {
                    Harmony h = new Harmony(owner);
                    h.UnpatchAll(owner);
                    Debug.Log("[KSPHotLoader] Unpatched Harmony owner '" + owner + "'.");
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[KSPHotLoader] Harmony cleanup warning: " + ex.Message);
            }
        }

        private static void CollectOwners(IEnumerable<Patch> patches, Assembly targetAsm, HashSet<string> owners)
        {
            if (patches == null)
            {
                return;
            }
            foreach (Patch p in patches)
            {
                if (p != null && p.PatchMethod != null && p.PatchMethod.DeclaringType != null &&
                    p.PatchMethod.DeclaringType.Assembly == targetAsm && !string.IsNullOrEmpty(p.owner))
                {
                    owners.Add(p.owner);
                }
            }
        }
    }
}
