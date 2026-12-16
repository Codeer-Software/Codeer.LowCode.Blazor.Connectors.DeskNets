namespace LowCodeApp.Server.Infrastructure
{
    /// <summary>
    /// desknet's NEO のアカウントでのログイン (appsettings の DeskNetsLogin)。DataSourceName が空なら使わない。
    /// desknet's NEO が確かめたユーザー ID (ユーザーシステム ID) を、ユーザーモジュールの LoginAccountContractField の ExternalLoginName (空なら LoginName) の列と突き合わせる。
    /// ログインのあとのデータの読み書きは、UseUserAccess が false (既定) ならデータソースの接続文字列の認証 (連携用のアクセスキー) のまま、
    /// true ならログインした人のアクセスキー (desknet's NEO がログインで発行したもの) になる (DeskNetsUserAccess)。
    /// </summary>
    public class DeskNetsLoginSettings
    {
        /// <summary>アカウントを確かめる desknet's NEO のデータソースの名前。</summary>
        public string DataSourceName { get; set; } = string.Empty;

        /// <summary>
        /// true なら、desknet's NEO のアカウントでログインした人の読み書きを、その人のアクセスキーで送る
        /// (desknet's NEO のその人の権限になり、登録者・更新者もその人になる)。そのデータソース (DataSourceName) だけ。
        /// ほかの方法でログインした人・ジョブなどの要求の外は、連携用のアクセスキーのまま。
        /// </summary>
        public bool UseUserAccess { get; set; }

        public bool IsEnabled => !string.IsNullOrEmpty(DataSourceName);
    }
}
