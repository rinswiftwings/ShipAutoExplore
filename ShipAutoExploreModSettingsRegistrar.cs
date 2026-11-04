using CoI.AutoHelpers.Settings;
using Mafi;
using Mafi.Core;
using Mafi.Unity;
using Mafi.Unity.Ui.Hud;
using Mafi.Unity.UiToolkit;

namespace ShipAutoExplore;

/// <summary>
/// Registers the ShipAutoExplore tab with the shared Mod Settings host (Alt+M).
/// </summary>
[GlobalDependency(RegistrationMode.AsEverything)]
public sealed class ShipAutoExploreModSettingsRegistrar {
    public ShipAutoExploreModSettingsRegistrar(
        HudController hudController,
        UiRoot uiRoot,
        IUnityInputMgr inputMgr) {

        try {
            ModSettings.EnsureInitialized(hudController, uiRoot, inputMgr);
            ModSettings.RegisterTab(ShipAutoExploreModSettingsTab.Create());
            Log.Info("ShipAutoExplore: Mod Settings tab registered (Alt+M).");
        } catch (System.Exception ex) {
            Log.Warning($"ShipAutoExplore: Failed to register Mod Settings tab: {ex.Message}");
        }
    }
}
