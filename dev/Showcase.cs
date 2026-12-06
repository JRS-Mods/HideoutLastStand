using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Comfort.Common;
using EFT;
using HarmonyLib;
using UnityEngine;
using UnityEngine.AI;

namespace HideoutSiege.Dev
{
    /// <summary>
    /// SIEGE_SHOW: films a siege for the 1.0.0 test clips. You stand behind the sentry looking at the front door, and your
    /// eyes go to whatever's happening: a prisoner, the thief, the one carrying your stolen gun, whoever's setting a charge,
    /// the scout or the quiet ones in a break, the newest breach marker, else the nearest attacker. If what's watched is out of
    /// sight for a while you're moved to where it's in sight. On the host it also plays the parts a player would: the cameras
    /// at the console (switching, night vision, thermal), a shutter's switch, the breaker after a surge, standing by a
    /// prisoner, and shooting the thief and the carrier. Each of those logs "[show] &lt;test id&gt;: ..." for cutting the clips.
    /// </summary>
    internal static class Showcase
    {
        internal static readonly bool On = Environment.GetEnvironmentVariable("SIEGE_SHOW") != null;

        private static readonly FieldInfo ThiefF = AccessTools.Field(typeof(SiegeDirector), "thief"),
            PrisonerF = AccessTools.Field(typeof(SiegeDirector), "prisoner"),
            CarrierF = AccessTools.Field(typeof(SiegeDirector), "carrier"),
            GrabbedF = AccessTools.Field(typeof(SiegeDirector), "thiefGrabbed"),
            AttackersF = AccessTools.Field(typeof(SiegeDirector), "attackers"),
            MarkWhere = AccessTools.Field(typeof(SiegeMarkers), "where"),
            MarkSince = AccessTools.Field(typeof(SiegeMarkers), "since");

        private static int Sight = -1;
        private static Vector3 home;
        private static bool homeSet;
        private static Vector3 focus;
        private static bool hasFocus;
        private static string focusWhat = "", lastLogged = "";
        private static object watched;
        private static float unseenSince = -1f, lastMove = -10f, nextPick, quietSince = -1f;
        private static SiegePhase lastPhase;
        private static int lastWave = -1, woundWave = -1;
        private static float busyUntil;
        private static BotOwner lastThief, lastCarrier, lastPrisoner;
        private static float thiefGrabbedAt = -1f, carrierSeenAt = -1f;
        private static bool shutterDone, consoleBusy, surgeSeen;
        private static float surgeAt = -1f;

        private static BotOwner Field(FieldInfo f) => SiegeDirector.Instance == null || f == null ? null : f.GetValue(SiegeDirector.Instance) as BotOwner;

        private static IEnumerable<BotOwner> Attackers()
        {
            if (SiegeDirector.Instance != null && AttackersF?.GetValue(SiegeDirector.Instance) is IEnumerable<BotOwner> list) return list.Where(b => b != null && !b.IsDead).ToList();
            var bots = Singleton<IBotGame>.Instantiated ? Singleton<IBotGame>.Instance.BotsController?.Bots?.BotOwners : null;
            return bots == null ? Enumerable.Empty<BotOwner>() : bots.Where(b => b != null && !b.IsDead && !SiegeCompat.PitFollower((IPlayer)b.GetPlayer)).ToList();
        }

        private static Vector3 Eye(Player me) => me.Position + Vector3.up * 1.5f;

        // Out of the front door, on the stairs: one of you there in a break starts the next wave, so you're never put there.
        private static bool Outside(Vector3 at) => Vector3.Dot(at - SiegeBreach.Doorway, SiegeBreach.Outward) > -.4f;

        private static bool Sees(Vector3 from, Vector3 to)
        {
            if (Sight < 0) { Sight = LayerMask.GetMask("HighPolyCollider", "Terrain"); DevDriver.Log.LogInfo($"[show] Sight mask {Sight}."); }
            return Sight == 0 || !Physics.Linecast(from, to, Sight);
        }

        private static void Show(string id, string what)
        {
            string line = $"[show] {id}: {what}";
            if (line == lastLogged) return;
            lastLogged = line;
            DevDriver.Log.LogInfo(line);
        }

