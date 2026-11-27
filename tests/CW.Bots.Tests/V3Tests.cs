using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CW.Bots.Core;
using Xunit;

namespace CW.Bots.Tests
{
    public class GazeTests
    {
        [Fact]
        public void NobodyRestsTheirViewMoreThanFiveDegreesDownOnFlatGround()
        {
            var rng = new Rng(3);
            for (int i = 0; i < 5000; i++)
            {
                float skill = rng.Value;
                float rest = Gaze.RestPitch(SkillProfile.For(skill).CrosshairPlacement, Gaze.RollBias(rng));
                Assert.InRange(rest, -2f, Gaze.MaxRestPitch);
                // Flat ground, bumps and kerbs included: the travelling view is the resting view.
                Assert.Equal(rest, Gaze.TravelPitch(rest, rng.Range(-0.3f, 0.3f), rng.Range(1f, 8f)));
            }
            Assert.True(Gaze.MaxRestPitch <= 5f);
        }

        [Fact]
        public void RecruitsSagMoreThanPros()
        {
            Assert.True(Gaze.RestPitch(SkillProfile.For(0.05f).CrosshairPlacement, 0f) > Gaze.RestPitch(SkillProfile.For(0.95f).CrosshairPlacement, 0f) + 1.5f);
        }

        [Fact]
        public void StairsTiltTheViewWithTheGround()
        {
            Assert.True(Gaze.TravelPitch(1f, -3f, 4f) > 20f, "going down a staircase looks down it");
            Assert.True(Gaze.TravelPitch(1f, 3f, 4f) < -20f, "going up looks up");
        }
    }

    public class PlaybookTests
    {
        private static Persona AnyPersona(Rng rng, float skill) { return Persona.Roll(rng, skill); }

        [Fact]
        public void RowsAreInEnumOrderAndComplete()
        {
            var moves = (Move[])Enum.GetValues(typeof(Move));
            Assert.Equal(moves.Length, Playbook.Rows.Length);
            for (int i = 0; i < moves.Length; i++)
            {
                Assert.Equal(moves[i], Playbook.Rows[i].Id);
                Assert.Equal(SkillProfile.TierCount, Playbook.Rows[i].Rate.Length);
                Assert.False(string.IsNullOrEmpty(Playbook.Rows[i].Name));
                Assert.False(string.IsNullOrEmpty(Playbook.Rows[i].What));
            }
        }

        [Fact]
        public void RecruitsNeverRollMovesTheirTierDoesNotKnow()
        {
            var rng = new Rng(7);
            var all = Needs.SourceMovement | Needs.Penetration | Needs.Support | Needs.Grenades;
            foreach (var row in Playbook.Rows)
            {
                for (int tier = 0; tier < SkillProfile.TierCount; tier++)
                {
                    if (row.Rate[tier] > 0f) continue;
                    for (int i = 0; i < 4000; i++)
                    {
                        float skill = MathX.Clamp((tier + rng.Value) / SkillProfile.TierCount, 0f, 0.9999f);
                        var ctx = new MoveContext { Skill = skill, Who = AnyPersona(rng, skill), Pressure = rng.Value, Have = all, ModeScale = rng.Range(0.5f, 3f) };
                        Assert.False(Playbook.Roll(rng, row.Id, ctx), SkillProfile.NameOf(tier) + " rolled " + row.Name);
                    }
                }
            }
            // The headline: a recruit never pulls the pro moves.
            foreach (var m in new[] { Move.JumpPeek, Move.StrafeJump, Move.CrouchSpam, Move.Prefire, Move.JigglePeek, Move.CounterStrafe })
                Assert.False(Playbook.Knows(m, 0.2f), m + " known to a recruit");
        }

        [Fact]
        public void ProsUseTheirMovesAtThePlannedRates()
        {
            var rng = new Rng(21);
            var all = Needs.SourceMovement | Needs.Penetration | Needs.Support | Needs.Grenades;
            float pro = SkillProfile.CentreOf(3);
            foreach (var row in Playbook.Rows)
            {
                int hits = 0, n = 20000;
                var ctx = new MoveContext { Skill = pro, Have = all, ModeScale = 1f };
                for (int i = 0; i < n; i++) if (Playbook.Roll(rng, row.Id, ctx)) hits++;
                float got = hits / (float)n;
                Assert.InRange(got, row.Rate[3] - 0.02f, row.Rate[3] + 0.02f);
            }
        }

        [Fact]
        public void VeteransDoTheProMovesMoreRarely()
        {
            float vet = SkillProfile.CentreOf(2), pro = SkillProfile.CentreOf(3);
            foreach (var m in new[] { Move.CrouchSpam, Move.JigglePeek, Move.Prefire, Move.JumpPeek, Move.StrafeJump, Move.CounterStrafe, Move.SlicePie, Move.Wallbang })
                Assert.True(Playbook.Rate(m, vet) < Playbook.Rate(m, pro), m.ToString());
            // And the beginner habits fade with skill.
            Assert.True(Playbook.Rate(Move.SprayAndPray, 0.1f) > Playbook.Rate(Move.SprayAndPray, vet) * 3f);
            Assert.True(Playbook.Rate(Move.AccidentalShot, 0.1f) > Playbook.Rate(Move.AccidentalShot, pro) * 3f);
        }

