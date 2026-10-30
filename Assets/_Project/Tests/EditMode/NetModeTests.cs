using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Match;
using WingingIt.Net;

namespace WingingIt.Tests
{
    /// <summary>
    /// The modes' state over the network: Ram Royale's lives, places and rams in the match state, the banner and capture
    /// field syncs and the ram notice on the wire, and a client's copy of the banner board.
    /// </summary>
    public class NetModeTests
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
        public void MatchState_RamRoyale_CarriesLivesPlacesAndRams_InStandingOrder()
        {
            var mode = new RamRoyaleMode { Pilots = 3 };
            var score = mode.CreateScore(3);
            object a = new object(), b = new object(), c = new object();
            score.Register(a, "Player 1", 0);
            score.Register(b, "Bot 1 (Heavy)", 1);
            score.Register(c, "Bot 2 (Fighter)", 2);
            mode.RecordRam(score, new PilotRef(a, "Player 1", 0), new PilotRef(b, "Bot 1 (Heavy)", 1), 0f, 40f);
            mode.RecordKill(score, new KillRecord(new PilotRef(b, "Bot 1 (Heavy)", 1), new PilotRef(a, "Player 1", 0), 0));
            var ids = new Dictionary<object, (ulong, bool)> { [a] = (5, false), [b] = (9, true), [c] = (11, true) };

            var state = RoundTrip(MatchState.From(MatchPhase.Playing, 60f, score, mode, p => ids[p], t => $"Pilot {t}"));

            Assert.IsTrue(state.FreeForAll);
            Assert.AreEqual("2 OF 3 STILL FLYING", state.Result.ToString());
            Assert.AreEqual(3, state.Pilots.Length);
            Assert.AreEqual(9UL, state.Pilots[2].Id, "the one out is last");
            Assert.IsTrue(state.Pilots[2].Out);
            Assert.AreEqual(3, state.Pilots[2].Place);
            var player = System.Array.Find(state.Pilots, p => p.Id == 5);
            Assert.AreEqual(1, player.Rams);
            Assert.AreEqual(1, player.Kills);
            Assert.IsFalse(player.Out);

            var view = new NetMatchView();
            view.Apply(state);
            Assert.IsTrue(view.FreeForAll);
            Assert.IsTrue(view.IsOut(9));
            Assert.IsFalse(view.IsOut(5));
            Assert.AreEqual(2, view.Flying);
            Assert.AreEqual("Bot 2 (Fighter)", view.SideName(2), "a free-for-all side is its pilot");
            Assert.AreEqual("Playing 60 s, 2 of 3 flying, 0 kills", view.Summary());
            Assert.AreEqual("Player 1 rammed down Bot 1 (Heavy)",
                view.KillLine(new KillNotice { Victim = 9, Killer = 5, KillerTeam = 0, Cause = DeathCause.Rammed }));
            Assert.AreEqual("Player 1 forced Bot 1 (Heavy) down", view.KillLine(new KillNotice
                { Victim = 9, Killer = 5, KillerTeam = 0, Cause = DeathCause.Collision }), "a crash with someone's damage on it");
        }

        [Test]
        public void MatchState_Banner_LeadsWithCaptures_AndCountsThemPerPilot()
        {
            var mode = new BannerMode();
            mode.SetStands(new[] { new Vector3(0f, 0f, -1000f), new Vector3(0f, 0f, 1000f) });
            var score = mode.CreateScore(2);
            object a = new object();
            score.Register(a, "Player 1", 0);
            var events = new List<BannerEvent>();
            mode.Board.Update(0.02f, new[] { new BannerSample(a, 0, new Vector3(0f, 10f, 1000f), 10f) }, events);
            mode.Board.Update(0.02f, new[] { new BannerSample(a, 0, new Vector3(0f, 10f, -1000f), 10f) }, events);
            mode.Apply(score, events);

            var state = RoundTrip(MatchState.From(MatchPhase.Playing, 60f, score, mode, _ => (5UL, false)));
            Assert.AreEqual(1, state.Pilots[0].Captures);
            Assert.AreEqual(300, state.TeamScores[0]);
            Assert.AreEqual(0, state.Winner);
            StringAssert.StartsWith("West  1  –  0  East  ·  CAPTURES", state.Result.ToString());
        }

        [Test]
        public void BannerSync_RoundTrips_AndSetsAClientsBoard()
        {
            var sync = RoundTrip(new BannerSync
            {
                Banners = new[]
                {
                    new BannerLine { State = BannerState.Carried, Carrier = 12, CarrierTeam = 1, Captures = 2 },
                    new BannerLine { State = BannerState.Dropped, Drop = new Vector3(5f, 0f, 7f), ReturnLeft = 13.5f },
                },
                Events = new[] { new BannerNotice { Kind = BannerEventKind.Dropped, Banner = 1, Pilot = 33, PilotTeam = 0 } },
            });
            Assert.AreEqual(2, sync.Banners.Length);
            Assert.AreEqual(BannerState.Carried, sync.Banners[0].State);
            Assert.AreEqual(12UL, sync.Banners[0].Carrier);
            Assert.AreEqual(1, sync.Banners[0].CarrierTeam);
            Assert.AreEqual(2, sync.Banners[0].Captures);
            Assert.AreEqual(new Vector3(5f, 0f, 7f), sync.Banners[1].Drop);
            Assert.AreEqual(13.5f, sync.Banners[1].ReturnLeft);
            Assert.AreEqual(BannerEventKind.Dropped, sync.Events[0].Kind);
            Assert.AreEqual(33UL, sync.Events[0].Pilot);

            var board = new BannerBoard(new[] { new Vector3(0f, 0f, -1000f), new Vector3(0f, 0f, 1000f) });
            object carrier = new object();
            board.SetServer(0, BannerState.Carried, carrier, 1, default, 0f, 2);
            board.SetServer(1, BannerState.Dropped, null, -1, new Vector3(5f, 0f, 7f), 13.5f, 0);
            Assert.AreEqual(0, board.CarriedBy(carrier));
            Assert.AreEqual(2, board.Captures(0));
            Assert.AreEqual(new Vector3(5f, 0f, 7f), board.Get(1).DropPosition);
            Assert.AreEqual(13.5f, board.Get(1).ReturnLeft);

            board.SetServer(0, BannerState.Home, carrier, 1, default, 0f, 2);
            Assert.AreEqual(-1, board.CarriedBy(carrier), "home again: nobody carries it");
            Assert.AreEqual(new Vector3(0f, 0f, -1000f), board.Get(0).DropPosition);
            Assert.AreEqual(0, board.LeaderByCaptures(), "2 - 0");
        }

