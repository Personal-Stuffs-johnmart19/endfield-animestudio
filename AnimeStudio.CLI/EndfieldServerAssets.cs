#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AnimeStudio.CLI
{
    /// <summary>
    /// <c>export-server-assets</c>: writes the client data a LR-S style server reads, in that server's layout, from a
    /// published resources platform folder (<c>export-resources</c> output). Tables become
    /// <c>assets/tables/&lt;Table&gt;.json</c>: maps as <c>[{"Key": вЂ¦, "Value": вЂ¦}]</c> lists with the declared key type,
    /// <c>I18nText</c> as its English string, <c>float</c> fields as their shortest binary32 text. Configs become
    /// <c>assets/configs/&lt;Name&gt;.json</c> from the MemoryPack JSON they are built from. Types come from the table
    /// schemas the export carries, not from the values.
    /// </summary>
    internal static partial class EndfieldServerAssets
    {
        internal const string Command = "export-server-assets";
        internal const string TablesFolder = "assets/tables";
        internal const string ConfigsFolder = "assets/configs";

        /// <summary>Server configs this command builds and the JSON data they come from (paths under files/JsonData/Data/Json).</summary>
        internal static readonly IReadOnlyDictionary<string, string> Configs = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [EndfieldCommonSkillConfig.FileName] = "The Character dictionary in the authored CommonSkillConfig ScriptableObject",
            ["LevelConfigTable.json"] = "LevelConfig/*.json, keyed by m_id",
            ["MapMarkDataTable.json"] = "GameplayConfig/LevelMapMark.json",
            ["TeleportValidationDataTable.json"] = "GameplayConfig/*TeleportValidationDataTable.json, merged",
            ["WorldEntityRegistry.json"] = "GameplayConfig/WorldEntityRegistry.json",
            ["ValleyPressurePlate.json"] = "Valley IV crate plate and manual switch with their telescopic targets and mission gates",
            ["ValleyForklift.json"] = "Valley IV forklift actor and authored quest gate",
            ["MiasmaCheckpoints.json"] = "North Wuling safe-zone return poses and mission gate from the authored placements",
            ["WulingMiasmaRock.json"] = "North Wuling bomb-only Miasma rock and authored throw bounds",
            ["WulingWaterBridge.json"] = "Wuling water switch, its authored bridge target and the linked map state",
            ["EnemyPlacements.json"] = "LevelData/**/*.json and WorldEntityRegistry: placed enemy levels and initial create states",
            ["ButterflyTreasure.json"] = "Authored Guide Butterfly owner, spline, v1 spawn graph and treasure reward",
            ["WulingButterflyWaves.json"] = "Three authored Wuling Guide Butterfly owners, one-wave slots and v1 treasure chains",
            ["ValleyNidwyrmDrops.json"] = "Fixed physical Nidwyrm material drops, native interactive variant and regional rewards",
            ["ValleyEnemyStockBills.json"] = "Direct non-respawning Valley enemies and their fixed Stock Bill brackets",
            ["WulingEnemyStockBills.json"] = "Direct non-respawning Wuling enemies and their fixed Stock Bill brackets",
            ["ExplorationTrial.json"] = "First Exploration Level trial mission, dungeon, entrance, scripts and authored spawner groups",
            ["ExplorationTrialTwo.json"] = "Second Exploration Level trial mission, dungeon, entrance, scripts and authored spawner groups",
            ["ExplorationTrialThree.json"] = "Third Exploration Level trial mission, dungeon, entrance, scripts and authored spawner groups",
            ["ExplorationTrialFour.json"] = "Fourth Exploration Level trial, independent portal requirement and authored spawner groups",
            ["AuthorityLevelRewards.json"] = "Permanent Authority Level Rewards calendar, stages, thresholds and fixed rewards",
            ["NewplayerMissionRewards.json"] = "Permanent early story milestone claims and their fixed permits",
            ["AwakeningCheckin.json"] = "Permanent Awakening Sign-In days, fixed grants, and equipped starter weapon",
            ["InteractiveTemplates.json"] = "Interactive/InteractiveData/*.json: each template's (and variant's) saved properties",
            ["InteractiveRewards.json"] = "LevelData/**/*.json: reward_id and audited Valley IV and Wuling chest progression locks",
            ["DoodadHarvest.json"] = "Valley and Wuling placements, interactive variants, doodad groups and rewards: standalone ore clusters",
            ["MissionDefinitions.json"] = "MissionRuntimeAsset/*.json and *_meta.json: each mission's accept mode, rewards and quest graph",
            ["QuestArrivals.json"] = "MissionRuntimeAsset and MissionAreaTable: verified server-owned arrival areas",
            ["MissionGuideBindings.json"] = "MissionRuntimeAsset/*.json: guide actions on quest hooks and guide completion conditions",
            ["QuestGuideRoutes.json"] = "MissionRuntimeAsset and converted GuideRuntimeAsset objects: supported server-owned guide objectives",
            ["SnsDialogGraph.json"] = "SNS tables and MissionRuntimeAsset/*.json: dialog routes, choices and quest tracking IDs",
            ["ChapterSkipRoutes.json"] = "SkipChapter, Activity, TimeRange and mission data: gates, destination and facility grants",
            ["DialogIds.json"] = "GameplayConfig/DialogIdTable.json: dialog and dialog option ids and their numbers",
            ["DialogContracts.json"] = "DialogIdTable and story/dialogue-graphs.jsonl: finish and choice IDs, and pending submissions",
            ["EquipmentTurnInRoutes.json"] = "Story dialogue graphs, missions, SubmitItem and equipment: equipment payment routes",
            ["LevelScripts.json"] = "LevelData/**/*.json: each level script's level, type, stage count and property ids",
            ["LevelScriptVolumes.json"] = "LevelScriptData/**/*.json: trigger-volume slots and authored entry limits",
            ["ValleyPacPlacement.json"] = "Valley mission, script and factory data: Place PAC, the hub and its tier-one panel",
            ["ValleyRelayTutorial.json"] = "Valley mission, relay placement, wire rules and PAC power guides",
            ["RefiningTutorial.json"] = "Valley mission, NPC variants, rooted dialogue graphs, level scripts and guide landing validations",
            ["RefiningPlacement.json"] = "Valley mission, mission area and starter building tables: Refining Unit placement and power",
            ["RefiningProduction.json"] = "Refining Unit normal formula group, factory items and activity limits: solid production recipes",
            ["ValleyMaymay.json"] = "Valley quest, NPC dialogue, powder bill and bombable interactive data for Maymay's route",
            ["ValleySemyon.json"] = "Valley quests, NPC dialogue and local weapon shop catalog for Semyon's route",
            ["ValleyAndreHandoff.json"] = "Valley quest, leader trigger, paired story dialogues and basement remote communication",
            ["ValleyQinHandoff.json"] = "Valley comm station quest, leader trigger, Qin dialogue and validated landing",
            ["ValleyCommRepair.json"] = "Valley comm station lock boards, repair cutscene and terminal state properties",
            ["ValleyCommFinale.json"] = "Valley communications debrief, farewell and authored equipment guides",
            ["ValleyBridgeEncounter.json"] = "Valley bridge approach, fixed combat actors and aftermath gate",
            ["ValleyBridgeAftermath.json"] = "Valley bridge aftermath cutscenes, callbacks and authored teleport landing",
            ["ValleyBridgeWave.json"] = "Valley bridge four-enemy spawner wave and follow-up quest gate",
            ["ValleyBridgeReturn.json"] = "Valley bridge stage-three dialogue, validation and reconnect route",
            ["ValleyBridgeInspection.json"] = "Valley bridge switch inspection, repair bill identity and authored survey",
            ["ValleyBridgePower.json"] = "Valley bridge radio relay, Electric Nexus and pending power objectives",
            ["ValleyPassEntry.json"] = "Valley Pass scene boundary, authored leader volume and entry dialogue",
            ["MarbleReplay.json"] = "Marble rank I story gate, replay arena and opening trigger",
            ["TriaggelosReplay.json"] = "Triaggelos rank I portal, arena wall and script actor",
            ["NefarithReplay.json"] = "Nefarith rank I portal, guide and two-phase arena",
            ["CenturReplay.json"] = "Centur rank I portal, cutscene and encounter",
            ["OldDamEntry.json"] = "PC Old Dam character-guide prerequisite and walking boundary",
            ["ValleyPassRoad.json"] = "Valley Pass road encounters, shelter and Valley Camp outpost travel",
            ["ValleyCampBriefing.json"] = "Valley Camp briefing leader volumes, dialogue and seven fixed enemy placements",
            ["ValleySubPac.json"] = "Valley Sub-PAC beacon, reveal and bounded local tutorial deployment",
            ["ValleyDepotNode.json"] = "Valley Depot Node Operations prices, quest objectives and Bonnie performances",
            ["ValleyResourceDungeon.json"] = "Valley EXP dungeon story objectives, arena, stage gates and waves",
            ["WulingEntry.json"] = "Dijiang Pelica and Wuling landing leader volumes, dialogues, and first-entry mission",
            ["WulingPacPlacement.json"] = "Wuling main hub marker, factory plot, footprint and power data",
            ["WulingSubPacPlacement.json"] = "Qingbo Stockade Sub-PAC beacon, commissioning condition and plot",
            ["FactoryPowerTechnology.json"] = "AIC Plan power conditions and Thermal Bank technology prerequisites",
            ["PrologueBattlefield.json"] = "Cold Start battlefield enter volumes, owned spawners, cannon sequence, and native clear condition",
            ["PrologueBattlefieldApproach.json"] = "Cold Start lea and Travel Pole approach to the battlefield",
            ["ValleyRopeApproach.json"] = "Valley rope, base arrival and terminal contracts",
            ["ValleyRopeObservation.json"] = "Valley base observation camera approaches and callbacks",
            ["ValleyStagger.json"] = "Valley stagger lesson fixed actor, authored stages and callbacks",
            ["ValleyCombo.json"] = "Valley combo guide callbacks and exact training enemy",
            ["ValleyOpeningApproach.json"] = "Valley opening one-shot approach and stagger-area arrival",
            ["ValleySecondWave.json"] = "Second Valley IV Aggeloi spawner, approach box and rope prerequisite",
            ["ValleyOpeningFight.json"] = "First Valley IV Aggeloi task, authored placements and client-only guides",
            ["ValleyOpening.json"] = "Valley IV entry presentation, authored leader volume and Aggeloi actors",
            ["PrologueHandoff.json"] = "Cold Start terminal action and authored Dijiang arrival",
            ["MarkerStonePortal.json"] = "Marker Stone's authored seamless portal trigger and destination",
            ["PrologueCombat.json"] = "Cold Start first combat arena, camera, wave, and post-fight objective",
            ["PrologueEreignisApproach.json"] = "Cold Start post-battlefield story callbacks and final walking sphere",
            ["PrologueSkills.json"] = "Cold Start Battle Skill and Ultimate tutorial volumes, guides, walls, and spawners",
            ["PrologueTravel.json"] = "Cold Start debris volumes, movement tutorials, and the first two Travel Pole routes",
            ["FarmingLessons.json"] = "MissionRuntimeAsset, MissionAreaTable and factory regions: farming objectives proven by placed soil and backpack stock",
            ["FactoryPlots.json"] = "Authored open-world factory regions, hub requirements and bounds by tier",
            ["FactoryGasMines.json"] = "Authored gas mining points and their factory coordinates",
            ["PipesAndFluids.json"] = "Pipes and Fluids Blackbox admission, stock, objectives and material drops",
            ["FactoryLiquidBodies.json"] = "Authored liquid bodies, factory chapter layers, capacities and bounds",
            ["ValleyBppcGate.json"] = "Valley mission, interactive placements and templates, world registry and item turn-in tables: BPPC gate",
            ["ValleyBppcArrival.json"] = "Valley mission, leader trigger, rooted dialogue and level script travel: BPPC arrival",
            ["ValleyBppcInvestigation.json"] = "Valley mission and level scripts: BPPC movement checkpoints and separate Landbreaker objective",
            ["ValleyBppcCombat.json"] = "Valley level script and spawner config: BPPC Landbreaker entry, wave and completion",
            ["ValleyBppcCrew.json"] = "Valley mission, level scripts and rooted dialogue: BPPC crew travel, exit triggers and ambush actors",
            ["NpcProxyDefinitions.json"] = "GameplayConfig/NpcProxy{,ExData}Table.json: proxy numbers, placements and ordered dialogue variants",
        };

        internal const string Help = """
            Usage: AnimeStudio.CLI.exe export-server-assets <PLATFORM_FOLDER> -o <SERVER_REPOSITORY> [OPTIONS]

            Write the client tables and configs a LR-S style server reads, in its layout, from a resources platform
            folder written by export-resources (for example endfield-resources/pc):
              assets/tables/<Table>.json    a config table; maps as [{"Key": ..., "Value": ...}] lists (declared key
                                            type), I18nText as English text, float fields as shortest binary32 text
              assets/configs/<Name>.json    LevelConfigTable (LevelConfig/*), MapMarkDataTable (LevelMapMark),
                                            TeleportValidationDataTable (all *TeleportValidationDataTable files
                                            merged), WorldEntityRegistry, EnemyPlacements (placed enemy levels and create states),
                                            InteractiveTemplates (each interactive
                                            template's and variant's saved properties: name, id, type, default),
                                            InteractiveRewards (each placed interactive's reward_id, from LevelData),
                                            DoodadHarvest (standalone Valley and Wuling ore clusters, rewards and quest gates),
                                            MissionDefinitions (each mission's accept mode and level, rewards, main
                                            path and quests with predecessors and objectives), QuestArrivals (server-owned arrival areas), DialogIds (dialog and
                                            dialog option numbers, from DialogIdTable), DialogContracts (authored
                                            finishes, choices and submission references), EquipmentTurnInRoutes
                                            (equipment payments, NPC slots and quest objectives), LevelScripts (each level
                                            script's level, type, stage count and property ids), LevelScriptVolumes
                                            (trigger-volume slots and entry limits), ValleyPacPlacement
                                            (story prompt, hub and tier-one panel), ValleyRelayTutorial (start of power transmission),
                                            RefiningTutorial (Andre's dialogue, ore requirement and travel callbacks), RefiningPlacement
                                            (Refining Unit and Electric Pylon placement), RefiningProduction (normal solid recipes),
                                            ValleyMaymay (Maymay's dialogue, powder turn-in and bombable rocks),
                                            ValleySemyon (Semyon's dialogue and local weapon shop goods),
                                            ValleyAndreHandoff (Andre's basement trigger and paired dialogue finishes),
                                            ValleyQinHandoff (comm station trigger, Qin dialogue and validated travel),
                                            ValleyCommRepair (comm station repair boards and cutscene),
                                            ValleyCommFinale (communications debrief, farewell and equipment guides),
                                            ValleyBridgeEncounter (bridge approach, fixed combat and aftermath gate),
                                            ValleyBridgeAftermath (bridge stage-two sequence and teleport landing),
                                            ValleyRopeApproach (Valley rope, base arrivals and terminal),
                                            ValleyRopeObservation (both early Valley observation routes),
                                            ValleyStagger (Valley stagger lesson actor and task),
                                            ValleyOpeningApproach (early Valley approach callback and stagger-area arrival),
                                            ValleySecondWave (early Valley Aggeloi reinforcements and rope quest prerequisite),
                                            ValleyBridgeWave (bridge spawner wave and follow-up quest gate),
                                            ValleyBridgeReturn (bridge dialogue and validated stage-three travel),
                                            ValleyBridgeInspection (bridge switch inspection, repair bill, repair objective and survey),
                                            ValleyPassEntry (Valley Pass boundary and entry dialogue),
                                            MarbleReplay (Marble rank I story gate and replay arena),
                                            TriaggelosReplay (Triaggelos rank I arena and wall),
                                            NefarithReplay (Nefarith rank I guide and arena),
                                            CenturReplay (Centur rank I portal and encounter),
                                            OldDamEntry (Old Dam prerequisite and authored walking boundary),
                                            ValleyPassRoad (Valley Pass road encounters, shelter and Valley Camp outpost),
                                            ValleyCampBriefing (Valley Camp leader briefing and fixed battle),
                                            ValleySubPac (Sub-PAC beacon, cinematic and local deployment),
                                            ValleyBridgePower (bridge radio relay, Electric Nexus and pending power objectives),
                                            ValleyBppcGate (repair and switch actors, quest objectives and item turn-in),
                                            ValleyBppcArrival (leader trigger, dialogue choices and travel callbacks),
                                            ValleyBppcInvestigation (movement checkpoint callbacks and Landbreaker objective),
                                            ValleyBppcCombat (Landbreaker entry, authored wave and completion callback),
                                            ValleyBppcCrew (crew travel, exit trigger and two ambush actor sets),
                                            NpcProxyDefinitions
                                            (proxy IDs, optional placements and dialogue variants), MissionGuideBindings
                                            (quest guide hooks and completion conditions), SnsDialogGraph (SNS
                                            routes and mission tracking), ChapterSkipRoutes (activity gates, mission
                                            destinations and facility grants), and any table
                                            whose root is one bean (ActivityConst, GlobalConst, ...)
            Every table and config already in the server's folders is rewritten from this release, and so is every
            one the server's code declares (a "<Name>.json" in gamesv/src/Assets.zig or gamesv/src/Assets/**/*.zig:
            under Assets/Tables a table, elsewhere a config), so adding a table to the server is adding its Zig file.
            Other files are left alone and listed.

            Options:
              -o, --output <SERVER_REPOSITORY>   Server repository root (required).
                  --table <NAME>                 Also write this table (repeatable), for example CharGrowthTable.
                  --config <NAME>                Also write this config (repeatable), for example LevelConfigTable.
                  --guide-assets <FOLDER>        Converted guide JSON for QuestGuideRoutes, ValleyRelayTutorial and ValleyCommFinale.
                                                 Defaults to the guides directory in the platform folder.
                  --no-declared                  Don't add the tables and configs the server's code declares.
                  --check                        After writing, check every field a declared struct requires (a
                                                 top-level field without a default in a file with
                                                 `pub const file = "<Name>.json";`) is in every row, and list the
                                                 written files no code reads. Exits with 1 when a field is missing.
            """;

        internal sealed record Result(IReadOnlyList<string> Tables, IReadOnlyList<string> Configs, IReadOnlyList<string> Kept, IReadOnlyList<string> Added);

        /// <summary>A table or config the server's code names, and the fields its root struct requires (when it has one).</summary>
        internal sealed record Declaration(string Name, bool IsConfig, IReadOnlyList<string> Fields);

        /// <summary>Missing required fields (or files) and written files no code reads.</summary>
        internal sealed record CheckReport(IReadOnlyList<string> Problems, IReadOnlyList<string> Unread);

        public static int Run(string[] args)
        {
            string? source = null, server = null, guideAssets = null;
            var tables = new List<string>();
            var configs = new List<string>();
            bool declared = true, check = false;
            for (var i = 1; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "-o":
                    case "--output":
                        server = Next(args, ref i);
                        break;
                    case "--table":
                        tables.Add(Next(args, ref i));
                        break;
                    case "--config":
                        configs.Add(Next(args, ref i));
                        break;
                    case "--guide-assets":
                        guideAssets = Next(args, ref i);
                        break;
                    case "--no-declared":
                        declared = false;
                        break;
                    case "--check":
                        check = true;
                        break;
                    default:
                        if (args[i].StartsWith('-') || source != null)
                            throw new ArgumentException($"Unexpected argument '{args[i]}'. See export-server-assets --help.");
                        source = args[i];
                        break;
                }
            }
            if (source == null || server == null)
                throw new ArgumentException("export-server-assets needs a platform folder and -o <SERVER_REPOSITORY>.");

            var result = Export(source, server, tables, configs, declared, guideAssets);
            if (result.Added.Count != 0)
                Console.WriteLine($"Added {result.Added.Count} the server declares: {string.Join(", ", result.Added)}");
            Console.WriteLine($"Wrote {result.Tables.Count} tables to {TablesFolder}: {string.Join(", ", result.Tables)}");
            Console.WriteLine($"Wrote {result.Configs.Count} configs to {ConfigsFolder}: {string.Join(", ", result.Configs)}");
            foreach (var kept in result.Kept)
                Console.WriteLine($"Kept {kept}: no AnimeStudio source for it in this export.");
            if (!check)
                return 0;

            var report = Check(server);
            foreach (var unread in report.Unread)
                Console.WriteLine($"Unread {unread}: no code in gamesv/src/Assets names it.");
            foreach (var problem in report.Problems)
                Console.WriteLine($"Missing {problem}");
            Console.WriteLine(report.Problems.Count == 0 ? "Check: every declared field is present." : $"Check: {report.Problems.Count} problems.");
            return report.Problems.Count == 0 ? 0 : 1;
        }

        private static string Next(string[] args, ref int i)
        {
            if (i + 1 >= args.Length)
                throw new ArgumentException($"{args[i]} needs a value.");
            return args[++i];
        }

        internal static Result Export(string platform, string server, IEnumerable<string> extraTables, IEnumerable<string> extraConfigs,
            bool declared = true, string? guideAssets = null)
        {
            var tableDir = Path.Combine(platform, "files", "Table", "Table");
            var schemaDir = Path.Combine(platform, "tables", "schemas");
            var jsonDir = Path.Combine(platform, "files", "JsonData", "Data", "Json");
            if (!Directory.Exists(tableDir) || !Directory.Exists(schemaDir))
                throw new DirectoryNotFoundException($"{platform} is not an export-resources platform folder (files/Table/Table and tables/schemas are needed).");

            var tablesOut = Path.Combine(server, TablesFolder);
            var configsOut = Path.Combine(server, ConfigsFolder);
            var declarations = declared ? Declarations(server) : Array.Empty<Declaration>();
            var listedTables = Listed(tablesOut).ToHashSet(StringComparer.Ordinal);
            var listedConfigs = Listed(configsOut).ToHashSet(StringComparer.Ordinal);
            var declaredTables = declarations.Where(d => !d.IsConfig).Select(d => d.Name);
            var declaredConfigs = declarations.Where(d => d.IsConfig).Select(d => d.Name);
            var tableNames = listedTables.Concat(extraTables.Select(Bare)).Concat(declaredTables).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var configNames = listedConfigs.Concat(extraConfigs.Select(Bare)).Concat(declaredConfigs).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var added = declarations.Select(d => d.Name).Where(n => !listedTables.Contains(n) && !listedConfigs.Contains(n)).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal).ToList();
            var kept = configNames.Where(n => !HasRecipe(tableDir, schemaDir, n)).Select(n => $"{ConfigsFolder}/{n}.json").ToList();
            configNames.RemoveAll(n => !HasRecipe(tableDir, schemaDir, n));

            var text = new Lazy<IReadOnlyDictionary<string, string>>(() => English(tableDir));
            var outputs = new List<(string Path, JToken Value, int Indent)>();
            foreach (var name in tableNames)
                outputs.Add((Path.Combine(tablesOut, name + ".json"), Table(tableDir, schemaDir, name, text), 2));
            foreach (var name in configNames)
            {
                var guideFolder = guideAssets ?? Path.Combine(platform, "guides");
                var value = name switch
                {
                    "CommonSkillConfig" => EndfieldCommonSkillConfig.Runtime(platform),
                    "QuestGuideRoutes" => QuestGuideRoutes(Path.Combine(jsonDir, "MissionRuntimeAsset"), guideFolder),
                    "ValleyRelayTutorial" => ValleyRelayTutorial(jsonDir, tableDir, guideFolder),
                    "ValleySubPac" => ValleySubPac(tableDir, jsonDir, Path.Combine(platform, "story"), guideFolder),
                    "ValleyResourceDungeon" => ValleyResourceDungeon(tableDir, jsonDir),
                    "WulingPacPlacement" => WulingPacPlacement(tableDir, jsonDir),
                    "WulingSubPacPlacement" => WulingSubPacPlacement(tableDir, jsonDir),
                    "FactoryPowerTechnology" => FactoryPowerTechnology(tableDir, jsonDir),
                    "PrologueBattlefield" => PrologueBattlefield(tableDir, jsonDir),
                    "PrologueBattlefieldApproach" => PrologueBattlefieldApproach(jsonDir),
                    "PrologueCombat" => PrologueCombat(tableDir, jsonDir),
                    "PrologueEreignisApproach" => PrologueEreignisApproach(jsonDir),
                    "PrologueSkills" => PrologueSkills(tableDir, jsonDir),
                    "ValleyRopeApproach" => ValleyRopeApproach(jsonDir),
                    "ValleyRopeObservation" => ValleyRopeObservation(jsonDir),
                    "ValleyStagger" => ValleyStagger(jsonDir),
                    "ValleyCombo" => ValleyCombo(jsonDir),
                    "ValleyOpeningApproach" => ValleyOpeningApproach(jsonDir),
                    "ValleySecondWave" => ValleySecondWave(jsonDir),
                    "ValleyOpeningFight" => ValleyOpeningFight(jsonDir, guideFolder),
                    "ValleyOpening" => ValleyOpening(jsonDir),
                    "PrologueHandoff" => PrologueHandoff(jsonDir, Path.Combine(platform, "story")),
                    "MarkerStonePortal" => MarkerStonePortal(jsonDir),
                    "PrologueTravel" => PrologueTravel(jsonDir),
                    "FarmingLessons" => FarmingLessons(tableDir, jsonDir, Path.Combine(platform, "story")),
                    "FactoryPlots" => FactoryPlots(tableDir, jsonDir),
                    "FactoryGasMines" => FactoryGasMines(tableDir, jsonDir),
                    "PipesAndFluids" => PipesAndFluids(tableDir, jsonDir),
                    "FactoryLiquidBodies" => FactoryLiquidBodies(tableDir, jsonDir),
                    "ValleyCommFinale" => ValleyCommFinale(jsonDir, Path.Combine(platform, "story"), guideFolder, Console.WriteLine),
                    _ => Config(tableDir, schemaDir, jsonDir, Path.Combine(platform, "story"), name, text),
                };
                outputs.Add((Path.Combine(configsOut, name + ".json"), value, 2));
            }

            // Everything is converted before the first file is replaced, so a failure leaves the server unchanged.
            Directory.CreateDirectory(tablesOut);
            Directory.CreateDirectory(configsOut);
            foreach (var (path, value, indent) in outputs)
                File.WriteAllText(path, Serialize(value, indent), new UTF8Encoding(false));
            return new Result(tableNames, configNames, kept, added);
        }

        private static readonly Regex JsonName = new("\"([A-Za-z0-9_]+)\\.json\"", RegexOptions.CultureInvariant);
        private static readonly Regex RootFile = new("^pub const file = \"([A-Za-z0-9_]+)\\.json\";", RegexOptions.Multiline | RegexOptions.CultureInvariant);
        private static readonly Regex RootField = new("^([A-Za-z_][A-Za-z0-9_]*):([^\\n]*)$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

        /// <summary>
        /// The tables and configs the server's code names: every <c>"&lt;Name&gt;.json"</c> in <c>gamesv/src/Assets.zig</c> and
        /// <c>gamesv/src/Assets/**/*.zig</c> (under <c>Assets/Tables</c> a table, elsewhere a config). A file whose root is the
        /// struct of a file (<c>pub const file = "вЂ¦";</c> at the start of a line) also gives the top-level fields without a
        /// default, which <c>std.json</c> requires in every row.
        /// </summary>
        internal static IReadOnlyList<Declaration> Declarations(string server)
        {
            var source = Path.Combine(server, "gamesv", "src");
            var folder = Path.Combine(source, "Assets");
            var files = new List<string>();
            if (File.Exists(Path.Combine(source, "Assets.zig")))
                files.Add(Path.Combine(source, "Assets.zig"));
            if (Directory.Exists(folder))
                files.AddRange(Directory.EnumerateFiles(folder, "*.zig", SearchOption.AllDirectories));

            var found = new Dictionary<string, Declaration>(StringComparer.Ordinal);
            foreach (var file in files.OrderBy(f => f, StringComparer.Ordinal))
            {
                var text = File.ReadAllText(file).Replace("\r\n", "\n");
                var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                var isTable = relative == "Tables.zig" || relative.StartsWith("Tables/", StringComparison.Ordinal);
                var root = RootFile.Match(text);
                foreach (Match match in JsonName.Matches(text))
                {
                    var name = match.Groups[1].Value;
                    var fields = root.Success && root.Groups[1].Value == name ? RequiredFields(text) : Array.Empty<string>();
                    if (found.TryGetValue(name, out var known))
                        found[name] = new Declaration(name, known.IsConfig && !isTable, known.Fields.Count >= fields.Count ? known.Fields : fields);
                    else
                        found[name] = new Declaration(name, !isTable, fields);
                }
            }
            return found.Values.OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
        }

        private static IReadOnlyList<string> RequiredFields(string text) => RootField.Matches(text)
            .Where(m => !m.Groups[2].Value.Contains('=') && !m.Groups[1].Value.Equals("test", StringComparison.Ordinal))
            .Select(m => m.Groups[1].Value)
            .ToList();

        /// <summary>Checks the written files against <see cref="Declarations"/>.</summary>
        internal static CheckReport Check(string server)
        {
            var declarations = Declarations(server);
            var problems = new List<string>();
            foreach (var declaration in declarations.Where(d => d.Fields.Count != 0))
            {
                var folder = declaration.IsConfig ? ConfigsFolder : TablesFolder;
                var path = Path.Combine(server, folder, declaration.Name + ".json");
                if (!File.Exists(path))
                {
                    problems.Add($"{folder}/{declaration.Name}.json: the file isn't written");
                    continue;
                }

                var root = Read(path);
                var rows = root is JArray list
                    ? list.OfType<JObject>().Select(row => row["Value"]).OfType<JObject>().ToList()
                    : root is JObject single ? new List<JObject> { single } : new List<JObject>();
                foreach (var field in declaration.Fields)
                {
                    var lacking = rows.Count(row => row[field] == null);
                    if (lacking != 0)
                        problems.Add($"{folder}/{declaration.Name}.json: '{field}' is missing from {lacking} of {rows.Count} rows");
                }
            }

            var names = declarations.Select(d => d.Name).ToHashSet(StringComparer.Ordinal);
            var unread = Listed(Path.Combine(server, TablesFolder)).Where(n => !names.Contains(n)).Select(n => $"{TablesFolder}/{n}.json")
                .Concat(Listed(Path.Combine(server, ConfigsFolder)).Where(n => !names.Contains(n)).Select(n => $"{ConfigsFolder}/{n}.json"))
                .OrderBy(n => n, StringComparer.Ordinal).ToList();
            return new CheckReport(problems, unread);
        }

        /// <summary>A config is built by a recipe of <see cref="Configs"/>, or is a table whose root is one bean (a <c>*Const</c>).</summary>
        private static bool HasRecipe(string tableDir, string schemaDir, string name)
        {
            if (Configs.ContainsKey(name + ".json"))
                return true;
            var schema = Path.Combine(schemaDir, name + ".json");
            return File.Exists(Path.Combine(tableDir, name + ".json")) && File.Exists(schema) && (string?)Read(schema)["root"]?["type"] == "bean";
        }

        private static IEnumerable<string> Listed(string folder) => Directory.Exists(folder)
            ? Directory.EnumerateFiles(folder, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)!)
            : Enumerable.Empty<string>();

        private static string Bare(string name) => name.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? name[..^5] : name;

        private static T Field<T>(JToken row, string name, JTokenType type, string source)
        {
            if (row is not JObject data || data[name] is not { } token || token.Type != type)
                throw new InvalidDataException($"{source}: expected {type} field {name}.");
            return token.Value<T>()!;
        }

        internal static string Serialize(JToken value, int indent)
        {
            var output = new StringWriter { NewLine = "\n" };
            using (var writer = new JsonTextWriter(output) { CloseOutput = false, Formatting = Formatting.Indented, Indentation = indent })
                value.WriteTo(writer);
            output.Write('\n');
            return output.ToString();
        }

        private static JToken Read(string path)
        {
            using var reader = new JsonTextReader(new StreamReader(path, Encoding.UTF8)) { DateParseHandling = DateParseHandling.None, FloatParseHandling = FloatParseHandling.Double };
            return JToken.ReadFrom(reader);
        }

        /// <summary>I18nTextTable_EN: text id -> English text.</summary>
        private static IReadOnlyDictionary<string, string> English(string tableDir)
        {
            var path = Path.Combine(tableDir, "I18nTextTable_EN.json");
            if (!File.Exists(path))
                throw new FileNotFoundException("I18nText fields need the English text table.", path);
            return ((JObject)Read(path)).Properties().ToDictionary(p => p.Name, p => (string?)p.Value ?? "", StringComparer.Ordinal);
        }

        internal static JToken Table(string tableDir, string schemaDir, string name, Lazy<IReadOnlyDictionary<string, string>> text)
        {
            var dataPath = Path.Combine(tableDir, name + ".json");
            var schemaPath = Path.Combine(schemaDir, name + ".json");
            if (!File.Exists(dataPath) || !File.Exists(schemaPath))
                throw new FileNotFoundException($"Table {name} is not in this export (needs files/Table/Table/{name}.json and tables/schemas/{name}.json).");
            var schema = new Schema((JObject)Read(schemaPath));
            var root = (JObject)schema.Json["root"]!;
            var data = Read(dataPath);
            return (string?)root["type"] == "map"
                ? schema.Convert(data, $"map<{(string)root["key"]!},{(string)root["value"]!}>", text, name)
                : schema.Convert(data, (string)root["value"]!, text, name);
        }

        private static JToken Config(string tableDir, string schemaDir, string jsonDir, string storyDir, string name, Lazy<IReadOnlyDictionary<string, string>> text)
        {
            switch (name)
            {
                case "LevelConfigTable":
                {
                    var levels = new SortedDictionary<string, JToken>(StringComparer.Ordinal);
                    foreach (var file in Directory.EnumerateFiles(Path.Combine(jsonDir, "LevelConfig"), "*.json"))
                    {
                        var level = Data(file);
                        var id = (string?)level["m_id"] ?? throw new InvalidDataException($"{file} has no m_id.");
                        if (!levels.TryAdd(id, level))
                            throw new InvalidDataException($"Level {id} is defined twice.");
                    }
                    return new JObject(levels.Select(l => new JProperty(l.Key, l.Value)));
                }
                case "MapMarkDataTable":
                    return Data(Path.Combine(jsonDir, "GameplayConfig", "LevelMapMark.json"));
                case "WorldEntityRegistry":
                    return Data(Path.Combine(jsonDir, "GameplayConfig", "WorldEntityRegistry.json"));
                case "ValleyPressurePlate":
                    return ValleyPressurePlate(jsonDir);
                case "ValleyForklift":
                    return ValleyForklift(jsonDir);
                case "MiasmaCheckpoints":
                    return MiasmaCheckpoints(jsonDir);
                case "WulingMiasmaRock":
                    return WulingMiasmaRock(jsonDir);
                case "WulingWaterBridge":
                    return WulingWaterBridge(jsonDir);
                case "EnemyPlacements":
                    return EnemyPlacements(jsonDir);
                case "ButterflyTreasure":
                    return ButterflyTreasure(tableDir, jsonDir);
                case "WulingButterflyWaves":
                    return WulingButterflyWaves(tableDir, jsonDir);
                case "ValleyNidwyrmDrops":
                    return ValleyNidwyrmDrops(tableDir, jsonDir);
                case "ValleyEnemyStockBills":
                    return ValleyEnemyStockBills(tableDir, jsonDir);
                case "WulingEnemyStockBills":
                    return WulingEnemyStockBills(tableDir, jsonDir);
                case "ExplorationTrial":
                    return ExplorationTrial(tableDir, jsonDir, 4);
                case "ExplorationTrialTwo":
                    return ExplorationTrial(tableDir, jsonDir, 5);
                case "ExplorationTrialThree":
                    return ExplorationTrial(tableDir, jsonDir, 6);
                case "ExplorationTrialFour":
                    return ExplorationTrial(tableDir, jsonDir, 7);
                case "AuthorityLevelRewards":
                    return AuthorityLevelRewards(tableDir);
                case "NewplayerMissionRewards":
                    return NewplayerMissionRewards(tableDir, jsonDir);
                case "AwakeningCheckin":
                    return AwakeningCheckin(tableDir);
                case "InteractiveTemplates":
                    return InteractiveTemplates(Path.Combine(jsonDir, "Interactive", "InteractiveData"));
                case "InteractiveRewards":
                    return InteractiveRewards(Path.Combine(jsonDir, "LevelData"));
                case "DoodadHarvest":
                    return DoodadHarvest(jsonDir, tableDir);
                case "MissionDefinitions":
                    return MissionDefinitions(Path.Combine(jsonDir, "MissionRuntimeAsset"));
                case "QuestArrivals":
                    return QuestArrivals(jsonDir);
                case "ValleyDepotNode":
                    return ValleyDepotNode(tableDir, jsonDir, storyDir);
                case "MissionGuideBindings":
                    return MissionGuideBindings(Path.Combine(jsonDir, "MissionRuntimeAsset"));
                case "SnsDialogGraph":
                    return SnsDialogGraph(tableDir, Path.Combine(jsonDir, "MissionRuntimeAsset"));
                case "ChapterSkipRoutes":
                    return ChapterSkipRoutes(tableDir, Path.Combine(jsonDir, "MissionRuntimeAsset"));
                case "LevelScripts":
                    return LevelScripts(Path.Combine(jsonDir, "LevelData"));
                case "LevelScriptVolumes":
                    return LevelScriptVolumes(Path.Combine(jsonDir, "LevelScriptData"));
                case "ValleyPacPlacement":
                    return ValleyPacPlacement(tableDir, jsonDir, storyDir);
                case "RefiningTutorial":
                    return RefiningTutorial(tableDir, jsonDir, storyDir);
                case "RefiningPlacement":
                    return RefiningPlacement(tableDir, jsonDir);
                case "RefiningProduction":
                    return RefiningProduction(tableDir, jsonDir, Console.WriteLine);
                case "ValleyMaymay":
                    return ValleyMaymay(tableDir, jsonDir, storyDir);
                case "ValleySemyon":
                    return ValleySemyon(tableDir, jsonDir, storyDir);
                case "ValleyAndreHandoff":
                    return ValleyAndreHandoff(tableDir, jsonDir, storyDir);
                case "WulingEntry":
                    return WulingEntry(jsonDir, tableDir, storyDir);
                case "ValleyQinHandoff":
                    return ValleyQinHandoff(jsonDir, storyDir);
                case "ValleyCommRepair":
                    return ValleyCommRepair(jsonDir);
                case "ValleyBridgeEncounter":
                    return ValleyBridgeEncounter(jsonDir);
                case "ValleyBridgeAftermath":
                    return ValleyBridgeAftermath(jsonDir);
                case "ValleyBridgeWave":
                    return ValleyBridgeWave(jsonDir);
                case "ValleyBridgeReturn":
                    return ValleyBridgeReturn(jsonDir, storyDir);
                case "ValleyBridgeInspection":
                    return ValleyBridgeInspection(tableDir, jsonDir, storyDir);
                case "MarbleReplay":
                    return MarbleReplay(tableDir, jsonDir);
                case "TriaggelosReplay":
                    return TriaggelosReplay(tableDir, jsonDir);
                case "NefarithReplay":
                    return NefarithReplay(tableDir, jsonDir);
                case "CenturReplay":
                    return CenturReplay(tableDir, jsonDir);
                case "OldDamEntry":
                    return OldDamEntry(tableDir, jsonDir, storyDir);
                case "ValleyPassEntry":
                    return ValleyPassEntry(jsonDir, storyDir);
                case "ValleyPassRoad":
                    return ValleyPassRoad(tableDir, jsonDir, storyDir);
                case "ValleyCampBriefing":
                    return ValleyCampBriefing(tableDir, jsonDir, storyDir);
                case "ValleyBridgePower":
                    return ValleyBridgePower(tableDir, jsonDir);
                case "ValleyBppcGate":
                    return ValleyBppcGate(tableDir, jsonDir);
                case "ValleyBppcArrival":
                    return ValleyBppcArrival(jsonDir, storyDir);
                case "ValleyBppcInvestigation":
                    return ValleyBppcInvestigation(jsonDir);
                case "ValleyBppcCombat":
                    return ValleyBppcCombat(jsonDir);
                case "ValleyBppcCrew":
                    return ValleyBppcCrew(jsonDir, storyDir);
                case "DialogIds":
                    return DialogIds(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"));
                case "DialogContracts":
                    return DialogContracts(Path.Combine(jsonDir, "GameplayConfig", "DialogIdTable.json"), storyDir);
                case "EquipmentTurnInRoutes":
                    return EquipmentTurnInRoutes(tableDir, jsonDir, storyDir);
                case "NpcProxyDefinitions":
                    return NpcProxyDefinitions(Path.Combine(jsonDir, "GameplayConfig"));
                case "TeleportValidationDataTable":
                {
                    var merged = new JObject();
                    foreach (var file in Directory.EnumerateFiles(Path.Combine(jsonDir, "GameplayConfig"), "*TeleportValidationDataTable.json").OrderBy(f => f, StringComparer.Ordinal))
                    {
                        foreach (var (id, entry) in Pairs(Data(file)["teleportValidationDatas"], file))
                        {
                            if (merged.ContainsKey(id))
                                throw new InvalidDataException($"Teleport validation {id} is defined twice ({Path.GetFileName(file)}).");
                            merged.Add(id, entry);
                        }
                    }
                    return new JObject(new JProperty("teleportValidationDatas", merged));
                }
                default:
                    return Table(tableDir, schemaDir, name, text);
            }
        }

        /// <summary>
        /// Every interactive template's saved properties (the state the server keeps per instance), keyed by template
        /// id, variants included with their base's properties: <c>{"id": {"saveProperties": [{"key", "id", "type",
        /// "default"}]}}</c>. <c>id</c> is the template's <c>propertyKeyToIdMap</c> entry, <c>type</c> the client's
        /// parameter type, <c>default</c> the first value's raw 64 bits.
        /// </summary>
        internal static JObject InteractiveTemplates(string dataDir)
        {
            var templates = new SortedDictionary<string, JToken>(StringComparer.Ordinal);
            var variants = new List<(string Id, JObject Template)>();
            foreach (var file in Directory.EnumerateFiles(dataDir, "*.json").OrderBy(f => f, StringComparer.Ordinal))
            {
                var data = Data(file);
                var id = (string?)data["id"] ?? throw new InvalidDataException($"{file} has no id.");
                var keyToId = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var (key, value) in Pairs(data["propertyKeyToIdMap"], file))
                    keyToId[key] = (int)value;

                var properties = new JArray();
                foreach (var property in (JArray?)data["saveProperties"] ?? new JArray())
                {
                    var key = (string)property["key"]!;
                    if (!keyToId.TryGetValue(key, out var number))
                        throw new InvalidDataException($"{file}: saved property {key} has no id.");
                    var values = (JArray?)property["value"]?["valueArray"];
                    properties.Add(new JObject(
                        new JProperty("key", key),
                        new JProperty("id", number),
                        new JProperty("type", (int)property["value"]!["type"]!),
                        new JProperty("default", values is { Count: > 0 } ? (long)values[0]["valueBit64"]! : 0L)));
                }

                var template = new JObject(new JProperty("saveProperties", properties));
                if (!templates.TryAdd(id, template))
                    throw new InvalidDataException($"Interactive template {id} is defined twice.");
                foreach (var variant in (JArray?)data["templateVariant"] ?? new JArray())
                {
                    if (variant is JArray { Count: 2 } pair && pair[0].Type == JTokenType.String)
                        variants.Add(((string)pair[0]!, template));
                }
            }
            // A template of its own wins over a variant of the same name.
            foreach (var (variantId, template) in variants)
                templates.TryAdd(variantId, template.DeepClone());
            return new JObject(templates.Select(t => new JProperty(t.Key, t.Value)));
        }

        /// <summary>
        /// The <c>reward_id</c> property of every interactive placed in the levels (treasure chests, collectibles),
        /// keyed by the instance's <c>levelLogicId</c>: <c>{"rewardIds": {"2100010036": "reward_eco_…"}}</c>. An
        /// instance placed twice must name the same reward. Audited direct gear and
        /// treasure chest cohorts retain their required quest or mission locks.
        /// </summary>
        internal static JObject InteractiveRewards(string levelDataDir)
        {
            var rewards = new SortedDictionary<ulong, string>();
            var questLocks = new SortedDictionary<ulong, JObject>();
            var missionLocks = new SortedDictionary<ulong, string>();
            var scriptActors = new HashSet<ulong>();
            var fixedGearLocks = new HashSet<ulong>();
            var jsonDir = Path.GetDirectoryName(Path.GetFullPath(levelDataDir))!;
            var missionDir = Path.Combine(jsonDir, "MissionRuntimeAsset");
            Dictionary<string, string>? missionPaths = null;
            var missionQuests = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            var directQuestScenes = new Dictionary<ulong, bool>();

            bool HasAuthoredQuest(string quest, out string owner)
            {
                var separator = quest.IndexOf("_q#", StringComparison.Ordinal);
                owner = separator > 0 ? quest[..separator] : "";
                if (owner.Length == 0 || !Directory.Exists(missionDir)) return false;
                if (!missionQuests.TryGetValue(owner, out var owned))
                {
                    missionPaths ??= MissionFiles(missionDir).ToDictionary(file => Path.GetFileNameWithoutExtension(file)!, StringComparer.Ordinal);
                    if (!missionPaths.TryGetValue(owner, out var file)) return false;
                    var authored = Data(file) as JObject;
                    var quests = authored?["questDic"];
                    if ((string?)authored?["missionId"] != owner || quests == null) return false;
                    owned = Pairs(quests, file).Select(pair => pair.Key).ToHashSet(StringComparer.Ordinal);
                    missionQuests.Add(owner, owned);
                }
                return owned.Contains(quest);
            }

            bool DirectQuestScene(string levelId, ulong scene)
            {
                if (!directQuestScenes.TryGetValue(scene, out var direct))
                {
                    var path = Path.Combine(jsonDir, "LevelConfig", levelId + ".json");
                    var config = File.Exists(path) ? Data(path) as JObject : null;
                    direct = (ulong?)config?["m_idNum"] == scene && (int?)config?["m_scope"] == 1 &&
                        (bool?)config?["m_isSeamless"] == true && (bool?)config?["m_isDimensionLevel"] == false;
                    directQuestScenes.Add(scene, direct);
                }
                return direct;
            }

            static bool ComparesCompleted(JToken? condition, string type) =>
                (string?)condition?["$type"] == type &&
                (int?)condition?["compareOperator"] == 0 && (int?)condition?["compareTarget"] == 3;
            static bool RequiresCompletedQuest(JToken? condition, string quest) =>
                ComparesCompleted(condition, "Beyond_Gameplay_SimpleConditionCheckQuestState") &&
                (string?)condition?["questId"] == quest;
            static bool AuditedMission(ulong scene, string? mission) => (scene, mission) is
                (2, "e1m4") or (3, "e1m9") or (28, "e2m8d5" or "e3m3") or
                (231, "e11m1" or "e11m8") or (233, "e7m1");
            static bool DirectPlacement(JToken interactive) =>
                (int?)interactive["createState"] == 0 && (ulong?)interactive["belongLevelScriptId"] == 0 &&
                (ulong?)interactive["dependencyGroupId"] == 0 && (bool?)interactive["isClientOnly"] == false;
            static bool OrdinaryTreasure(string? template) =>
                template is "int_trchest_common" or "int_trchest_common_normal" or "int_trchest_common_high" or "int_trchest_common_gorgeous";
            static JObject QuestLock(string mission, string quest) => new() { ["missionId"] = mission, ["questId"] = quest };
            foreach (var file in Directory.EnumerateFiles(levelDataDir, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var level = Data(file) as JObject ?? throw new InvalidDataException($"{file} is not a level.");
                var levelId = Path.GetFileName(Path.GetDirectoryName(file));
                var missionScene = levelId switch
                {
                    "map01_lv002" => 2UL,
                    "map01_lv003" => 3UL,
                    "map01_lv007" => 28UL,
                    "map02_lv008" => 231UL,
                    "map02_lv003" => 233UL,
                    _ => 0UL
                };
                var questGate = levelId switch
                {
                    "map01_lv001" => (Scene: 21UL, Mission: "e1m1", Quest: "e1m1_q#46"),
                    "map01_lv005" => (Scene: 34UL, Mission: "e2m1", Quest: "e2m1_q#3"),
                    "map01_lv006" => (Scene: 35UL, Mission: "e2m5d5", Quest: "e2m5d5_q#13"),
                    "map02_lv002" => (Scene: 228UL, Mission: "e5m3", Quest: "e5m3_q#3"),
                    "map02_lv008" => (Scene: 231UL, Mission: "e1m1", Quest: "e1m1_q#46"),
                    "map02_lv004" => (Scene: 234UL, Mission: "e8m1", Quest: "e8m1_q#2"),
                    "map02_lv009" => (Scene: 361UL, Mission: "c34m1", Quest: "c34m1_q#1"),
                    "map02_lv011" => (Scene: 422UL, Mission: "c40m1", Quest: "c40m1_q#1"),
                    _ => (Scene: 0UL, Mission: "", Quest: "")
                };
                var remainingQuestScene = levelId switch
                {
                    "map01_lv007" => 28UL,
                    "map02_lv001" => 101UL,
                    "map02_lv007" => 102UL,
                    "map02_lv008" => 231UL,
                    "map02_lv005" => 232UL,
                    "map02_lv006" => 250UL,
                    _ => 0UL
                };
                scriptActors.UnionWith(level.SelectTokens("$..refWorldEntityIdList[*]").Select(id => (ulong)id));
                foreach (var interactive in (JArray?)level["interactives"] ?? new JArray())
                {
                    foreach (var property in (JArray?)interactive["properties"] ?? new JArray())
                    {
                        if ((string?)property["key"] != "reward_id")
                            continue;
                        var values = (JArray?)property["value"]?["valueArray"];
                        var reward = values is { Count: 1 } ? (string?)values[0]["valueString"] : null;
                        var id = (ulong)interactive["levelLogicId"]!;
                        if (string.IsNullOrEmpty(reward))
                            throw new InvalidDataException($"{file}: interactive {id} has a reward_id that isn't one string.");
                        if (rewards.TryGetValue(id, out var known) && known != reward)
                            throw new InvalidDataException($"Interactive {id} names both {known} and {reward}.");
                        rewards[id] = reward;
                        var template = (string?)interactive["entityDataIdKey"];
                        var condition = interactive["progressLockCondition"];
                        if (id / 100_000_000 == 101 && template == "int_trchest_equip")
                        {
                            if (!RequiresCompletedQuest(condition, "e5m1_q#4") || !DirectPlacement(interactive))
                                throw new InvalidDataException($"{file}: the Wuling Core gear chest admission changed for actor {id}.");
                            questLocks[id] = QuestLock("e5m1", "e5m1_q#4");
                            fixedGearLocks.Add(id);
                        }
                        else if (OrdinaryTreasure(template) && DirectPlacement(interactive) && (bool?)interactive["isLocked"] == false)
                        {
                            if (questGate.Scene != 0 && id / 100_000_000 == questGate.Scene && RequiresCompletedQuest(condition, questGate.Quest))
                                questLocks[id] = QuestLock(questGate.Mission, questGate.Quest);
                            else if (missionScene != 0 && id / 100_000_000 == missionScene &&
                                ComparesCompleted(condition, "Beyond_Gameplay_SimpleConditionCheckMissionState") &&
                                (string?)condition?["missionId"] is { } mission && AuditedMission(missionScene, mission))
                                missionLocks[id] = mission;
                            else if (remainingQuestScene != 0 && id / 100_000_000 == remainingQuestScene &&
                                ComparesCompleted(condition, "Beyond_Gameplay_SimpleConditionCheckQuestState") &&
                                (string?)condition?["questId"] is { } quest && DirectQuestScene(levelId!, remainingQuestScene) &&
                                HasAuthoredQuest(quest, out var owner))
                                questLocks[id] = QuestLock(owner, quest);
                        }
                    }
                }
            }
            foreach (var actor in scriptActors)
            {
                if (!fixedGearLocks.Contains(actor))
                    questLocks.Remove(actor);
                missionLocks.Remove(actor);
            }
            string ActorKey(ulong actor) => actor.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return new JObject
            {
                ["rewardIds"] = new JObject(rewards.Select(row => new JProperty(ActorKey(row.Key), row.Value))),
                ["questLocks"] = new JObject(questLocks.Select(row => new JProperty(ActorKey(row.Key), row.Value))),
                ["missionLocks"] = new JObject(missionLocks.Select(row => new JProperty(ActorKey(row.Key), row.Value))),
            };
        }

        private const string ServerPlaceholder = "Beyond.Gameplay.GameConditionServerPlaceHolder, Gameplay.Beyond";

        /// <summary>
        /// Every mission of <c>MissionRuntimeAsset</c> (a <c>&lt;id&gt;.json</c> with its <c>&lt;id&gt;_meta.json</c>), keyed by
        /// mission id: <c>{"missions": {"a1m1": {"missionType", "acceptMode", "acceptLevelId", "levelId", "rewardId",
        /// "mainPathQuests", "quests": [{"id", "prev", "objectiveConditionNum", "rewardId", "objectives": [{"id",
        /// "target", "server", "subIds"}]}]}}}</c>. <c>acceptMode</c> is the meta's <c>MissionAcceptMode</c> number and
        /// <c>acceptLevelId</c> the level its accept trigger lives in, <c>acceptDialogId</c>
        /// and <c>acceptFinishId</c> the NPC dialog that accepts it and its finish (-1 any). An objective's <c>id</c> is its condition's
        /// <c>uniqueId</c>, <c>target</c> its constant <c>_progressToCompare</c> (1 when it has none), <c>server</c> whether
        /// the condition is a server placeholder the client data doesn't define, <c>subIds</c> the nested conditions' ids.
        /// </summary>
        internal static JObject MissionDefinitions(string missionDir)
        {
            var missions = new SortedDictionary<string, JToken>(StringComparer.Ordinal);
            foreach (var file in MissionFiles(missionDir))
            {
                var mission = Data(file) as JObject ?? throw new InvalidDataException($"{file} is not a mission.");
                var id = (string?)mission["missionId"] ?? throw new InvalidDataException($"{file} has no missionId.");
                var metaFile = Path.Combine(missionDir, id + "_meta.json");
                var meta = File.Exists(metaFile) ? Data(metaFile) as JObject : null;
                var accept = meta?["acceptMode"] as JObject;
                var acceptLevel = (string?)accept?["modeInfo"]?["levelId"] ?? (string?)accept?["levelId"] ?? (string?)mission["levelId"] ?? "";

                var quests = new JArray();
                foreach (var (questId, quest) in Pairs(mission["questDic"], file))
                {
                    var objectives = new JArray();
                    foreach (var objective in (JArray?)quest["objectiveList"] ?? new JArray())
                    {
                        var condition = objective["condition"] as JObject ?? throw new InvalidDataException($"{file}: {questId} has an objective without a condition.");
                        var target = (id, questId) switch
                        {
                            (ValleyPassMission, ValleyPassFightQuest or ValleyPassSecondFightQuest) => new JValue(ValleyPassFightTarget(condition, questId)),
                            (ValleyCampMission, ValleyCampFightQuest) => new JValue(ValleyCampFightTarget(condition)),
                            _ => condition["_progressToCompare"]?["constValue"],
                        };
                        var subIds = new JArray();
                        foreach (var sub in NestedConditions(condition))
                            subIds.Add((string)sub["uniqueId"]!);
                        objectives.Add(new JObject(
                            new JProperty("id", (string?)condition["uniqueId"] ?? throw new InvalidDataException($"{file}: {questId} has a condition without uniqueId.")),
                            new JProperty("target", target is { Type: JTokenType.Integer } ? (long)target : 1L),
                            new JProperty("server", (string?)condition["$type"] == ServerPlaceholder),
                            new JProperty("subIds", subIds)));
                    }
                    quests.Add(new JObject(
                        new JProperty("id", questId),
                        new JProperty("prev", quest["prevQuestIdList"] ?? new JArray()),
                        new JProperty("objectiveConditionNum", (int?)quest["objectiveConditionNum"] ?? 0),
                        new JProperty("rewardId", (string?)quest["rewardId"] ?? ""),
                        new JProperty("objectives", objectives)));
                }

                missions.Add(id, new JObject(
                    new JProperty("missionType", (int?)mission["missionType"] ?? 0),
                    new JProperty("acceptMode", (int?)accept?["mode"] ?? 0),
                    new JProperty("acceptLevelId", acceptLevel),
                    new JProperty("acceptDialogId", (string?)accept?["modeInfo"]?["dialogId"] ?? ""),
                    new JProperty("acceptFinishId", (int?)accept?["modeInfo"]?["finishId"] ?? -1),
                    new JProperty("levelId", (string?)mission["levelId"] ?? ""),
                    new JProperty("rewardId", (string?)mission["rewardId"] ?? ""),
                    new JProperty("mainPathQuests", mission["mainPathQuests"] ?? new JArray()),
                    new JProperty("quests", quests)));
            }
            return new JObject(new JProperty("missions", new JObject(missions.Select(m => new JProperty(m.Key, m.Value)))));
        }

        private static IEnumerable<string> MissionFiles(string directory) => Directory.EnumerateFiles(directory, "*.json")
            .Where(file => !file.EndsWith("_meta.json", StringComparison.Ordinal)).OrderBy(file => file, StringComparer.Ordinal);

        internal static JObject ChapterSkipRoutes(string tableDir, string missionDir)
        {
            JObject TableObject(string name) => Read(Path.Combine(tableDir, name + ".json")) as JObject
                ?? throw new InvalidDataException($"{name} is not a table object.");
            var activities = TableObject("ActivityTable");
            var activityRoutes = TableObject("ActivitySkipChapterTable");
            var windows = TableObject("TimeRangeTable");
            var facilityRoutes = TableObject("SkipChapterFactoryTable");
            var facilities = TableObject("SkipChapterFactoryBuildingTable");
            var routes = new JObject();
            foreach (var entry in TableObject("SkipChapterTable").Properties().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var id = entry.Name;
                var route = entry.Value;
                var activityId = (string)route["bindActivityId"]!;
                var missionId = (string)route["missionId"]!;
                if (string.IsNullOrEmpty(missionId) || missionId != Path.GetFileName(missionId))
                    throw new InvalidDataException($"Chapter skip {id} has an invalid mission ID.");
                if ((string?)route["skipChapterConfigId"] != id || (string?)activityRoutes[activityId]?["skipChapterConfigId"] != id ||
                    activities[activityId] is not JObject activity || (string?)activity["id"] != activityId)
                    throw new InvalidDataException($"Chapter skip {id} has an invalid activity binding.");
                var mission = Data(Path.Combine(missionDir, missionId + ".json"));
                if ((string?)mission["missionId"] != missionId || mission["missionChapterBitmask"] is not { Type: JTokenType.Integer } mask)
                    throw new InvalidDataException($"Chapter skip {id} has an invalid destination mission.");
                var timeId = (string)activity["timeId"]!;
                if (windows[timeId]?["timeRangeList"] is not JArray timeRanges)
                    throw new InvalidDataException($"Chapter skip {id} has no activity time range {timeId}.");
                if (facilityRoutes[id]?["list"] is not JArray facilityIds)
                    throw new InvalidDataException($"Chapter skip {id} has no facility list.");
                var buildings = new JObject();
                foreach (var buildingId in facilityIds.Values<string>())
                {
                    if (buildingId == null || facilities[buildingId] is not JObject building || (string?)building["buildingId"] != buildingId ||
                        !buildings.TryAdd(buildingId, building["skipInvalidDomain"]!.DeepClone()))
                        throw new InvalidDataException($"Chapter skip {id} has an invalid or repeated facility {buildingId}.");
                }
                var conditions = new JArray();
                foreach (var condition in (JArray)activity["conditions"]!)
                {
                    conditions.Add(new JObject
                    {
                        ["id"] = (string)condition["conditionId"]!, ["type"] = (int)condition["conditionType"]!,
                        ["compare"] = (int)condition["compareOperator"]!, ["target"] = (int)condition["progressToCompare"]!,
                        ["parameters"] = condition["parameters"]!.DeepClone(),
                    });
                }
                routes.Add(id, new JObject
                {
                    ["missionId"] = missionId, ["levelId"] = (string)mission["levelId"]!, ["chapterMask"] = mask.DeepClone(),
                    ["activityId"] = activityId, ["activityType"] = (int)activity["type"]!, ["timeRanges"] = timeRanges.DeepClone(),
                    ["dialogId"] = (string)route["bindDlgId"]!, ["rewardId"] = (string)route["rewardId"]!,
                    ["previewRewardId"] = (string)activity["rewardId"]!, ["conditions"] = conditions, ["buildings"] = buildings,
                });
            }
            return new JObject { ["routes"] = routes };
        }

        /// <summary>Conversation graph for the server; presentation stays in the client.</summary>
        internal static JObject SnsDialogGraph(string tableDir, string missionDir)
        {
            JObject TableObject(string name) => Read(Path.Combine(tableDir, name + ".json")) as JObject
                ?? throw new InvalidDataException($"{name} is not a table object.");
            static string Key(int id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var start = (int)TableObject("SNSConst")["snsDialogStartContentId"]!;
            var numbers = (JObject)TableObject("StrIdNumTable")["sns_dialog_option_id"]!["dic"]!;
            var optionRows = TableObject("SNSDialogOptionTable");
            var options = new Dictionary<string, (int Number, int Target, bool HasNpcCondition)>(StringComparer.Ordinal);
            var seen = new HashSet<int>();
            foreach (var row in optionRows.Properties())
            {
                var number = (int?)numbers[row.Name] ?? 0;
                if (number <= 0 || !seen.Add(number) || (string?)row.Value["optionId"] != row.Name)
                    throw new InvalidDataException($"SNS option {row.Name} has an invalid numeric identity.");
                options.Add(row.Name, (number, (int)row.Value["optionNextContentId"]!,
                    (int)row.Value["optionNPCCount"]! != 0 || row.Value["optionNPCIds"] is JArray { Count: > 0 }));
            }

            var chats = TableObject("SNSChatTable");
            var mapGates = TableObject("SNSDialogValidMapTable");
            var dialogs = new JObject();
            foreach (var row in TableObject("SNSDialogTable").Properties().OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                var dialog = row.Value;
                var chatId = (string)dialog["chatId"]!;
                if ((string?)dialog["dialogId"] != row.Name || chats[chatId] is not JObject chat || (string?)chat["chatId"] != chatId)
                    throw new InvalidDataException($"SNS dialog {row.Name} has an invalid dialog or chat ID.");
                var content = (JObject)dialog["dialogContentData"]!;
                if (!content.ContainsKey(Key(start)))
                    throw new InvalidDataException($"SNS dialog {row.Name} has no start node {start}.");
                var nodes = new JObject();
                foreach (var entry in content.Properties())
                {
                    var node = entry.Value;
                    var terminal = (bool)node["isEnd"]!;
                    var next = (int)node["nextContentId"]!;
                    var choiceIds = (JArray)node["dialogOptionIds"]!;
                    if (entry.Name != Key((int)node["contentId"]!) || (!terminal && choiceIds.Count == 0 && !content.ContainsKey(Key(next))))
                        throw new InvalidDataException($"SNS dialog {row.Name} has an invalid node or destination at {entry.Name}.");
                    var choices = new JObject();
                    var restricted = false;
                    foreach (var id in choiceIds.Values<string>())
                    {
                        if (id == null || !options.TryGetValue(id, out var option) || !content.ContainsKey(Key(option.Target)) ||
                            !choices.TryAdd(Key(option.Number), new JValue(option.Target)))
                            throw new InvalidDataException($"SNS dialog {row.Name} has an invalid choice at {entry.Name}.");
                        restricted |= option.HasNpcCondition;
                    }
                    var linkMission = (string)node["linkMissionId"]!;
                    var parameters = (JArray)node["contentParam"]!;
                    var missionLinkOnly = linkMission.Length != 0 && parameters.Count == 1 &&
                        parameters[0].Type == JTokenType.String && (string?)parameters[0] == linkMission;
                    int contentType = (int)node["contentType"]!;
                    var exported = new JObject
                    {
                        ["contentType"] = contentType, ["next"] = next, ["terminal"] = terminal,
                        ["optionType"] = (int)node["optionType"]!, ["choices"] = choices, ["restrictedChoices"] = restricted,
                        ["hasExtraParameters"] = ((string)node["contentParams"]!).Length != 0 || (parameters.Count != 0 && !missionLinkOnly),
                        ["linkMissionId"] = linkMission, ["linkRewardId"] = (string)node["linkRewardId"]!,
                        ["missionLinkOnly"] = missionLinkOnly,
                    };
                    // SNSContentPic renders this parameter from the client's sprite atlas.
                    // Preserve the one-key case without authorizing links or server effects.
                    if (contentType == 2 && parameters.Count == 1 &&
                        parameters[0].Type == JTokenType.String && (string?)parameters[0] is { Length: > 0 } sprite &&
                        ((string)node["contentParams"]!).Length == 0 && linkMission.Length == 0 &&
                        ((string)node["linkRewardId"]!).Length == 0)
                        exported["staticPicture"] = sprite;
                    nodes.Add(entry.Name, exported);
                }
                dialogs.Add(row.Name, new JObject
                {
                    ["chatId"] = chatId, ["chatType"] = (int)chat["chatType"]!, ["dialogType"] = (int)dialog["dialogType"]!,
                    ["noticeType"] = (int)dialog["noticeType"]!, ["relatedMissionId"] = (string)dialog["relatedMissionId"]!,
                    ["topicId"] = (string)dialog["topicId"]!, ["skipToFirstOption"] = (bool)dialog["skipToFirstOption"]!,
                    ["hasMapGate"] = mapGates.ContainsKey(row.Name), ["nodes"] = nodes,
                });
            }

            var bindings = new JArray();
            foreach (var file in MissionFiles(missionDir))
            {
                var mission = (JObject)Data(file);
                foreach (var (questId, quest) in Pairs(mission["questDic"], file))
                foreach (var objective in quest["objectiveList"] as JArray ?? new JArray())
                foreach (var tracked in objective["trackingInfoList"] as JArray ?? new JArray())
                {
                    if ((string?)tracked["$type"] != "Beyond.Gameplay.SnsTrackingInfo, Gameplay.Beyond")
                        continue;
                    var condition = (JObject)objective["condition"]!;
                    var overrideLevel = (bool?)quest["overrideLevelId"] == true;
                    bindings.Add(new JObject
                    {
                        ["missionId"] = (string)mission["missionId"]!, ["questId"] = questId,
                        ["conditionId"] = (string)condition["uniqueId"]!, ["dialogId"] = (string)tracked["snsDialogId"]!,
                        ["levelId"] = (string?) (overrideLevel ? quest["levelIdOverride"] : mission["levelId"]) ?? "",
                    });
                }
            }
            return new JObject { ["startContentId"] = start, ["dialogs"] = dialogs, ["bindings"] = bindings };
        }

        /// <summary>Authoritative quest hooks and conditions involving guides. Keeps action IDs and condition IDs to trace them to the mission.</summary>
        internal static JObject MissionGuideBindings(string missionDir)
        {
            const string start = "Beyond.Gameplay.Actions.ManuallyStartGuideGroup, Gameplay.Beyond";
            const string accept = "Beyond.Gameplay.Actions.ManuallyAcceptClientGuideGroup, Gameplay.Beyond";
            const string checkComplete = "Beyond.Gameplay.CheckGuideGroupComplete, Gameplay.Beyond";
            var hooks = new JArray();
            var objectives = new JArray();
            foreach (var file in MissionFiles(missionDir))
            {
                var mission = Data(file) as JObject ?? throw new InvalidDataException($"{file} is not a mission.");
                string RequiredString(JToken? token, string field)
                {
                    if (token is JValue { Value: string value } && value.Length != 0)
                        return value;
                    throw new InvalidDataException($"{file}: {field} must be a non-empty string.");
                }
                var missionId = RequiredString(mission["missionId"], "missionId");
                var quests = Pairs(mission["questDic"], file).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
                var keys = mission["clientActionMapKey"] as JArray ?? new JArray();
                var roots = mission["clientActionMapValue"] as JArray ?? new JArray();
                if (keys.Count != roots.Count)
                    throw new InvalidDataException($"{file}: quest action keys and roots differ in count.");

                var actions = new Dictionary<int, JObject>();
                var list = (mission["actionMapRaw"] as JObject)?["dataMap"] as JObject;
                foreach (var action in (list?["actionList"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    if ((int?)action["_ID"] is int id && !actions.TryAdd(id, action))
                        throw new InvalidDataException($"{file}: action ID {id} is repeated.");
                }
                for (var i = 0; i < keys.Count; i++)
                {
                    var key = keys[i] as JObject ?? throw new InvalidDataException($"{file}: quest action key {i} is not an object.");
                    var root = (int)roots[i]!;
                    var seen = new HashSet<int>();
                    for (var id = root; id is not (0 or -1);)
                    {
                        if (!seen.Add(id) || !actions.TryGetValue(id, out var action))
                            throw new InvalidDataException($"{file}: quest action chain at {root} has an invalid link to {id}.");
                        var type = (string?)action["$type"];
                        if (type is start or accept)
                        {
                            var questId = RequiredString(key["questId"], "quest action questId");
                            if (!quests.ContainsKey(questId))
                                throw new InvalidDataException($"{file}: guide action {id} references unknown quest {questId}.");
                            hooks.Add(new JObject
                            {
                                ["missionId"] = missionId, ["questId"] = questId,
                                ["trigger"] = (int)key["action"]!, ["rootActionId"] = root, ["actionId"] = id,
                                ["startsGuide"] = type == start,
                                ["groupId"] = RequiredString((action["_groupId"] as JObject)?["constValue"], $"guide action {id} group ID"),
                            });
                        }
                        id = (int?)action["_nextID"] ?? -1;
                    }
                }
                foreach (var (questId, quest) in quests)
                foreach (var objective in quest["objectiveList"] as JArray ?? new JArray())
                {
                    if (objective["condition"] is not JObject parent)
                        continue;
                    foreach (var condition in NestedConditions(parent).Prepend(parent))
                    {
                        if ((string?)condition["$type"] != checkComplete)
                            continue;
                        objectives.Add(new JObject
                        {
                            ["missionId"] = missionId, ["questId"] = questId,
                            ["objectiveId"] = RequiredString(parent["uniqueId"], "guide objective uniqueId"),
                            ["conditionId"] = RequiredString(condition["uniqueId"], "guide condition uniqueId"),
                            ["groupId"] = RequiredString((condition["_guideGroupId"] as JObject)?["constValue"], "guide condition group ID"),
                            ["completeType"] = (int?)((condition["_completeType"] as JObject)?["constValue"])
                                ?? throw new InvalidDataException($"{file}: {questId} has no constant guide completion type."),
                        });
                    }
                }
            }
            return new JObject { ["hooks"] = hooks, ["objectives"] = objectives };
        }

        /// <summary>
        /// The dialog and dialog option numbers the client sends, from DialogIdTable:
        /// <c>{"dialogs": {"dlg_a1m10_1": 3589}, "options": {"option_dlg_a1m10_1_1_001": 6790}}</c>. A number names one id.
        /// </summary>
        internal static JObject DialogIds(string path)
        {
            var table = Data(path) as JObject ?? throw new InvalidDataException($"{path} is not a dialog id table.");
            JObject Numbers(string field)
            {
                var ids = new SortedDictionary<string, int>(StringComparer.Ordinal);
                var numbers = new HashSet<int>();
                foreach (var (id, number) in Pairs(table[field], path))
                {
                    if (!ids.TryAdd(id, (int)number) || !numbers.Add((int)number))
                        throw new InvalidDataException($"{path}: {field} repeats {id} or its number {number}.");
                }
                return new JObject(ids.Select(i => new JProperty(i.Key, i.Value)));
            }
            return new JObject(new JProperty("dialogs", Numbers("dialogStrToNum")), new JProperty("options", Numbers("dialogOptionStrToNum")));
        }

        internal static JObject DialogContracts(string registryPath, string storyDir)
        {
            var registry = DialogIds(registryPath);
            var brief = Pairs(Data(registryPath)["dialogBriefInfo"], registryPath).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var dialogs = (JObject)registry["dialogs"]!;
            var options = (JObject)registry["options"]!;
            var sources = File.ReadLines(Path.Combine(storyDir, EndfieldStoryGraphs.IndexFile)).Where(line => !string.IsNullOrWhiteSpace(line))
                .Select(JObject.Parse).ToLookup(row => (string?)row["asset_name"], StringComparer.Ordinal);
            var verified = new JObject();
            var unresolved = new JArray();
            foreach (var identity in dialogs.Properties().OrderBy(item => (int)item.Value))
            {
                var matches = sources[identity.Name].Take(2).ToArray();
                string? reason = matches.Length switch { 0 => "missing_graph", 1 => null, _ => "ambiguous_graph" };
                var finishes = new SortedSet<int>();
                var choices = new SortedSet<int>();
                var submissions = new JArray();
                if (reason == null)
                {
                    var source = matches[0];
                    var graph = ReadDialogueGraph(storyDir, source);
                    var nodes = (JArray)graph["nodes"]!;
                    if (!brief.TryGetValue(identity.Name, out var info) ||
                        (graph["derivedData"] as JObject)?["_dialogType"] is not { Type: JTokenType.Integer } graphType || (int)graphType != (int?)info["dialogType"])
                        reason = "dialog_type_mismatch";
                    foreach (var node in nodes.OfType<JObject>())
                    {
                        if (node.ContainsKey("finishNum")) reason = "unresolved_finish_number";
                        switch ((string?)node["$type"])
                        {
                            case "Beyond.Gameplay.DialogTreeFinishNode":
                                // The client's managed finish node defaults both fields to zero.
                                if (((int?)node["dialogFinishType"] ?? 0) != 0) reason = "nondefault_finish_type";
                                finishes.Add((int?)node["finishId"] ?? 0);
                                break;
                            case "Beyond.Gameplay.DialogTreeDialogNode" when (int?)node["finishId"] is int finish:
                                finishes.Add(finish);
                                break;
                            case "Beyond.Gameplay.DialogTreeOptionNode":
                                foreach (var option in (JArray?)node["_normalOptions"] ?? new JArray())
                                {
                                    var optionId = (string?)option["_optionId"] ?? "";
                                    if ((int?)options[optionId] is int number)
                                        choices.Add(number);
                                    else
                                        reason = "unregistered_choice";
                                }
                                break;
                            case "Beyond.Gameplay.DialogTreeOpenUINode":
                                if (node["_actionData"] is not JObject action || (string?)action["$type"] != "Beyond.Gameplay.DialogOpenUIAction" ||
                                    (string?)action["param"] is not string parameter || !parameter.Contains("\"submitId\"", StringComparison.Ordinal)) break;
                                var payload = JObject.Parse(parameter);
                                submissions.Add(new JObject
                                {
                                    ["nodeId"] = (string)node["$id"]!,
                                    ["submitId"] = (string)payload["submitId"]!,
                                    ["questId"] = (string?)payload["questId"] ?? "",
                                    ["objectId"] = payload["objId"]?.DeepClone() ?? JValue.CreateNull(),
                                });
                                break;
                        }
                    }
                    if (finishes.Count == 0) reason ??= "missing_finish";
                }
                if (reason != null)
                    unresolved.Add(new JObject { ["dialogId"] = identity.Name, ["reason"] = reason });
                else
                    verified.Add(identity.Value.ToString(), new JObject
                    {
                        ["finishes"] = new JArray(finishes), ["options"] = new JArray(choices), ["submissions"] = submissions,
                    });
            }
            return new JObject { ["dialogs"] = verified, ["unresolved"] = unresolved };
        }

        private static JObject ReadDialogueGraph(string storyDir, JObject source)
        {
            var relative = (string)source["graph"]!;
            var path = Path.GetFullPath(Path.Combine(storyDir, relative));
            var underStory = Path.GetRelativePath(storyDir, path).Replace('\\', '/');
            if (!underStory.StartsWith(EndfieldStoryGraphs.DialogueFolder + "/", StringComparison.Ordinal))
                throw new InvalidDataException($"Dialogue graph path is outside the decoded dialogue folder: {relative}.");
            var raw = File.ReadAllBytes(path);
            var digest = Convert.ToHexString(SHA256.HashData(raw));
            if (raw.Length != (long)source["graph_bytes"]! || !string.Equals(digest, (string?)source["graph_sha256"], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Dialogue graph {relative} differs from its AnimeStudio manifest.");
            var graph = JObject.Parse(Encoding.UTF8.GetString(raw).TrimStart('\uFEFF'));
            if ((string?)graph["type"] != EndfieldStoryGraphs.DialogTreeType || graph["nodes"] is not JArray nodes || nodes.Count != (int)source["node_count"]!)
                throw new InvalidDataException($"Dialogue graph {relative} has an invalid manifest identity.");
            return graph;
        }

        /// <summary>
        /// Every level script the levels declare (<c>levelScriptBriefDataDict</c> of <c>LevelData/**</c>), keyed by script
        /// id: <c>{"scripts": {"2100010002": {"levelIdNum", "levelScriptType", "maxStage", "properties": {"key": id}}}}</c>.
        /// A script declared twice must be declared the same way.
        /// </summary>
        internal static JObject LevelScripts(string levelDataDir)
        {
            var scripts = new SortedDictionary<ulong, JObject>();
            foreach (var file in Directory.EnumerateFiles(levelDataDir, "*.json", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
            {
                var level = Data(file) as JObject ?? throw new InvalidDataException($"{file} is not a level.");
                foreach (var entry in (JArray?)level["levelScriptBriefDataDict"] ?? new JArray())
                {
                    var levelNum = (int?)level["levelIdNum"] ?? throw new InvalidDataException($"{file} declares level scripts but has no levelIdNum.");
                    if (entry is not JArray { Count: 2 } pair || pair[1] is not JObject brief)
                        throw new InvalidDataException($"{file}: a level script entry isn't a [id, data] pair.");
                    var id = (ulong)pair[0];
                    var properties = new JObject();
                    foreach (var mapping in (JArray?)brief["propertyIdToKeyMap"] ?? new JArray())
                        properties[(string)mapping[1]!] = (int)mapping[0]!;
                    var script = new JObject(
                        new JProperty("levelIdNum", levelNum),
                        new JProperty("levelScriptType", (int?)brief["levelScriptType"] ?? 0),
                        new JProperty("maxStage", (int?)brief["maxStage"] ?? 0),
                        new JProperty("properties", properties));
                    if (scripts.TryGetValue(id, out var known) && !JToken.DeepEquals(known, script))
                        throw new InvalidDataException($"Level script {id} is declared differently in {file}.");
                    scripts[id] = script;
                }
            }
            return new JObject(new JProperty("scripts", new JObject(scripts.Select(s => new JProperty(s.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), s.Value)))));
        }

        /// <summary>Trigger slots declared by concrete level scripts. Zero is an unlimited count.</summary>
        internal static JObject LevelScriptVolumes(string directory)
        {
            var scripts = new SortedDictionary<ulong, JObject>();
            foreach (var file in Directory.EnumerateFiles(directory, "*.json", SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal))
            {
                if (Data(file) is not JObject script || script["scriptId"] is not { Type: JTokenType.Integer } scriptId)
                    throw new InvalidDataException($"{file} is not a level script with a numeric script ID.");
                var id = (ulong)scriptId;
                if (script["triggerVolumes"] is not JArray volumes)
                {
                    if (script["triggerVolumes"] is { Type: not JTokenType.Null })
                        throw new InvalidDataException($"{file}: triggerVolumes must be a [slot, data] list.");
                    continue;
                }
                var slots = new JObject();
                foreach (var entry in volumes)
                {
                    if (entry is not JArray { Count: 2 } pair || pair[0] is not { Type: JTokenType.Integer } slot ||
                        pair[1] is not JObject volume || (ulong?)volume["slotId"] != (ulong)slot ||
                        volume["triggerCountLimit"] is not { Type: JTokenType.Integer } count || (int)count < 0)
                        throw new InvalidDataException($"{file}: invalid trigger-volume slot or limit.");
                    var key = ((ulong)slot).ToString(System.Globalization.CultureInfo.InvariantCulture);
                    if (!slots.TryAdd(key, count.DeepClone()))
                        throw new InvalidDataException($"{file}: trigger-volume slot {key} is declared twice.");
                }
                if (!scripts.TryAdd(id, slots) && !JToken.DeepEquals(scripts[id], slots))
                    throw new InvalidDataException($"{file}: script {id} has conflicting trigger-volume declarations.");
            }
            return new JObject { ["scripts"] = new JObject(scripts.Select(s => new JProperty(
                s.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), s.Value))) };
        }

        /// <summary>Joins authored proxy identities and their dialogue arrays. Some identities have no runtime placement.</summary>
        internal static JObject NpcProxyDefinitions(string gameplayConfigDir)
        {
            var proxyPath = Path.Combine(gameplayConfigDir, "NpcProxyTable.json");
            var extraPath = Path.Combine(gameplayConfigDir, "NpcProxyExDataTable.json");
            if (Data(proxyPath) is not JObject proxyTable || Data(extraPath) is not JObject extra)
                throw new InvalidDataException("The NPC proxy tables must be JSON objects.");
            var placements = Pairs(proxyTable["dataTable"], proxyPath).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var info = Pairs(extra["proxyInfoData"], extraPath).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var variants = Pairs(extra["data"], extraPath).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

            var numbers = new HashSet<int>();
            var rows = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
            foreach (var (key, value) in Pairs(extra["proxyNumId2Str"], extraPath))
            {
                if (!int.TryParse(key, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number)
                    || number <= 0 || !numbers.Add(number) || value.Type != JTokenType.String
                    || (string?)value is not { Length: > 0 } id || rows.ContainsKey(id))
                    throw new InvalidDataException($"{extraPath}: invalid or duplicate proxy number or ID at '{key}'.");
                if (!info.TryGetValue(id, out var infoRow) || infoRow is not JObject metadata
                    || metadata["npcId"]?.Type != JTokenType.String || metadata["mapId"]?.Type != JTokenType.String
                    || metadata["npcProxyType"]?.Type != JTokenType.Integer)
                    throw new InvalidDataException($"{extraPath}: missing or invalid proxy info for '{id}'.");
                if (!variants.TryGetValue(id, out var variantsRow) || variantsRow is not JArray ordered || ordered.Any(v => v is not JObject))
                    throw new InvalidDataException($"{extraPath}: missing or invalid dialogue variants for '{id}'.");

                var row = new JObject
                {
                    ["proxyNumId"] = number,
                    ["npcId"] = metadata["npcId"]!.DeepClone(),
                    ["mapId"] = metadata["mapId"]!.DeepClone(),
                    ["npcProxyType"] = metadata["npcProxyType"]!.DeepClone(),
                    ["dialogueVariants"] = ordered.DeepClone(),
                };
                if (placements.TryGetValue(id, out var placement))
                {
                    if (placement is not JObject placed || (string?)placed["proxyId"] != id
                        || (string?)placed["levelId"] is not { Length: > 0 } level
                        || placed["levelLogicId"]?.Type != JTokenType.Integer
                        || placed["createState"]?.Type != JTokenType.Integer || placed["controlByLevelScript"]?.Type != JTokenType.Boolean)
                        throw new InvalidDataException($"{proxyPath}: invalid placement for '{id}'.");
                    row["placement"] = new JObject
                    {
                        ["levelId"] = level,
                        ["levelLogicId"] = placed["levelLogicId"]!.DeepClone(),
                        ["createState"] = placed["createState"]!.DeepClone(),
                        ["controlByLevelScript"] = placed["controlByLevelScript"]!.DeepClone(),
                    };
                }
                rows.Add(id, row);
            }
            if (rows.Count != info.Count || rows.Count != variants.Count || placements.Keys.Any(id => !rows.ContainsKey(id)))
                throw new InvalidDataException("An NPC proxy info, dialogue or placement record has no numeric identity.");
            return new JObject(new JProperty("proxies", new JObject(rows.Select(row => new JProperty(row.Key, row.Value)))));
        }

        /// <summary>The conditions nested in a combined condition, depth first.</summary>
        private static IEnumerable<JObject> NestedConditions(JObject condition)
        {
            foreach (var sub in (condition["subConditions"] as JArray ?? new JArray()).OfType<JObject>())
            {
                if (sub["uniqueId"] != null)
                    yield return sub;
                foreach (var nested in NestedConditions(sub))
                    yield return nested;
            }
        }

        /// <summary>A MemoryPack JSON file's value: the <c>data</c> of a <c>{"$root": type, "data": вЂ¦}</c> wrapper, or the file itself.</summary>
        private static JToken Data(string path)
        {
            var token = Read(path);
            return token is JObject o && o.ContainsKey("$root") ? o["data"]! : token;
        }

        /// <summary>A dictionary written either as an object or as MemoryPack's list of [key, value] pairs.</summary>
        private static IEnumerable<(string Key, JToken Value)> Pairs(JToken? token, string file)
        {
            switch (token)
            {
                case JObject o:
                    foreach (var p in o.Properties())
                        yield return (p.Name, p.Value);
                    break;
                case JArray a when a.All(pair => pair is JArray { Count: 2 } p && p[0].Type == JTokenType.String):
                    foreach (var pair in a)
                        yield return ((string)pair[0]!, pair[1]!);
                    break;
                default:
                    throw new InvalidDataException($"{file}: a map is neither an object nor a key/value list.");
            }
        }

        /// <summary>One table's declared beans and enums, and the conversion of its values by declared type.</summary>
        private sealed class Schema
        {
            private static readonly HashSet<string> Integers = new(StringComparer.Ordinal) { "int", "long", "short", "byte", "sbyte", "uint", "ulong", "ushort" };
            private readonly Dictionary<string, Dictionary<string, string>> _beans = new(StringComparer.Ordinal);
            internal JObject Json { get; }

            internal Schema(JObject json)
            {
                Json = json;
                foreach (var bean in json["beans"]!.Cast<JObject>())
                    _beans[(string)bean["name"]!] = bean["fields"]!.Cast<JObject>().ToDictionary(f => (string)f["name"]!, f => (string)f["type"]!, StringComparer.Ordinal);
            }

            internal JToken Convert(JToken value, string type, Lazy<IReadOnlyDictionary<string, string>> text, string path)
            {
                if (value.Type == JTokenType.Null)
                    return value;
                var (outer, args) = Split(type);
                switch (outer)
                {
                    case "map":
                    {
                        var keyType = args[0];
                        var result = new JArray();
                        foreach (var (key, item) in Entries(value, path))
                        {
                            JToken typedKey = Integers.Contains(keyType) ? new JValue(long.Parse(key, System.Globalization.CultureInfo.InvariantCulture)) : new JValue(key);
                            result.Add(new JObject(new JProperty("Key", typedKey), new JProperty("Value", Convert(item, args[1], text, $"{path}/{key}"))));
                        }
                        return result;
                    }
                    case "array" or "list" or "set":
                        return value is JArray items
                            ? new JArray(items.Select((item, i) => Convert(item, args[0], text, $"{path}[{i}]")))
                            : throw new InvalidDataException($"{path}: expected a list for {type}.");
                    case "float":
                        return value.Type is JTokenType.Float or JTokenType.Integer ? new JValue((float)value.Value<double>()) : value;
                    case "I18nText":
                        return new JValue(Text(value, text));
                }
                if (value is JObject obj && _beans.TryGetValue(type, out var fields))
                {
                    var result = new JObject();
                    foreach (var property in obj.Properties())
                        result.Add(property.Name, fields.TryGetValue(property.Name, out var fieldType)
                            ? Convert(property.Value, fieldType, text, $"{path}/{property.Name}")
                            : property.Value.DeepClone());
                    return result;
                }
                return value.DeepClone();
            }

            private static string Text(JToken value, Lazy<IReadOnlyDictionary<string, string>> text)
            {
                if (value is not JObject o)
                    return (string?)value ?? "";
                if ((string?)o["text"] is { Length: > 0 } inline)
                    return inline;
                var id = o["id"]?.ToString(Formatting.None) ?? "0";
                return id == "0" ? "" : text.Value.TryGetValue(id, out var english) ? english : "";
            }

            private static IEnumerable<(string Key, JToken Value)> Entries(JToken value, string path) => value switch
            {
                JObject o => o.Properties().Select(p => (p.Name, p.Value)),
                JArray { Count: 0 } => Enumerable.Empty<(string, JToken)>(),
                _ => throw new InvalidDataException($"{path}: expected a map."),
            };

            /// <summary>"map&lt;int,array&lt;X&gt;&gt;" -> ("map", ["int", "array&lt;X&gt;"]); a plain name has no arguments.</summary>
            internal static (string Outer, string[] Args) Split(string type)
            {
                var open = type.IndexOf('<');
                if (open < 0 || !type.EndsWith('>'))
                    return (type, Array.Empty<string>());
                var inner = type[(open + 1)..^1];
                var args = new List<string>();
                var depth = 0;
                var start = 0;
                for (var i = 0; i < inner.Length; i++)
                {
                    if (inner[i] == '<') depth++;
                    else if (inner[i] == '>') depth--;
                    else if (inner[i] == ',' && depth == 0)
                    {
                        args.Add(inner[start..i].Trim());
                        start = i + 1;
                    }
                }
                args.Add(inner[start..].Trim());
                return (type[..open], args.ToArray());
            }
        }
    }
}
