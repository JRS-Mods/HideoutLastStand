namespace HideoutSiege.Server;

/// <summary>
/// The siege's rooms, built onto the hideout with Hideout Extensions (their spots are in the mod's hideoutextensions folder):
/// the Surveillance room (cameras, the camera alarm, night vision, thermal, breach detection), the Shutter control room
/// (shutters on every doorway) and the Barracks (where PIT Fireteams teammates defend from). Without Hideout Extensions
/// there are no rooms, and what they'd hold is built at the Security station as before.
/// </summary>
public static class SiegeRooms
{
    public const string Surveillance = "6a5e6e1e0000000000100001", Shutters = "6a5e6e1e0000000000100002", Barracks = "6a5e6e1e0000000000100003";

    private static bool? present;

    /// <summary>Hideout Extensions' server mod is loaded, so the rooms can be built.</summary>
    // Off for now: the rooms are being replaced by areas of their own, put in rooms you've already built.
    public static bool Present => present ??= false;

    /// <summary>Where it's built: its room's own place when there are rooms, otherwise where it says.</summary>
    public static string PlaceOf(DoorUpgrade upgrade) => upgrade.Room is not null && Present ? RoomPlace(upgrade.Room) : upgrade.Place;

    public static string RoomPlace(string room) => room switch { Surveillance => "surveillance", Shutters => "shutters", _ => "room" };

    public static string RoomName(string room, string language) => SiegeLang.In(language, room switch
    {
        Surveillance => "room.surveillance", Shutters => "room.shutters", _ => "room.barracks",
    });

    /// <summary>The room's been built (a room is a build of Hideout Extensions', kept like any other).</summary>
    public static bool Built(SPTarkov.Server.Core.Models.Eft.Common.PmcData pmc, string room)
    {
        var improvements = pmc.Hideout?.Improvements;
        if (improvements is null || !improvements.TryGetValue(new SPTarkov.Server.Core.Models.Common.MongoId(room), out var progress) || progress is null) return false;
        return progress.Completed == true || (progress.ImproveCompleteTimestamp is long done && done > 0 && done <= DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }
}
