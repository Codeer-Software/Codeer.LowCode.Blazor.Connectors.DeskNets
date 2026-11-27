namespace LowCodeApp.Server.Infrastructure
{
    /// <summary>
    /// desknet's NEO のアカウントでのログイン (appsettings の DeskNetsLogin)。DataSourceName が空なら使わない。
    /// desknet's NEO が確かめたユーザー ID (ユーザーシステム ID) を、ユーザーモジュールの LoginAccountContractField の ExternalLoginName (空なら LoginName) の列と突き合わせる。
    /// ログインのあとのデータの読み書きは、データソースの接続文字列の認証 (連携用のアクセスキー) のまま。
    /// </summary>
    public class DeskNetsLoginSettings
    {
        /// <summary>アカウントを確かめる desknet's NEO のデータソースの名前。</summary>
        public string DataSourceName { get; set; } = string.Empty;

        public bool IsEnabled => !string.IsNullOrEmpty(DataSourceName);
    }
}
