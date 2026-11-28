using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace Team3.Market.Tests
{
    public class ExchangeTests
    {
        private static List<AssetProfile> Assets(int count)
        {
            var list = new List<AssetProfile>();
            for (int i = 0; i < count; i++)
                list.Add(new AssetProfile("A" + i, 100, 0.004, 0.006, 30000));
            return list;
        }

        private static Exchange NewExchange(int assets = 3, Action<MarketSettings> configure = null)
        {
            var settings = new MarketSettings { Seed = 1234, StartingCash = 10000, StartingHoldings = 0 };
            configure?.Invoke(settings);
            var exchange = new Exchange(settings, Assets(assets));
            exchange.OpenTrading();
            return exchange;
        }

        [TestCase(2)]
        [TestCase(7)]
        public void AssetCountOutsideThreeToSix_Throws(int count)
        {
            Assert.Throws<ArgumentException>(() => new Exchange(new MarketSettings(), Assets(count)));
        }

        [Test]
        public void RegisterPlayer_IsIdempotentAndKeepsPortfolio()
        {
            var ex = NewExchange();
            var p1 = ex.RegisterPlayer("key", "Alice");
            Assert.AreEqual(TradeResult.Success, ex.ExecuteOrder("key", 0, 10).Result);

            var p2 = ex.RegisterPlayer("key", "Alice2");
            Assert.AreSame(p1, p2);
            Assert.AreEqual(10, p2.GetHolding(0));
            Assert.AreEqual("Alice2", p2.DisplayName);
            Assert.AreEqual(1, ex.Players.Count);
        }

        [Test]
        public void Buy_RaisesPriceAndChargesCash()
        {
            var ex = NewExchange();
            var p = ex.RegisterPlayer("k", "P");
            double before = ex.GetAsset(0).Price;

            var r = ex.ExecuteOrder("k", 0, 50);

            Assert.AreEqual(TradeResult.Success, r.Result);
            Assert.AreEqual(50, r.Quantity);
            Assert.Greater(ex.GetAsset(0).Price, before);
            Assert.Greater(r.UnitPrice, before, "スプレッドとインパクトで買値は中値より高い");
            Assert.AreEqual(10000 - r.Total, p.Cash, 1e-6);
            Assert.AreEqual(50, p.GetHolding(0));
        }

        [Test]
        public void Sell_LowersPrice()
        {
            var ex = NewExchange();
            ex.RegisterPlayer("k", "P");
            ex.ExecuteOrder("k", 1, 40);
            double before = ex.GetAsset(1).Price;

            var r = ex.ExecuteOrder("k", 1, -40);

            Assert.AreEqual(TradeResult.Success, r.Result);
            Assert.AreEqual(-40, r.Quantity);
            Assert.Less(ex.GetAsset(1).Price, before);
        }

        [Test]
        public void RoundTrip_LosesMoney()
        {
            var ex = NewExchange();
            var p = ex.RegisterPlayer("k", "P");
            ex.ExecuteOrder("k", 0, 80);
            ex.ExecuteOrder("k", 0, -80);
            Assert.Less(p.Cash, 10000, "即時の往復売買では利益が出ない");
            Assert.AreEqual(0, p.GetHolding(0));
        }

        [Test]
        public void OrdersAreRejectedWhenInvalid()
        {
            var ex = NewExchange(configure: s => s.MaxOrderQuantity = 100);
            ex.RegisterPlayer("k", "P");

            Assert.AreEqual(TradeResult.UnknownPlayer, ex.ExecuteOrder("nobody", 0, 1).Result);
            Assert.AreEqual(TradeResult.InvalidAsset, ex.ExecuteOrder("k", 3, 1).Result);
            Assert.AreEqual(TradeResult.InvalidQuantity, ex.ExecuteOrder("k", 0, 0).Result);
            Assert.AreEqual(TradeResult.InvalidQuantity, ex.ExecuteOrder("k", 0, 101).Result);
            Assert.AreEqual(TradeResult.InsufficientHoldings, ex.ExecuteOrder("k", 0, -1).Result);

            ex.IsTradingOpen = false;
            Assert.AreEqual(TradeResult.MarketClosed, ex.ExecuteOrder("k", 0, 1).Result);
        }

        [Test]
        public void BuyMoreThanCash_FailsOrClamps()
        {
            var ex = NewExchange();
            var p = ex.RegisterPlayer("k", "P");

            Assert.AreEqual(TradeResult.InsufficientCash, ex.ExecuteOrder("k", 0, 1000).Result);
            Assert.AreEqual(10000, p.Cash);

            var r = ex.ExecuteOrder("k", 0, 1000, clampToAvailable: true);
            Assert.AreEqual(TradeResult.Success, r.Result);
            Assert.Greater(r.Quantity, 0);
            Assert.Less(r.Quantity, 1000);
            Assert.GreaterOrEqual(p.Cash, 0);
            Assert.Less(p.Cash, ex.GetAsset(0).Price * 1.1, "ほぼ使い切っている");
        }

        [Test]
        public void SellClamp_SellsEverythingHeld()
        {
            var ex = NewExchange();
            var p = ex.RegisterPlayer("k", "P");
            ex.ExecuteOrder("k", 2, 15);

            var r = ex.ExecuteOrder("k", 2, -999, clampToAvailable: true);

            Assert.AreEqual(-15, r.Quantity);
            Assert.AreEqual(0, p.GetHolding(2));
        }

        [Test]
        public void Tick_MovesPricesAndRecordsHistory()
        {
            var ex = NewExchange(configure: s => s.HistoryLength = 50);
            double before = ex.GetAsset(0).Price;
            for (int i = 0; i < 200; i++) ex.Tick();

            Assert.AreEqual(200, ex.TickCount);
            Assert.AreNotEqual(before, ex.GetAsset(0).Price);
            Assert.AreEqual(50, ex.GetAsset(0).History.Count, "履歴は上限で打ち切られる");
            Assert.AreEqual((float)ex.GetAsset(0).Price, ex.GetAsset(0).History.Last);
        }

        [Test]
        public void PricesStayAboveMinimum()
        {
            var ex = NewExchange(configure: s =>
            {
                s.MinPrice = 5;
                s.EventsPerMinute = 600;
                s.EventMinPercent = 0.5;
                s.EventMaxPercent = 0.9;
            });
            for (int i = 0; i < 5000; i++)
            {
                ex.Tick();
                for (int a = 0; a < ex.AssetCount; a++)
                    Assert.GreaterOrEqual(ex.GetAsset(a).Price, 5 - 1e-9);
            }
        }

        [Test]
        public void SameSeed_ProducesSamePrices()
        {
            var a = NewExchange();
            var b = NewExchange();
            for (int i = 0; i < 100; i++)
            {
                a.Tick();
                b.Tick();
            }
            Assert.AreEqual(a.GetAsset(1).Price, b.GetAsset(1).Price);
        }

        [Test]
        public void Standings_SortedByNetWorth()
        {
            var ex = NewExchange();
            ex.RegisterPlayer("a", "A");
            ex.RegisterPlayer("b", "B");
            ex.RegisterPlayer("c", "C");
            ex.ExecuteOrder("a", 0, 90);
            ex.ExecuteOrder("a", 0, -90); // a はスプレッド分だけ減る

            var standings = ex.GetStandings();

            Assert.AreEqual(3, standings.Count);
            Assert.AreEqual(1, standings[0].Rank);
            Assert.AreEqual(1, standings[1].Rank, "同額は同順位");
            Assert.AreEqual("a", standings[2].PlayerKey);
            Assert.AreEqual(3, standings[2].Rank);
        }

        [Test]
        public void ResetRound_RestoresCashAndPrices()
        {
            var ex = NewExchange();
            var p = ex.RegisterPlayer("k", "P");
            ex.ExecuteOrder("k", 0, 10);
            for (int i = 0; i < 20; i++) ex.Tick();

            ex.ResetRound();

            Assert.IsFalse(ex.IsTradingOpen);
            Assert.AreEqual(10000, p.Cash);
            Assert.AreEqual(0, p.GetHolding(0));
            Assert.AreEqual(100, ex.GetAsset(0).Price, 1e-9);
            Assert.AreEqual(1, ex.GetAsset(0).History.Count);
        }

        [Test]
        public void Rumor_IsFollowedByShockOnSameAsset()
        {
            var ex = NewExchange(configure: s =>
            {
                s.EventsPerMinute = 30;
                s.RumorChance = 1;
                s.RumorLeadMinSeconds = 5;
                s.RumorLeadMaxSeconds = 5;
            });

            long rumorTick = -1;
            int rumorAsset = -1;
            for (int i = 0; i < 2000; i++)
            {
                foreach (var e in ex.Tick())
                {
                    if (rumorTick < 0 && e.Type == MarketEventType.Rumor)
                    {
                        rumorTick = e.Tick;
                        rumorAsset = e.AssetIndex;
                    }
                    else if (rumorTick >= 0 && e.Type == MarketEventType.Shock && e.AssetIndex == rumorAsset)
                    {
                        Assert.AreEqual(rumorTick + 10, e.Tick, "噂の 5 秒（10 ティック）後に動く");
                        return;
                    }
                }
            }
            Assert.Fail("噂のあとに急変動が起きなかった");
        }

        [Test]
        public void Commentary_ReportsBuyingPressure()
        {
            var ex = NewExchange(configure: s =>
            {
                s.EventsPerMinute = 0;
                s.CommentaryIntervalSeconds = 5;
            });
            ex.Tick(); // 直近の基準点
            for (int p = 0; p < 5; p++)
            {
                ex.RegisterPlayer("p" + p, "P");
                ex.ExecuteOrder("p" + p, 2, 50);
            }

            bool found = false;
            for (int i = 0; i < 20 && !found; i++)
                foreach (var e in ex.Tick())
                    if (e.Type == MarketEventType.Flow && e.AssetIndex == 2 && e.Volume > 0) found = true;

            Assert.IsTrue(found, "買いが集中した銘柄の需給ニュースが出る");
        }

        [Test]
        public void StartingHoldings_AreGrantedOnJoinAndReset()
        {
            var ex = NewExchange(configure: s => s.StartingHoldings = 10);
            var p = ex.RegisterPlayer("k", "P");

            for (int i = 0; i < ex.AssetCount; i++) Assert.AreEqual(10, p.GetHolding(i));
            Assert.AreEqual(10000, p.Cash, "初期保有は無料");
            Assert.AreEqual(100, p.GetAverageCost(0), 1e-9, "取得単価は配った時点の価格");

            ex.ExecuteOrder("k", 0, -10);
            Assert.AreEqual(0, p.GetHolding(0));
            ex.ResetRound();
            Assert.AreEqual(10, p.GetHolding(0), "ラウンドをやり直すと配り直す");
        }

        [Test]
        public void PriceHistory_KeepsNewestInOrder()
        {
            var h = new PriceHistory(3);
            for (int i = 1; i <= 5; i++) h.Add(i);
            CollectionAssert.AreEqual(new[] { 3f, 4f, 5f }, h.ToArray());
        }
    }
}