        [Fact]
        public void AMoveNeedsWhatTheGameOffers()
        {
            float pro = SkillProfile.CentreOf(3);
            var ctx = new MoveContext { Skill = pro, ModeScale = 1f, Have = Needs.None };
            Assert.Equal(0f, Playbook.Chance(Move.StrafeJump, ctx));
            Assert.Equal(0f, Playbook.Chance(Move.Wallbang, ctx));
            Assert.Equal(0f, Playbook.Chance(Move.Mortar, ctx));
            Assert.Equal(0f, Playbook.Chance(Move.Grenade, ctx));
            ctx.Have = Needs.SourceMovement;
            Assert.True(Playbook.Chance(Move.StrafeJump, ctx) > 0f);
        }

        [Fact]
        public void AccidentalShotsAreVeryRare()
        {
            foreach (float s in new[] { 0.1f, 0.4f, 0.6f, 0.9f })
                Assert.InRange(Playbook.Rate(Move.AccidentalShot, s), 0.001f, 0.025f);
            Assert.True(Playbook.Row(Move.AccidentalShot).Cooldown >= 30f);
        }

        [Fact]
        public void CooldownsHold()
        {
            var log = new MoveLog();
            var rng = new Rng(5);
            var ctx = new MoveContext { Skill = 0.9f, ModeScale = 100f };
            Assert.True(log.Try(rng, Move.JumpPeek, ctx, 10f));
            Assert.False(log.Try(rng, Move.JumpPeek, ctx, 12f));
            Assert.True(log.Try(rng, Move.JumpPeek, ctx, 10f + Playbook.Row(Move.JumpPeek).Cooldown));
            Assert.Equal(2, log.Count(Move.JumpPeek));
        }

        [Fact]
        public void EveryModeHasARowAndGunGameHasNoSupports()
        {
            foreach (int id in new[] { ModeTable.Deathmatch, ModeTable.TeamElimination, ModeTable.TargetDesignation, ModeTable.TacticalConquest, ModeTable.GunGame })
            {
                var row = ModeTable.For(id);
                Assert.Equal(id, row.Id);
                Assert.Equal(Playbook.Rows.Length, row.MoveScale.Length);
            }
            Assert.Equal(0f, ModeTable.For(ModeTable.GunGame).MoveScale[(int)Move.Mortar]);
            Assert.Equal(ModeTable.TeamElimination, ModeTable.For(777).Id);
            Assert.True(ModeTable.For(ModeTable.TargetDesignation).LifeValue > ModeTable.For(ModeTable.GunGame).LifeValue);
        }
    }

    public class AimGapTests
    {
        [Fact]
        public void TheHandGapBetweenRecruitAndProIsAtMostHalfOfWhatItWas()
        {
            var lo = SkillProfile.For(0f);
            var hi = SkillProfile.For(1f);
            float oldReaction = AimGap.OldReactionRecruit - AimGap.OldReactionPro;
            float oldError = AimGap.OldErrorRecruit - AimGap.OldErrorPro;
            Assert.True(lo.ReactionMedian - hi.ReactionMedian <= oldReaction * 0.5f + 1e-4f);
            Assert.True(lo.EndpointError - hi.EndpointError <= oldError * 0.5f + 1e-4f);
            Assert.True(lo.ReactionMedian > hi.ReactionMedian);
        }

        [Fact]
        public void SkillShowsInTheHeadAndFeetFarMoreThanInTheHand()
        {
            var lo = SkillProfile.For(0.05f);
            var hi = SkillProfile.For(0.95f);
            Assert.True(hi.ReactionMedian / lo.ReactionMedian > 0.55f, "a pro's reaction is not twice a recruit's");
            Assert.True(hi.CrosshairPlacement > lo.CrosshairPlacement * 5f);
            Assert.True(hi.CornerChecking > lo.CornerChecking * 5f);
            Assert.True(hi.GameSense > lo.GameSense + 0.7f);
            Assert.True(hi.Positioning > lo.Positioning + 0.6f);
            Assert.Equal("pro", SkillProfile.NameOf(3));
        }
    }

    public class ChatV3Tests
    {
        private static ChatBook Defaults()
        {
            using (var s = typeof(ChatBook).Assembly.GetManifestResourceStream("CW.Bots.ChatDefaults.txt"))
            using (var r = new StreamReader(s))
                return ChatBook.Parse(r.ReadToEnd());
        }

        [Fact]
        public void EveryDefaultLineIsGroundedAndShort()
        {
            var book = Defaults();
            Assert.Empty(book.Dropped);
            foreach (string cat in book.CategoryNames)
                foreach (var line in book.Lines(cat))
                {
                    Assert.True(line.Text.Length <= 34, "too long for pub chat: " + line.Text);
                    Assert.True(ChatLint.Sound(line, cat), line.Text);
                }
        }

        [Fact]
        public void ALineThatClaimsAFactWithoutItsTagIsDropped()
        {
            var book = ChatBook.Parse("[death]\nnice headshot\nhs: nice headshot\ntoxic: stop camping\ncamper: stop camping\nu peeked wide\nns\n");
            Assert.Equal(3, book.Dropped.Count);
            Assert.Equal(3, book.Count("death"));
        }

