using System.Text;

namespace Team3.Game.Network
{
    /// <summary>
    /// 通信の互換性を確かめるためのバージョン。
    ///
    /// 進行役（PC）とプレイヤー（WebGL）でコードが違うと、送り合うデータの形が合わず
    /// おかしな動きになる（例: 能力値の数が違い、機体の大きさや連射速度がずれる）。
    /// 参加時にこの値を送り、違えば接続を断って「再読み込みしてください」と出す。
    ///
    /// ★ RPC の引数・NetTypes・BattleSetup の中身・能力値の数など、通信するデータの形を変えたら Protocol を 1 増やすこと。
    /// </summary>
    public static class GameVersion
    {
        public const int Protocol = 2;

        private const string Prefix = "team3:";

        public static byte[] Payload => Encoding.UTF8.GetBytes(Prefix + Protocol);

        public static bool IsCompatible(byte[] payload)
        {
            if (payload == null || payload.Length == 0) return false;
            try
            {
                return Encoding.UTF8.GetString(payload) == Prefix + Protocol;
            }
            catch
            {
                return false;
            }
        }

        public const string MismatchReason =
            "アプリのバージョンが進行役と違います。ページを再読み込みしてください（直らない場合はブラウザのタブを閉じて開き直してください）";
    }
}
