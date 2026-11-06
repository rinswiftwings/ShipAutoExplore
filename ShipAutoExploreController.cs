using System;
using System.IO;
using System.Reflection;
using Mafi;
using Mafi.Core;
using Mafi.Core.Buildings.Shipyard;
using Mafi.Core.Fleet;
using Mafi.Core.Simulation;
using Mafi.Core.World;
using Mafi.Serialization;

namespace ShipAutoExplore;

/// <summary>
/// Core runtime controller for ShipAutoExplore. Registered as a global dependency so
/// the DI system constructs it automatically alongside the game.
///
/// Behaviour overview
/// ──────────────────
/// On every sim tick, when auto-explore is enabled, the controller drives one of two
/// behaviours depending on where the ship currently is:
///
///  1. Ship is "idle in world" (parked at a non-home location with no path):
///     vanilla auto-return only triggers when there's nothing left to explore,
///     so left to itself the ship sits at the discovered town/resource node forever.
///     We dispatch a return-home command to keep the auto-explore cycle moving.
///
///  2. Ship is "settled at home dock" (docked at home with cargo unloaded, repaired,
///     refueled, no jobs): scan the world map for the nearest viable unexplored
///     location and dispatch via GoToLocationCmd.
///
/// Re-scan cadence is tick-based, not edge-triggered, so transient blockers (low fuel,
/// repairs in progress, cargo unload pending) don't permanently lock dispatching out.
///
/// Serialization note
/// ──────────────────
/// ISimLoopEvents.Update is a serialized event — our subscription is written to the save
/// file. On load the game calls our Deserialize, which creates a lightweight "zombie"
/// instance via the private parameterless constructor and registers it as the DI instance.
/// InstantiateAllAndLock then skips the public constructor (zombie is "already resolved").
/// ShipAutoExploreMod.Initialize calls LateInit() to inject the real managers; the zombie's
/// existing event subscription then drives onSimUpdate normally.
/// </summary>
[GlobalDependency(RegistrationMode.AsEverything)]
public class ShipAutoExploreController {

    // ── Serialization ─────────────────────────────────────────────────────────

    private static readonly Action<object, BlobWriter> s_serializeAction =
        (o, w) => ((ShipAutoExploreController)o).serializeData(w);
    private static readonly Action<object, BlobReader> s_deserializeAction =
        (o, r) => ((ShipAutoExploreController)o).deserializeData(r);

    private void serializeData(BlobWriter _) { }
    private void deserializeData(BlobReader _) { }

    public static void Serialize(ShipAutoExploreController value, BlobWriter writer) {
        if (writer.TryStartClassSerialization(value))
            writer.EnqueueDataSerialization(value, s_serializeAction);
    }

    public static ShipAutoExploreController Deserialize(BlobReader reader) {
        if (reader.TryStartClassDeserialization(out ShipAutoExploreController obj, null, null, false))
            reader.EnqueueDataDeserialization(obj, s_deserializeAction);
        return obj;
    }

    // ── Tunables ──────────────────────────────────────────────────────────────

    /// <summary>
    /// How many sim ticks between scans when the ship is settled at dock but no viable
    /// destination was found (or after a successful dispatch, before the path registers).
    /// 30 ticks ≈ 1 sim second. 300 ticks gives players ~10 seconds to react before the
    /// next automatic re-scan, which is responsive without burning CPU.
    /// </summary>
    private const int SCAN_COOLDOWN_TICKS = 300;

    // ── Fields ────────────────────────────────────────────────────────────────

    private bool _isInitialized;
    private TravelingFleetManager? _fleetManager;
    private WorldMapManager? _mapManager;

    private bool _canGetEnemyScore;
    private MethodInfo? _battleFleetGetScore;

    private int _scanCooldown;          // re-scan throttle while at home dock
    private int _returnHomeCooldown;    // re-issue throttle while parked in world
    private bool _diagnosticsLogged;    // one-shot per settled period
    private string? _lastScanSignature; // last scan result fingerprint, for log de-duplication
    private string? _lastShipyardWaitSignature;

    // ── Constructors ──────────────────────────────────────────────────────────

    /// <summary>Private parameterless ctor — used by deserializer to create a zombie.</summary>
    private ShipAutoExploreController() { }