        [Fact]
        public void NoLineIsEverPickedWithoutItsFactBeingTrue()
        {
            var book = Defaults();
            var rng = new Rng(99);
            var cats = book.CategoryNames.ToArray();
            int picked = 0;
            for (int i = 0; i < 60000; i++)
            {
                float skill = rng.Value;
                var facts = (Fact)(int)(rng.NextULong() & rng.NextULong() & 0x7FFFFFF);
                if (rng.Chance(0.3f)) facts = Fact.None;
                var sp = new Speaker
                {
                    P = Persona.Roll(rng, skill), Tilt = rng.Value, Confidence = rng.Value,
                    Raging = rng.Chance(0.1f), TeamGame = rng.Chance(0.5f), Facts = facts
                };
                string cat = cats[rng.Next(cats.Length)];
                string text = book.Pick(rng, cat, sp);
                if (text == null) continue;
                picked++;
                var said = new ChatLine { Text = text, Tags = new string[0], Facts = facts };
                Assert.True(ChatLint.Ungrounded(said, ChatLint.Implied(cat)) == Fact.None, "\"" + text + "\" said with facts " + facts);
            }
            Assert.True(picked > 30000);
        }

        [Fact]
        public void FactLinesAreUsedWhenTheFactIsTrue()
        {
            var book = Defaults();
            var rng = new Rng(4);
            var p = Persona.Roll(rng, 0.5f);
            int knifeLines = 0;
            for (int i = 0; i < 400; i++)
            {
                string t = book.Pick(rng, "death", new Speaker { P = p, Facts = Fact.Knife });
                if (t != null && t.ToLowerInvariant().Contains("kni")) knifeLines++;
            }
            Assert.True(knifeLines > 60, "knife deaths should often get a knife line, got " + knifeLines);
        }

        private sealed class Sim
        {
            internal readonly ChatDirector Dir = new ChatDirector();
            internal readonly Persona[] Bots;
            internal readonly Rng Rng;

            internal Sim(ulong seed, int bots, float strength)
            {
                Rng = new Rng(seed);
                Bots = Enumerable.Range(0, bots).Select(i => Persona.Roll(Rng, Rng.Value).Tempered(strength)).ToArray();
                Dir.NewMatch();
                Dir.SetLobby(Enumerable.Range(0, bots).ToArray(), Bots.Select(b => b.Chattiness).ToArray(), Rng);
            }

            internal void Ask(int who, ChatEvent ev, Fact facts, float now, bool dead)
            {
                Dir.Allow(new ChatAsk
                {
                    Who = who, Event = ev, Facts = facts, Chattiness = Bots[who].Chattiness, Toxicity = Bots[who].Toxicity,
                    Dead = dead, InCombat = !dead && Rng.Chance(0.5f)
                }, now, Rng);
            }

            /// <summary>A busy ten-minute match: a kill every three seconds, the human in a third of them.</summary>
            internal void RunMatch()
            {
                int n = Bots.Length;
                for (int who = 0; who < n; who++) Ask(who, ChatEvent.Hello, Fact.None, 2f + who, false);
                for (float t = 20f; t < 600f; t += 3f)
                {
                    int killer = Rng.Next(n), victim = Rng.Next(n);
                    Fact f = (Fact)(int)(Rng.NextULong() & Rng.NextULong() & 0xFFFFFF);
                    if (Rng.Chance(0.33f)) f |= Fact.Human; else f &= ~Fact.Human;
                    Ask(killer, ChatEvent.Kill, f, t, false);
                    Ask(victim, ChatEvent.Death, f, t + 0.5f, true);
                    if (Rng.Chance(0.05f)) Ask(killer, ChatEvent.Streak, f | Fact.Streak, t + 1f, false);
                    if (Rng.Chance(0.03f)) Ask(Rng.Next(n), ChatEvent.HumanStreak, Fact.Human, t + 1.5f, false);
                    if (Rng.Chance(0.01f)) Ask(Rng.Next(n), ChatEvent.Status, Fact.None, t + 2f, false);
                    if (Rng.Chance(0.004f)) Ask(Rng.Next(n), ChatEvent.Outburst, Fact.None, t + 2f, true);
                    if (((int)t - 20) % 120 == 117) for (int who = 0; who < n; who++) Ask(who, ChatEvent.RoundEnd, Fact.None, t + 2.5f, false);
                }
                Dir.MatchEnded();
                for (int who = 0; who < n; who++) Ask(who, ChatEvent.MatchEnd, Fact.None, 600f + who * 0.3f, false);
            }
        }

        [Fact]
        public void ATenMinuteTwelveBotMatchIsQuietAndHalfTheLobbySaysNothing()
        {
            int total = 0, worst = 0, runs = 300;
            for (int seed = 1; seed <= runs; seed++)
            {
                var sim = new Sim((ulong)seed, 12, Persona.DefaultStrength);
                sim.RunMatch();
                Assert.True(sim.Dir.Lines < 25, "seed " + seed + ": " + sim.Dir.Lines + " lines");
                Assert.True(sim.Dir.Speakers <= 6, "seed " + seed + ": " + sim.Dir.Speakers + " of 12 spoke");
                total += sim.Dir.Lines;
                worst = Math.Max(worst, sim.Dir.Lines);
            }
            // Quiet, not dead: a typical match still has some talk.
            Assert.InRange(total / (float)runs, 5f, 22f);
        }

