using System.Text.Json;
using System.Text.Json.Nodes;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Hideout;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Models.Spt.Config;
using SPTarkov.Server.Core.Models.Spt.Tables;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Utils;

namespace HideoutSiege.Server;

/// <summary>
/// The siege's own hideout areas, alongside the game's: the Surveillance area (CCTV and shutters on some doors, then
/// the camera alarm and shutters on the rest, night vision, thermal: four levels) and the Barracks (PIT Fireteams teammates defend
/// the hideout from it). Each is built and upgraded like any other area, from its icon. The game shows them in a room of
/// yours with nothing else in it (the client's SiegeAreas). Their types are numbers the game doesn't use. Shutter control
/// (51) was an area of its own for a while: it's part of Surveillance now, and taken out of any profile that has it.
/// </summary>
[Injectable(InjectionType.Singleton, TypePriority = OnLoadOrder.PostLoad + 45)]
public sealed class SiegeAreas(HideoutTable hideout, LocaleTable locales, SaveServer saves, JsonUtil json, SiegeStore store, HideoutConfig hideoutConfig, ISptLogger<SiegeAreas> logger) : IOnLoad
{
    public const int Surveillance = 50, Barracks = 52;
    // Shutter control, which is now Surveillance's first two levels.
    private const int Retired = 51;
    public static readonly int[] All = [Surveillance, Barracks];

    private const string Roubles = "5449016a4bdc2d6f028b456f", Nails = "590c31c586f774245e3141b2", Bolts = "57347c5b245977448d35f6e1",
        Wires = "5c06779c86f77426e00dd782", Capacitors = "5c06782b86f77426df5407d2", Circuit = "590a3b0486f7743954552bdb", PowerCord = "59e36c6f86f774176c10a2a7",
        MilitaryCable = "5d0375ff86f774186372f685", MetalParts = "61bf7b6302b3924be92fa8c3", Motor = "5d1b2fa286f77425227d1674", Bulb = "5d1b392c86f77425243e98fe",
        Gauge = "5d1b327086f7742525194449", MilitaryBoard = "5d0376a486f7747d8050965c";

    // Each level: the Security level it needs, what it costs, and how long it takes.
    private static readonly Dictionary<int, (int Security, (string Item, int Count)[] Cost, int Seconds)[]> Levels = new()
    {
        [Surveillance] =
        [
            // CCTV, and shutters on the doors nearest the front door.
            (1, [(Roubles, 120000), (Circuit, 2), (PowerCord, 2), (MilitaryCable, 1), (MetalParts, 2), (Motor, 1)], 300),
            // The camera alarm, and shutters on every other door.
            (1, [(Wires, 2), (Capacitors, 2), (Bulb, 2), (MetalParts, 2), (Motor, 1), (Bolts, 4)], 600),
            (2, [(Roubles, 90000), (Circuit, 2), (Bulb, 2), (Capacitors, 2)], 900),
            (3, [(Roubles, 200000), (MilitaryBoard, 1), (MilitaryCable, 2), (Gauge, 1)], 1200),
        ],
        [Barracks] = [(0, [(Roubles, 120000), (Nails, 3), (Bolts, 2)], 600)],
    };

    /// <summary>No level of ours takes longer than this to build (20 minutes), whatever the table says.</summary>
    public const int LongestBuild = 1200;

    /// <summary>
    /// PIT Fireteams' server mod is loaded. Then everyone has the Barracks without building it, as it's what PIT's
    /// teammates defend the hideout from.
    /// </summary>
    public static bool PitInstalled { get; private set; }

    // The siege's old builds these levels stand for: built once the area's at that level.
    public static readonly Dictionary<string, (int Area, int Level)> Unlocks = new()
    {
        ["6a5e6e1e00000000000e0004"] = (Surveillance, 1), // CCTV
        ["6a5e6e1e00000000000e0006"] = (Surveillance, 2), // the camera alarm
        ["6a5e6e1e00000000000e000b"] = (Surveillance, 3), // night vision cameras
        ["6a5e6e1e00000000000e000c"] = (Surveillance, 4), // thermal cameras
        ["6a5e6e1e00000000000e0007"] = (Surveillance, 1), // security shutters (the rest of the doors at level 2)
    };

