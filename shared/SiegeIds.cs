namespace HideoutSiege
{
    /// <summary>Names both the server and the client need to agree on.</summary>
    internal static class SiegeIds
    {
        // The siege borrows an unused location slot, so mods that skip the real hideout treat it as an ordinary raid.
        public const string LocationId = "Suburbs";
        public const string HideoutPreset = "assets/content/locations/_presets/bunker.scenespreset.bundle";
        public const string RouteState = "/hideoutsiege/state";
        public const string RouteTrigger = "/hideoutsiege/trigger";
        // How the siege plays (difficulty, timings, which parts are on): the server's config.json sets it.
        public const string RouteRules = "/hideoutsiege/rules";
        public const string RouteResult = "/hideoutsiege/result";
        public const string RouteGear = "/hideoutsiege/gear";
        public const string RouteDoor = "/hideoutsiege/door";
        public const string RouteDefeatSeen = "/hideoutsiege/defeatseen";
        // Turning the defence down: what they'll take, then what the game took out of the stash.
        public const string RouteDecline = "/hideoutsiege/decline";
        public const string RouteDeclined = "/hideoutsiege/declined";
        // A siege of your own: "practice" or "endless" (or "" for the invasion), said before it starts.
        public const string RouteMode = "/hideoutsiege/mode";
        // Everything you build for the siege in the hideout, and what's broken; and a siege saying what it broke.
        public const string RouteProjects = "/hideoutsiege/projects";
        public const string RouteDamage = "/hideoutsiege/damage";
        public const string RouteShutters = "/hideoutsiege/shutters";
        // The automated sentries: how many a player has and what's loaded in them; and, after a siege, what they fired.
        public const string RouteSentry = "/hideoutsiege/sentry";
        public const string RouteSentryUsed = "/hideoutsiege/sentryused";
        // Who put a sentry down (kept per hideout), so its rounds and its kills are theirs.
        public const string RouteSentryPlaced = "/hideoutsiege/sentry/placed";
        // A player's hideout, said by their game as they start the defence; and, for a Fika headless, whose siege it's hosting.
        public const string RouteLayout = "/hideoutsiege/layout";
        public const string RouteOwner = "/hideoutsiege/owner";
        // The Shared Hideout: going in and out, where everyone inside is, and the decor and rooms files they share.
        public const string RouteSharedEnter = "/hideoutsiege/shared/enter";
        public const string RouteSharedLeave = "/hideoutsiege/shared/leave";
        public const string RouteSharedPos = "/hideoutsiege/shared/pos";
        public const string RouteSharedFiles = "/hideoutsiege/shared/files";
        public const string RouteSharedRacks = "/hideoutsiege/shared/racks";
        public const string RouteSharedFile = "/hideoutsiege/shared/file";
        // How the shared hideout starts (the first one in chooses whose hideout to copy), and each player's own layouts to copy from.
        public const string RouteSharedStart = "/hideoutsiege/shared/start";
        public const string RouteSharedOwn = "/hideoutsiege/shared/own";
        // One editor at a time in the shared hideout: a lock on decorating, building, or one area.
        public const string RouteSharedLock = "/hideoutsiege/shared/lock";
        public const string RouteSharedUnlock = "/hideoutsiege/shared/unlock";
        public const string RouteSharedState = "/hideoutsiege/shared/state";
        // The shared hideout as it stands, for a game inside to bring its scene up to date with the others' changes.
        public const string RouteSharedHideout = "/hideoutsiege/shared/hideout";
        public const string RouteSharedTrigger = "/hideoutsiege/shared/trigger";
        // Copies of what's on your real racks, as they appear in a siege, all start with this.
        public const string GearPrefix = "5151e9e0";
        // A gun they stole from you before, on an attacker's back: its id starts with this, so the game can tell who has it.
        public const string StolenPrefix = "5151e9e2";
        // On the loading screen, before the bots are made: the attackers a siege will send (role and difficulty), so the
        // server gives a stolen gun to one of them and not to one of the game's spare bots, who never come in.
        public const string RouteStolenExpect = "/hideoutsiege/stolen/expect";
        // A player's game says whose siege it's in, and is told which stash box is theirs.
        public const string RouteJoin = "/hideoutsiege/join";
        // The stash boxes in the siege, kept inside the Stash station: one each, of a set size. What a player puts in
        // theirs goes to their real stash. Each one's id is this and its number (two hex digits).
        public const string StashBoxPrefix = "5151e9e1000000000000b0";
        public const int StashBoxes = 8;
        public static string StashBoxId(int number) => StashBoxPrefix + number.ToString("x2");
        public static bool IsStashBox(string id) => id != null && id.StartsWith(StashBoxPrefix);
        // A box nobody owns with a big grid that takes anything: the developers' junkbox, renamed "Stash" for the siege.
        public const string StashBoxTemplate = "5c0a5f6c86f774753654890e";
        // The security tablet: carried in a raid, it shows the hideout.
        public const string TabletTemplate = "6a5e6e1e00000000000a0001";
        // The automated sentry (a case for one 7.62x54R box), and its place on Prapor's shelf.
        public const string SentryTemplate = "6a5e6e1e00000000000a0002", SentryOffer = "6a5e6e1e00000000000a0003";
        // Its model's asset bundle, as the game asks for it and as it lies in the server mod's bundles folder.
        public const string TabletBundle = "assets/hideoutsiege/item_spec_tablet.bundle";
    }
}