        internal static void Reset()
        {
            homeSet = shutterDone = consoleBusy = surgeSeen = consoleShown = false;
            consoleAt = -1f;
            lastWave = woundWave = -1;
            lastThief = lastCarrier = lastPrisoner = null;
            thiefGrabbedAt = carrierSeenAt = surgeAt = -1f;
            busyUntil = 0f;
        }

        internal static void Tick(Player me, bool host)
        {
            if (!On || me == null || SiegeCinematic.Active) return;
            var phase = SiegeState.Phase;
            if (phase == SiegePhase.None) { if (homeSet) Reset(); return; }
            if (!homeSet)
            {
                homeSet = true;
                Vector3 want = SiegeBreach.Doorway - SiegeBreach.Outward * 10.5f;
                home = NavMesh.SamplePosition(want, out var hit, 3f, NavMesh.AllAreas) ? hit.position : want;
                Move(me, home, "home, behind the sentry");
                Look(me, SiegeBreach.Doorway + Vector3.up * 1.2f, 1f);
            }
            if (phase != lastPhase || SiegeState.Wave != lastWave)
            {
                DevDriver.Log.LogInfo($"[show] Now {phase}, wave {SiegeState.Wave} of {SiegeState.TotalWaves}.");
                lastPhase = phase;
                lastWave = SiegeState.Wave;
            }
            if (host) Script(me, phase);
            if (Time.time < busyUntil || consoleBusy) return;
            if (Time.time >= nextPick) { nextPick = Time.time + .25f; Pick(me, phase); }
            if (hasFocus) Look(me, focus, Time.deltaTime);
        }

        // ---- what to look at --------------------------------------------------------------------------------------------

        private static void Pick(Player me, SiegePhase phase)
        {
            var attackers = Attackers().ToList();
            BotOwner bot = null;
            string what = "";
            var prisoner = Field(PrisonerF);
            var thief = Field(ThiefF);
            var carrier = Field(CarrierF);
            if (prisoner != null && !prisoner.IsDead) { bot = prisoner; what = "the prisoner"; }
            else if (thief != null && !thief.IsDead) { bot = thief; what = "the thief"; }
            else if (carrier != null && !carrier.IsDead) { bot = carrier; what = "your stolen gun's carrier"; }
            else if (SiegeDirector.Breachers.FirstOrDefault(b => b != null && !b.IsDead) is BotOwner breacher) { bot = breacher; what = "the one setting a charge"; }
            else if (phase == SiegePhase.Intermission && attackers.FirstOrDefault(b => !SiegeDirector.Waiting.Contains(b)) is BotOwner sneak) { bot = sneak; what = "one in during the break"; }
            if (bot == null && MarkSince != null && MarkWhere != null && Time.time - (float)MarkSince.GetValue(null) < 2.5f)
            {
                Aim((Vector3)MarkWhere.GetValue(null) + Vector3.up * 1.2f, "the newest breach marker", null);
                return;
            }
            if (bot == null)
            {
                Vector3 eye = Eye(me);
                var inside = attackers.Where(b => !SiegeDirector.Waiting.Contains(b)).OrderBy(b => (b.Position - me.Position).sqrMagnitude).ToList();
                bot = inside.FirstOrDefault(b => Sees(eye, b.Position + Vector3.up * 1.3f)) ?? inside.FirstOrDefault();
                what = "the nearest of them";
            }
            if (bot == null)
            {
                if (quietSince < 0f) quietSince = Time.time;
                // Nothing going on for a while: back to the spot behind the sentry.
                if (Time.time - quietSince > 6f && (me.Position - home).sqrMagnitude > 1f && Time.time - lastMove > 4f) Move(me, home, "home: nothing going on");
                Aim(SiegeBreach.Doorway + Vector3.up * 1.2f, "the front door", null);
                return;
            }
            quietSince = -1f;
            Aim(bot.Position + Vector3.up * 1.3f, what, bot);
            // Kept out of sight a while: go where it can be seen.
            if (Sees(Eye(me), focus)) { unseenSince = -1f; return; }
            if (unseenSince < 0f) unseenSince = Time.time;
            // Never out of the front door: one of you on the stairs starts the next wave.
            if (Time.time - unseenSince > 2.5f && Time.time - lastMove > 4f && !Outside(bot.Position)) Near(me, bot.Position, 4.5f, what);
        }

