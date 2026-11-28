using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Bots;
using WingingIt.Flight;
using WingingIt.Match;
using WingingIt.Net;

namespace WingingIt.Tests
{
    /// <summary>
    /// A network match's plain logic: the server's phases, which team a player joins, the match and kill messages and
    /// what a client makes of them, and the AA guns' aim, order and state.
    /// </summary>
    public class NetMatchTests
    {
        static T RoundTrip<T>(T value) where T : INetworkSerializable, new()
        {
            using var writer = new FastBufferWriter(64, Allocator.Temp, 64 * 1024);
            writer.WriteNetworkSerializable(value);
            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializable(out T back);
            return back;
        }

        [Test]
        public void Clock_WaitsForAPilot_ThenWarmup_Play_Scoreboard_AndWarmupAgain()
        {
            var clock = new NetMatchClock(warmup: 10f, matchLength: 300f, endHold: 5f);
            Assert.IsFalse(clock.Tick(1f, anyPilots: false));
            Assert.AreEqual(MatchPhase.Menu, clock.Phase);

            Assert.IsTrue(clock.Tick(1f, anyPilots: true));
            Assert.AreEqual(MatchPhase.Countdown, clock.Phase);
            Assert.AreEqual(10f, clock.TimeLeft);
            Assert.IsFalse(clock.Tick(9f, true));
            Assert.IsTrue(clock.Tick(1f, true));
            Assert.AreEqual(MatchPhase.Playing, clock.Phase);
            Assert.AreEqual(300f, clock.TimeLeft);
            Assert.IsTrue(clock.Tick(300f, true));
            Assert.AreEqual(MatchPhase.Ended, clock.Phase);
            Assert.AreEqual(5f, clock.TimeLeft);
            Assert.IsTrue(clock.Tick(5f, true));
            Assert.AreEqual(MatchPhase.Countdown, clock.Phase, "round again");
            Assert.AreEqual(10f, clock.TimeLeft);
        }

        [Test]
        public void Clock_WithNobodyLeft_WaitsAgain_AndOnlyAMatchInPlayEndsEarly()
        {
            var clock = new NetMatchClock(10f, 300f, 5f);
            Assert.IsFalse(clock.End(), "nothing to end while waiting");
            clock.Tick(0f, true);
            Assert.IsFalse(clock.End(), "nor in warmup");
            clock.Tick(10f, true);
            Assert.IsTrue(clock.End());
            Assert.AreEqual(MatchPhase.Ended, clock.Phase);
            Assert.AreEqual(5f, clock.TimeLeft);

            clock.Tick(5f, true);
            clock.Tick(10f, true);
            Assert.AreEqual(MatchPhase.Playing, clock.Phase);
            Assert.IsTrue(clock.Tick(0f, anyPilots: false));
            Assert.AreEqual(MatchPhase.Menu, clock.Phase);
            Assert.AreEqual(0f, clock.TimeLeft);
        }

        [Test]
        public void ANewPlayer_JoinsTheTeamWithFewerPlayers_TheFirstOnATie()
        {
            Assert.AreEqual(0, NetTeams.ForNewPilot(new[] { 0, 0 }));
            Assert.AreEqual(1, NetTeams.ForNewPilot(new[] { 1, 0 }));
            Assert.AreEqual(0, NetTeams.ForNewPilot(new[] { 2, 2 }));
            Assert.AreEqual(0, NetTeams.ForNewPilot(new[] { 3, 4 }));
        }

        [Test]
        public void MatchState_FromTheScore_RoundTrips_AndAClientReadsIt()
        {
            var score = new TeamsMode().CreateScore(2);
            object a = new object(), b = new object(), c = new object();
            score.Register(a, "Player 1", 0);
            score.Register(b, "Bot 1-1 (Fighter)", 1);
            score.Register(c, "Bot 0-1 (Support)", 0);
            score.RecordDeath(b, "Bot 1-1 (Fighter)", 1, a, "Player 1", 0);
            score.RecordAssist(c, "Bot 0-1 (Support)", 0, 1);
            var ids = new Dictionary<object, (ulong, bool)> { [a] = (5, false), [b] = (9, true), [c] = (11, true) };

            var state = RoundTrip(MatchState.From(MatchPhase.Playing, 123.5f, score, new TeamsMode(), p => ids[p]));
            Assert.AreEqual(MatchPhase.Playing, state.Phase);
            Assert.AreEqual(123.5f, state.TimeLeft);
            Assert.AreEqual(0, state.Winner);
            CollectionAssert.AreEqual(new[] { 70, 0 }, state.TeamScores);
            Assert.AreEqual(3, state.Pilots.Length);
            Assert.AreEqual("West  70  –  0  East", state.Result.ToString());
            Assert.IsFalse(state.FreeForAll);
            Assert.AreEqual(5UL, state.Pilots[0].Id, "in scoreboard order: points, then kills, then fewest deaths");
            Assert.AreEqual("Player 1", state.Pilots[0].Name.ToString());
            Assert.AreEqual(1, state.Pilots[0].Kills);
            Assert.AreEqual(50, state.Pilots[0].Points);
            Assert.IsFalse(state.Pilots[0].Bot);
            Assert.AreEqual(1, state.Pilots[2].Team);
            Assert.AreEqual(1, state.Pilots[2].Deaths);
            Assert.IsTrue(state.Pilots[2].Bot);
            Assert.IsFalse(state.Pilots[2].Out, "Teams has no lives");
            Assert.AreEqual(1, state.Pilots[1].Assists);

            var view = new NetMatchView();
            view.Apply(state);
            Assert.AreEqual(70, view.TeamScore(0));
            Assert.AreEqual("Bot 1-1 (Fighter)", view.NameOf(9));
            Assert.AreEqual("Pilot 77", view.NameOf(77), "someone not on the scoreboard");
            Assert.AreEqual(new[] { 5UL, 11UL, 9UL }, view.Scoreboard().ConvertAll(p => p.Id).ToArray(), "the server's order");
            view.Tick(3.5f);
            Assert.AreEqual(120f, view.TimeLeft, 1e-4f, "the clock runs on between states");
            Assert.AreEqual("Playing 120 s, West 70 - East 0, 3 pilots, 0 kills", view.Summary());
        }

