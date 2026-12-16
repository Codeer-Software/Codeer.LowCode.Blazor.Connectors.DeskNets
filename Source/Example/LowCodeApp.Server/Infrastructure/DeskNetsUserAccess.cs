using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Extras.Server.Auth;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using System.Collections.Concurrent;

namespace LowCodeApp.Server.Infrastructure
{
    /// <summary>
    /// desknet's NEO のアカウントでログインした人のアクセスキーで desknet's NEO を読み書きする (DeskNetsLogin の UseUserAccess が true のとき)。
    /// アクセスキーはログインのとき (AccountController.LoginDeskNets) に desknet's NEO が発行したもので、アプリの Cookie の認証プロパティに入れる
    /// (Cookie は暗号化されていてブラウザからは読めない)。ログアウトで desknet's NEO のログアウトも送って捨てる。
    /// desknet's NEO 側でキーが切れたら (期限・desknet's NEO でのログアウト)、読み書きはログインし直しを求めるエラーになる (連携用のキーで送り直さない)。
    /// AI チャットのエージェント (要求の外で、依頼した利用者の権限でレコードを読む) も、その利用者のログインのキーで読む (<see cref="ApplyRemembered"/>)。
    /// ジョブと意味検索の再索引 (アプリが決めた処理) は連携用のキーのまま。
    /// </summary>
    public static class DeskNetsUserAccess
    {
        //Cookie に入れるログインの方法の名前 (外部 IdP の名前と重ならないもの)
        public const string ProviderName = "DeskNets";

        //認証プロパティのトークンの名前
        const string AccessKeyTokenName = "desknets_access_key";

        static DeskNetsLoginSettings Settings => SystemConfig.Instance.DeskNetsLogin;

        /// <summary>ログインのとき、発行されたアクセスキーを認証プロパティに入れる (UseUserAccess がオフ・キーが空なら何もしない)。</summary>
        public static void StoreAccessKey(AuthenticationProperties properties, string accessKey)
        {
            if (!Settings.UseUserAccess || string.IsNullOrEmpty(accessKey)) return;
            properties.StoreTokens([new AuthenticationToken { Name = AccessKeyTokenName, Value = accessKey }]);
        }

        /// <summary>
        /// ログインのデータソースの接続を、その要求でログインしている人のアクセスキーで送る接続にする (UseUserAccess がオフ・ほかのデータソースはそのまま)。
        /// 誰のキーで送るかは送るたびに要求を見て決める。
        /// </summary>
        public static DeskNetsConnection Apply(DeskNetsConnection connection, IHttpContextAccessor? httpContextAccessor)
        {
            if (!Settings.UseUserAccess || httpContextAccessor == null || connection.Settings.Name != Settings.DataSourceName) return connection;
            return connection.ForUser(() => GetAccessKeyAsync(httpContextAccessor.HttpContext));
        }

        /// <summary>
        /// 要求の外で続く処理 (AI チャットのエージェント) が、その利用者の今のログインのキーで送る接続にする。
        /// その利用者の最後の要求が desknet's NEO のアカウントでのログインならそのキー (ログアウト済みなら desknet's NEO に断られてエラー = 連携用のキーで読まない)、
        /// ほかの方法でのログイン・要求をまだ受けていない利用者なら連携用のキーのまま。
        /// </summary>
        public static DeskNetsConnection ApplyRemembered(DeskNetsConnection connection, string userId)
        {
            if (!Settings.UseUserAccess || connection.Settings.Name != Settings.DataSourceName) return connection;
            return connection.ForUser(() => Task.FromResult<string?>(
                !_sessionKeys.TryGetValue(userId, out var key) ? null
                : key.Length != 0 ? key
                : throw NoAccessKey()));
        }

        //利用者 ID → その利用者の最後の要求のログインのキー (desknet's NEO のログインなのにキーが無ければ空の文字)。
        //要求の外の処理は Cookie を読めないので、要求のたびにここへ控える (このプロセスのメモリの中だけ)。
        //ログアウトでは消さない (ログアウトした後も動いている処理が、連携用のキーで読み続けないように。捨てたキーは desknet's NEO が断る)
        static readonly ConcurrentDictionary<string, string> _sessionKeys = new();

        /// <summary>認証の後のミドルウェアから呼ぶ。その利用者の今のログインのキーを、要求の外の処理のために控える。</summary>
        public static async Task RememberAsync(HttpContext http)
        {
            if (!Settings.UseUserAccess) return;
            var userId = LoginPrincipal.GetUserId(http.User);
            if (string.IsNullOrEmpty(userId)) return;
            var (isDeskNetsLogin, key) = await ReadStoredKeyAsync(http);
            if (isDeskNetsLogin) _sessionKeys[userId] = key ?? string.Empty;
            else _sessionKeys.TryRemove(userId, out _);
        }

        static DeskNetsException NoAccessKey() => new(
            "The sign-in has no desknet's NEO access key (it was made before reading and writing with the signed-in user's access key was turned on). Sign out and sign in with the desknet's NEO account again.",
            DeskNetsErrorKind.Authentication) { RequiresSignIn = true };

        /// <summary>
        /// その要求でログインしている人のアクセスキー。desknet's NEO のアカウントでログインしていない (未ログイン・ほかの方法でのログイン・要求の外) なら null (連携用のキーで送る)。
        /// desknet's NEO のアカウントでログインしているのにキーが無い (UseUserAccess をオンにする前のログインの Cookie など) ときは、
        /// 連携用のキーで送らずにログインし直しを求める例外 (<see cref="DeskNetsErrorKind.Authentication"/>)。
        /// </summary>
        public static async Task<string?> GetAccessKeyAsync(HttpContext? http)
        {
            var (isDeskNetsLogin, key) = await ReadStoredKeyAsync(http);
            if (!isDeskNetsLogin) return null;
            return key ?? throw NoAccessKey();
        }

        //desknet's NEO のアカウントでのログインか・Cookie に入っているキー
        static async Task<(bool IsDeskNetsLogin, string? Key)> ReadStoredKeyAsync(HttpContext? http)
        {
            if (http == null) return (false, null);
            //認証の処理の途中 (Cookie の検証のイベントなど) では、まだ利用者が決まっていない
            var user = http.User;
            if (user?.Identity?.IsAuthenticated != true) return (false, null);
            if (!string.Equals(user.FindFirst(LoginPrincipal.IdpClaimType)?.Value, ProviderName, StringComparison.Ordinal)) return (false, null);
            var result = await http.AuthenticateAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            var key = result.Succeeded ? result.Properties?.GetTokenValue(AccessKeyTokenName) : null;
            return (true, string.IsNullOrEmpty(key) ? null : key);
        }

        /// <summary>アプリのログアウトのとき、その人のアクセスキーを desknet's NEO のログアウトで捨てる (失敗しても続ける)。</summary>
        public static async Task SignOutAsync(HttpContext http)
        {
            var (_, key) = await ReadStoredKeyAsync(http);
            if (key == null) return;
            var connection = DeskNetsConnection.FromDataSources(SystemConfig.Instance.DataSources).FirstOrDefault(e => e.Settings.Name == Settings.DataSourceName);
            if (connection != null) await connection.LogoutAsync(key);
        }
    }
}