        private static void Aim(Vector3 at, string what, object who)
        {
            focus = at;
            hasFocus = true;
            if (!ReferenceEquals(who, watched) || what != focusWhat)
            {
                watched = who;
                focusWhat = what;
                unseenSince = -1f;
                DevDriver.Log.LogInfo($"[show] Watching {what} at {at:F1}.");
            }
        }

        internal static void Look(Player me, Vector3 at, float dt)
        {
            Vector3 way = at - Eye(me);
            if (way.sqrMagnitude < .01f) return;
            float yaw = Mathf.Atan2(way.x, way.z) * Mathf.Rad2Deg;
            float pitch = Mathf.Clamp(-Mathf.Asin(way.normalized.y) * Mathf.Rad2Deg, -60f, 60f);
            float k = dt >= 1f ? 1f : 1f - Mathf.Exp(-5f * dt);
            Vector2 now = me.Rotation;
            me.Rotation = new Vector2(Mathf.LerpAngle(now.x, yaw, k), Mathf.LerpAngle(now.y, pitch, k));
        }

        private static void Move(Player me, Vector3 to, string why)
        {
            me.Teleport(to, true);
            lastMove = Time.time;
            unseenSince = -1f;
            DevDriver.Log.LogInfo($"[show] Moved to {to:F1}: {why}.");
        }

        // Somewhere on the floor about `range` from it with it in sight.
        internal static bool Near(Player me, Vector3 target, float range, string what, bool outsideOk = false)
        {
            Vector3 head = target + Vector3.up * 1.3f;
            Vector3 best = default;
            float bestScore = float.MaxValue;
            for (int i = 0; i < 16; i++)
            {
                float r = range * (i < 8 ? 1f : .6f);
                float a = i * 45f * Mathf.Deg2Rad + (i < 8 ? 0f : .4f);
                Vector3 p = target + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * r;
                if (!NavMesh.SamplePosition(p, out var hit, 1.2f, NavMesh.AllAreas)) continue;
                if (Mathf.Abs(hit.position.y - target.y) > 1.5f || (!outsideOk && Outside(hit.position)) || !Sees(hit.position + Vector3.up * 1.5f, head)) continue;
                // Rather the side towards the middle of the hideout than the stairs.
                float score = (hit.position - home).sqrMagnitude;
                if (score < bestScore) { bestScore = score; best = hit.position; }
            }
            if (bestScore == float.MaxValue) return false;
            Move(me, best, "to see " + what);
            Look(me, head, 1f);
            return true;
        }

        // ---- the host's parts -------------------------------------------------------------------------------------------

