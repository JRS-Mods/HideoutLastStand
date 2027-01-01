using SPTarkov.Server.Core.Models.Common;
using HarmonyLib;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums.Hideout;
using SPTarkov.Server.Core.Services.InRaid;

namespace HideoutSiege.Server;

/// <summary>
/// The shared hideout invaded. It keeps its own schedule (state.json, under "shared"), and anyone inside sees its alert in
/// place of their own. The one who starts the defence goes into the siege still swapped in, so the siege is of the shared
/// hideout, and the other players join as they would any co-op siege. A lost siege knocks one shared station down a level, and
/// each player who defended it loses what a defeat of their own would take by the shared hideout's Security, picked at random
/// from among their most valuable things (stash, racks and mannequins). Once it's over they're put back in their own hideouts.
/// </summary>
public sealed partial class SharedHideout
{
    /// <summary>The id the invasions, damage and results are kept under: the shared hideout's if this player is inside it, else their own.</summary>
    public static string StateId(string session) => IsInside(session) ? Id : session;

    private bool PatchSiege(Harmony harmony)
    {
        var over = AccessTools.Method(typeof(LocationLifecycleService), "HandlePostRaidPmc");
        if (over is null) return false;
        harmony.Patch(over, postfix: new HarmonyMethod(typeof(SharedHideout), nameof(RaidOver)));
        return true;
    }

    // The shared siege's raid has been taken out of their profile: now their own hideout goes back (and the save that follows
    // keeps it). If the shared hideout fell, what they owe for it is taken then, from their own stash and racks.
    private static void RaidOver(MongoId sessionId, SptProfile fullServerProfile, string locationName)
    {
        // Any raid's end can change a member's things (their own hideout's racks are shown while they're out).
        instance?.RacksMayHaveChanged();
        if (instance is null || !string.Equals(locationName, SiegeIds.LocationId, StringComparison.OrdinalIgnoreCase)) return;
        if (!instance.inside.ContainsKey(sessionId) || !SiegePlayModes.InSharedHideout(sessionId.ToString())) return;
        instance.Leave(sessionId, "the shared hideout's siege is over", false);
        // Only its invasion's fall costs anyone anything: a practice or endless of it doesn't.
        if (SiegePlayModes.IsShared(sessionId.ToString())) SiegeDefeat.TakeSharedLoss(sessionId.ToString(), fullServerProfile?.CharacterData?.PmcData);
    }

    /// <summary>
    /// The shared hideout fell: a station knocked down a level, what happened kept for those inside to see, and each of the
    /// players who defended it owing a defeat's loss, taken when their own hideout's back (now, for any who've left already).
    /// </summary>
    public static void Overrun(int tier, string session, IEnumerable<string> defenders)
    {
        if (instance is not { shared.Hideout: { } hideout } me) return;
        List<SiegeWrecked> wrecked;
        int security, medstation;
        lock (me.gate)
        {
            wrecked = SiegeDefeat.WreckShared(hideout, SiegeLang.Of(session));
            security = hideout.Areas?.FirstOrDefault(a => a.Type == HideoutAreas.Security)?.Level ?? 0;
            medstation = hideout.Areas?.FirstOrDefault(a => a.Type == HideoutAreas.MedStation)?.Level ?? 0;
            me.Note("", "", "overrun", -1);
        }
        // How many each loses: as their own defeat would, by the shared hideout's Security and the siege's difficulty.
        int take = Math.Max(1, SiegeDefeat.MostTaken(tier, security) + me.Store.LastDifficulty(Id) - 1);
        var players = defenders.ToList();
        me.Store.RecordDefeat(Id, new SiegeDefeatReport
        {
            Defenders = players,
            Wrecked = wrecked, Tier = tier, MostTaken = take, StashSafe = !me.Store.StealOnDefeat, LevelsSafe = !me.Store.DowngradeOnDefeat, Health = .12 + .08 * medstation, Energy = .3, Hydration = .3, Security = security, Medstation = medstation,
        });
        // Registered first, then taken from anyone whose raid has already ended (their own hideout and racks are back, and
        // their profile can be saved). The rest pay as their raid ends (RaidOver). Whichever comes second takes it, once.
        SiegeDefeat.SharedLost(players, new SiegeDefeat.SharedLoss(take, tier, security, wrecked));
        foreach (string p in players)
        {
            if (IsInside(p) || me.Profiles.GetPmcProfile(new MongoId(p)) is not { } pmc) continue;
            if (SiegeDefeat.TakeSharedLoss(p, pmc)) _ = me.Saves.SaveProfileAsync(new MongoId(p));
        }
        me.Log.Info($"[siege] shared: the shared hideout was overrun at tier {tier}: {(wrecked.Count == 0 ? "nothing to knock down" : string.Join(", ", wrecked.Select(w => $"{w.Name} {w.Was} -> {w.Now}")))}; version {me.changeVersion}; {players.Count} defender(s) lose up to {take} things each.");
    }
}