        [Fact]
        public void BigAndSmallLobbiesStayQuietToo()
        {
            foreach (int bots in new[] { 2, 4, 8, 16, 31 })
                for (int seed = 1; seed <= 60; seed++)
                {
                    var sim = new Sim((ulong)(seed * 31 + bots), bots, 1f);
                    sim.RunMatch();
                    Assert.True(sim.Dir.Lines < 25, bots + " bots: " + sim.Dir.Lines + " lines");
                    Assert.True(sim.Dir.Speakers <= Math.Max(1, bots / 2), bots + " bots: " + sim.Dir.Speakers + " spoke");
                }
        }

        [Fact]
        public void NobodyTypesInTheMiddleOfAFight()
        {
            var dir = new ChatDirector();
            var rng = new Rng(1);
            dir.NewMatch();
            dir.SetLobby(new[] { 0, 1, 2 }, new[] { 0.9f, 0.9f, 0.9f }, rng);
            for (int i = 0; i < 2000; i++)
                Assert.False(dir.Allow(new ChatAsk { Who = i % 3, Event = ChatEvent.Outburst, Chattiness = 1f, InCombat = true }, i, rng));
        }

        [Fact]
        public void ABotAnswersToItsOwnNameEvenIfItIsAQuietOne()
        {
            var dir = new ChatDirector();
            var rng = new Rng(2);
            dir.NewMatch();
            dir.SetLobby(new[] { 0, 1, 2, 3, 4, 5 }, new[] { 0.9f, 0.8f, 0.1f, 0.1f, 0.1f, 0.1f }, rng);
            int quiet = Enumerable.Range(0, 6).First(i => !dir.IsVoice(i));
            Assert.False(dir.Allow(new ChatAsk { Who = quiet, Event = ChatEvent.Reply }, 1f, rng));
            Assert.True(dir.Allow(new ChatAsk { Who = quiet, Event = ChatEvent.Reply, Addressed = true }, 1f, rng));
        }
    }

    public class StuckLadderTests
    {
        private const float Dt = 1f / 60f;

        [Fact]
        public void ABotThatCannotMoveClimbsTheLadderAndRespawnsInsideTwelveSeconds()
        {
            var ladder = new StuckLadder();
            var steps = new List<StuckStep>();
            float respawnAt = -1f;
            for (float t = 0f; t < 12f && respawnAt < 0f; t += Dt)
            {
                var s = ladder.Tick(Dt, 5f, 0f, 5f, true, 0f, 5f);
                if (s != StuckStep.None) steps.Add(s);
                if (s == StuckStep.Respawn) respawnAt = t;
            }
            Assert.Equal(new[] { StuckStep.Sidestep, StuckStep.Hop, StuckStep.BackOff, StuckStep.Repath, StuckStep.NewGoal, StuckStep.Nudge, StuckStep.Respawn }, steps.ToArray());
            Assert.InRange(respawnAt, 0f, 12f);
        }

        [Fact]
        public void WrigglingOnTheSpotDoesNotResetTheBigClock()
        {
            var ladder = new StuckLadder();
            bool respawned = false;
            for (float t = 0f; t < 12f && !respawned; t += Dt)
            {
                // Circling a crate at full speed inside a metre: fast feet, going nowhere.
                float x = (float)Math.Cos(t * 6f) * 0.5f, z = (float)Math.Sin(t * 6f) * 0.5f;
                respawned = ladder.Tick(Dt, x, 0f, z, true, 3f, 5f) == StuckStep.Respawn;
            }
            Assert.True(respawned);
        }

        [Fact]
        public void AWalkingBotOrOneHoldingASpotNeverTriggersIt()
        {
            var ladder = new StuckLadder();
            for (float t = 0f; t < 60f; t += Dt)
                Assert.Equal(StuckStep.None, ladder.Tick(Dt, t * 2.2f, 0f, 0f, true, 2.2f, 2.2f));
            ladder.Reset();
            for (float t = 0f; t < 60f; t += Dt)
                Assert.Equal(StuckStep.None, ladder.Tick(Dt, 1f, 0f, 1f, false, 0f, 0f));
        }

        [Fact]
        public void GettingFreeStartsOver()
        {
            var ladder = new StuckLadder();
            for (float t = 0f; t < 3f; t += Dt) ladder.Tick(Dt, 0f, 0f, 0f, true, 0f, 5f);
            Assert.True(ladder.Jammed);
            ladder.Tick(Dt, 3f, 0f, 0f, true, 5f, 5f);
            Assert.False(ladder.Jammed);
            Assert.Equal(0f, ladder.JamFor);
        }
    }

