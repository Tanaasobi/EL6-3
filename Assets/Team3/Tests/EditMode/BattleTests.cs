using System;
using System.Collections.Generic;
using NUnit.Framework;
using Team3.Battle;

namespace Team3.Market.Tests
{
    public class BattleTests
    {
        private static BattleSetup MakeSetup(BattleRule rule, int players, ulong seed = 42, Action<BattleSettings> configure = null)
        {
            var settings = new BattleSettings();
            configure?.Invoke(settings);
            var list = new List<(int, string, int[])>();
            var rng = new Random(7);
            for (int i = 0; i < players; i++)
            {
                var holdings = new int[5];
                for (int a = 0; a < 5; a++) holdings[a] = rng.Next(0, 60);
                list.Add((i, "P" + i, holdings));
            }
            return BattleSetup.Create(settings, rule, seed, list);
        }

        private static BattleSimulation RunToEnd(BattleSetup setup, int maxTicks = 100000)
        {
            var sim = new BattleSimulation(setup);
            while (!sim.IsFinished && sim.Tick < maxTicks) sim.Step();
            return sim;
        }

        // ---------------------------------------------------------------- Fix

        [Test]
        public void Fix_BasicMath()
        {
            Assert.AreEqual(2.0, Fix.Sqrt(Fix.FromInt(4)).ToDouble(), 1e-4);
            Assert.AreEqual(1.4142, Fix.Sqrt(Fix.FromInt(2)).ToDouble(), 1e-3);
            Assert.AreEqual(6.0, (Fix.FromInt(2) * Fix.FromInt(3)).ToDouble(), 1e-9);
            Assert.AreEqual(0.5, (Fix.One / Fix.FromInt(2)).ToDouble(), 1e-9);
        }

        [TestCase(0, 0.0, 1.0)]
        [TestCase(90, 1.0, 0.0)]
        [TestCase(180, 0.0, -1.0)]
        [TestCase(270, -1.0, 0.0)]
        [TestCase(45, 0.7071, 0.7071)]
        [TestCase(-30, -0.5, 0.8660)]
        public void Fix_SinCos(int degrees, double sin, double cos)
        {
            int angle = Fix.DegreesToAngle(degrees);
            Assert.AreEqual(sin, Fix.Sin(angle).ToDouble(), 2e-3);
            Assert.AreEqual(cos, Fix.Cos(angle).ToDouble(), 2e-3);
        }

        // ---------------------------------------------------------------- stats

        [Test]
        public void Stats_GrowProportionallyWithHoldingsAndCap()
        {
            var settings = new BattleSettings();
            var hp = settings.FindGrowth(StatType.MaxHp);

            var zero = settings.EvaluateStats(new[] { 0, 0, 0, 0, 0 });
            var hundred = settings.EvaluateStats(new[] { 100, 0, 0, 0, 0 });
            var huge = settings.EvaluateStats(new[] { 100000, 0, 0, 0, 0 });

            Assert.AreEqual(hp.Base, zero[(int)StatType.MaxHp]);
            Assert.AreEqual(hp.Base + hp.PerUnit * 100, hundred[(int)StatType.MaxHp], 1e-9);
            Assert.AreEqual(hp.Max, huge[(int)StatType.MaxHp]);
            Assert.AreEqual(zero[(int)StatType.MoveSpeed], hundred[(int)StatType.MoveSpeed], "他の銘柄の能力は変わらない");
        }

        // ---------------------------------------------------------------- determinism

        [TestCase(BattleRule.BattleRoyale)]
        [TestCase(BattleRule.Deathmatch)]
        public void SameSetup_ProducesIdenticalBattle(BattleRule rule)
        {
            var a = new BattleSimulation(MakeSetup(rule, 30));
            var b = new BattleSimulation(MakeSetup(rule, 30));
            for (int i = 0; i < 3000 && !a.IsFinished; i++)
            {
                a.Step();
                b.Step();
                if (i % 100 == 0) Assert.AreEqual(a.Checksum(), b.Checksum(), $"tick {a.Tick} でずれた");
            }
            Assert.AreEqual(a.Checksum(), b.Checksum());
        }

        [Test]
        public void SetupSurvivesNetworkRoundTrip()
        {
            var original = MakeSetup(BattleRule.BattleRoyale, 20);
            var copy = BattleSetup.FromRaw(original.ToRaw(), original.Names());

            var a = new BattleSimulation(original);
            var b = new BattleSimulation(copy);
            for (int i = 0; i < 1500; i++)
            {
                a.Step();
                b.Step();
            }
            Assert.AreEqual(a.Checksum(), b.Checksum());
            Assert.AreEqual(original.Players[3].Name, copy.Players[3].Name);
        }

