using System;
using System.Reflection;
using Mafi;
using Mafi.Core;
using Mafi.Localization;
using Mafi.Unity;
using Mafi.Unity.InputControl;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;

namespace ShipAutoExplore;

/// <summary>
/// Injects an "Auto-explore when idle" toggle into the vanilla ship inspector panel,
/// directly below the "Automatically return home" toggle.
///
/// Strategy (same as COI-ResearchQueue, no Harmony required):
///   1. Subscribe to <see cref="IUnityInputMgr.ControllerActivated"/>.
///   2. On the first activation of <c>TravelingFleetInspector</c>, find its
///      <c>MainBody</c> column via reflection and insert our <see cref="Panel"/>
///      at index 1 (after the auto-return toggle at index 0).
///   3. The toggle reads / writes <see cref="ShipAutoExploreMod.JsonConfig"/> so
///      it stays in sync with the Mod Settings panel and survives save / load.
/// </summary>
[GlobalDependency(RegistrationMode.AsEverything)]
public class ShipAutoExploreUiInjector {

    // Full type name of the internal class we are patching.
    private const string INSPECTOR_FULL_NAME = "Mafi.Unity.Ui.Inspectors.TravelingFleetInspector";
    private const string PARAM_NAME          = "auto_explore_enabled";

    private readonly IUnityInputMgr _inputMgr;
    private bool _injected;

    public ShipAutoExploreUiInjector(IUnityInputMgr inputMgr) {
        _inputMgr = inputMgr;
        _inputMgr.ControllerActivated += onControllerActivated;
        Log.Info("ShipAutoExplore: UI Injector constructed");
    }

    // ── Controller event ──────────────────────────────────────────────────────

    private void onControllerActivated(IUnityInputController controller) {
        if (_injected) return;
        if (controller.GetType().FullName != INSPECTOR_FULL_NAME) return;
        tryInject(controller);
    }

    // ── Injection ─────────────────────────────────────────────────────────────

    private void tryInject(IUnityInputController controller) {
        try {
            // MainBody is `public readonly Column` on BaseInspector<T>.
            // Walk up the type hierarchy to find it on the closed generic base.
            var mainBodyField = findFieldInHierarchy(controller.GetType(), "MainBody");
            if (mainBodyField == null) {
                Log.Warning("ShipAutoExplore: MainBody field not found — toggle NOT injected. " +
                            "Game update may have renamed the field.");
                return;
            }

            var mainBody = mainBodyField.GetValue(controller) as Column;
            if (mainBody == null) {
                Log.Warning("ShipAutoExplore: MainBody value is null — toggle NOT injected.");
                return;
            }

            // Build a Toggle that mirrors the "Automatically return home" pattern:
            //   new Toggle(standalone: true).Label(...).Tooltip(...).ObserveValue(...).OnValueChanged(...).AlignSelfCenter()
            var toggle = new Toggle(standalone: true)
                .Label("Auto-explore when idle".AsLoc())
                .Tooltip("Mod: ShipAutoExplore\nAutomatically dispatch the ship to explore the nearest viable node when idle at port.".AsLoc())
                .ObserveValue(() => ShipAutoExploreMod.Instance?.AutoExploreEnabled ?? false)
                .OnValueChanged(delegate(bool isOn) {
                    var cfg = ShipAutoExploreMod.Instance?.JsonConfig;
                    if (cfg == null) {
                        Log.Warning("ShipAutoExplore: Toggle fired but JsonConfig is null.");
                        return;
                    }
                    bool ok = cfg.TrySetValue(PARAM_NAME, isOn, out string err);
                    if (!ok) Log.Warning($"ShipAutoExplore: Toggle failed to set {PARAM_NAME}={isOn}: {err}");;
                })
                .AlignSelfCenter();

            // Replicate AddPanel internals:
            //   Panel panel = new Panel().BodyAdd(children);
            //   panel.Body.PaddingTopBottom(2.pt());
            //   MainBody.Show().Add(panel);
            // But instead of appending we insert at index 1 so we appear
            // immediately below "Automatically return home" (index 0).
            var panel = new Panel().BodyAdd(toggle);
            panel.Body.PaddingTopBottom(2.pt());
            // InsertAt(index, child, alreadyInHierarchy: false) — the Panel is new, not yet parented.
            mainBody.InsertAt(1, panel, alreadyInHierarchy: false);

            _injected = true;
            Log.Info("ShipAutoExplore: Toggle successfully injected into ship inspector.");
        } catch (Exception ex) {
            Log.Error($"ShipAutoExplore: Exception while injecting toggle: {ex.Message}\n{ex.StackTrace}");
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Walks up the type hierarchy (including closed-generic base types) looking
    /// for a public instance field with the given name. This is necessary because
    /// <c>Type.GetField</c> with <c>FlattenHierarchy</c> does not see non-static
    /// fields declared on generic base types.
    /// </summary>
    private static FieldInfo? findFieldInHierarchy(Type? type, string name) {
        while (type != null && type != typeof(object)) {
            var fi = type.GetField(name,
                BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            if (fi != null) return fi;
            type = type.BaseType;
        }
        return null;
    }
}
