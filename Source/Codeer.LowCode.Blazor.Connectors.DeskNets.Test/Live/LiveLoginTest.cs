using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DesignLogic;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>
    /// L. ログイン (P1。ログイン ID は環境変数 DESKNETS_TEST_LOGIN_ID、パスワードは DESKNETS_TEST_PASSWORD)。
    /// 誤ったパスワードは 1 回の実行で 1 回だけ (L2)。パスワード・発行されたアクセスキー・login の応答は出力に出さない。
    /// </summary>
    public class LiveLoginTest : LiveBase
    {
        protected override DesignData CreateDesign() => new();

        static string LoginId => RequireEnv("DESKNETS_TEST_LOGIN_ID", "P1");
        static string Password => RequireEnv("DESKNETS_TEST_PASSWORD", "P1");

        static string Show(DeskNetsAccountResult r) => $"Status={r.Status} UserId={r.UserId} Name={r.Name} Message={r.Message}";

        [Test, Order(1)]
        public async Task L1_正しいパスワードで専用ユーザーとして通る()
        {
            var result = await Connection.VerifyAccountAsync(LoginId, Password);
            Record("L1", Show(result));
            Assert.That((result.Status, result.UserId, result.Name), Is.EqualTo((DeskNetsAccountStatus.Succeeded, TestUserId, TestUserName)));
            //login と logout が 1 回ずつ
            Assert.That(HttpLines().Count(e => e.Contains("action=login", StringComparison.Ordinal)), Is.EqualTo(1));
            Assert.That(HttpLines().Count(e => e.Contains("action=logout", StringComparison.Ordinal)), Is.EqualTo(1));
        }

        [Test, Order(2)]
        public async Task L2_誤ったパスワードは1回だけでInvalid()
        {
            var result = await Connection.VerifyAccountAsync(LoginId, Password + "-wrong");
            Record("L2", Show(result));
            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.InvalidCredentials));
            Assert.That((result.UserId, result.Name), Is.EqualTo((string.Empty, string.Empty)).Or.EqualTo(((string?)null, (string?)null)));
            Assert.That(HttpLines().Count(e => e.Contains("action=login", StringComparison.Ordinal)), Is.EqualTo(1), "やり直さない");
        }

        [Test, Order(3)]
        public async Task L3_存在しないログインIDはInvalid()
        {
            var result = await Connection.VerifyAccountAsync("clb-no-such-user-" + Guid.NewGuid().ToString("N"), "x");
            Record("L3", Show(result));
            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.InvalidCredentials));
        }

        [Test, Order(4)]
        public async Task L4_空のIDと空のパスワードは送らずにInvalid()
        {
            var noId = await Connection.VerifyAccountAsync("", "x");
            var noPassword = await Connection.VerifyAccountAsync("someone", "");
            Assert.That((noId.Status, noPassword.Status), Is.EqualTo((DeskNetsAccountStatus.InvalidCredentials, DeskNetsAccountStatus.InvalidCredentials)));
            Assert.That(HttpLines(), Is.Empty, "送らない");
        }

        [Test, Order(5)]
        public async Task L5_ログインで発行したキーはログアウトで使えなくなる()
        {
            var (status, body, _) = await RawPostAsync("dneor", "", ("action", "login"), ("login_id", LoginId), ("password", Password));
            var json = JsonNode.Parse(body)!.AsObject();
            var key = json["access_key"]?.ToString();
            Record("L5 login", $"HTTP={status} status={json["status"]} user_id={json["user_id"]} access_key={(string.IsNullOrEmpty(key) ? "なし" : "あり")}");
            Assert.That(key, Is.Not.Null.And.Not.Empty);
            var loggedOut = false;
            try
            {
                var before = await RawPostAsync("appsr", key, ("action", "get_app"), ("app_id", "1"));
                Record("L5 発行したキーで get_app", StatusOf(before.Body));
                Assert.That(JsonNode.Parse(before.Body)!["status"]!.ToString(), Is.EqualTo("ok"));

                var logout = await RawPostAsync("dneor", key, ("action", "logout"));
                loggedOut = true;
                Record("L5 logout", StatusOf(logout.Body));

                var after = await RawPostAsync("appsr", key, ("action", "get_app"), ("app_id", "1"));
                Record("L5 ログアウト後のキーで get_app", $"HTTP={after.Status} {StatusOf(after.Body)}");
                //実物 (V9.7) は本文なしの HTTP 403 (誤ったアクセスキーと同じ)。JSON で返す版なら status = ng
                Assert.That(after.Status == 403 || StatusOf(after.Body).Contains("status=ng"), Is.True, "ログアウトしたキーは使えない");
            }
            finally
            {
                if (!loggedOut) await RawPostAsync("dneor", key, ("action", "logout"));
            }
        }
    }
}
