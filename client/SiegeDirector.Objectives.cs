using System.Collections;
using System.Collections.Generic;
using System.Linq;
using EFT;
using EFT.Hideout;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege
{
    /// <summary>
    /// What's worth doing beyond holding out, each paying if you hold: keep the generator running, keep them out of the
    /// Intelligence Center, stop the thief who goes for your stash, take a prisoner, and get back a gun they stole before.
    /// The host keeps score; the HUD shows them as "objectives" = "text|state;...", state ok, failed or open.
    /// </summary>
    internal sealed partial class SiegeDirector
    {
        private readonly Dictionary<string, (string Text, string State)> objectives = new Dictionary<string, (string, string)>();
        private BotOwner carrier, thief, prisoner;
        private string carried = "";
        private bool thiefGrabbed, prisonerTaken;
        private readonly HashSet<BotOwner> askedToSurrender = new HashSet<BotOwner>();
        private float nearPrisonerSince = -1f, surrenderedAt;

        private void Objective(string key, string text, string state)
        {
            objectives[key] = (text, state);
            SiegeState.Set("objectives", string.Join(";", objectives.Values.Select(o => o.Text + "|" + o.State)));
            SiegeState.Set("met", string.Join(",", objectives.Where(o => o.Value.State == "ok").Select(o => o.Key)));
            Net.Broadcast();
        }

        private static HideoutArea Area(EAreaType type) => Object.FindObjectsOfType<HideoutArea>().FirstOrDefault(a => a.AreaTemplate != null && a.AreaTemplate.Type == type);

        // As the siege starts: the ones this hideout has.
        private void PlanObjectives()
        {
            objectives.Clear();
            if (!Plugin.Objectives.Value || SiegeLauncher.Mode == SiegeLauncher.Practice) return;
            if (SiegeGenerator.Built) Objective("generator", Loc.K("objective.generator"), "ok");
            if (HideoutCopy.Levels().TryGetValue(EAreaType.IntelligenceCenter, out int intel) && intel > 0) Objective("intel", Loc.K("objective.intel"), "ok");
            SiegeState.Set("leader", waves.Length > 0 ? waves[waves.Length - 1].Name : "");
        }

        // They cut the power, or tripped it: the generator didn't keep running.
        private void GeneratorLost()
        {
            if (objectives.TryGetValue("generator", out var o) && o.State == "ok") Objective("generator", o.Text, "failed");
        }

        /// <summary>A gun they took from you before, on this profile's back (the server gives one to an attacker each siege).</summary>
        internal static bool CarriesStolenGun(Profile profile) => StolenGunOf(profile?.Inventory?.Equipment) != null;

        private static EFT.InventoryLogic.Item StolenGunOf(EFT.InventoryLogic.InventoryEquipment equipment)
        {
            var slung = equipment?.GetSlot(EFT.InventoryLogic.EquipmentSlot.SecondPrimaryWeapon)?.ContainedItem;
            return slung != null && slung.Id.ToString().StartsWith(SiegeIds.StolenPrefix, System.StringComparison.Ordinal) ? slung : null;
        }

        // One of the attackers came with a gun they took from you before, on his back. "stolen" says how it went for the
        // server: "alive" while he is (they keep it if he gets away), "down" once he's killed (it's on his body for you to
        // take); nothing if he never came, and the gun's still theirs for another siege.
        private void CheckCarrier(BotOwner bot)
        {
            var slung = StolenGunOf(bot.GetPlayer?.Inventory?.Equipment);
            if (slung == null) return;
            carrier = bot;
            carried = GunName(slung);
            SiegeState.Set("carrier", bot.ProfileId + "|" + carried.ToUpperInvariant());
            SiegeState.Set("stolen", "alive");
            if (Plugin.Objectives.Value) Objective("recovered", Loc.K("objective.recover", carried), "open");
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} has your {carried} on his back.");
        }

        // What the gun's called, in your language: its short name ("AK-74N"), or its full name if it has no short one (a
        // modded gun can come without), or just "gun". Item.ShortName and Name are the texts' keys ("<id> ShortName"), not
        // the texts: shown as they are, the objective read "Get your 69f9... ShortName back".
        private static string GunName(EFT.InventoryLogic.Item gun)
        {
            string Said(string key)
            {
                if (string.IsNullOrEmpty(key)) return null;
                string text = null;
                try { text = key.Localized(); }
                catch (System.Exception) { }
                return string.IsNullOrWhiteSpace(text) || text == key || text.EndsWith(" ShortName") || text.EndsWith(" Name") ? null : text;
            }
            return Said(gun.ShortName) ?? Said(gun.Name) ?? Said(gun.TemplateId + " ShortName") ?? Said(gun.TemplateId + " Name") ?? Loc.T("objective.gun");
        }

        // The one with your gun is down: it's on his body. Whether or not objectives are on, and before the siege's result
        // is said (the last of a wave killed ends it before the next half-second's check).
        private void SettleCarrier()
        {
            if (carrier == null || !carrier.IsDead) return;
            SiegeState.Set("stolen", "down");
            if (objectives.TryGetValue("recovered", out var r) && r.State == "open") Objective("recovered", Loc.K("objective.recoverBody", carried), "ok");
            SiegeState.Notify(Loc.K("notice.carrierDown", carried), 6f);
            SiegeState.Set("carrier", "");
            carrier = null;
        }

        // Every half second in a wave.
        private void TrackObjectives()
        {
            SettleCarrier();
            if (thief != null && thief.IsDead)
            {
                if (objectives.TryGetValue("theft", out var t) && t.State == "open") Objective("theft", Loc.K("objective.theft"), "ok");
                if (thiefGrabbed) { SiegeState.Announce(Loc.K("banner.theftStopped"), 3f); Net.Broadcast(); }
                thief = null;
            }
            Surrenders();
        }

        // ---- the thief ----------------------------------------------------------------------------------------------

        // From the second wave, once a siege, one of them goes for your stash: there a few seconds, he's got something, and
        // makes for the front door. Out of it and up the stairs, he's away with the most valuable thing in your stash.
        private IEnumerator Thief(int wave)
        {
            if (!Plugin.Objectives.Value || thiefTried || wave < 1 || SiegeLauncher.Mode == SiegeLauncher.Practice || (!TestAlways && UnityEngine.Random.value > .4f)) yield break;
            var stash = Area(EAreaType.Stash);
            if (stash == null) yield break;
            thiefTried = true;
            yield return new WaitForSeconds(4f);
            BotOwner bot = null;
            yield return Free(30f, b => b != carrier && b != prisoner, b => bot = b);
            if (bot == null || finished) yield break;
            thief = bot;
            Objective("theft", Loc.K("objective.theft"), "open");
            SiegeState.Set("thief", bot.ProfileId);
            Vector3 at = NavMesh.SamplePosition(stash.transform.position, out var hit, 3f, NavMesh.AllAreas) ? hit.position : stash.transform.position;
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} is going for your stash at {at:F1}.");
            SiegeMarkers.Breach(at, Loc.K("marker.thief"));
            yield return RushTo(bot, at);
            if (bot == null || bot.IsDead || finished || (bot.Position - at).sqrMagnitude > 2.5f * 2.5f) yield break;
            float done = Time.time + 3f;
            while (Time.time < done && bot != null && !bot.IsDead && !finished) yield return null;
            if (bot == null || bot.IsDead || finished) yield break;
            thiefGrabbed = true;
            SiegeState.Announce(Loc.K("banner.thiefGot"), 3f);
            Objective("theft", Loc.K("objective.theftRunning"), "open");
            // Out, and up the stairs.
            Vector3 away = SiegeBreach.Doorway + SiegeBreach.Outward * 5f;
            away = NavMesh.SamplePosition(away, out hit, 3f, NavMesh.AllAreas) ? hit.position : away;
            float giveUp = Time.time + 40f;
            while (Time.time < giveUp && bot != null && !bot.IsDead && !finished && Vector3.Dot(bot.Position - SiegeBreach.Doorway, SiegeBreach.Outward) < 3f)
            {
                yield return RushTo(bot, away);
                // With one of you close, the run stops at once so he can fight: he tries again in a moment, not every frame
                // (each try sent him on his way, let him go and told him who you are).
                yield return new WaitForSeconds(.5f);
            }
            if (bot == null || bot.IsDead || finished || Vector3.Dot(bot.Position - SiegeBreach.Doorway, SiegeBreach.Outward) < 3f) yield break;
            SiegeState.Set("theft", "1");
            Objective("theft", Loc.K("objective.theftFailed"), "failed");
            SiegeState.Announce(Loc.K("banner.thiefAway"), 3f);
            Net.Broadcast();
            thief = null;
            try { DropAttacker(bot); bot.LeaveData.RemoveFromMap(); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] The thief didn't leave: " + e.Message); }
        }

        private bool thiefTried;

        // ---- the Intelligence Center --------------------------------------------------------------------------------

        // From the third wave, now and then one goes to wreck the Intelligence Center: there long enough, and what it had is lost.
        private IEnumerator IntelSaboteur(int wave)
        {
            if (!objectives.TryGetValue("intel", out var o) || o.State != "ok" || wave < 2 || (!TestAlways && UnityEngine.Random.value > .5f)) yield break;
            var centre = Area(EAreaType.IntelligenceCenter);
            if (centre == null) yield break;
            yield return new WaitForSeconds(6f);
            BotOwner bot = null;
            yield return Free(30f, b => b != thief && b != carrier && b != prisoner, b => bot = b);
            if (bot == null || finished) yield break;
            Vector3 at = NavMesh.SamplePosition(centre.transform.position, out var hit, 3f, NavMesh.AllAreas) ? hit.position : centre.transform.position;
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} is going for the Intelligence Center at {at:F1}.");
            SiegeMarkers.Breach(at, Loc.K("marker.saboteurIntel"));
            yield return RushTo(bot, at);
            if (bot == null || bot.IsDead || finished || (bot.Position - at).sqrMagnitude > 2.5f * 2.5f) yield break;
            float done = Time.time + 4f;
            while (Time.time < done && bot != null && !bot.IsDead && !finished) yield return null;
            if (bot == null || bot.IsDead || finished) yield break;
            Objective("intel", Loc.K("objective.intelFailed"), "failed");
            SiegeState.Announce(Loc.K("banner.intelWrecked"), 3f);
            Net.Broadcast();
        }

        // ---- a prisoner -----------------------------------------------------------------------------------------------

        // Badly hurt, now and then one gives up: he drops his gun and kneels. Stand by him a couple of seconds and he's
        // your prisoner, and he talks. Shoot him and he's just dead.
        private void Surrenders()
        {
            if (!Plugin.Objectives.Value || prisonerTaken || SiegeLauncher.Mode == SiegeLauncher.Practice) return;
            if (prisoner == null)
            {
                foreach (var bot in attackers)
                {
                    if (bot == null || bot.IsDead || Waiting.Contains(bot) || Breachers.Contains(bot) || bot == thief || bot == carrier || askedToSurrender.Contains(bot)) continue;
                    if (BossOrGuard(bot.Profile.Info.Settings.Role)) continue;
                    var health = bot.GetPlayer?.ActiveHealthController?.GetBodyPartHealth(EBodyPart.Common);
                    if (health == null || health.Value.Current > health.Value.Maximum * .35f) continue;
                    askedToSurrender.Add(bot);
                    if (!TestAlways && UnityEngine.Random.value > .3f) continue;
                    Surrender(bot);
                    break;
                }
                return;
            }
            if (prisoner.IsDead) { prisoner = null; if (objectives.TryGetValue("prisoner", out var p) && p.State == "open") Objective("prisoner", Loc.K("objective.prisonerDead"), "failed"); return; }
            // Left a minute, he thinks better of it and fights again.
            if (Time.time - surrenderedAt > 60f)
            {
                var again = prisoner;
                prisoner = null;
                Breachers.Remove(again);
                SiegePush.Release(again);
                Tell(again);
                GunBack(again);
                Objective("prisoner", Loc.K("objective.prisonerGone"), "failed");
                return;
            }
            if (!DefenderWithin(prisoner.Position, 3f)) { nearPrisonerSince = -1f; return; }
            if (nearPrisonerSince < 0f) nearPrisonerSince = Time.time;
            if (Time.time - nearPrisonerSince < 2f) return;
            prisonerTaken = true;
            Objective("prisoner", Loc.K("objective.prisoner"), "ok");
            SiegeState.Announce(Loc.K("banner.prisoner"), 3f);
            SiegeState.Notify(Loc.K("notice.prisonerTalks"), 6f);
            Net.Broadcast();
            var taken = prisoner;
            prisoner = null;
            Breachers.Remove(taken);
            SiegePush.Release(taken);
            try { DropAttacker(taken); taken.LeaveData.RemoveFromMap(); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] The prisoner didn't go: " + e.Message); }
        }

        private void Surrender(BotOwner bot)
        {
            prisoner = bot;
            surrenderedAt = Time.time;
            // Held where he is by the siege's own walking, so his own fighting doesn't run.
            Breachers.Add(bot);
            SiegePush.Order(bot, bot.Position);
            bot.Mover?.Stop();
            try { bot.GetPlayer.SetEmptyHands(_ => { }); } catch (System.Exception) { }
            StartCoroutine(Crouch(bot, .2f));
            Objective("prisoner", Loc.K("objective.prisonerStand"), "open");
            SiegeMarkers.Breach(bot.Position, Loc.K("marker.surrendering"));
            SiegeState.Announce(Loc.K("banner.givingUp"), 3f);
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} is giving up at {bot.Position:F1}.");
        }
    }
}