    public class EdgeMemoryTests
    {
        [Fact]
        public void ThreeBlamesBlockAStretchAndItSurvivesSaving()
        {
            var m = new EdgeMemory();
            m.Blame(4, 9);
            Assert.True(m.Penalty(4, 9) > 0f);
            Assert.False(m.Blocked(4, 9));
            m.Blame(4, 9);
            m.Blame(4, 9);
            m.Blame(4, 9);
            Assert.True(m.Blocked(4, 9));
            Assert.False(m.Blocked(9, 4));
            Assert.Equal(0f, m.Penalty(1, 2));

            var w = new StringWriter();
            m.Save(w, 100, 300);
            var back = EdgeMemory.Load(new StringReader(w.ToString()), 100, 300);
            Assert.True(back.Blocked(4, 9));
            Assert.Equal(1, back.Count);
            // A re-baked map (different counts) starts clean, and so does a broken file.
            Assert.Equal(0, EdgeMemory.Load(new StringReader(w.ToString()), 101, 300).Count);
            Assert.Equal(0, EdgeMemory.Load(new StringReader("garbage\n1 2 3\n"), 100, 300).Count);
            Assert.Equal(0, EdgeMemory.Load(null, 100, 300).Count);
        }
    }

    public class GameLevelTests
    {
        /// <summary>Links as the nav grid keeps them: for each place, where one can go from it.</summary>
        private static void Graph(int count, int[][] links, out int[] start, out int[] to)
        {
            var list = new System.Collections.Generic.List<int>();
            start = new int[count + 1];
            for (int n = 0; n < count; n++)
            {
                start[n] = list.Count;
                for (int k = 0; k < links.Length; k++) if (links[k][0] == n) list.Add(links[k][1]);
            }
            start[count] = list.Count;
            to = list.ToArray();
        }

        [Fact]
        public void Places_with_no_way_out_leave_the_map()
        {
            // 0..9: a ring walked both ways (the arena). 10..12: a sealed room. 13,14: a pit one can
            // drop into from 3. 15,16: a ledge one can drop off onto 5.
            var links = new System.Collections.Generic.List<int[]>();
            for (int i = 0; i < 10; i++) { links.Add(new[] { i, (i + 1) % 10 }); links.Add(new[] { (i + 1) % 10, i }); }
            links.Add(new[] { 10, 11 }); links.Add(new[] { 11, 10 }); links.Add(new[] { 11, 12 }); links.Add(new[] { 12, 11 });
            links.Add(new[] { 3, 13 }); links.Add(new[] { 13, 14 }); links.Add(new[] { 14, 13 });
            links.Add(new[] { 15, 16 }); links.Add(new[] { 16, 15 }); links.Add(new[] { 16, 5 });
            int[] start, to;
            Graph(17, links.ToArray(), out start, out to);

            bool[] keep;
            int[] region;
            Assert.Equal(1, NavPrune.Sort(17, start, to, out keep, out region, 5));
            Assert.NotNull(keep);
            for (int i = 0; i < 10; i++) { Assert.True(keep[i]); Assert.Equal(0, region[i]); }
            for (int i = 10; i <= 14; i++) Assert.False(keep[i], "place " + i + " has no way to the arena");
            Assert.True(keep[15] && keep[16], "a ledge one can drop from stays");
            Assert.True(region[15] < 0 && region[16] < 0, "but nobody is sent up there");
        }

        [Fact]
        public void Two_big_parts_with_no_link_are_two_regions()
        {
            // 0..19 and 20..31: two rings the bake found no way between. 32..34: a sealed box.
            var links = new System.Collections.Generic.List<int[]>();
            for (int i = 0; i < 20; i++) { links.Add(new[] { i, (i + 1) % 20 }); links.Add(new[] { (i + 1) % 20, i }); }
            for (int i = 0; i < 12; i++) { links.Add(new[] { 20 + i, 20 + (i + 1) % 12 }); links.Add(new[] { 20 + (i + 1) % 12, 20 + i }); }
            links.Add(new[] { 32, 33 }); links.Add(new[] { 33, 34 }); links.Add(new[] { 34, 32 });
            int[] start, to;
            Graph(35, links.ToArray(), out start, out to);

            bool[] keep;
            int[] region;
            Assert.Equal(2, NavPrune.Sort(35, start, to, out keep, out region, 5));
            for (int i = 0; i < 20; i++) Assert.Equal(0, region[i]);
            for (int i = 20; i < 32; i++) { Assert.Equal(1, region[i]); Assert.True(keep[i]); }
            for (int i = 32; i < 35; i++) Assert.False(keep[i]);
        }

        [Fact]
        public void The_ground_outside_the_fence_goes_when_the_spawn_points_are_known()
        {
            // 0..19: the ground outside, the biggest stretch. 20..31: the yard people spawn in.
            // 32..35: a spawn deck, high up: one drops off it into the yard (35 to 22) and, as the
            // bake has it, over the fence too (34 to 3). 36,37: a pit in the yard.
            var links = new System.Collections.Generic.List<int[]>();
            for (int i = 0; i < 20; i++) { links.Add(new[] { i, (i + 1) % 20 }); links.Add(new[] { (i + 1) % 20, i }); }
            for (int i = 0; i < 12; i++) { links.Add(new[] { 20 + i, 20 + (i + 1) % 12 }); links.Add(new[] { 20 + (i + 1) % 12, 20 + i }); }
            for (int i = 32; i < 35; i++) { links.Add(new[] { i, i + 1 }); links.Add(new[] { i + 1, i }); }
            links.Add(new[] { 35, 22 }); links.Add(new[] { 34, 3 });
            links.Add(new[] { 25, 36 }); links.Add(new[] { 36, 37 }); links.Add(new[] { 37, 36 });
            int[] start, to;
            Graph(38, links.ToArray(), out start, out to);

            // Three people spawn in the yard and one on the deck: only that one leads outside.
            bool[] keep;
            int[] region;
            Assert.Equal(1, NavPrune.Sort(38, start, to, out keep, out region, 5, new[] { 21, 26, 30, 33, -1 }));
            for (int i = 0; i < 20; i++) Assert.False(keep[i], "outside the fence");
            for (int i = 20; i < 32; i++) { Assert.True(keep[i]); Assert.Equal(0, region[i]); }
            for (int i = 32; i < 36; i++) { Assert.True(keep[i], "the spawn deck stays"); Assert.Equal(-1, region[i]); }
            Assert.False(keep[36] || keep[37], "the pit goes");

            // Everyone spawns on the deck: the yard under it and the ground beyond are both where they lead.
            Assert.Equal(2, NavPrune.Sort(38, start, to, out keep, out region, 5, new[] { 32, 33 }));
            Assert.Equal(0, region[3]);
            Assert.Equal(1, region[24]);

            // Spawn points that lead nowhere big were read wrong: the map is sorted without them.
            Assert.Equal(2, NavPrune.Sort(38, start, to, out keep, out region, 5, new[] { 36 }));
            Assert.Equal(0, region[3]);
            Assert.Equal(1, region[24]);
        }