    /// <summary>DI ctor — used on first load from a save with no saved subscription.</summary>
    public ShipAutoExploreController(
        TravelingFleetManager fleetManager,
        WorldMapManager mapManager,
        ISimLoopEvents simLoopEvents) {

        LateInit(fleetManager, mapManager, subscribeToEvent: true, sim: simLoopEvents);
        Log.Info("ShipAutoExplore: Controller constructed");
    }

    // ── Initialization ────────────────────────────────────────────────────────

    internal void LateInit(
        TravelingFleetManager fleetManager,
        WorldMapManager mapManager,
        bool subscribeToEvent,
        ISimLoopEvents? sim = null) {

        if (_isInitialized) return;
        _isInitialized = true;

        _fleetManager = fleetManager;
        _mapManager = mapManager;
        ShipAutoExploreShipyardStatus.Bind(fleetManager);

        _battleFleetGetScore = typeof(BattleFleet).GetMethod(
            "GetBattleScore", BindingFlags.Public | BindingFlags.Instance);
        _canGetEnemyScore = _battleFleetGetScore != null;

        LogHealthReport();

        if (ShipAutoExploreMod.Instance != null)
            ShipAutoExploreMod.Instance.JsonConfig.OnValueChanged += onConfigChanged;

        if (subscribeToEvent && sim != null)
            sim.Update.Add(this, onSimUpdate);
    }

    // ── Sim update ────────────────────────────────────────────────────────────

    private void onSimUpdate() {
        if (!_isInitialized) return;
        ShipAutoExploreModSettingsTab.TickShipyardStatusDisplay();
        if (!_fleetManager!.HasFleet) return;
        if (!IsEnabled) return;

        var ship = _fleetManager.TravelingFleet;

        // Branch 1: ship parked at a non-home location with no path queued.
        // Vanilla logic only sends ship home if there's nothing left to explore;
        // if there are remaining unexplored nodes it sets m_didFindNextValidLocation
        // and waits for player input. We force a return home so the cycle continues.
        if (ship.IsIdleInWorld) {
            if (_returnHomeCooldown > 0) {
                _returnHomeCooldown--;
                return;
            }
            TryDispatchHome(ship);
            _returnHomeCooldown = SCAN_COOLDOWN_TICKS;
            return;
        }
        _returnHomeCooldown = 0;

        // Branch 2: ship settled at home dock, ready for a new exploration.
        if (!isSettledAtHomeDock(ship)) {
            logShipyardWaitIfApplicable(ship);
            _scanCooldown = 0;
            _diagnosticsLogged = false;
            _lastScanSignature = null;
            return;
        }
        _lastShipyardWaitSignature = null;

        if (_scanCooldown > 0) {
            _scanCooldown--;
            return;
        }

        bool firstScanThisSettledPeriod = !_diagnosticsLogged;
        if (firstScanThisSettledPeriod) {
            _diagnosticsLogged = true;
            Log.Info($"ShipAutoExplore: Ship settled at home — fuel={ship.FuelQuantity.Value}/{ship.FuelBuffer.Capacity.Value}, " +
                     $"hp={ship.CurrentHp}/{ship.MaxHp}, cargo={ship.Cargo.Count}");
        }

        TryDispatch(ship, verbose: firstScanThisSettledPeriod);
        // Always set cooldown — on success, ship leaves dock and IsSettledAtHomeDock
        // becomes false, so this counter is irrelevant. On failure, this throttles the
        // next scan (e.g. while waiting for the dock to finish unloading or refueling).
        _scanCooldown = SCAN_COOLDOWN_TICKS;
    }

    // ── Config change handler ────────────────────────────────────────────────

    private void onConfigChanged(string paramName) {
        _scanCooldown = 0;
        _returnHomeCooldown = 0;
        _diagnosticsLogged = false;
        _lastScanSignature = null;
        _lastShipyardWaitSignature = null;
    }

    // ── State checks ─────────────────────────────────────────────────────────