        [Test]
        public void FieldSync_RoundTrips_FieldsDefensesHoldingAndCaptures()
        {
            var sync = RoundTrip(new FieldSync
            {
                Fields = new[]
                {
                    new FieldLine { Owner = 1, Capturing = 0, Progress = 128, Contested = true, Tower = 0, Guns = new byte[] { 255, 3 } },
                    new FieldLine { Owner = -1, Capturing = -1, Tower = 255, Guns = new byte[0] },
                },
                HoldingAll = -1,
                HoldingAllTime = 0f,
                Captures = new[] { new FieldNotice { Field = 1, Team = 0, OldOwner = -1, Pilots = new ulong[] { 5, 9 } } },
            });
            Assert.AreEqual(2, sync.Fields.Length);
            Assert.AreEqual(1, sync.Fields[0].Owner);
            Assert.AreEqual(0, sync.Fields[0].Capturing);
            Assert.AreEqual(128, sync.Fields[0].Progress);
            Assert.IsTrue(sync.Fields[0].Contested);
            Assert.AreEqual(0, sync.Fields[0].Tower);
            CollectionAssert.AreEqual(new byte[] { 255, 3 }, sync.Fields[0].Guns);
            Assert.AreEqual(-1, sync.Fields[1].Owner);
            Assert.AreEqual(0, sync.Fields[1].Guns.Length);
            Assert.AreEqual(-1, sync.HoldingAll);
            Assert.AreEqual(1, sync.Captures[0].Field);
            CollectionAssert.AreEqual(new ulong[] { 5, 9 }, sync.Captures[0].Pilots);
        }

        [Test]
        public void FieldHealth_OnlyAWreckReadsZero()
        {
            Assert.AreEqual(0, FieldLine.PackHealth(0f));
            Assert.AreEqual(1, FieldLine.PackHealth(0.001f), "a scratch of HP left is still standing");
            Assert.AreEqual(255, FieldLine.PackHealth(1f));
            Assert.AreEqual(128, FieldLine.PackHealth(0.5f));
        }

        [Test]
        public void DominationMode_TakesTheServersHoldingClock()
        {
            var mode = new DominationMode();
            mode.SetFields(3);
            mode.SetServerHolding(1, 12f);
            Assert.AreEqual(1, mode.HoldingAll);
            Assert.AreEqual(12f, mode.HoldingAllTime);
            mode.SetServerHolding(FieldBoard.Neutral, 5f);
            Assert.AreEqual(0f, mode.HoldingAllTime, "nobody holds them all: no clock");
        }

        [Test]
        public void RamNotice_RoundTrips()
        {
            var ram = RoundTrip(new RamNotice { Hitter = 4, Victim = 8, HitterTook = 12.5f, VictimTook = 41f, ClosingSpeed = 63f });
            Assert.AreEqual(4UL, ram.Hitter);
            Assert.AreEqual(8UL, ram.Victim);
            Assert.AreEqual(12.5f, ram.HitterTook);
            Assert.AreEqual(41f, ram.VictimTook);
            Assert.AreEqual(63f, ram.ClosingSpeed);
        }

        [Test]
        public void ASnapshot_CarriesTheBannerTow()
        {
            var snapshot = RoundTrip(new PlaneSnapshot { CarryingBanner = true, Alive = true, Life = 3 });
            Assert.IsTrue(snapshot.CarryingBanner);
            Assert.AreEqual(3, snapshot.Life);
            Assert.IsFalse(RoundTrip(new PlaneSnapshot { Alive = true }).CarryingBanner);
        }

        [Test]
        public void TheSessionsMode_ComesFromItsCardId_TeamsOtherwise()
        {
            Assert.IsInstanceOf<RamRoyaleMode>(NetSession.CreateMode("RamRoyale"));
            Assert.IsInstanceOf<BannerMode>(NetSession.CreateMode("banner"), "any case");
            Assert.IsInstanceOf<DominationMode>(NetSession.CreateMode(DominationMode.Id));
            Assert.IsInstanceOf<TeamsMode>(NetSession.CreateMode(null));
            Assert.IsInstanceOf<TeamsMode>(NetSession.CreateMode("NoSuchMode"));
            Assert.IsNotNull(NetSession.CreateMode("RamRoyale").Info, "made from its card, so it has its length");
        }

        [Test]
        public void AFreeForAllPilot_JoinsTheFirstEmptySide()
        {
            var humans = new int[16];
            humans[0] = 1;
            Assert.AreEqual(1, NetTeams.ForNewPilot(humans));
        }
    }
}
