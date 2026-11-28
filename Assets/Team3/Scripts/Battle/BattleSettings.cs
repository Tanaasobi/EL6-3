using System;
using System.Collections.Generic;

namespace Team3.Battle
{
    /// <summary>戦闘中の能力値の種類。</summary>
    public enum StatType
    {
        MaxHp = 0,
        RamDamage,
        MoveSpeed,
        Defense,
        KnockbackResist,
        BulletDamage,
        Range,
        BulletKnockback,
        BulletSpeed,
        FireRate,
        BarrelTurnSpeed,
        BodySize,
        BulletHp,

        /// <summary>弾の半径（口径）。大きいほど当てやすく、弾同士の撃ち合いにも強い。</summary>
        BulletSize,
    }

    public enum BattleRule : byte
    {
        /// <summary>最後の 1 人が勝ち。時間で範囲が縮む。</summary>
        BattleRoyale = 0,

        /// <summary>一定時間戦い、Kill 数で順位を決める。倒されても復活する。</summary>
        Deathmatch = 1,
    }

    /// <summary>
    /// 1 つの能力値の決め方。値 = Base + PerUnit × 保有数（Max で頭打ち）。
    /// どの銘柄（取引グラフ）の保有数で伸びるかを AssetIndex で指定する。
    /// </summary>
    [Serializable]
    public class StatGrowth
    {
        public StatType Stat;
        public int AssetIndex;
        public double Base;
        public double PerUnit;
        public double Max;

        public StatGrowth() { }

        public StatGrowth(StatType stat, int assetIndex, double baseValue, double perUnit, double max)
        {
            Stat = stat;
            AssetIndex = assetIndex;
            Base = baseValue;
            PerUnit = perUnit;
            Max = max;
        }

        public double Evaluate(int units) => Math.Min(Max, Base + PerUnit * Math.Max(0, units));
    }

    /// <summary>
    /// 戦闘のパラメータ。サーバーだけが double で持ち、Fix に変換して配る。
    /// </summary>
    [Serializable]
    public class BattleSettings
    {
        public const int StatCount = 14;

        /// <summary>1 秒あたりのシミュレーション回数。</summary>
        public int TickRate = 30;

        [Serializable]
        public class RuleSettings
        {
            /// <summary>バトルロワイヤル: 範囲が縮み始めるまでの秒数。</summary>
            public double ShrinkStartSeconds = 10;

            /// <summary>バトルロワイヤル: 最小まで縮むのにかかる秒数。</summary>
            public double ShrinkSeconds = 60;

            /// <summary>バトルロワイヤル: 最終的な範囲の大きさ（最初の範囲に対する割合）。</summary>
            public double MinZoneRatio = 0.2;

            /// <summary>バトルロワイヤル: 決着がつかないときの制限時間（秒）。</summary>
            public double RoyaleTimeLimitSeconds = 90;

            /// <summary>デスマッチ: 試合時間（秒）。</summary>
            public double DeathmatchSeconds = 90;

            /// <summary>デスマッチ: 倒されてから復活するまでの秒数。</summary>
            public double RespawnSeconds = 3;
        }

        public RuleSettings Rules = new RuleSettings();

        /// <summary>フィールドの一辺 = max(MinArenaSize, ArenaSizePerSqrtPlayer × √人数)。</summary>
        public double ArenaSizePerSqrtPlayer = 330;
        public double MinArenaSize = 1000;

        /// <summary>撃つたびに自分が後ろへ押される速さ（単位/秒）。反動抑制で減る。</summary>
        public double FireRecoil = 30;

        /// <summary>ノックバックの速さが 1 秒で残る割合（0.1 なら 1 秒で 10% に減る）。</summary>
        public double KnockbackRetainPerSecond = 0.08;

        /// <summary>同時に存在できる弾の上限（超えた分は撃たない）。</summary>
        public int MaxBullets = 3000;

        public List<StatGrowth> Stats = DefaultStats();

        /// <summary>
        /// 初期値。資金 10,000・価格 100 なら、1 銘柄に全額で約 100 単位。
        /// 0 単位 → 基礎値、100 単位 → おおむね 2〜4 倍になるように設定している。
        /// </summary>
        public static List<StatGrowth> DefaultStats()
        {
            const int body = 0, motion = 1, power = 2, gun = 3, size = 4;
            return new List<StatGrowth>
            {
                //             能力値                     銘柄    基礎値  1単位あたり  上限
                new StatGrowth(StatType.MaxHp,           body,   100,    2.0,     1000),
                new StatGrowth(StatType.RamDamage,       body,   10,     0.3,     200),
                new StatGrowth(StatType.MoveSpeed,       motion, 80,     0.8,     400),
                new StatGrowth(StatType.Defense,         motion, 0,      0.05,    30),
                new StatGrowth(StatType.KnockbackResist, motion, 0,      0.006,   0.9),
                new StatGrowth(StatType.BulletDamage,    power,  8,      0.12,    200),
                new StatGrowth(StatType.Range,           power,  350,    4,       2000),
                new StatGrowth(StatType.BulletKnockback, power,  40,     1.5,     600),
                new StatGrowth(StatType.BulletSpeed,     gun,    250,    3,       1200),
                new StatGrowth(StatType.FireRate,        gun,    1.5,    0.04,    12),
                new StatGrowth(StatType.BarrelTurnSpeed, gun,    90,     2.5,     720),
                new StatGrowth(StatType.BulletSize,      size,   6,      0.25,    40),
                new StatGrowth(StatType.BulletHp,        size,   5,      0.2,     200),
                // 機体の大きさはどの銘柄にも結び付けない（全員同じ大きさ）
                new StatGrowth(StatType.BodySize,        -1,     24,     0,       24),
            };
        }

        /// <summary>保有数から能力値（表示用の double）を計算する。</summary>
        public double[] EvaluateStats(IReadOnlyList<int> holdings)
        {
            var values = new double[StatCount];
            foreach (StatType s in Enum.GetValues(typeof(StatType)))
                values[(int)s] = FindGrowth(s)?.Base ?? 0;

            foreach (var g in Stats)
            {
                int units = g.AssetIndex >= 0 && holdings != null && g.AssetIndex < holdings.Count ? holdings[g.AssetIndex] : 0;
                values[(int)g.Stat] = g.Evaluate(units);
            }
            return values;
        }

        public StatGrowth FindGrowth(StatType stat)
        {
            foreach (var g in Stats)
                if (g.Stat == stat) return g;
            return null;
        }

        public static string StatLabel(StatType stat)
        {
            switch (stat)
            {
                case StatType.MaxHp: return "最大体力";
                case StatType.RamDamage: return "体当たり";
                case StatType.MoveSpeed: return "移動速度";
                case StatType.Defense: return "防御力";
                case StatType.KnockbackResist: return "反動抑制";
                case StatType.BulletDamage: return "弾の威力";
                case StatType.Range: return "射程距離";
                case StatType.BulletKnockback: return "反動強化";
                case StatType.BulletSpeed: return "弾速";
                case StatType.FireRate: return "連射速度";
                case StatType.BarrelTurnSpeed: return "旋回速度";
                case StatType.BodySize: return "機体の大きさ";
                case StatType.BulletSize: return "弾の大きさ";
                case StatType.BulletHp: return "弾の体力";
                default: return stat.ToString();
            }
        }
    }
}
