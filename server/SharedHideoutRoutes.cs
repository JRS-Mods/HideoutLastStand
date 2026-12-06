using System.Text.Json;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Utils;

namespace HideoutSiege.Server;

/// <summary>Where a player is in the shared hideout, as their game says it a few times a second.</summary>
public record SharedPosData : IRequestData
{
    public float X { get; init; }
    public float Y { get; init; }
    public float Z { get; init; }
    public float Yaw { get; init; }
    public float Speed { get; init; }
    // Whether their game is in the hideout itself, not at the menu.
    public bool Here { get; init; }
    // What they're moving just now (an area, decorations), or just put down: shown to the others as it moves.
    public List<SharedCarryData>? Carry { get; init; }
    // Their hideout dog (K9 Companion), as that mod describes it: passed on to the others as it is.
    public string? Dog { get; init; }
}

/// <summary>
/// One thing a player is moving: an area ("area:" and its type; X and Z from its home spot, turned Yaw) or a decoration or one
/// of the hideout's things ("decor:" or "item:" and its key; X, Y, Z and the rotation QX..QW). Done: put down (or put back),
/// and this is where it ended up.
/// </summary>
public record SharedCarryData
{
    public string? K { get; init; }
    public float X { get; init; }
    public float Y { get; init; }
    public float Z { get; init; }
    public float Yaw { get; init; }
    public float QX { get; init; }
    public float QY { get; init; }
    public float QZ { get; init; }
    public float QW { get; init; }
    public bool Done { get; init; }
}

/// <summary>A decor or rooms file one player's game saved in the shared hideout.</summary>
public record SharedFileData : IRequestData
{
    public string? Name { get; init; }
    public string? Content { get; init; }
}

/// <summary>A game taking or giving up a lock on decorating, building, or one station.</summary>
public record SharedLockData : IRequestData
{
    public string? Kind { get; init; }
}

[Injectable]
public sealed class SharedHideoutRouter(JsonUtil json, SharedHideout shared) : StaticRouter(json,
[
    new RouteAction<SharedEnterData>(SiegeIds.RouteSharedEnter, (_, data, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(shared.Enter(session, data?.From)))),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteSharedStart, (_, _, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(shared.Choices(session)))),
    new RouteAction<SharedOwnFilesData>(SiegeIds.RouteSharedOwn, (_, data, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(new { Ok = shared.KeepOwnFiles(session, data?.Files) }))),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteSharedLeave, (_, _, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(new { Ok = true, Was = shared.Leave(session, "they left") }))),
    new RouteAction<SharedPosData>(SiegeIds.RouteSharedPos, (_, data, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(shared.Beat(session, data)))),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteSharedRacks, (_, _, session, _, _) =>
        new ValueTask<string>(shared.RackView(session))),
    new RouteAction<SharedSinceData>(SiegeIds.RouteSharedHideout, (_, data, session, _, _) =>
        new ValueTask<string>(shared.HideoutNow(session, data?.Since ?? 0))),
    new RouteAction<SharedLockData>(SiegeIds.RouteSharedLock, (_, data, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(shared.Lock(session, data.Kind)))),
    new RouteAction<SharedLockData>(SiegeIds.RouteSharedUnlock, (_, data, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(shared.Unlock(session, data.Kind)))),
    new RouteAction<SiegeEmptyData>(SiegeIds.RouteSharedFiles, (_, _, _, _, _) =>
    {
        var files = shared.Files(out long version);
        return new ValueTask<string>(JsonSerializer.Serialize(new { Files = files, Version = version }));
    }),
    new RouteAction<SharedFileData>(SiegeIds.RouteSharedFile, (_, data, session, _, _) =>
        new ValueTask<string>(JsonSerializer.Serialize(new { Ok = shared.KeepFile(session, data.Name, data.Content) }))),
]);
