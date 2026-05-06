using System.IO;
using Mafi;
using Mafi.Collections;
using Mafi.Core;
using Mafi.Core.Game;
using Mafi.Core.Mods;
using Mafi.Core.Prototypes;
using Mafi.Core.Simulation;
using Mafi.Core.World;

namespace ShipAutoExplore;

/// <summary>
/// Mod entry point. Thin shell; all runtime logic lives in ShipAutoExploreController,
/// which is auto-registered via [GlobalDependency].
/// </summary>
public sealed class ShipAutoExploreMod : IMod {

    public string Name => "ShipAutoExplore";
    public int Version => 1;
    public bool IsUiOnly => false;

    public ModManifest Manifest { get; }
    public Option<IConfig> ModConfig => Option<IConfig>.None;
    public ModJsonConfig JsonConfig { get; }

    /// <summary>
    /// Static reference so <see cref="ShipAutoExploreController"/> can access
    /// <see cref="JsonConfig"/> without needing it in the DI graph.
    /// </summary>
    public static ShipAutoExploreMod? Instance { get; private set; }

    // ── Config helpers ────────────────────────────────────────────────────────
    /// <summary>Whether auto-explore is enabled. Read from Mod Settings / in-panel toggle.</summary>
    public bool AutoExploreEnabled => JsonConfig.GetBool("auto_explore_enabled");

    /// <summary>
    /// How much the ship's battle score must exceed an enemy's before the mod
    /// will dispatch there. Read from Mod Settings.
    /// </summary>
    public int MinBattleScoreMargin => JsonConfig.GetInt("min_battle_score_margin");

    public ShipAutoExploreMod(ModManifest manifest) {
        Manifest = manifest;
        JsonConfig = new ModJsonConfig(this);
        Instance = this;
        Log.Info("ShipAutoExplore: Constructed");
    }

    public void Initialize(DependencyResolver resolver, bool gameWasLoaded) {
        if (JsonConfig.IsEmpty) {
            // The game framework did not populate the schema (happens when the mod is first
            // added to a save that has no stored config data). Load it manually.
            string configPath = Path.Combine(Manifest.RootDirectoryPath, "config.json");
            if (File.Exists(configPath)) {
                if (ModJsonConfig.TryLoadFromFile(configPath, Manifest.Id, out ModJsonConfig loaded, out string errors)) {
                    JsonConfig.ReplaceWith(loaded);
                    Log.Info("ShipAutoExplore: Config schema loaded from config.json (first run on this save).");
                } else {
                    Log.Warning($"ShipAutoExplore: Failed to load config schema: {errors}");
                }
            } else {
                Log.Warning($"ShipAutoExplore: config.json not found at '{configPath}'.");
            }
        }

        // Repair zombie controller instances.
        //
        // ISimLoopEvents.Update is serialized: our controller subscription is saved.
        // On load, TryStartClassDeserialization creates a zombie (private ctor, null managers)
        // and registers it as the DI instance before InstantiateAllAndLock runs.
        // Initialize() is called after all game data is loaded and all DI types from the
        // save are restored — making it the right place to inject real managers into the zombie.
        // LateInit() is idempotent: it's a no-op when the DI-constructor already ran.
        var ctrl = resolver.Resolve<ShipAutoExploreController>();
        var fm   = resolver.Resolve<TravelingFleetManager>();
        var mm   = resolver.Resolve<WorldMapManager>();
        ctrl.LateInit(fm, mm, subscribeToEvent: false);
    }

    public void ChangeConfigs(Lyst<IConfig> configs) {
        configs.Add(JsonConfig);
    }

    public void RegisterPrototypes(ProtoRegistrator registrator) { }

    /// <summary>
    /// ShipAutoExploreController is registered automatically via its
    /// [GlobalDependency] attribute — no manual registration needed here.
    /// </summary>
    public void RegisterDependencies(DependencyResolverBuilder depBuilder,
        ProtosDb protosDb, bool wasLoaded) { }

    public void EarlyInit(DependencyResolver resolver) { }

    public void MigrateJsonConfig(VersionSlim savedVersion,
        Dict<string, object> savedValues) { }

    public void Dispose() {
        Instance = null;
    }
}
