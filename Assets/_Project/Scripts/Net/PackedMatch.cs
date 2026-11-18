using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using WingingIt.Flight;
using WingingIt.Match;
using WingingIt.Profile;

namespace WingingIt.Net
{
    /// <summary>
    /// One pilot's line on a network match's scoreboard. <see cref="Id"/> is its plane's network object id. Captures
    /// (banners or fields), rams, the finishing place and whether it's out of lives are 0 / false in modes without them.
    /// </summary>
    public struct PilotLine : INetworkSerializable
    {
        public ulong Id;
        public FixedString64Bytes Name;
        public byte Team;
        public bool Bot;
        public ushort Kills, Assists, Deaths;
        public int Points;
        public ushort Captures, Rams;
        /// <summary>Finishing place in a last-plane-standing mode (0: still flying).</summary>
        public byte Place;
        /// <summary>Out of lives: down for the rest of the match.</summary>
        public bool Out;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Id);
            s.SerializeValue(ref Name);
            s.SerializeValue(ref Team);
            s.SerializeValue(ref Bot);
            s.SerializeValue(ref Kills);
            s.SerializeValue(ref Assists);
            s.SerializeValue(ref Deaths);
            s.SerializeValue(ref Points);
            s.SerializeValue(ref Captures);
            s.SerializeValue(ref Rams);
            s.SerializeValue(ref Place);
            s.SerializeValue(ref Out);
        }
    }

    /// <summary>
    /// The whole match as the server sends it (reliably, on every change and once a second): the phase, the seconds
    /// left in it, each team's score, the winner (or leader), the mode's headline (what it's scored on: captures, fields
    /// held, planes still flying), whether it's a free-for-all, and every pilot's line in the mode's scoreboard order.
    /// About 35 bytes a pilot.
    /// </summary>
    public struct MatchState : INetworkSerializable
    {
        public MatchPhase Phase;
        public float TimeLeft;
        public int[] TeamScores;
        public int Winner;
        /// <summary>The mode's result line (<see cref="MatchMode.ResultLine"/>).</summary>
        public FixedString128Bytes Result;
        /// <summary>Every pilot is a team of its own (Ram Royale): teams are named by their pilot.</summary>
        public bool FreeForAll;
        public PilotLine[] Pilots;

        /// <summary>
        /// The state of <paramref name="score"/> as <paramref name="mode"/> scores it: each pilot is the object it was
        /// registered as, which <paramref name="identify"/> turns into its network id and whether it's a bot;
        /// <paramref name="teamName"/> names the sides in the headline (West / East by default).
        /// </summary>
        public static MatchState From(MatchPhase phase, float timeLeft, MatchScore score, MatchMode mode,
            Func<object, (ulong id, bool bot)> identify, Func<int, string> teamName = null)
        {
            var scores = new int[score.TeamCount];
            for (int t = 0; t < scores.Length; t++)
                scores[t] = score.TeamScore(t);
            var order = new List<PilotScore>(score.Pilots);
            order.Sort(mode.CompareForScoreboard);
            var pilots = new List<PilotLine>(order.Count);
            foreach (var p in order)
            {
                var (id, bot) = identify(p.Pilot);
                pilots.Add(new PilotLine
                {
                    Id = id,
                    Name = Truncate(p.Name),
                    Team = (byte)Mathf.Clamp(p.Team, 0, 255),
                    Bot = bot,
                    Kills = Clamp16(p.Kills),
                    Assists = Clamp16(p.Assists),
                    Deaths = Clamp16(p.Deaths),
                    Points = p.Points,
                    Captures = Clamp16(p.Captures),
                    Rams = Clamp16(p.Rams),
                    Place = (byte)Mathf.Clamp(p.Place, 0, 255),
                    Out = mode.Lives > 0 && !mode.CanRespawn(p),
                });
            }
            var result = new FixedString128Bytes();
            foreach (char c in mode.ResultLine(score, teamName ?? NetMatchView.TeamName))
                if (result.Append(c) != FormatError.None)
                    break;
            return new MatchState
            {
                Phase = phase, TimeLeft = timeLeft, TeamScores = scores, Winner = mode.Winner(score), Result = result,
                FreeForAll = mode.IsFreeForAll, Pilots = pilots.ToArray(),
            };
        }

        static ushort Clamp16(int v) => (ushort)Mathf.Clamp(v, 0, ushort.MaxValue);

        /// <summary>A name cut to what a <see cref="FixedString64Bytes"/> holds.</summary>
        public static FixedString64Bytes Truncate(string name)
        {
            name ??= "";
            var fixedName = new FixedString64Bytes();
            foreach (char c in name)
                if (fixedName.Append(c) != FormatError.None)
                    break;
            return fixedName;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            byte phase = (byte)Phase;
            s.SerializeValue(ref phase);
            Phase = (MatchPhase)phase;
            s.SerializeValue(ref TimeLeft);
            sbyte winner = (sbyte)Mathf.Clamp(Winner, -1, 127);
            s.SerializeValue(ref winner);
            Winner = winner;
            s.SerializeValue(ref Result);
            s.SerializeValue(ref FreeForAll);

            byte teams = (byte)(TeamScores?.Length ?? 0);
            s.SerializeValue(ref teams);
            if (s.IsReader)
                TeamScores = new int[teams];
            for (int t = 0; t < teams; t++)
                s.SerializeValue(ref TeamScores[t]);

            ushort count = (ushort)(Pilots?.Length ?? 0);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Pilots = new PilotLine[count];
            for (int i = 0; i < count; i++)
                Pilots[i].NetworkSerialize(s);
        }
    }

    /// <summary>
    /// A plane went down in play, as the server scored it: the victim, the credited pilot (0: none) or the AA of
    /// <see cref="KillerTeam"/>, how it died, and who assisted. Pilots are network object ids.
    /// </summary>
    public struct KillNotice : INetworkSerializable
    {
        public ulong Victim;
        public ulong Killer;
        /// <summary>The team credited (-1: nobody, a crash).</summary>
        public int KillerTeam;
        public bool ByAA;
        public DeathCause Cause;
        public ulong[] Assisters;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Victim);
            s.SerializeValue(ref Killer);
            sbyte team = (sbyte)Mathf.Clamp(KillerTeam, -1, 127);
            s.SerializeValue(ref team);
            KillerTeam = team;
            s.SerializeValue(ref ByAA);
            byte cause = (byte)Cause;
            s.SerializeValue(ref cause);
            Cause = (DeathCause)cause;
            byte count = (byte)Mathf.Min(Assisters?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Assisters = new ulong[count];
            for (int i = 0; i < count; i++)
                s.SerializeValue(ref Assisters[i]);
        }
    }

    /// <summary>
    /// A direction in 4 bytes: heading 0..360° and elevation -90..90°, each in 65536ths (better than 0.006°).
    /// </summary>
    public struct PackedAim
    {
        public ushort Yaw, Pitch;

        public static PackedAim Pack(Vector3 direction)
        {
            if (direction.sqrMagnitude < 1e-8f)
                direction = Vector3.forward;
            direction.Normalize();
            float yaw = Mathf.Atan2(direction.x, direction.z) * Mathf.Rad2Deg;
            if (yaw < 0f)
                yaw += 360f;
            float pitch = Mathf.Asin(Mathf.Clamp(direction.y, -1f, 1f)) * Mathf.Rad2Deg;
            return new PackedAim
            {
                Yaw = (ushort)(Mathf.RoundToInt(yaw / 360f * 65536f) & 0xffff),
                Pitch = (ushort)Mathf.Clamp(Mathf.RoundToInt((pitch + 90f) / 180f * 65535f), 0, 65535),
            };
        }

        public Vector3 Unpack()
        {
            float yaw = Yaw / 65536f * 360f * Mathf.Deg2Rad;
            float pitch = (Pitch / 65535f * 180f - 90f) * Mathf.Deg2Rad;
            float flat = Mathf.Cos(pitch);
            return new Vector3(Mathf.Sin(yaw) * flat, Mathf.Sin(pitch), Mathf.Cos(yaw) * flat);
        }
    }

    /// <summary>
    /// Every AA gun's aim and whether it's firing, by its place in the guns' agreed order (see
    /// <see cref="NetAirDefense"/>), sent 10 times a second. Up to 32 guns.
    /// </summary>
    public struct AirDefenseState : INetworkSerializable
    {
        public const int MaxGuns = 32;

        public PackedAim[] Aims;
        /// <summary>Bit <c>i</c>: gun <c>i</c> is firing.</summary>
        public uint Firing;

        public bool IsFiring(int gun) => gun >= 0 && gun < MaxGuns && (Firing & (1u << gun)) != 0;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            byte count = (byte)Mathf.Min(Aims?.Length ?? 0, MaxGuns);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Aims = new PackedAim[count];
            for (int i = 0; i < count; i++)
            {
                s.SerializeValue(ref Aims[i].Yaw);
                s.SerializeValue(ref Aims[i].Pitch);
            }
            s.SerializeValue(ref Firing);
        }
    }

    /// <summary>
    /// Two planes rammed on the server (ram damage on: Ram Royale): the hitter, the plane it hit, what each took, and the
    /// closing speed. Pilots are network object ids. For the clients' ram flash and logs; the damage itself comes in the
    /// snapshots and the ram count on the scoreboard.
    /// </summary>
    public struct RamNotice : INetworkSerializable
    {
        public ulong Hitter, Victim;
        public float HitterTook, VictimTook, ClosingSpeed;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Hitter);
            s.SerializeValue(ref Victim);
            s.SerializeValue(ref HitterTook);
            s.SerializeValue(ref VictimTook);
            s.SerializeValue(ref ClosingSpeed);
        }
    }

    /// <summary>
    /// What the server settled for one human pilot when the round ended: the coin and XP parts, worked out from the
    /// server's own scoreboard with the server's rates. The client only applies it to its profile.
    /// </summary>
    public struct PayoutNotice : INetworkSerializable
    {
        public int CoinBase, CoinScore, CoinWin;
        public int XpBase, XpScore, XpWin;

        public CoinPayout Coins => new(CoinBase, CoinScore, CoinWin);

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref CoinBase);
            s.SerializeValue(ref CoinScore);
            s.SerializeValue(ref CoinWin);
            s.SerializeValue(ref XpBase);
            s.SerializeValue(ref XpScore);
            s.SerializeValue(ref XpWin);
        }

        /// <summary>The settlement for a pilot with <paramref name="points"/> who did or didn't win, under the current rates.</summary>
        public static PayoutNotice Settle(int points, bool won)
        {
            var coins = CoinRates.Current.Payout(points, won);
            var (xb, xs, xw) = LevelRates.Current.Earned(points, won);
            return new PayoutNotice
            {
                CoinBase = coins.Base, CoinScore = coins.Score, CoinWin = coins.Win,
                XpBase = xb, XpScore = xs, XpWin = xw,
            };
        }
    }

    /// <summary>One team's banner as the server's board has it (Capture the Banner).</summary>
    public struct BannerLine
    {
        public BannerState State;
        /// <summary>The carrier's network object id (0: none).</summary>
        public ulong Carrier;
        public sbyte CarrierTeam;
        /// <summary>Where it lies while dropped.</summary>
        public Vector3 Drop;
        /// <summary>Seconds until a dropped banner goes home.</summary>
        public float ReturnLeft;
        /// <summary>The team's captures so far.</summary>
        public byte Captures;
    }

    /// <summary>Something that happened to a banner on the server (a <see cref="BannerEvent"/>); pilots are network object ids.</summary>
    public struct BannerNotice
    {
        public BannerEventKind Kind;
        public byte Banner;
        public ulong Pilot;
        public sbyte PilotTeam;
    }

    /// <summary>
    /// Capture the Banner as the server has it: every banner (<see cref="BannerLine"/>, by team) and the events since the
    /// last sync, sent reliably on every event and once a second. A client puts the lines into its own board and plays
    /// the events into its world (the towed cloth, callouts). About 30 bytes a banner and 12 an event.
    /// </summary>
    public struct BannerSync : INetworkSerializable
    {
        public BannerLine[] Banners;
        public BannerNotice[] Events;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            byte count = (byte)Mathf.Min(Banners?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Banners = new BannerLine[count];
            for (int i = 0; i < count; i++)
            {
                ref var b = ref Banners[i];
                byte state = (byte)b.State;
                s.SerializeValue(ref state);
                b.State = (BannerState)state;
                s.SerializeValue(ref b.Carrier);
                s.SerializeValue(ref b.CarrierTeam);
                s.SerializeValue(ref b.Drop);
                s.SerializeValue(ref b.ReturnLeft);
                s.SerializeValue(ref b.Captures);
            }
            count = (byte)Mathf.Min(Events?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Events = new BannerNotice[count];
            for (int i = 0; i < count; i++)
            {
                ref var e = ref Events[i];
                byte kind = (byte)e.Kind;
                s.SerializeValue(ref kind);
                e.Kind = (BannerEventKind)kind;
                s.SerializeValue(ref e.Banner);
                s.SerializeValue(ref e.Pilot);
                s.SerializeValue(ref e.PilotTeam);
            }
        }
    }

    /// <summary>
    /// One capture field as the server has it (Airfield Domination): owner, the team capturing it and how far (in
    /// 255ths), whether it's contested, and its defenses' HP (tower, then each light AA gun, in 255ths of full, rounded
    /// up so only a wreck reads 0).
    /// </summary>
    public struct FieldLine
    {
        public sbyte Owner, Capturing;
        public byte Progress;
        public bool Contested;
        public byte Tower;
        public byte[] Guns;

        /// <summary>A share of full HP in 255ths, rounded up so only 0 HP reads as 0.</summary>
        public static byte PackHealth(float fraction) =>
            (byte)Mathf.Clamp(Mathf.CeilToInt(Mathf.Clamp01(fraction) * 255f - 1e-3f), 0, 255);
    }

    /// <summary>A field the server's board flipped: which, to whom, from whom, and the capturing pilots (network ids).</summary>
    public struct FieldNotice
    {
        public byte Field;
        public sbyte Team, OldOwner;
        public ulong[] Pilots;
    }

    /// <summary>
    /// Airfield Domination as the server has it: every capture field (<see cref="FieldLine"/>, in board order), who holds
    /// all of them and for how long, and the captures since the last sync. Sent reliably 4 times a second (capture
    /// progress moves smoothly) and on every capture. About 10 bytes a field.
    /// </summary>
    public struct FieldSync : INetworkSerializable
    {
        public FieldLine[] Fields;
        public sbyte HoldingAll;
        public float HoldingAllTime;
        public FieldNotice[] Captures;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            byte count = (byte)Mathf.Min(Fields?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Fields = new FieldLine[count];
            for (int i = 0; i < count; i++)
            {
                ref var f = ref Fields[i];
                s.SerializeValue(ref f.Owner);
                s.SerializeValue(ref f.Capturing);
                s.SerializeValue(ref f.Progress);
                s.SerializeValue(ref f.Contested);
                s.SerializeValue(ref f.Tower);
                Bytes(s, ref f.Guns);
            }
            s.SerializeValue(ref HoldingAll);
            s.SerializeValue(ref HoldingAllTime);
            count = (byte)Mathf.Min(Captures?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Captures = new FieldNotice[count];
            for (int i = 0; i < count; i++)
            {
                ref var c = ref Captures[i];
                s.SerializeValue(ref c.Field);
                s.SerializeValue(ref c.Team);
                s.SerializeValue(ref c.OldOwner);
                byte pilots = (byte)Mathf.Min(c.Pilots?.Length ?? 0, 255);
                s.SerializeValue(ref pilots);
                if (s.IsReader)
                    c.Pilots = new ulong[pilots];
                for (int p = 0; p < pilots; p++)
                    s.SerializeValue(ref c.Pilots[p]);
            }
        }

        static void Bytes<T>(BufferSerializer<T> s, ref byte[] values) where T : IReaderWriter
        {
            byte count = (byte)Mathf.Min(values?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                values = new byte[count];
            for (int i = 0; i < count; i++)
                s.SerializeValue(ref values[i]);
        }
    }

    /// <summary>One radar station as the server has it: owner, the team capturing it and how far (in 255ths), contested.</summary>
    public struct RadarLine
    {
        public sbyte Owner, Capturing;
        public byte Progress;
        public bool Contested;
    }

    /// <summary>
    /// The radar stations as the server has them (<see cref="RadarLine"/>, in board order) and the captures since the
    /// last sync (<see cref="FieldNotice"/>, the station's index as the field). Sent reliably 4 times a second and on
    /// every capture. About 4 bytes a station.
    /// </summary>
    public struct RadarSync : INetworkSerializable
    {
        public RadarLine[] Stations;
        public FieldNotice[] Captures;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            byte count = (byte)Mathf.Min(Stations?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Stations = new RadarLine[count];
            for (int i = 0; i < count; i++)
            {
                ref var r = ref Stations[i];
                s.SerializeValue(ref r.Owner);
                s.SerializeValue(ref r.Capturing);
                s.SerializeValue(ref r.Progress);
                s.SerializeValue(ref r.Contested);
            }
            count = (byte)Mathf.Min(Captures?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Captures = new FieldNotice[count];
            for (int i = 0; i < count; i++)
            {
                ref var c = ref Captures[i];
                s.SerializeValue(ref c.Field);
                s.SerializeValue(ref c.Team);
                s.SerializeValue(ref c.OldOwner);
                byte pilots = (byte)Mathf.Min(c.Pilots?.Length ?? 0, 255);
                s.SerializeValue(ref pilots);
                if (s.IsReader)
                    c.Pilots = new ulong[pilots];
                for (int p = 0; p < pilots; p++)
                    s.SerializeValue(ref c.Pilots[p]);
            }
        }
    }

    /// <summary>One supply crate the server has out: its id, where it lands, and how long it's been out (in tenths of a second).</summary>
    public struct SupplyLine
    {
        public ushort Id;
        public Vector3 Ground;
        public ushort Age;
    }

    /// <summary>A supply crate taken: which, by which team, and the taker's network id (0 if it's not a networked plane).</summary>
    public struct SupplyTake
    {
        public ushort Id;
        public sbyte Team;
        public ulong Pilot;
    }

    /// <summary>
    /// The supply crates the server has out (<see cref="SupplyLine"/>) and the ones taken since the last sync
    /// (<see cref="SupplyTake"/>). Sent reliably once a second and whenever a crate comes or goes. About 16 bytes a crate.
    /// </summary>
    public struct SupplySync : INetworkSerializable
    {
        public SupplyLine[] Drops;
        public SupplyTake[] Takes;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            byte count = (byte)Mathf.Min(Drops?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Drops = new SupplyLine[count];
            for (int i = 0; i < count; i++)
            {
                ref var d = ref Drops[i];
                s.SerializeValue(ref d.Id);
                s.SerializeValue(ref d.Ground);
                s.SerializeValue(ref d.Age);
            }
            count = (byte)Mathf.Min(Takes?.Length ?? 0, 255);
            s.SerializeValue(ref count);
            if (s.IsReader)
                Takes = new SupplyTake[count];
            for (int i = 0; i < count; i++)
            {
                ref var t = ref Takes[i];
                s.SerializeValue(ref t.Id);
                s.SerializeValue(ref t.Team);
                s.SerializeValue(ref t.Pilot);
            }
        }
    }

    /// <summary>One of the server's AA shells burst on a plane: which gun, which plane, and where in the plane's own space.</summary>
    public struct AirDefenseHit : INetworkSerializable
    {
        public byte Gun;
        public ulong Target;
        public Vector3 LocalPoint;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Gun);
            s.SerializeValue(ref Target);
            s.SerializeValue(ref LocalPoint);
        }
    }
}