    /// <summary>
    /// True only when the ship is fully ready for a new exploration: docked at home,
    /// cargo unloaded, repaired, refuelled, no active world-map path or battle.
    /// CanRequestLocationVisit covers the per-trip "can I make this trip" gates;
    /// these settling checks ensure we don't yank the ship away mid-dock-interaction.
    /// </summary>
    private static bool isSettledAtHomeDock(BattleShip ship) {
        if (!ship.IsAtHomeCell) return false;
        if (!ship.IsDocked) return false;
        if (ship.HasWorldMapPath) return false;
        if (ship.InBattle) return false;
        if (!ship.CanOperate) return false;       // covers crew, MinOperableHp, dock not repairing/modifying
        if (ship.NeedsRepair) return false;       // wait for HP fully topped up
        bool waitForEmptyCargo = !(ShipAutoExploreMod.Instance?.DepartWithCargo ?? false);
        if (waitForEmptyCargo && ship.Cargo.Count > 0) return false;
        if (ShipAutoExploreShipyardStatus.IsBlockingDispatch(ship)) return false;
        int fuelThreshold = ShipAutoExploreMod.Instance?.MinFuelPercentBeforeDepart ?? 95;
        long curFuel = ship.FuelQuantity.Value;
        long capFuel = ship.FuelBuffer.Capacity.Value;
        if (capFuel > 0 && curFuel * 100 < capFuel * fuelThreshold) return false;
        return true;
    }

    private void logShipyardWaitIfApplicable(BattleShip ship) {
        if (!ship.IsAtHomeCell || !ship.IsDocked || ship.HasWorldMapPath) return;
        if (!ShipAutoExploreShipyardStatus.IsBlockingDispatch(ship)) return;
        Shipyard? dock = ship.AssignedDock.ValueOrNull;
        if (dock == null) return;
        long stored = dock.TotalStoredQuantity.Value;
        long cap = dock.Prototype.CargoCapacity.Value;
        int maxFill = ShipAutoExploreMod.Instance?.MaxShipyardFillPercentBeforeDepart ?? 100;
        string signature = $"stored={stored},cap={cap},maxFill={maxFill}";
        if (signature == _lastShipyardWaitSignature) return;
        _lastShipyardWaitSignature = signature;
        Log.Info($"ShipAutoExplore: Waiting for shipyard storage — {stored}/{cap} " +
                 $"(limit {maxFill}% before depart). Adjust in Mod Settings (Alt+M) or clear shipyard cargo.");
    }

    // ── Return-home dispatch ──────────────────────────────────────────────────

    private void TryDispatchHome(BattleShip ship) {
        var homeId = _mapManager!.Map.HomeLocation.Id;
        try {
            ((IAction<GoToLocationCmd>)_fleetManager!)
                .Invoke(new GoToLocationCmd(homeId, LocationVisitReason.General));
            Log.Info($"ShipAutoExplore: Ship parked at non-home location — issued return home.");
        } catch (Exception ex) {
            Log.Warning($"ShipAutoExplore: Return-home dispatch failed: {ex.Message}");
        }
    }

    // ── Exploration dispatch ──────────────────────────────────────────────────

