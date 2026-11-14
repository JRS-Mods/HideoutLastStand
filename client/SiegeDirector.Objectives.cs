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
            if (SiegeGenerator.Built) Objective("generator", "Keep the generator running", "ok");
            if (HideoutCopy.Levels().TryGetValue(EAreaType.IntelligenceCenter, out int intel) && intel > 0) Objective("intel", "Keep them out of the Intelligence Center", "ok");
            SiegeState.Set("leader", waves.Length > 0 ? waves[waves.Length - 1].Name : "");
        }

        // They cut the power, or tripped it: the generator didn't keep running.
        private void GeneratorLost()
        {
            if (objectives.TryGetValue("generator", out var o) && o.State == "ok") Objective("generator", o.Text, "failed");
        }

        // One of the attackers came with a gun they took from you before, on his back.
        private void CheckCarrier(BotOwner bot)
        {
            var slung = bot.GetPlayer?.Inventory?.Equipment?.GetSlot(EFT.InventoryLogic.EquipmentSlot.SecondPrimaryWeapon)?.ContainedItem;
            if (slung == null || !slung.Id.ToString().StartsWith("5151e9e2")) return;
            carrier = bot;
            carried = slung.ShortName ?? slung.Name;
            SiegeState.Set("carrier", bot.ProfileId + "|" + carried.ToUpperInvariant());
            if (Plugin.Objectives.Value) Objective("recovered", $"Get your {carried} back: one of them has it", "open");
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} has your {carried} on his back.");
        }

        // Every half second in a wave.
        private void TrackObjectives()
        {
            if (carrier != null && carrier.IsDead && objectives.TryGetValue("recovered", out var r) && r.State == "open")
            {
                Objective("recovered", $"Get your {carried} back: it's on his body", "ok");
                SiegeState.Notify($"He's down: your {carried} is on his body", 6f);
                SiegeState.Set("carrier", "");
                carrier = null;
            }
            if (thief != null && thief.IsDead)
            {
                if (objectives.TryGetValue("theft", out var t) && t.State == "open") Objective("theft", "Stop the thief", "ok");
                if (thiefGrabbed) { SiegeState.Announce("THEFT STOPPED", 3f); Net.Broadcast(); }
                thief = null;
            }
            Surrenders();
        }

        // ---- the thief ----------------------------------------------------------------------------------------------

        // From the second wave, once a siege, one of them goes for your stash: there a few seconds, he's got something, and
        // makes for the front door. Out of it and up the stairs, he's away with the most valuable thing in your stash.
        private IEnumerator Thief(int wave)
        {
            if (!Plugin.Objectives.Value || thiefTried || wave < 1 || SiegeLauncher.Mode == SiegeLauncher.Practice || UnityEngine.Random.value > .4f) yield break;
            var stash = Area(EAreaType.Stash);
            if (stash == null) yield break;
            thiefTried = true;
            yield return new WaitForSeconds(4f);
            var bot = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && !BossOrGuard(b.Profile.Info.Settings.Role) && b != carrier).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
            if (bot == null || finished) yield break;
            thief = bot;
            Objective("theft", "Stop the thief", "open");
            SiegeState.Set("thief", bot.ProfileId);
            Vector3 at = NavMesh.SamplePosition(stash.transform.position, out var hit, 3f, NavMesh.AllAreas) ? hit.position : stash.transform.position;
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} is going for your stash at {at:F1}.");
            SiegeMarkers.Breach(at, "THIEF: YOUR STASH");
            yield return RushTo(bot, at);
            if (bot == null || bot.IsDead || finished || (bot.Position - at).sqrMagnitude > 2.5f * 2.5f) yield break;
            float done = Time.time + 3f;
            while (Time.time < done && bot != null && !bot.IsDead && !finished) yield return null;
            if (bot == null || bot.IsDead || finished) yield break;
            thiefGrabbed = true;
            SiegeState.Announce("HE'S GOT SOMETHING FROM YOUR STASH", 3f);
            Objective("theft", "Stop the thief before he's out of the front door", "open");
            // Out, and up the stairs.
            Vector3 away = SiegeBreach.Doorway + SiegeBreach.Outward * 5f;
            away = NavMesh.SamplePosition(away, out hit, 3f, NavMesh.AllAreas) ? hit.position : away;
            float giveUp = Time.time + 40f;
            while (Time.time < giveUp && bot != null && !bot.IsDead && !finished && Vector3.Dot(bot.Position - SiegeBreach.Doorway, SiegeBreach.Outward) < 3f)
            {
                yield return RushTo(bot, away);
                yield return null;
            }
            if (bot == null || bot.IsDead || finished || Vector3.Dot(bot.Position - SiegeBreach.Doorway, SiegeBreach.Outward) < 3f) yield break;
            SiegeState.Set("theft", "1");
            Objective("theft", "Stop the thief: he got away", "failed");
            SiegeState.Announce("THE THIEF GOT AWAY", 3f);
            Net.Broadcast();
            thief = null;
            try { attackers.Remove(bot); bot.LeaveData.RemoveFromMap(); }
            catch (System.Exception e) { Plugin.Log.LogWarning("[siege] The thief didn't leave: " + e.Message); }
        }

        private bool thiefTried;

        // ---- the Intelligence Center --------------------------------------------------------------------------------

        // From the third wave, now and then one goes to wreck the Intelligence Center: there long enough, and what it had is lost.
        private IEnumerator IntelSaboteur(int wave)
        {
            if (!objectives.TryGetValue("intel", out var o) || o.State != "ok" || wave < 2 || UnityEngine.Random.value > .5f) yield break;
            var centre = Area(EAreaType.IntelligenceCenter);
            if (centre == null) yield break;
            yield return new WaitForSeconds(6f);
            var bot = attackers.Where(b => b != null && !b.IsDead && !Waiting.Contains(b) && !Breachers.Contains(b) && !BossOrGuard(b.Profile.Info.Settings.Role) && b != thief && b != carrier).OrderBy(_ => UnityEngine.Random.value).FirstOrDefault();
            if (bot == null || finished) yield break;
            Vector3 at = NavMesh.SamplePosition(centre.transform.position, out var hit, 3f, NavMesh.AllAreas) ? hit.position : centre.transform.position;
            SiegeMarkers.Breach(at, "SABOTEUR: INTELLIGENCE CENTER");
            yield return RushTo(bot, at);
            if (bot == null || bot.IsDead || finished || (bot.Position - at).sqrMagnitude > 2.5f * 2.5f) yield break;
            float done = Time.time + 4f;
            while (Time.time < done && bot != null && !bot.IsDead && !finished) yield return null;
            if (bot == null || bot.IsDead || finished) yield break;
            Objective("intel", "Keep them out of the Intelligence Center: they wrecked it", "failed");
            SiegeState.Announce("THEY'VE WRECKED THE INTELLIGENCE CENTER", 3f);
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
                    if (UnityEngine.Random.value > .3f) continue;
                    Surrender(bot);
                    break;
                }
                return;
            }
            if (prisoner.IsDead) { prisoner = null; if (objectives.TryGetValue("prisoner", out var p) && p.State == "open") Objective("prisoner", "Take a prisoner: he's dead", "failed"); return; }
            // Left a minute, he thinks better of it and fights again.
            if (Time.time - surrenderedAt > 60f)
            {
                var again = prisoner;
                prisoner = null;
                Breachers.Remove(again);
                SiegePush.Release(again);
                Tell(again);
                GunBack(again);
                Objective("prisoner", "Take a prisoner: he thought better of it", "failed");
                return;
            }
            bool near = Defenders().Any(d => (d.Position - prisoner.Position).sqrMagnitude < 3f * 3f);
            if (!near) { nearPrisonerSince = -1f; return; }
            if (nearPrisonerSince < 0f) nearPrisonerSince = Time.time;
            if (Time.time - nearPrisonerSince < 2f) return;
            prisonerTaken = true;
            Objective("prisoner", "Take a prisoner", "ok");
            SiegeState.Announce("PRISONER TAKEN", 3f);
            SiegeState.Notify("He talks: you'll know who leads their next attack", 6f);
            Net.Broadcast();
            var taken = prisoner;
            prisoner = null;
            Breachers.Remove(taken);
            SiegePush.Release(taken);
            try { attackers.Remove(taken); taken.LeaveData.RemoveFromMap(); }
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
            Objective("prisoner", "Take a prisoner: stand by the one who's given up", "open");
            SiegeMarkers.Breach(bot.Position, "SURRENDERING");
            SiegeState.Announce("ONE OF THEM'S GIVING UP", 3f);
            Net.Broadcast();
            Plugin.Log.LogInfo($"[siege] A {bot.Profile.Info.Settings.Role} is giving up at {bot.Position:F1}.");
        }
    }
}
