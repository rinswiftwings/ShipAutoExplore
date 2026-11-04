using System;
using System.Collections.Generic;
using CoI.AutoHelpers.Settings;
using Mafi;
using Mafi.Localization;
using Mafi.Unity.UiToolkit.Component;
using Mafi.Unity.UiToolkit.Library;

namespace ShipAutoExplore;

/// <summary>
/// Builds the ShipAutoExplore tab for the in-game Mod Settings window (Alt+M).
/// </summary>
internal static class ShipAutoExploreModSettingsTab {
    private static Action? s_refreshShipyardStatus;

    private const string ModId = "ShipAutoExplore";
    private const int TabOrder = 40;
    private const string ShipIcon =
        "Assets/Unity/UserInterface/World/TravelingFleet.svg";

    internal static ModSettingsTab Create() {
        return new ModSettingsTab(
            ModId,
            "ShipAutoExplore".AsLoc(),
            "Exploration".AsLoc(),
            TabOrder,
            buildContent: BuildContent,
            modIconAssetPath: ShipIcon);
    }

    private static UiComponent BuildContent() {
        var refreshers = new List<Action>();
        var column = new Column().AlignItemsStretch();

        column.Add(SectionHeading("AUTO-EXPLORE"));
        column.Add(ToggleRow(
            "Auto-explore when idle",
            "Master switch. When on, the ship auto-dispatches from home and auto-returns when parked at discovered nodes.",
            () => GetBool("auto_explore_enabled"),
            v => SetBool("auto_explore_enabled", v),
            refreshers));

        column.Add(SectionHeading("TARGETING & SAFETY"));
        column.Add(IntRow(
            "Battle score margin",
            "Skip enemy nodes unless the ship's score exceeds theirs by at least this amount. 0 ignores battle score.",
            () => GetInt("min_battle_score_margin"),
            v => SetInt("min_battle_score_margin", v),
            min: 0, max: 200, step: 5,
            refreshers));

        column.Add(SectionHeading("DEPARTURE CONDITIONS"));
        column.Add(ToggleRow(
            "Wait for empty ship cargo",
            "When on, the ship waits until its cargo bay is empty before leaving home. Turn off to allow departure with cargo still aboard.",
            () => !GetBool("depart_with_cargo"),
            v => SetBool("depart_with_cargo", !v),
            refreshers));

        column.Add(ToggleRow(
            "Wait for shipyard storage",
            "When on, the ship waits while the shipyard is at or above the fill limit below (same idea as the overloaded warning).",
            () => GetBool("wait_for_shipyard_storage"),
            v => SetBool("wait_for_shipyard_storage", v),
            refreshers));

        column.Add(IntRow(
            "Max shipyard fill before depart (%)",
            "Auto-dispatch only when shipyard stored cargo is below this percent of capacity. Use 90 for headroom before return loot.",
            () => GetInt("max_shipyard_fill_percent_before_depart"),
            v => SetInt("max_shipyard_fill_percent_before_depart", v),
            min: 50, max: 100, step: 5,
            refreshers));

        column.Add(ShipyardStatusPanel());

        column.Add(IntRow(
            "Min fuel before depart (%)",
            "Minimum ship fuel tank fill required before auto-dispatch from home.",
            () => GetInt("min_fuel_percent_before_depart"),
            v => SetInt("min_fuel_percent_before_depart", v),
            min: 50, max: 100, step: 5,
            refreshers));

        column.Add(new Label(
            "Changes apply immediately and sync with the ship inspector toggle.".AsLoc())
            .MarginTop(8.pt()));

        return column;
    }

    private static Label SectionHeading(string text) =>
        new Label(text.AsLoc()).MarginTop(12.pt()).MarginBottom(4.pt());