        [Fact]
        public void A_big_spawn_deck_leads_to_the_yard_and_not_back()
        {
            // 0..11: the yard. 12..19: a deck big enough to be a region, with a drop into the yard.
            var links = new System.Collections.Generic.List<int[]>();
            for (int i = 0; i < 12; i++) { links.Add(new[] { i, (i + 1) % 12 }); links.Add(new[] { (i + 1) % 12, i }); }
            for (int i = 0; i < 8; i++) { links.Add(new[] { 12 + i, 12 + (i + 1) % 8 }); links.Add(new[] { 12 + (i + 1) % 8, 12 + i }); }
            links.Add(new[] { 15, 4 });
            int[] start, to;
            Graph(20, links.ToArray(), out start, out to);

            bool[] keep;
            int[] region;
            Assert.Equal(2, NavPrune.Sort(20, start, to, out keep, out region, 5, new[] { 2, 13 }));
            Assert.Null(keep);
            bool[] leads = NavPrune.Leads(20, start, to, region, 2);
            int yard = region[0], deck = region[12];
            Assert.True(leads[deck * 2 + yard], "off the deck into the yard");
            Assert.False(leads[yard * 2 + deck], "no way back up");
            Assert.True(leads[yard * 2 + yard] && leads[deck * 2 + deck]);
        }

        [Fact]
        public void A_map_that_hangs_together_is_left_whole()
        {
            var links = new System.Collections.Generic.List<int[]>();
            for (int i = 0; i < 40; i++) { links.Add(new[] { i, (i + 1) % 40 }); links.Add(new[] { (i + 1) % 40, i }); }
            int[] start, to;
            Graph(40, links.ToArray(), out start, out to);
            bool[] keep;
            int[] region;
            Assert.Equal(1, NavPrune.Sort(40, start, to, out keep, out region));
            Assert.Null(keep);
            Assert.All(region, delegate(int r) { Assert.Equal(0, r); });
        }

        [Fact]
        public void A_doorway_is_a_funnel_and_a_corner_is_not()
        {
            // Bits: 0 north, 1 north-east, 2 east, 3 south-east, 4 south, 5 south-west, 6 west, 7 north-west.
            Assert.True(NavPrune.Funnel((1 << 2) | (1 << 6)));                           // walls east and west, open north and south
            Assert.Equal(0, NavPrune.FunnelAxis((1 << 2) | (1 << 6)) % 4);                // it runs north-south
            Assert.True(NavPrune.Funnel((1 << 1) | (1 << 2) | (1 << 3) | (1 << 5) | (1 << 6) | (1 << 7))); // a corridor
            Assert.False(NavPrune.Funnel(0));                                             // open ground
            Assert.False(NavPrune.Funnel((1 << 2)));                                      // one wall
            Assert.False(NavPrune.Funnel((1 << 0) | (1 << 1) | (1 << 2)));                // a corner
            Assert.False(NavPrune.Funnel((1 << 2) | (1 << 6) | (1 << 0)));                // a dead end: walls on three sides
            Assert.False(NavPrune.Funnel(0xFF));                                          // boxed in
        }

        [Fact]
        public void The_scoreboard_level_reads_as_skill()
        {
            int last = 0;
            for (int i = 0; i <= 100; i++)
            {
                float skill = i / 100f;
                int tier = SkillProfile.TierOf(skill);
                int[] from = { 1, 15, 35, 55 }, to = { 14, 34, 54, 70 };
                for (ulong seed = 1; seed < 40; seed++)
                    Assert.InRange(GameLevel.ShownFor(skill, seed * 7919UL << 13), from[tier], to[tier]);
                // The same person never drops as they get better.
                int shown = GameLevel.ShownFor(skill, 424242UL);
                Assert.True(shown >= last, "skill " + skill + " shows " + shown + " after " + last);
                last = shown;
            }
            Assert.True(GameLevel.ShownFor(0.05f, 9UL) <= 14);
            Assert.True(GameLevel.ShownFor(0.95f, 9UL) >= 55);
        }

