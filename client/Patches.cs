using System;
using System.Linq;
using System.Reflection;
using SPTushonka.Reflection.Patching;

namespace HideoutSiege
{
    /// <summary>A patch whose target is found at run time and handed in.</summary>
    internal abstract class TargetedPatch : ModulePatch
    {
        private readonly MethodBase target;

        protected TargetedPatch(MethodBase target) { this.target = target; }

        protected override MethodBase GetTargetMethod() => target;
    }

    internal static class Patches
    {
        /// <summary>One patch on its own: if it can't go on, that's logged and the rest still go on.</summary>
        internal static bool Enable(Func<ModulePatch> make, string what = null)
        {
            try { make().Enable(); return true; }
            catch (Exception e)
            {
                Plugin.Log.LogWarning($"[siege] {what ?? "A patch"} couldn't go on: {(e.InnerException ?? e).Message}");
                return false;
            }
        }

        /// <summary>The patches that go on as the plugin loads.</summary>
        internal static void EnableAll()
        {
            Enable(() => new BonusPanelGuard());
            Enable(() => new SharedButtonPatch());
            Enable(() => new SharedButtonFollowPatch());
            Enable(() => new SharedButtonReconnectPatch());
            Enable(() => new SharedClickPatch());
            Enable(() => new SharedAreaOpenPatch());
            Enable(() => new SharedAreaClosePatch());
            Enable(() => new SharedAreaUpgradePatch());
            Enable(() => new SharedAreaUpgradeButtonPatch());
            Enable(() => new CountShotsPatch());
            Enable(() => new SiegeAreas.TemplatesPatch());
            Enable(() => new SiegeAreas.ScenePatch());
            Enable(() => new SiegeAreas.LockedStatusPatch());
            Enable(() => new SiegeAreas.LockedIconPatch());
            Enable(() => new SiegeAreas.LockedUpgradePatch());
            Enable(() => new SiegeAreas.LockedUpgradeButtonPatch());
            Enable(() => new AskFirstPatch());
            Enable(() => new SiegeBotCapPatch());
            Enable(() => new WaitingBrainsPatch());
            Enable(() => new BoarGuardsPatch());
            Enable(() => new GluharFightPatch());
            Enable(() => new KolontayPatch());
            Enable(() => new KolontayPatch.TargetPatch());
            Enable(() => new KolontayPatch.ProtectPatch());
            Enable(() => new KolontayPatch.CallOffPatch());
            Enable(() => new WaitingBotsPatch());
            Enable(() => new WaitingBotsPhysicsPatch());
            Enable(() => new ShutterDoorPatch());
            Enable(() => new StationInteractionPatch());
            Enable(() => new HideoutAfterSiegePatch());
            Enable(() => new HoldAxesPatch());
            Enable(() => new HoldCommandPatch());
            Enable(() => new DefeatBeforeTreatmentPatch());
            Enable(() => new PickupEndsPatch());
            Enable(() => new SentryNoOperatePatch());
            Enable(() => new TakeLoadoutPatch());
            Enable(() => new BotCreateWatchPatch());
            Enable(() => new AttackersAreFriendsPatch());
            Enable(() => new AttackersJudgedFriendsPatch());
            Enable(() => new WaitingLightsPatch());
            Enable(() => new DarkSightPatch());
            Enable(() => new SmokeExplodedPatch());
            Enable(() => new SmokeSightPatch());
            Enable(() => new SiegeHoldLegs());
            Enable(() => new MagazineSwapPatch());
            Enable(() => new PreloadBotsPatch());
            Enable(() => new CarrierFirstPatch());
            foreach (var target in NoBackupBotsPatch.Targets()) Enable(() => new NoBackupBotsPatch(target), "No backup bots");
            Enable(() => new SpatialAudioPatch());
            foreach (var target in SpatialOcclusionPatch.Targets()) Enable(() => new SpatialOcclusionPatch(target), "No sound occlusion");
            Enable(() => new DoorOcclusionPatch());
            Enable(() => new BotsInitPatch());
            Enable(() => new LookThroughAreaPatch());
            Enable(() => new NoDoorDetourPatch());
            Enable(() => new NoDoorPassPatch());
            Enable(() => new LegsRanPatch());
            Enable(() => new NoNearDoorStatePatch());
            Enable(() => new MoverStaysThisSidePatch());
            Enable(() => new MoverNoLongJumpPatch());
            foreach (var target in WaitingGoNowherePatch.Targets()) Enable(() => new WaitingGoNowherePatch(target), "Waiting bots go nowhere");
            Enable(() => new WaitingNoWayPatch());
            Enable(() => new SiegeNvg.GogglesPatch());
            Enable(() => new SiegeRepairs.WordsPatch());
            Enable(() => new SiegeRepairs.ViewWordsPatch());
            Enable(() => new SiegeRepairs.RecountPatch());
            Enable(() => new GameStartPatch());
            Enable(() => new GameEndPatch());
            Enable(() => new BackToMenuPatch());
            Enable(() => new SiegeShotGuard());
            Enable(() => new SiegeSmokeGuard());
            foreach (var target in RackGearReportPatch.Targets()) Enable(() => new RackGearReportPatch(target), "The rack gear report");
            foreach (var target in QuietFeetPatch.Targets()) Enable(() => new QuietFeetPatch(target), "Quiet feet");
            foreach (var target in QuietVoicePatch.Targets()) Enable(() => new QuietVoicePatch(target), "Quiet voices");
        }
    }
}
