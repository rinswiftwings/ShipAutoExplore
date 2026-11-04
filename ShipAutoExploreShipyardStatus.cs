using Mafi.Core.Buildings.Shipyard;
using Mafi.Core.World;

namespace ShipAutoExplore;

/// <summary>
/// Live shipyard fill for Mod Settings and shared departure gate math.
/// </summary>
internal static class ShipAutoExploreShipyardStatus {
    private static TravelingFleetManager? s_fleetManager;

    internal static void Bind(TravelingFleetManager fleetManager) {
        s_fleetManager = fleetManager;
    }

    internal static Shipyard? GetAssignedDock() {
        BattleShip? ship = s_fleetManager?.TravelingFleet;
        return ship?.AssignedDock.ValueOrNull;
    }

    internal static long StoredQuantity => GetAssignedDock()?.TotalStoredQuantity.Value ?? -1;

    internal static long Capacity => GetAssignedDock()?.Prototype.CargoCapacity.Value ?? -1;

    internal static int DisplayFillPercent(long stored, long capacity) {
        if (capacity <= 0 || stored < 0) return 0;
        return (int)(stored * 100 / capacity);
    }

    internal static bool IsOverloaded(long stored, long capacity) =>
        capacity > 0 && stored > capacity;

    internal static bool WouldBlockDispatch(
        long stored,
        long capacity,
        int maxFillPercentBeforeDepart,
        bool waitForShipyardStorage) {

        if (!waitForShipyardStorage) return false;
        if (capacity <= 0 || stored < 0) return false;
        return stored * 100 >= capacity * maxFillPercentBeforeDepart;
    }

    internal static bool IsBlockingDispatch(BattleShip ship) {
        if (!(ShipAutoExploreMod.Instance?.WaitForShipyardStorage ?? true)) return false;
        Shipyard? dock = ship.AssignedDock.ValueOrNull;
        if (dock == null) return false;
        long stored = dock.TotalStoredQuantity.Value;
        long cap = dock.Prototype.CargoCapacity.Value;
        int maxFill = ShipAutoExploreMod.Instance?.MaxShipyardFillPercentBeforeDepart ?? 100;
        return WouldBlockDispatch(stored, cap, maxFill, waitForShipyardStorage: true);
    }

    internal static string FormatPrimaryLine(
        long stored,
        long capacity,
        int maxFillPercentBeforeDepart,
        bool waitForShipyardStorage) {

        if (stored < 0 || capacity < 0)
            return "Shipyard cargo: — (no assigned dock)";

        int pct = DisplayFillPercent(stored, capacity);
        string overload = IsOverloaded(stored, capacity) ? " — overloaded" : "";
        return $"Shipyard cargo: {stored} / {capacity} ({pct}%){overload}";
    }

    internal static string FormatSecondaryLine(
        long stored,
        long capacity,
        int maxFillPercentBeforeDepart,
        bool waitForShipyardStorage) {

        if (stored < 0 || capacity < 0)
            return "Assign a ship to a shipyard to see live fill.";

        if (!waitForShipyardStorage)
            return "Wait-for-shipyard is off; fill does not block auto-dispatch.";

        if (WouldBlockDispatch(stored, capacity, maxFillPercentBeforeDepart, waitForShipyardStorage: true))
            return $"Blocks auto-dispatch at home (depart below {maxFillPercentBeforeDepart}% fill).";

        return $"Under depart limit ({maxFillPercentBeforeDepart}%); shipyard fill OK.";
    }
}