    /// <param name="verbose">
    /// True for the first scan of a settled period (always logs). False for follow-up
    /// scans during the same settled period — those only log when the result changes,
    /// or on a successful dispatch / unexpected error.
    /// </param>
    private void TryDispatch(BattleShip ship, bool verbose) {
        var mod = ShipAutoExploreMod.Instance;
        int minMargin = mod?.MinBattleScoreMargin ?? 10;
        int shipScore = ship.FleetEntity.GetBattleScore();

        WorldMapLocation? best = null;
        int bestDist = int.MaxValue;
        int totalLocations = 0, notExplored = 0, weaponBlocked = 0, scoreBlocked = 0,
            visitBlocked = 0, pathBlocked = 0;
        bool shipHasNoUsableWeapon = ship.FleetEntity.HasNoUsableWeapon;

        foreach (var loc in _mapManager!.Map.Locations) {
            totalLocations++;
            if (loc.State != WorldMapLocationState.NotExplored) continue;
            notExplored++;

            var enemy = loc.Enemy.ValueOrNull;
            // Only skip when the enemy is revealed (radar / prior intel) — unexplored nodes
            // may have hidden Enemy data; let the game accept or reject via CanRequestLocationVisit.
            if (enemy != null && loc.IsEnemyKnown && shipHasNoUsableWeapon) {
                weaponBlocked++;
                continue;
            }

            if (enemy != null && loc.IsEnemyKnown && _canGetEnemyScore) {
                try {
                    int enemyScore = (int)_battleFleetGetScore!.Invoke(enemy, null)!;
                    if (shipScore < enemyScore + minMargin) { scoreBlocked++; continue; }
                } catch (Exception ex) {
                    Log.Warning($"ShipAutoExplore: GetBattleScore() threw: {ex.Message}");
                }
            }

            var visitResult = _fleetManager!.CanRequestLocationVisit(loc);
            if (visitResult != TravelingFleetManager.LocationVisitCheckResult.Ok) {
                visitBlocked++;
                continue;
            }

            if (!_fleetManager.ComputeRoundtripPathAndCosts(loc.Id, out int dist, out _, out _)) {
                pathBlocked++;
                continue;
            }

            if (dist < bestDist) { bestDist = dist; best = loc; }
        }

        // Build a fingerprint of this scan's outcome for de-duplication.
        // Including shipScore so an upgrade visibly logs even if blocker counts match.
        string signature = $"score={shipScore},notExplored={notExplored},weaponBlocked={weaponBlocked}," +
                           $"scoreBlocked={scoreBlocked},visitBlocked={visitBlocked},pathBlocked={pathBlocked}," +
                           $"viable={best?.Name ?? "none"}";

        if (best == null) {
            // Throttle: only log "no viable" lines when the signature changes.
            if (verbose || signature != _lastScanSignature) {
                Log.Info($"ShipAutoExplore: Scan — shipScore={shipScore}, notExplored={notExplored}, " +
                         $"weaponBlocked={weaponBlocked}, scoreBlocked={scoreBlocked}, visitBlocked={visitBlocked}, " +
                         $"pathBlocked={pathBlocked}, viable=none (will retry while toggle stays on)");
                _lastScanSignature = signature;
            }
            return;
        }

        try {
            ((IAction<GoToLocationCmd>)_fleetManager!)
                .Invoke(new GoToLocationCmd(best.Id, LocationVisitReason.General));
            Log.Info($"ShipAutoExplore: Dispatched to '{best.Name}' (shipScore={shipScore}, " +
                     $"roundtrip ~{bestDist} km, notExplored={notExplored}, weaponBlocked={weaponBlocked}, " +
                     $"scoreBlocked={scoreBlocked}, visitBlocked={visitBlocked}).");
            _lastScanSignature = null; // ship is leaving; reset for the next settled period
        } catch (Exception ex) {
            Log.Error($"ShipAutoExplore: Dispatch failed: {ex.Message}");
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static bool IsEnabled =>
        ShipAutoExploreMod.Instance?.AutoExploreEnabled ?? false;

    private static string ReadMaxVerifiedVersion() {
        try {
            var modDir = ShipAutoExploreMod.Instance?.Manifest.RootDirectoryPath;
            var dir = !string.IsNullOrEmpty(modDir)
                ? modDir
                : System.IO.Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            var text = File.ReadAllText(Path.Combine(dir!, "manifest.json"));
            const string key = "\"max_verified_game_version\"";
            int ki = text.IndexOf(key); if (ki < 0) return "unknown";
            int ci = text.IndexOf(':', ki + key.Length); if (ci < 0) return "unknown";
            int sq = text.IndexOf('"', ci + 1); int eq = text.IndexOf('"', sq + 1);
            if (sq < 0 || eq < 0) return "unknown";
            return text.Substring(sq + 1, eq - sq - 1);
        } catch { return "unknown"; }
    }

    private void LogHealthReport() {
        Log.Info("ShipAutoExplore: === Health Check ===");
        Log.Info($"ShipAutoExplore: Max verified game version: {ReadMaxVerifiedVersion()}");
        if (_canGetEnemyScore)
            Log.Info("ShipAutoExplore: All 1 reflection targets resolved — fully operational");
        else
            Log.Warning("ShipAutoExplore: GetBattleScore() not found — score gating disabled (fully optional)");
        Log.Info("ShipAutoExplore: ================================");
    }
}