    private static string Id(int type) => "6a5e6e1e00000000002000" + type.ToString("x2");

    public static int Level(PmcData? pmc, int type) => pmc?.Hideout?.Areas?.FirstOrDefault(a => (int?)a.Type == type)?.Level ?? 0;

    private static SiegeStore? stateStore;
    private static JsonUtil? jsonUtil;

    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        stateStore = store;
        jsonUtil = json;
        PitInstalled = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "pitFireTeam.Server");
        // The game's areas were shortened by the server's build time override before this runs: ours follow it here.
        SiegeBuildTime.Override = hideoutConfig.OverrideBuildTimeSeconds;
        if (SiegeBuildTime.Override >= 0)
            logger.Info($"Hideout Last Stand: the server's hideout config shortens builds to {SiegeBuildTime.Override} s, so the siege's builds take that long too.");
        logger.Info(PitInstalled
            ? "Hideout Last Stand: PIT Fireteams is installed, so every profile has the Barracks built."
            : "Hideout Last Stand: PIT Fireteams isn't installed, so the Barracks is built like any other area.");
        try
        {
            var security = hideout.Areas.FirstOrDefault(a => a.Type == HideoutAreas.Security);
            if (security == null) { logger.Warning("Hideout Last Stand: no Security area to make the siege's areas from."); return Task.CompletedTask; }
            string pattern = json.Serialize(security) ?? "{}";
            foreach (int type in All)
            {
                if (hideout.Areas.Any(a => (int?)a.Type == type)) continue;
                var area = JsonNode.Parse(pattern)!.AsObject();
                area["_id"] = Id(type);
                area["type"] = type;
                area["enabled"] = true;
                area["needsFuel"] = false;
                area["displayLevel"] = true;
                area["requirements"] = new JsonArray();
                var stageZero = area["stages"]?["0"]?.DeepClone() ?? new JsonObject();
                var stages = new JsonObject { ["0"] = Clean(stageZero.AsObject(), 0) };
                var levels = Levels[type];
                for (int i = 0; i < levels.Length; i++)
                {
                    var stage = Clean((area["stages"]?["1"]?.DeepClone() ?? new JsonObject()).AsObject(), (int)SiegeBuildTime.Of(Math.Min(levels[i].Seconds, LongestBuild)));
                    var requirements = new JsonArray();
                    if (levels[i].Security > 0) requirements.Add(new JsonObject { ["areaType"] = (int)HideoutAreas.Security, ["requiredLevel"] = levels[i].Security, ["type"] = "Area" });
                    // For a test (SIEGE_CHEAP_AREAS on the server): a few roubles each, and a minute to build.
                    bool cheap = Environment.GetEnvironmentVariable("SIEGE_CHEAP_AREAS") != null;
                    if (cheap) stage["constructionTime"] = 60;
                    foreach (var (item, count) in cheap ? [(Roubles, 1000)] : levels[i].Cost)
                        requirements.Add(new JsonObject { ["templateId"] = item, ["count"] = count, ["isFunctional"] = false, ["isEncoded"] = false, ["isSpawnedInSession"] = false, ["type"] = "Item" });
                    stage["requirements"] = requirements;
                    stages[(i + 1).ToString()] = stage;
                }
                area["stages"] = stages;
                var made = json.Deserialize<HideoutArea>(area.ToJsonString());
                if (made == null) { logger.Warning($"Hideout Last Stand: couldn't make area {type}."); continue; }
                hideout.Areas.Add(made);
            }
            foreach (var (language, table) in locales.Global)
                table.AddTransformer(text =>
                {
                    if (text == null) return text;
                    foreach (int type in All)
                    {
                        string key = type == Surveillance ? "surveillance" : "barracks";
                        text[$"hideout_area_{type}_name"] = SiegeLang.In(language, "area." + key);
                        // The prompt at an area ("Switch to (SECURITY)") names it by its type's own name, which for ours is
                        // its number: "50" said "Switch to (50)". In capitals, as the game's own are.
                        text[type.ToString()] = SiegeLang.In(language, "area." + key).ToUpperInvariant();
                        for (int level = 0; level <= Levels[type].Length; level++)
                            text[$"hideout_area_{type}_stage_{level}_description"] = SiegeLang.In(language, type == Barracks && level == 1 && PitInstalled ? "area.barracks.1.pit" : $"area.{key}.{level}");
                    }
                    return text;
                });
            int fixedUp = 0;
            foreach (var (id, profile) in saves.GetProfiles())
                if (Give(profile?.CharacterData?.PmcData, id.ToString()))
                {
                    fixedUp++;
                    // Saved now, so the change is in the profile's file even if the server's closed before it next saves.
                    _ = saves.SaveProfileAsync(id);
                }
            logger.Info($"Hideout Last Stand: the Surveillance and Barracks areas are in the hideout ({fixedUp} profiles given them or changed).");
            if (Environment.GetEnvironmentVariable("SIEGE_CHEAP_AREAS") != null) logger.Info("Hideout Last Stand: (for a test, the areas cost 1,000 roubles a level and take a minute.)");
        }
        catch (Exception e) { logger.Warning("Hideout Last Stand: couldn't add the siege's areas: " + e); }
        return Task.CompletedTask;
    }

    // A level as copied from the Security's, without its bonuses, crafts or slots, taking this long.
    private static JsonObject Clean(JsonObject stage, int seconds)
    {
        stage["requirements"] = new JsonArray();
        stage["bonuses"] = new JsonArray();
        stage["slots"] = 0;
        stage["constructionTime"] = seconds;
        stage["autoUpgrade"] = false;
        stage["improvements"] = new JsonArray();
        return stage;
    }

    /// <summary>
    /// The areas in a profile that hasn't got them: as they were last saved (from the mod's state), or at level 0. With PIT
    /// Fireteams, the Barracks built. A build of ours due to finish more than 20 minutes from now (from before they were
    /// quicker) finishes in 20. True if it changed.
    /// </summary>
    public static bool Give(PmcData? pmc, string? id = null)
    {
        if (pmc?.Hideout?.Areas == null) return false;
        id ??= pmc.Id?.ToString();
        List<BotHideoutArea>? kept = null;
        try
        {
            string? saved = id != null ? stateStore?.Areas(id) : null;
            if (!string.IsNullOrEmpty(saved)) kept = jsonUtil?.Deserialize<List<BotHideoutArea>>(saved);
        }
        catch (Exception) { kept = null; }
        bool changed = false;
        // Shutter control isn't an area any more: a profile that has it loses it (the game would find no area for it).
        if (pmc.Hideout.Areas.RemoveAll(a => (int?)a.Type == Retired) > 0) changed = true;
        foreach (int type in All)
        {
            if (pmc.Hideout.Areas.Any(a => (int?)a.Type == type)) continue;
            var was = kept?.FirstOrDefault(a => (int?)a.Type == type);
            pmc.Hideout.Areas.Add(was ?? new BotHideoutArea { Type = (HideoutAreas)type, Level = 0, Active = true, PassiveBonusesEnabled = true, CompleteTime = 0, Constructing = false, Slots = [] });
            changed = true;
        }
        // The Barracks comes with PIT Fireteams. If PIT's taken out later it stays: it does nothing without PIT, and taking
        // an area away could break the save.
        var barracks = pmc.Hideout.Areas.FirstOrDefault(a => (int?)a.Type == Barracks);
        if (PitInstalled && barracks != null && (barracks.Level ?? 0) < 1)
        {
            barracks.Level = 1;
            barracks.Constructing = false;
            barracks.CompleteTime = 0;
            changed = true;
        }
        long latest = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + LongestBuild;
        foreach (var area in pmc.Hideout.Areas)
            if (All.Contains((int?)area.Type ?? 0) && area.Constructing == true && area.CompleteTime > latest)
            {
                area.CompleteTime = (int)latest;
                changed = true;
            }
        return changed;
    }
}