        [Test]
        public void ALongName_IsCutToFit()
        {
            string name = new string('x', 100);
            Assert.AreEqual(61, MatchState.Truncate(name).Length);
            Assert.AreEqual("Bot 0-1", MatchState.Truncate("Bot 0-1").ToString());
        }

        [Test]
        public void KillNotice_RoundTrips_AndReadsAsAFeedLine()
        {
            var view = new NetMatchView();
            view.Apply(new MatchState
            {
                Phase = MatchPhase.Playing,
                TeamScores = new[] { 0, 0 },
                Pilots = new[]
                {
                    new PilotLine { Id = 5, Name = "Player 1" },
                    new PilotLine { Id = 9, Name = "Bot 1-1", Team = 1 },
                    new PilotLine { Id = 11, Name = "Bot 0-2" },
                },
            });
            var shot = RoundTrip(new KillNotice { Victim = 9, Killer = 5, KillerTeam = 0, Cause = DeathCause.ShotDown, Assisters = new ulong[] { 11 } });
            Assert.AreEqual(DeathCause.ShotDown, shot.Cause);
            Assert.AreEqual("Player 1 shot down Bot 1-1 (+ Bot 0-2)", view.AddKill(shot));
            var flak = RoundTrip(new KillNotice { Victim = 5, KillerTeam = 1, ByAA = true });
            Assert.AreEqual(-1, RoundTrip(new KillNotice { Victim = 5, KillerTeam = -1 }).KillerTeam);
            Assert.AreEqual("East AA shot down Player 1", view.AddKill(flak));
            Assert.AreEqual("Bot 0-2 crashed", view.AddKill(new KillNotice { Victim = 11, KillerTeam = -1, Cause = DeathCause.Collision }));
            Assert.AreEqual(3, view.Kills);

            for (int i = 0; i < NetMatchView.FeedLength; i++)
                view.AddKill(new KillNotice { Victim = 9, KillerTeam = -1 });
            Assert.AreEqual(NetMatchView.FeedLength, view.Feed.Count, "only the last few");

            view.Apply(new MatchState { Phase = MatchPhase.Countdown, TeamScores = new[] { 0, 0 } });
            Assert.AreEqual(0, view.Feed.Count, "a new round starts a clean feed");
            Assert.AreEqual(0, view.Kills);
        }

        [Test]
        public void PackedAim_RoundTripsADirection_WithinAHundredthOfADegree()
        {
            foreach (var dir in new[]
                     {
                         Vector3.forward, Vector3.back, Vector3.left, new Vector3(1f, 2f, -3f), new Vector3(-0.2f, 0.9f, 0.1f),
                         new Vector3(0.3f, -0.5f, -0.7f), new Vector3(1e-4f, 1f, 0f),
                     })
                Assert.Less(Vector3.Angle(dir, PackedAim.Pack(dir).Unpack()), 0.01f, dir.ToString());
        }

        [Test]
        public void AirDefenseState_RoundTrips_AimsAndWhichGunsFire()
        {
            var state = RoundTrip(new AirDefenseState
            {
                Aims = new[] { PackedAim.Pack(Vector3.up + Vector3.forward), PackedAim.Pack(Vector3.left), PackedAim.Pack(Vector3.back) },
                Firing = 0b101,
            });
            Assert.AreEqual(3, state.Aims.Length);
            Assert.Less(Vector3.Angle(Vector3.left, state.Aims[1].Unpack()), 0.01f);
            Assert.IsTrue(state.IsFiring(0));
            Assert.IsFalse(state.IsFiring(1));
            Assert.IsTrue(state.IsFiring(2));
            Assert.IsFalse(state.IsFiring(40));

            var hit = RoundTrip(new AirDefenseHit { Gun = 2, Target = 17, LocalPoint = new Vector3(1f, -2f, 3f) });
            Assert.AreEqual(2, hit.Gun);
            Assert.AreEqual(17UL, hit.Target);
            Assert.AreEqual(new Vector3(1f, -2f, 3f), hit.LocalPoint);
        }

        [Test]
        public void AAGuns_AreOrderedByPlace_IgnoringFloatNoise()
        {
            var places = new List<Vector3> { new(10f, 0f, 5f), new(-3f, 2f, 8f), new(10f, 0f, -5f), new(-3f, 1f, 8.00001f) };
            places.Sort(NetAirDefense.SortKey);
            CollectionAssert.AreEqual(new[] { new Vector3(-3f, 1f, 8.00001f), new(-3f, 2f, 8f), new(10f, 0f, -5f), new(10f, 0f, 5f) }, places);
        }

        [Test]
        public void ABotsPatrol_IsTwoFightAreas_NearestHomeFirst()
        {
            var areas = new[] { new Vector3(0f, 300f, 2000f), new Vector3(0f, 300f, 0f), new Vector3(0f, 300f, 1000f) };
            var route = TeamFill.PatrolRoute(areas, new Vector3(0f, 0f, -500f), 0);
            CollectionAssert.AreEqual(new[] { areas[1], areas[2] }, route);
            Assert.AreEqual(0, TeamFill.PatrolRoute(new Vector3[0], Vector3.zero, 3).Count);
            Assert.AreEqual(1, TeamFill.PatrolRoute(new[] { areas[0] }, Vector3.zero, 3).Count);
        }
    }
}