        [Test]
        public void DifferentSeed_ProducesDifferentBattle()
        {
            var a = new BattleSimulation(MakeSetup(BattleRule.Deathmatch, 10, seed: 1));
            var b = new BattleSimulation(MakeSetup(BattleRule.Deathmatch, 10, seed: 2));
            for (int i = 0; i < 300; i++)
            {
                a.Step();
                b.Step();
            }
            Assert.AreNotEqual(a.Checksum(), b.Checksum());
        }

        // ---------------------------------------------------------------- rules

        [Test]
        public void BattleRoyale_EndsWithOneSurvivorOrTimeLimit()
        {
            var sim = RunToEnd(MakeSetup(BattleRule.BattleRoyale, 12));

            Assert.IsTrue(sim.IsFinished);
            Assert.IsTrue(sim.AliveCount <= 1 || sim.Tick >= sim.Setup.TimeLimitTick);
            var ranking = sim.GetRanking();
            Assert.AreEqual(12, ranking.Count);
            Assert.AreEqual(1, ranking[0].Rank);
            if (sim.AliveCount == 1) Assert.IsTrue(ranking[0].Survived);
        }

        [Test]
        public void BattleRoyale_ZoneShrinksAndTanksStayInside()
        {
            var sim = new BattleSimulation(MakeSetup(BattleRule.BattleRoyale, 8));
            var start = sim.ZoneHalfSize;
            while (!sim.IsFinished)
            {
                sim.Step();
                foreach (var t in sim.Tanks)
                {
                    if (!t.Alive) continue;
                    Assert.LessOrEqual(Fix.Abs(t.Position.X).Raw, sim.ZoneHalfSize.Raw);
                    Assert.LessOrEqual(Fix.Abs(t.Position.Y).Raw, sim.ZoneHalfSize.Raw);
                }
            }
            if (sim.Tick > sim.Setup.ShrinkStartTick + 10) Assert.Less(sim.ZoneHalfSize.Raw, start.Raw);
        }

        [Test]
        public void Deathmatch_RunsFullTimeWithRespawnsAndRanksByKills()
        {
            var sim = RunToEnd(MakeSetup(BattleRule.Deathmatch, 10));

            Assert.AreEqual(sim.Setup.TimeLimitTick, sim.Tick);
            bool anyRespawn = false;
            foreach (var e in sim.Events) if (e.Type == BattleEventType.Respawn) anyRespawn = true;
            Assert.IsTrue(anyRespawn, "倒された戦車が復活している");

            var ranking = sim.GetRanking();
            for (int i = 1; i < ranking.Count; i++)
                Assert.GreaterOrEqual(ranking[i - 1].Kills, ranking[i].Kills);
        }

        [Test]
        public void Caliber_ChangesBulletSizeNotBodySize()
        {
            var settings = new BattleSettings();
            var players = new List<(int, string, int[])>
            {
                (0, "Small", new[] { 0, 0, 0, 0, 0 }),
                (1, "Big", new[] { 0, 0, 0, 0, 100 }),
            };
            var sim = new BattleSimulation(BattleSetup.Create(settings, BattleRule.Deathmatch, 1, players));

            Assert.AreEqual(sim.Tanks[0].Radius, sim.Tanks[1].Radius, "機体の大きさは全員同じ");
            Assert.Greater(sim.Tanks[1].BulletRadius.Raw, sim.Tanks[0].BulletRadius.Raw, "口径を買うと弾が大きくなる");
            Assert.AreEqual(sim.Tanks[1].BulletRadius, sim.Setup.MaxBulletRadius);

            for (int i = 0; i < 200 && sim.BulletCount == 0; i++) sim.Step();
            for (int i = 0; i < sim.BulletCount; i++)
            {
                var b = sim.GetBullet(i);
                Assert.AreEqual(sim.Tanks[b.Owner].BulletRadius, b.Radius, "弾は撃った戦車の口径の大きさ");
            }
        }

        [Test]
        public void StrongTank_BeatsWeakTanksMostOfTheTime()
        {
            int strongWins = 0;
            for (ulong seed = 1; seed <= 10; seed++)
            {
                var settings = new BattleSettings();
                var players = new List<(int, string, int[])> { (0, "Strong", new[] { 100, 60, 100, 60, 30 }) };
                for (int i = 1; i < 6; i++) players.Add((i, "Weak" + i, new[] { 0, 0, 0, 0, 0 }));
                var sim = RunToEnd(BattleSetup.Create(settings, BattleRule.BattleRoyale, seed, players));
                if (sim.GetRanking()[0].PlayerId == 0) strongWins++;
            }
            Assert.GreaterOrEqual(strongWins, 7, "能力値を上げたプレイヤーが勝ちやすい");
        }
    }
}
