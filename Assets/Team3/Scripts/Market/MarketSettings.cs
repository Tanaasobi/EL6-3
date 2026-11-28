using System;

namespace Team3.Market
{
    /// <summary>
    /// 市場全体のパラメータ。サーバー（進行役PC）だけが使う。
    /// </summary>
    [Serializable]
    public class MarketSettings
    {
        /// <summary>価格を更新する間隔（秒）。</summary>
        public double TickSeconds = 0.5;

        /// <summary>保持・配信する価格履歴の点数（グラフに表示される長さ）。</summary>
        public int HistoryLength = 600;

        /// <summary>各プレイヤーの初期資金。</summary>
        public double StartingCash = 10000;

        /// <summary>各プレイヤーが最初から持っている、各銘柄の数（無料で配る）。</summary>
        public int StartingHoldings = 10;

        /// <summary>
        /// 売買手数料にあたるスプレッド（片側）。買いは中値×(1+rate)、売りは中値×(1-rate)。
        /// 往復売買で必ず少し損をするので、価格を上げて売り抜けるだけの操作が無意味になる。
        /// </summary>
        public double SpreadRate = 0.003;

        /// <summary>
        /// 売買による価格インパクトのうち、恒久的に残る割合（0〜1）。
        /// 残りは時間とともに元の水準へ戻る。プレイヤーの動向がトレンドとして残る度合い。
        /// </summary>
        public double PermanentImpactRatio = 0.35;

        /// <summary>市場全体で 1 分あたりに起きるランダムイベント（ニュース）の平均回数。</summary>
        public double EventsPerMinute = 0.6;

        /// <summary>急変動のうち、事前に噂が流れる割合（0〜1）。</summary>
        public double RumorChance = 0.7;

        /// <summary>噂の向きが当たる確率（0〜1）。外れると逆方向に動く。</summary>
        public double RumorAccuracy = 0.75;

        /// <summary>噂が流れてから実際に動くまでの秒数（下限・上限）。</summary>
        public double RumorLeadMinSeconds = 10;
        public double RumorLeadMaxSeconds = 25;

        /// <summary>市況・需給のニュースを出す間隔（秒）。</summary>
        public double CommentaryIntervalSeconds = 15;

        /// <summary>市況・需給を判断する直近の時間（秒）。</summary>
        public double CommentaryWindowSeconds = 30;

        /// <summary>市況ニュースを出す最小の変化率（これ未満の動きは話題にしない）。</summary>
        public double TrendNewsThreshold = 0.02;

        /// <summary>イベントによる価格変動幅（割合）の下限と上限。</summary>
        public double EventMinPercent = 0.04;
        public double EventMaxPercent = 0.15;

        /// <summary>1 回の注文で売買できる最大数量。</summary>
        public int MaxOrderQuantity = 1000;

        /// <summary>価格の下限。</summary>
        public double MinPrice = 1;

        /// <summary>乱数シード。0 のときは毎回ランダム。</summary>
        public int Seed = 0;
    }

    /// <summary>
    /// 1 つの銘柄（取引グラフ）の性格。
    /// </summary>
    [Serializable]
    public class AssetProfile
    {
        public string Name = "Asset";

        public double InitialPrice = 100;

        /// <summary>長期トレンドのブレ（対数価格、1/√秒あたり）。大きいほど大きな上げ下げが続く。</summary>
        public double TrendVolatility = 0.004;

        /// <summary>短期ノイズのブレ（対数価格、1/√秒あたり）。グラフのギザギザ感。</summary>
        public double NoiseVolatility = 0.006;

        /// <summary>短期のズレ（ノイズ・一時的インパクト）がトレンドへ戻る速さ（1/秒）。</summary>
        public double MeanReversion = 0.05;

        /// <summary>
        /// この金額ぶん売買すると価格が約 1% 動く。小さいほどプレイヤーの売買で動きやすい。
        /// 金額基準なので、銘柄の価格帯が違っても同じ感覚で調整できる（初期資金 10,000 なら 30,000 で「3 人の全力買いで約 1%」）。
        /// </summary>
        public double Liquidity = 30000;

        /// <summary>ランダムイベント（ニュース）の効きやすさ。1 で標準、0 でイベントの対象外。</summary>
        public double EventSensitivity = 1;

        public AssetProfile() { }

        public AssetProfile(string name, double initialPrice, double trendVol, double noiseVol, double liquidity, double eventSensitivity = 1)
        {
            Name = name;
            InitialPrice = initialPrice;
            TrendVolatility = trendVol;
            NoiseVolatility = noiseVol;
            Liquidity = liquidity;
            EventSensitivity = eventSensitivity;
        }
    }
}