        [Fact]
        public void BandsGiveLevelsInTheirRange()
        {
            var rng = new Rng(8);
            for (int i = 0; i < 2000; i++)
            {
                ulong seed = rng.NextULong();
                Assert.InRange(GameLevel.LevelFor(LevelBand.Low, seed, 50), 1, 14);
                Assert.InRange(GameLevel.LevelFor(LevelBand.Mid, seed, 50), 15, 34);
                Assert.InRange(GameLevel.LevelFor(LevelBand.High, seed, 50), 35, 54);
                Assert.InRange(GameLevel.LevelFor(LevelBand.Max, seed, 3), 55, 70);
                Assert.Equal(50, GameLevel.LevelFor(LevelBand.Mixed, seed, 50));
                Assert.Equal(GameLevel.LevelFor(LevelBand.Max, seed, 3), GameLevel.LevelFor(LevelBand.Max, seed, 9));
            }
        }

        [Fact]
        public void LowAccountsAreBareAndMaxAccountsHaveTheLot()
        {
            var rng = new Rng(12);
            int wtask = 0, rare = 0, rosich = 0, n = 2000;
            int lowSkills = 0, maxSkills = 0;
            for (int i = 0; i < n; i++)
            {
                ulong seed = rng.NextULong();
                var low = GameLevel.OutfitFor(GameLevel.LevelFor(LevelBand.Low, seed, 1), seed);
                Assert.Equal(WeaponTier.Stock, low.Weapon);
                Assert.InRange(low.ArmourTier, 0, 1);
                Assert.Equal(0, low.CareeristSkills);
                Assert.NotEqual(2, low.Camo);
                Assert.Equal(0, low.SupportTier);
                lowSkills += low.SkillCount;

                var max = GameLevel.OutfitFor(GameLevel.LevelFor(LevelBand.Max, seed, 1), seed);
                Assert.True(max.Fort, "max level without FORT armour");
                Assert.True(max.Weapon >= WeaponTier.Tuned);
                Assert.InRange(max.CareeristSkills, 1, 4);
                Assert.Equal(3, max.SupportTier);
                if (max.Weapon == WeaponTier.WTask) wtask++;
                if (max.Camo == 2) rare++;
                if (max.ArmourTier == 5) rosich++;
                maxSkills += max.SkillCount;
            }
            Assert.InRange(wtask / (float)n, 0.45f, 0.75f);
            Assert.InRange(rare / (float)n, 0.15f, 0.45f);
            Assert.True(rosich > n / 4);
            Assert.True(maxSkills > lowSkills * 5);
        }

        [Fact]
        public void BandNamesParse()
        {
            LevelBand b;
            Assert.True(GameLevel.TryParse("MAX", out b));
            Assert.Equal(LevelBand.Max, b);
            Assert.True(GameLevel.TryParse("0", out b));
            Assert.Equal(LevelBand.Low, b);
            Assert.False(GameLevel.TryParse("huge", out b));
            Assert.Equal(LevelBand.High, GameLevel.BandOf(40));
        }
    }

    public class ClanTests
    {
        private static List<Persona> Lobby(Rng rng, int n)
        {
            return Enumerable.Range(0, n).Select(i => Persona.Roll(rng, rng.Value)).ToList();
        }

        [Fact]
        public void AStackIsThreeToFiveFriendsOfSimilarSkillUnderOneTag()
        {
            var rng = new Rng(17);
            for (int i = 0; i < 300; i++)
            {
                var lobby = Lobby(rng, rng.Range(6, 17));
                var plan = Clans.Roll(rng, lobby, 1f);
                Assert.NotNull(plan);
                Assert.InRange(plan.Members.Length, Clans.MinSize, Math.Min(Clans.MaxSize, lobby.Count / 2));
                Assert.Equal(plan.Members.Length, plan.Members.Distinct().Count());
                Assert.InRange(plan.Tag.Length, 1, 5);
                Clans.Apply(plan, lobby);
                Assert.All(plan.Members, m => Assert.Equal(plan.Tag, lobby[m].ClanTag));
            }
        }

        [Fact]
        public void StacksAreRareAndNeedARealLobby()
        {
            var rng = new Rng(18);
            Assert.Null(Clans.Roll(rng, Lobby(rng, 5), 1f));
            int stacks = 0, n = 3000;
            var lobby = Lobby(rng, 12);
            for (int i = 0; i < n; i++) if (Clans.Roll(rng, lobby, 0.12f) != null) stacks++;
            Assert.InRange(stacks / (float)n, 0.08f, 0.16f);
        }
    }

    public class PersonalityTests
    {
        [Fact]
        public void FullStrengthIsThePersonAsRolledAndLowerIsCloserToOrdinary()
        {
            var rng = new Rng(31);
            double rawSpread = 0, softSpread = 0;
            for (int i = 0; i < 500; i++)
            {
                var p = Persona.Roll(rng, rng.Value);
                var full = p.Tempered(1f);
                Assert.Equal(p.Toxicity, full.Toxicity, 4);
                Assert.Equal(p.CrouchSpam, full.CrouchSpam, 4);
                Assert.Equal(p.Aggression, full.Aggression, 4);
                var soft = p.Tempered(Persona.DefaultStrength);
                Assert.Equal(p.Name, soft.Name);
                Assert.Equal(p.Skill, soft.Skill);
                rawSpread += Math.Abs(p.Teabag - 0.01f) + Math.Abs(p.Toxicity - 0.08f) + Math.Abs(p.Humor - 0.15f);
                softSpread += Math.Abs(soft.Teabag - 0.01f) + Math.Abs(soft.Toxicity - 0.08f) + Math.Abs(soft.Humor - 0.15f);
            }
            Assert.True(softSpread < rawSpread * 0.4);
        }

