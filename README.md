<p align="center">
  <img src="assets/ksphotloader-banner.png" alt="KSPHotLoader — Live Mod Hot-Reload for KSP 1.12" width="100%"/>
</p>

# KSPHotLoader

Generic live hot-reloading development mod loader for Kerbal Space Program (1.12.x).

## How it works
1. Rename any target `[KSPAddon]` / Harmony mod DLL from `*.dll` to `*.hotdll` so KSP's static `AssemblyLoader` skips it at startup.
2. Add a `MOD` entry in `GameData/KSPHotLoader/HotReload.cfg`:
   ```cfg
   HOT_RELOAD
   {
       autoReload = True
       toggleKey = F10
       MOD
       {
           name = PreciseEditor
           dllPath = GameData/PreciseEditor/Plugins/PreciseEditor.hotdll
       }
   }
   ```
3. Before each `Assembly.Load(byte[])`, `KSPHotLoader` rewrites the assembly name and MVID in memory via KSP's bundled `Mono.Cecil` (`<Name>_hot1`, `<Name>_hot2`, …) so Unity's Mono runtime and `ScriptingManager` instantiate the freshly compiled code instead of returning the cached first revision.
4. `KSPHotLoader` manages both `once = true` bootstrap addons and scene-specific `[KSPAddon]` lifecycles across scene transitions, automatically dismisses open `PopupDialog`s, unpatches Harmony patches belonging to the old assembly, and reloads the new build in ~15–20 ms.
5. Click the **HR** toolbar button to open the control window (status, manual per-mod reload, `Auto-Reload on file change`), or press `RightShift + F10` (`LeftAlt + F10` on Windows) anytime to **Reload All** directly.

## Important notes & limitations
- **Dev tool only:** Mono cannot unload assemblies from the main `AppDomain`, so each reload stays in memory until KSP restarts (fine for dozens of dev iterations, not meant for regular gameplay distribution).
- **Best suited for:** `[KSPAddon]` and Harmony mods (UI tools, editor helpers, flight HUDs, QoL tweaks).
- **Not suitable for:** Mods that define custom `PartModule` / `ScenarioModule` classes bound by KSP's startup `AssemblyLoader`, or library DLLs referenced directly by other loaded mods.
- **Replacing `.hotdll` while KSP runs:** Always replace atomically (`cp --remove-destination` or `mv`), never truncate an open file in-place.
- **Compiling with Linux `mcs`:** Pass `-nostdlib -noconfig` and reference KSP's own `KSP_Data/Managed/mscorlib.dll`, `System.dll`, and `System.Core.dll` to avoid type-forwarding mismatches (e.g., `Stack<T>`).
