using System;
using System.Collections.Generic;

namespace Team3.Battle
{
    /// <summary>1 人分の戦闘用能力値（固定小数点）。</summary>
    public sealed class TankStats
    {
        public readonly Fix[] Values = new Fix[BattleSettings.StatCount];

        public Fix this[StatType stat]
        {
            get => Values[(int)stat];
            set => Values[(int)stat] = value;
        }
    }

    public sealed class BattlePlayer
    {
        /// <summary>取引セッションでの番号（MarketSession の PlayerId）。</summary>
        public int PlayerId;
        public string Name;
        public TankStats Stats = new TankStats();
    }

    /// <summary>
    /// 戦闘の初期条件。サーバーが作って全員に配る。同じ BattleSetup からは全端末で同じ戦闘が再現される。
    /// 数値はすべて Fix（整数）なので、配った後の計算に端末差は出ない。
    /// </summary>
    public sealed class BattleSetup
    {
        public BattleRule Rule;
        public ulong Seed;
        public int TickRate;

        public Fix ArenaHalfSize;
        public Fix MinZoneRatio;
        public int ShrinkStartTick;
        public int ShrinkTicks;
        public int TimeLimitTick;
        public int RespawnTicks;

        /// <summary>撃ったときの反動（単位/ティック）。</summary>
        public Fix FireRecoil;

        /// <summary>ノックバック速度が 1 ティックで残る割合。</summary>
        public Fix KnockbackRetain;

        /// <summary>全員の中で最大の弾の半径（当たり判定の格子の大きさを決めるのに使う）。</summary>
        public Fix MaxBulletRadius;
        public int MaxBullets;

        public List<BattlePlayer> Players = new List<BattlePlayer>();

        /// <summary>サーバー専用: 設定と各プレイヤーの保有数から作る（ここだけ double を使う）。</summary>
        public static BattleSetup Create(BattleSettings settings, BattleRule rule, ulong seed,
            IReadOnlyList<(int playerId, string name, int[] holdings)> players)
        {
            int tickRate = Math.Max(1, settings.TickRate);
            var r = settings.Rules;
            double side = Math.Max(settings.MinArenaSize, settings.ArenaSizePerSqrtPlayer * Math.Sqrt(Math.Max(1, players.Count)));

            var setup = new BattleSetup
            {
                Rule = rule,
                Seed = seed,
                TickRate = tickRate,
                ArenaHalfSize = Fix.FromDouble(side / 2),
                MinZoneRatio = Fix.FromDouble(Clamp01(r.MinZoneRatio)),
                ShrinkStartTick = (int)Math.Round(r.ShrinkStartSeconds * tickRate),
                ShrinkTicks = Math.Max(1, (int)Math.Round(r.ShrinkSeconds * tickRate)),
                TimeLimitTick = (int)Math.Round((rule == BattleRule.Deathmatch ? r.DeathmatchSeconds : r.RoyaleTimeLimitSeconds) * tickRate),
                RespawnTicks = (int)Math.Round(r.RespawnSeconds * tickRate),
                FireRecoil = Fix.FromDouble(settings.FireRecoil / tickRate),
                KnockbackRetain = Fix.FromDouble(Math.Pow(Clamp01(settings.KnockbackRetainPerSecond), 1.0 / tickRate)),
                MaxBullets = Math.Max(1, settings.MaxBullets),
            };

            foreach (var (playerId, name, holdings) in players)
            {
                var values = settings.EvaluateStats(holdings);
                var p = new BattlePlayer { PlayerId = playerId, Name = name ?? "" };
                for (int i = 0; i < BattleSettings.StatCount; i++) p.Stats.Values[i] = Fix.FromDouble(values[i]);
                setup.Players.Add(p);
                setup.MaxBulletRadius = Fix.Max(setup.MaxBulletRadius, BulletRadiusOf(p.Stats));
            }
            return setup;
        }

        /// <summary>弾の半径（小さすぎると当たらないので下限あり）。</summary>
        public static Fix BulletRadiusOf(TankStats stats) => Fix.Max(Fix.FromInt(2), stats[StatType.BulletSize]);

        private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

        // ---------------------------------------------------------------- 通信用（数値部分を long 配列にする）

        private const int HeaderLength = 13;

        public long[] ToRaw()
        {
            var raw = new long[HeaderLength + Players.Count * (1 + BattleSettings.StatCount)];
            raw[0] = (long)Rule;
            raw[1] = unchecked((long)Seed);
            raw[2] = TickRate;
            raw[3] = ArenaHalfSize.Raw;
            raw[4] = MinZoneRatio.Raw;
            raw[5] = ShrinkStartTick;
            raw[6] = ShrinkTicks;
            raw[7] = TimeLimitTick;
            raw[8] = RespawnTicks;
            raw[9] = FireRecoil.Raw;
            raw[10] = KnockbackRetain.Raw;
            raw[11] = MaxBulletRadius.Raw;
            raw[12] = MaxBullets;
            int k = HeaderLength;
            foreach (var p in Players)
            {
                raw[k++] = p.PlayerId;
                for (int i = 0; i < BattleSettings.StatCount; i++) raw[k++] = p.Stats.Values[i].Raw;
            }
            return raw;
        }

        public string[] Names()
        {
            var names = new string[Players.Count];
            for (int i = 0; i < names.Length; i++) names[i] = Players[i].Name;
            return names;
        }

        public static BattleSetup FromRaw(long[] raw, IReadOnlyList<string> names)
        {
            if (raw == null || raw.Length < HeaderLength) throw new ArgumentException("BattleSetup のデータが不正です");
            var setup = new BattleSetup
            {
                Rule = (BattleRule)raw[0],
                Seed = unchecked((ulong)raw[1]),
                TickRate = (int)raw[2],
                ArenaHalfSize = Fix.FromRaw(raw[3]),
                MinZoneRatio = Fix.FromRaw(raw[4]),
                ShrinkStartTick = (int)raw[5],
                ShrinkTicks = (int)raw[6],
                TimeLimitTick = (int)raw[7],
                RespawnTicks = (int)raw[8],
                FireRecoil = Fix.FromRaw(raw[9]),
                KnockbackRetain = Fix.FromRaw(raw[10]),
                MaxBulletRadius = Fix.FromRaw(raw[11]),
                MaxBullets = (int)raw[12],
            };
            int stride = 1 + BattleSettings.StatCount;
            if ((raw.Length - HeaderLength) % stride != 0)
                throw new ArgumentException("BattleSetup の形が合いません（進行役とアプリのバージョンが違う可能性があります）");
            int count = (raw.Length - HeaderLength) / stride;
            for (int n = 0; n < count; n++)
            {
                int k = HeaderLength + n * stride;
                var p = new BattlePlayer
                {
                    PlayerId = (int)raw[k],
                    Name = names != null && n < names.Count ? names[n] : "Player" + n,
                };
                for (int i = 0; i < BattleSettings.StatCount; i++) p.Stats.Values[i] = Fix.FromRaw(raw[k + 1 + i]);
                setup.Players.Add(p);
            }
            return setup;
        }
    }
}