        [Fact]
        public void AnticsAreAtMostAThirdAsFrequentAtTheDefaultStrength()
        {
            Assert.True(CountEpisodes(Persona.DefaultStrength) * 3 <= CountEpisodes(1f), CountEpisodes(Persona.DefaultStrength) + " vs " + CountEpisodes(1f));
        }

        private static int CountEpisodes(float strength)
        {
            var rng = new Rng(77);
            int episodes = 0;
            for (int i = 0; i < 400; i++)
            {
                var p = Persona.Roll(rng, rng.Value).Tempered(strength);
                var mood = new Mood(p);
                var dice = new Rng((ulong)i + 1);
                float now = 0f;
                for (int roll = 0; roll < 400; roll++)
                {
                    now += 5f;
                    mood.Tilt = roll % 3 == 0 ? 0.9f : 0.1f;
                    if (mood.RollEpisode(dice, now, true, roll % 3 != 0, false) != Episode.None) { episodes++; mood.ForceEnd(now); }
                }
            }
            return episodes;
        }

        [Fact]
        public void CareerSurvivesTheRosterFileAndOldLinesStillLoad()
        {
            var rng = new Rng(40);
            var p = Persona.Roll(rng, 0.7f);
            p.Matches = 12; p.Kills = 340; p.Deaths = 290; p.Grudge = -4;
            var back = Persona.Parse(p.Serialize());
            Assert.Equal(12, back.Matches);
            Assert.Equal(340, back.Kills);
            Assert.Equal(290, back.Deaths);
            Assert.Equal(-4, back.Grudge);

            string line = p.Serialize();
            string old = line.Substring(0, line.IndexOf("|v3|", StringComparison.Ordinal));
            var legacy = Persona.Parse(old);
            Assert.NotNull(legacy);
            Assert.Equal(p.Name, legacy.Name);
            Assert.Equal(0, legacy.Matches);
        }
    }

    public class DuelRhythmTests
    {
        private static List<Beat> Beats(float skill, int n)
        {
            var rng = new Rng(55);
            var beats = new List<Beat>();
            int dir = 0;
            bool afterFake = false;
            for (int i = 0; i < n; i++)
            {
                var b = DuelRhythm.Next(rng, skill, dir, afterFake);
                Assert.InRange(b.Length, DuelRhythm.MinBeat, DuelRhythm.MaxBeat);
                Assert.InRange(b.Dir, -1, 1);
                beats.Add(b);
                dir = b.Dir;
                afterFake = b.Fake;
            }
            return beats;
        }

        [Fact]
        public void ProsChangeDirectionFasterAndStandLessThanRecruits()
        {
            var lo = Beats(0.1f, 4000);
            var hi = Beats(0.9f, 4000);
            Func<List<Beat>, float> median = l => l.Where(b => b.Dir != 0 && !b.Fake).Select(b => b.Length).OrderBy(x => x).ElementAt(l.Count(b => b.Dir != 0 && !b.Fake) / 2);
            Assert.True(median(hi) < median(lo) * 0.5f);
            Assert.True(hi.Count(b => b.Dir == 0) * 3 < lo.Count(b => b.Dir == 0));
            Assert.True(hi.Count(b => b.Fake) > 200);
            Assert.True(lo.Count(b => b.Fake) < 80);
        }

        [Fact]
        public void TheTimingIsUnevenNotAMetronome()
        {
            foreach (float skill in new[] { 0.1f, 0.5f, 0.9f })
            {
                var lens = Beats(skill, 3000).Where(b => b.Dir != 0 && !b.Fake).Select(b => (double)b.Length).ToArray();
                double mean = lens.Average();
                double sd = Math.Sqrt(lens.Select(x => (x - mean) * (x - mean)).Average());
                Assert.True(sd / mean > 0.22, "skill " + skill + " strafes like a metronome: " + sd / mean);
            }
        }

        [Fact]
        public void TickHoldsABeatUntilItIsOver()
        {
            var r = new DuelRhythm();
            var rng = new Rng(9);
            int d0 = r.Tick(rng, 0.5f, 0f);
            float len = r.Current.Length;
            Assert.Equal(d0, r.Tick(rng, 0.5f, len * 0.5f));
        }
    }

    public class CloseGameTests
    {
        [Fact]
        public void ItNudgesALittleAndNeverPastTheLimit()
        {
            var c = new CloseGame();
            Assert.Equal(0f, c.Update(3, 0));
            for (int i = 0; i < 200; i++) c.Update(40 + i, 2);
            Assert.InRange(c.Offset, 0.05f, CloseGame.MaxOffset);
            for (int i = 0; i < 200; i++) c.Update(2, 40 + i);
            Assert.InRange(c.Offset, -CloseGame.MaxOffset, -0.05f);
            Assert.InRange(c.Apply(0.98f), 0.02f, 0.99f);
        }
    }
}