        private static void Script(Player me, SiegePhase phase)
        {
            var thief = Field(ThiefF);
            var carrier = Field(CarrierF);
            var prisoner = Field(PrisonerF);

            // A shutter's switch, early in the first prep: down, then up.
            if (!shutterDone && phase == SiegePhase.Prep && SiegeShutters.All.Count > 0 && Time.time > busyUntil)
            {
                shutterDone = true;
                var shutter = SiegeShutters.All.Where(s => s != null).OrderBy(s => (s.position - home).sqrMagnitude).First();
                int index = SiegeShutters.IndexOf(shutter);
                if (Near(me, shutter.position, 3.5f, "a shutter"))
                {
                    Look(me, shutter.position + Vector3.up * 1.2f, 1f);
                    Show("G5", $"the switch rolls shutter {index} down");
                    busyUntil = Time.time + 7f;
                    Later(.8f, () => SiegeShutters.Set(index, true));
                    Later(4.5f, () => { Show("G5", $"and back up"); SiegeShutters.Set(index, false); });
                    Later(7f, () => Move(me, home, "home after the shutter"));
                }
            }

            // The cameras at the console, a few seconds into a wave: each camera, then night vision and thermal.
            if (!consoleBusy && phase == SiegePhase.Fighting && !consoleShown && SiegeCctv.Cameras.Count > 0)
            {
                // 5 s into the first wave that lasts that long (the sentry can finish a small one sooner).
                if (consoleAt < 0f || consoleWave != SiegeState.Wave) { consoleAt = Time.time + 5f; consoleWave = SiegeState.Wave; }
                if (Time.time >= consoleAt)
                {
                    consoleShown = consoleBusy = true;
                    Show("G3", $"the cameras full screen ({SiegeCctv.Cameras.Count} cameras)");
                    SiegeCctvView.Open();
                    float t = 0f;
                    for (int i = 1; i < Mathf.Min(4, SiegeCctv.Cameras.Count); i++) { t += 3f; int n = i; Later(t, () => { Show("G3", $"next camera ({n + 1})"); SiegeCctvView.Step(1); }); }
                    if (SiegeCamModes.Any)
                    {
                        t += 3f; Later(t, () => { SiegeCamModes.Next(); Show("G13", "picture: " + SiegeCamModes.Name); });
                        t += 3f; Later(t, () => { SiegeCamModes.Next(); Show("G13", "picture: " + SiegeCamModes.Name); });
                        t += 3f; Later(t, () => { while (SiegeCamModes.Mode != CamMode.Normal) SiegeCamModes.Next(); });
                    }
                    else DevDriver.Log.LogInfo("[show] G13: no night vision or thermal built.");
                    t += 3f;
                    Later(t, () => { SiegeCctvView.Close(); consoleBusy = false; Show("G3", "console closed"); });
                }
            }

            // A surge trips the breaker: a few seconds in the dark, then reset it at the generator.
            if (SiegeGenerator.Tripped && !surgeSeen) { surgeSeen = true; surgeAt = Time.time; Show("E2", "the breaker's tripped"); }
            if (surgeSeen && surgeAt > 0f && Time.time - surgeAt > 7f && SiegeGenerator.Tripped && Time.time > busyUntil)
            {
                surgeAt = -1f;
                ResetBreaker(me);
            }

            // Hurt one of them each wave from the second (SiegeState.Wave counts from 1), so one may give up; then stand by the prisoner.
            if (phase == SiegePhase.Fighting && SiegeState.Wave >= 2 && woundWave != SiegeState.Wave && prisoner == null)
            {
                Vector3 eye = Eye(me);
                var pick = Attackers().Where(b => !SiegeDirector.Waiting.Contains(b) && !SiegeDirector.Breachers.Contains(b) && b != thief && b != carrier
                        && !IsBoss(b) && (b.Position - me.Position).sqrMagnitude < 20f * 20f && Sees(eye, b.Position + Vector3.up * 1.3f)).FirstOrDefault();
                if (pick != null) { woundWave = SiegeState.Wave; Wound(pick); }
            }
            if (prisoner != null && prisoner != lastPrisoner)
            {
                lastPrisoner = prisoner;
                Show("F4", "one's giving up: standing by him");
                // Mid-wave, so standing on the stairs by him doesn't start the next one.
                Near(me, prisoner.Position, 1.6f, "the prisoner", true);
                busyUntil = Time.time + 4f;
            }
            if (prisoner != null && Time.time > busyUntil - 3.5f) Look(me, prisoner.Position + Vector3.up * .8f, Time.deltaTime);

            // The thief: watched to the stash; once he's got something, shot.
            if (thief != null && thief != lastThief) { lastThief = thief; thiefGrabbedAt = -1f; Show("F3", "one's going for the stash"); }
            if (thief != null && !thief.IsDead && GrabbedF != null && (bool)GrabbedF.GetValue(SiegeDirector.Instance))
            {
                if (thiefGrabbedAt < 0f) { thiefGrabbedAt = Time.time; Show("F3", "he's got something and runs"); }
                else if (Time.time - thiefGrabbedAt > 3f) { Show("F3", "the thief shot"); thief.GetPlayer.ActiveHealthController.Kill(EDamageType.Bullet); }
            }

            // The one with your stolen gun on his back: watched a while, then shot.
            if (carrier != null && carrier != lastCarrier) { lastCarrier = carrier; carrierSeenAt = -1f; Show("D7", "one has your stolen gun on his back"); }
            if (carrier != null && !carrier.IsDead && Sees(Eye(me), carrier.Position + Vector3.up * 1.3f))
            {
                if (carrierSeenAt < 0f) carrierSeenAt = Time.time;
                else if (Time.time - carrierSeenAt > 8f) { Show("F5", "the carrier shot"); carrier.GetPlayer.ActiveHealthController.Kill(EDamageType.Bullet); }
            }
        }

