using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;

namespace HideoutSiege.Server;

/// <summary>
/// One editor at a time in the shared hideout. A player takes a lock before decorating ("decor"), before building a room or
/// editing the floor plan ("extensions"), and before working on a station ("area:" and its number); two players can work on
/// different stations, but not the same one. A lock is a lease: it lapses if its holder leaves or isn't heard from for 20
/// seconds (the position poll counts), and all of a player's go when they leave. The hideout requests of a station someone
/// else holds are refused.
/// </summary>
public sealed partial class SharedHideout
{
    private const long LeaseMs = 20000;

    private sealed class Held
    {
        public MongoId Holder;
        public string Name = "";
        public long Beat;
    }

    private readonly ConcurrentDictionary<string, Held> locks = new();
    private readonly object lockGate = new();

    private static bool KnownKind(string? kind) =>
        kind == "decor" || kind == "extensions" || (kind != null && kind.StartsWith("area:") && int.TryParse(kind.AsSpan(5), out int type) && type >= 0);

    // Who holds it besides this player now, if anyone still does (a lapsed lease, or a holder who's gone, is nobody).
    private Held? Other(string kind, MongoId session)
    {
        if (!locks.TryGetValue(kind, out var held) || held.Holder == session) return null;
        if (!inside.ContainsKey(held.Holder) || Environment.TickCount64 - held.Beat > LeaseMs)
        {
            if (locks.TryRemove(kind, out _)) logger.Info($"[siege] shared: {held.Name}'s lock on {kind} lapsed.");
            return null;
        }
        return held;
    }

    /// <summary>Takes a lock, or says who has it. Asked again, it's the same lock kept for longer.</summary>
    public object Lock(MongoId session, string? kind)
    {
        if (!inside.TryGetValue(session, out var me)) return new { Ok = false, NotInside = true, Why = "notinside" };
        if (!KnownKind(kind)) return new { Ok = false, Why = "kind" };
        lock (lockGate)
        {
            var other = Other(kind!, session);
            if (other != null)
            {
                logger.Info($"[siege] shared: {me.Name} asked for the {kind} lock but {other.Name} has it.");
                return new { Ok = false, Holder = other.Name, Kind = kind, Why = "held" };
            }
            bool had = locks.TryGetValue(kind!, out var mine) && mine.Holder == session;
            locks[kind!] = new Held { Holder = session, Name = me.Name, Beat = Environment.TickCount64 };
            if (!had) logger.Info($"[siege] shared: {me.Name} took the {kind} lock.");
        }
        // Other: the latest change by anyone else, so the game can show it before it starts on the thing (its position poll can be
        // a second behind, and once it holds the lock it leaves that thing alone).
        return new { Ok = true, Holder = me.Name, Kind = kind, Version = shared?.Version ?? 0, Other = OthersLatest(me.ProfileId) };
    }

    /// <summary>Gives a lock back (only the holder's own).</summary>
    public object Unlock(MongoId session, string? kind)
    {
        if (kind != null && locks.TryGetValue(kind, out var held) && held.Holder == session && locks.TryRemove(kind, out _))
            logger.Info($"[siege] shared: {held.Name} gave up the {kind} lock.");
        return new { Ok = true };
    }

    // Who holds what now, for the top panel: the presence poll says it to everyone inside.
    private List<object> LocksNow()
    {
        long now = Environment.TickCount64;
        return locks.Where(p => now - p.Value.Beat <= LeaseMs && inside.ContainsKey(p.Value.Holder))
            .Select(p => (object)new { Kind = p.Key, Name = p.Value.Name, ById = p.Value.Holder.ToString() }).ToList();
    }

    // Everything this player holds, kept for longer: their game's been heard from.
    private void Heartbeat(MongoId session)
    {
        long now = Environment.TickCount64;
        foreach (var held in locks.Values)
            if (held.Holder == session) held.Beat = now;
    }

    // All of a player's locks, as they leave.
    private void DropLocks(MongoId session)
    {
        foreach (var (kind, held) in locks.ToList())
            if (held.Holder == session && locks.TryRemove(kind, out _))
                logger.Info($"[siege] shared: {held.Name}'s {kind} lock dropped: they left.");
    }

    // Lapsed leases, now and then.
    private void ExpireLocks()
    {
        long now = Environment.TickCount64;
        foreach (var (kind, held) in locks.ToList())
            if (now - held.Beat > LeaseMs && locks.TryRemove(kind, out _))
                logger.Info($"[siege] shared: {held.Name}'s lock on {kind} lapsed: not heard from for {LeaseMs / 1000} s.");
    }

    // What the prefix tells the postfix (HideoutRequest): refused here, or how many warnings the answer had before.
    private const int Refused = -1;

    // A hideout request for a station someone else is working on: refused, with a warning the game shows.
    private static bool NotLocked(object[] __args, ref ValueTask<ItemEventRouterResponse> __result, out int __state)
    {
        __state = Warnings(__args);
        try
        {
            if (instance is null || __args.Length < 3) return true;
            var session = SessionOf(__args);
            if (session.IsEmpty || !instance.inside.TryGetValue(session, out var who)) return true;
            int area = AreaOf(__args[1]);
            if (area < 0) return true;
            Held? other;
            lock (instance.lockGate) other = instance.Other("area:" + area, session);
            if (other == null) return true;
            string text = SiegeLang.T(session.ToString(), "shared.lock.refused", other.Name);
            instance.Log.Warning($"[siege] shared: refused {who.Name}'s request for area {area} ({__args[1].GetType().Name}): {other.Name} is working on it.");
            __result = new ValueTask<ItemEventRouterResponse>(instance.Refusal(session, __args.OfType<ItemEventRouterResponse>().FirstOrDefault(), text));
            __state = Refused;
            return false;
        }
        catch (Exception e)
        {
            instance?.Log.Warning("[siege] shared: couldn't check a hideout request against the locks: " + e.Message);
            return true;
        }
    }
}
