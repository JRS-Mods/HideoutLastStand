using System.Collections.Concurrent;
using SPTarkov.Server.Core.Models.Common;

namespace HideoutSiege.Server;

/// <summary>Who's inside the shared hideout and where they stand: each game says where its player is, and is told where the others are.</summary>
public sealed partial class SharedHideout
{
    // Not heard from in this long, and they're not shown.
    private const long ShownFor = 5;
    // The most things one player's moving at once that are passed on, and the longest key.
    private const int MostCarried = 64, LongestCarryKey = 200, LongestDog = 1000;

    private sealed class Spot
    {
        public float X, Y, Z, Yaw, Speed;
        public bool Here;
        public long When;
        public List<SharedCarryData>? Carry;
        public string? Dog;
    }

    private readonly ConcurrentDictionary<MongoId, Spot> spots = new();

    /// <summary>
    /// A player's game says where they are (and that it's still there), and hears who else is inside, where, and the latest
    /// change to the hideout. Asked up to 10 times a second in the hideout (3 while nobody's moving), now and then at the menu.
    /// </summary>
    public object Beat(MongoId session, SharedPosData data)
    {
        if (!inside.TryGetValue(session, out var me)) return new { Ok = false, NotInside = true };
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        me.LastBeat = now;
        Heartbeat(session);
        var spot = spots.GetOrAdd(session, _ => new Spot());
        spot.X = data.X; spot.Y = data.Y; spot.Z = data.Z; spot.Yaw = data.Yaw; spot.Speed = data.Speed; spot.Here = data.Here;
        spot.Carry = data.Carry is { Count: > 0 } carry
            ? carry.Where(c => !string.IsNullOrEmpty(c.K) && c.K.Length <= LongestCarryKey).Take(MostCarried).ToList()
            : null;
        spot.Dog = data.Dog is { Length: > 0 and <= LongestDog } dog ? dog : null;
        spot.When = Environment.TickCount64;
        var others = new List<object>();
        foreach (var (id, one) in inside)
        {
            if (id == session || !spots.TryGetValue(id, out var there) || !there.Here || Environment.TickCount64 - there.When > ShownFor * 1000) continue;
            others.Add(new { ProfileId = one.ProfileId, one.Aid, one.Name, there.X, there.Y, there.Z, there.Yaw, there.Speed, Age = (Environment.TickCount64 - there.When) / 1000f, there.Carry, there.Dog });
        }
        long version = shared?.Version ?? 0;
        return new
        {
            Ok = true, Version = version, Players = others, Locks = LocksNow(), Racks = RacksSignature(),
            Last = new { By = changeBy, ById = changeById, What = changeWhat, Area = changeArea, Version = changeVersion },
            // The latest change that wasn't theirs: their game fetches the hideout when this moves on (the last change alone can
            // be their own, hiding someone else's just before it).
            Other = OthersLatest(me.ProfileId),
        };
    }
}