        private static bool consoleShown;
        private static float consoleAt = -1f;
        private static int consoleWave = -1;

        private static bool IsBoss(BotOwner b)
        {
            var role = b.Profile.Info.Settings.Role;
            return role.ToString().StartsWith("boss") || role.ToString().StartsWith("follower");
        }

        // Down to about a quarter: arms, legs and stomach nearly gone, the chest at 40%, the head untouched.
        private static void Wound(BotOwner bot)
        {
            var health = bot.GetPlayer?.ActiveHealthController;
            if (health == null) return;
            void Cut(EBodyPart part, float keep)
            {
                var h = health.GetBodyPartHealth(part);
                float damage = h.Current - h.Maximum * keep;
                if (damage > 0f) health.ApplyDamage(part, damage, new EFT.Ballistics.DamageInfo { DamageType = EDamageType.Bullet, Damage = damage, Direction = Vector3.forward });
            }
            foreach (var part in new[] { EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg, EBodyPart.Stomach }) Cut(part, .15f);
            Cut(EBodyPart.Chest, .4f);
            var common = health.GetBodyPartHealth(EBodyPart.Common);
            DevDriver.Log.LogInfo($"[show] F4: wounded a {bot.Profile.Info.Settings.Role} to {common.Current:F0} of {common.Maximum:F0}.");
        }

        private static void ResetBreaker(Player me)
        {
            var owner = (Singleton<AbstractGame>.Instance as BaseLocalGame<EftGamePlayerOwner>)?.PlayerOwner;
            var trigger = UnityEngine.Object.FindObjectsOfType<EFT.Hideout.HideoutInteractionTrigger>()
                .FirstOrDefault(t => t.transform.root.name == SiegeGenerator.Station && t.gameObject.activeInHierarchy && t.GetComponent<Collider>() != null);
            if (owner == null || trigger == null) { DevDriver.Log.LogWarning("[show] E2: no generator to reset."); return; }
            Vector3 at = trigger.GetComponent<Collider>().bounds.center;
            Vector3 from = NavMesh.SamplePosition(new Vector3(at.x, 0f, at.z + 1.6f), out var hit, 2f, NavMesh.AllAreas) ? hit.position : new Vector3(at.x, 0f, at.z + 1.6f);
            Move(me, from, "the generator, to reset the breaker");
            Look(me, at, 1f);
            busyUntil = Time.time + 6f;
            Later(1.5f, () =>
            {
                var state = InteractionContextHelper.GetAvailableActions(owner, trigger);
                var action = state?.Actions?.FirstOrDefault();
                Show("E2", $"at the generator: '{action?.Name}'");
                action?.Action();
            });
            Later(4f, () => Show("E2", $"lights back: tripped {SiegeGenerator.Tripped}"));
            Later(6f, () => Move(me, home, "home after the breaker"));
        }

        // ---- a few things a little later ------------------------------------------------------------------------------

        private static readonly List<(float At, Action Do)> later = new List<(float, Action)>();

        private static void Later(float after, Action act) => later.Add((Time.time + after, act));

        internal static void RunLater()
        {
            for (int i = later.Count - 1; i >= 0; i--)
            {
                if (Time.time < later[i].At) continue;
                var act = later[i].Do;
                later.RemoveAt(i);
                try { act(); }
                catch (Exception e) { DevDriver.Log.LogWarning("[show] " + e.Message); }
            }
        }
    }
}