    private static UiComponent ShipyardStatusPanel() {
        var primary = new Label("Shipyard cargo: …".AsLoc());
        var secondary = new Label("".AsLoc()).MarginTop(2.pt());

        void refresh() {
            long stored = ShipAutoExploreShipyardStatus.StoredQuantity;
            long cap = ShipAutoExploreShipyardStatus.Capacity;
            int maxFill = GetInt("max_shipyard_fill_percent_before_depart");
            bool wait = GetBool("wait_for_shipyard_storage");
            primary.Value(ShipAutoExploreShipyardStatus.FormatPrimaryLine(
                stored, cap, maxFill, wait).AsLoc());
            secondary.Value(ShipAutoExploreShipyardStatus.FormatSecondaryLine(
                stored, cap, maxFill, wait).AsLoc());
        }

        refresh();
        s_refreshShipyardStatus = refresh;

        var panel = new Column().MarginTop(6.pt()).MarginBottom(4.pt());
        panel.Add(primary);
        panel.Add(secondary);
        return panel;
    }

    /// <summary>Called from sim loop while the settings panel may be open.</summary>
    internal static void TickShipyardStatusDisplay() {
        if (s_refreshShipyardStatus == null) return;
        if (++s_shipyardStatusSimTicks % 15 != 0) return;
        s_refreshShipyardStatus.Invoke();
    }

    private static int s_shipyardStatusSimTicks;

    private static Row ToggleRow(
        string label,
        string tooltip,
        Func<bool> getValue,
        Action<bool> setValue,
        List<Action> refreshers) {

        var toggle = new Toggle(standalone: true)
            .Label(label.AsLoc())
            .Tooltip(tooltip.AsLoc())
            .ObserveValue(getValue)
            .OnValueChanged(setValue);

        refreshers.Add(() => toggle.Value(getValue()));

        var row = new Row().AlignItemsCenter().MarginTop(2.pt());
        row.Add(toggle);
        return row;
    }

    private static Row IntRow(
        string label,
        string tooltip,
        Func<int> getValue,
        Action<int> setValue,
        int min,
        int max,
        int step,
        List<Action> refreshers) {

        var valueLabel = new Label().Tooltip(tooltip.AsLoc());
        void refresh() => valueLabel.Value(getValue().ToString().AsLoc());
        refresh();
        refreshers.Add(refresh);

        var minus = new ButtonIcon(
            "Assets/Unity/UserInterface/General/Minus128.png",
            () => {
                setValue(Math.Max(min, getValue() - step));
                refresh();
            }).Compact();

        var plus = new ButtonIcon(
            "Assets/Unity/UserInterface/General/Plus128.png",
            () => {
                setValue(Math.Min(max, getValue() + step));
                refresh();
            }).Compact();

        var row = new Row().AlignItemsCenter().MarginTop(2.pt());
        row.Add(new Label(label.AsLoc()).Tooltip(tooltip.AsLoc()));
        row.Add(valueLabel.MarginLeft(8.pt()));
        row.Add(minus);
        row.Add(plus);
        return row;
    }

    private static bool GetBool(string key) =>
        ShipAutoExploreMod.Instance?.JsonConfig.GetBool(key) ?? false;

    private static int GetInt(string key) =>
        ShipAutoExploreMod.Instance?.JsonConfig.GetInt(key) ?? 0;

    private static void SetBool(string key, bool value) {
        var cfg = ShipAutoExploreMod.Instance?.JsonConfig;
        if (cfg == null) return;
        if (!cfg.TrySetValue(key, value, out string err))
            Log.Warning($"ShipAutoExplore: Mod settings failed to set {key}: {err}");
        else if (key == "wait_for_shipyard_storage")
            s_refreshShipyardStatus?.Invoke();
    }

    private static void SetInt(string key, int value) {
        var cfg = ShipAutoExploreMod.Instance?.JsonConfig;
        if (cfg == null) return;
        if (!cfg.TrySetValue(key, value, out string err))
            Log.Warning($"ShipAutoExplore: Mod settings failed to set {key}: {err}");
        else if (key == "max_shipyard_fill_percent_before_depart")
            s_refreshShipyardStatus?.Invoke();
    }
}
