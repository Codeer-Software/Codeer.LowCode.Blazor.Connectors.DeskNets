using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using System.Net;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>接続 (認証・応答の判定・再試行・ログインの確認)。</summary>
    [SetUICulture("en-US")]
    public class ConnectionTest
    {
        FakeDeskNets _fake = null!;
        List<TimeSpan> _delays = null!;

        [SetUp]
        public void SetUp()
        {
            _fake = new FakeDeskNets();
            TestApps.AddApps(_fake);
            _delays = new();
        }

        [TearDown]
        public void TearDown() => _fake.Dispose();

        DeskNetsConnection Create(string extra = "") => TestConnections.Create(_fake, _delays, extra);

        static readonly IReadOnlyCollection<FilterItem> NoFilter = Array.Empty<FilterItem>();

        // ---------------------------------------------------------------- 認証・送り方

        [Test]
        public async Task 既定はヘッダーのアクセスキーでフォームをPOSTする()
        {
            await Create().CountAsync("Customer", NoFilter);

            var request = _fake.Requests.Single();
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Url, Is.EqualTo("https://example.com/cgi-bin/dneo/appsr.cgi"));
            Assert.That(request.Header("X-Desknets-Auth"), Is.EqualTo(TestConnections.AccessKey));
            Assert.That(request.Header("Content-Type"), Does.StartWith("application/x-www-form-urlencoded"));
            Assert.That(request.Form, Is.EqualTo(new[] { new KeyValuePair<string, string>("action", "count_data"), new("app_id", "11") }));
            Assert.That(request.Header("Authorization"), Is.Null);
        }

        [Test]
        public async Task Parameterならフォームのaccess_keyで送りヘッダーは付けない()
        {
            await Create(";AccessKeyIn=Parameter").CountAsync("Customer", NoFilter);

            var request = _fake.Requests.Single();
            Assert.That(request.Header("X-Desknets-Auth"), Is.Null);
            Assert.That(request.Param("access_key"), Is.EqualTo(TestConnections.AccessKey));
        }

        [Test]
        public async Task Basic認証を付ける()
        {
            await Create(";BasicUser=webuser;BasicPassword=webpass").CountAsync("Customer", NoFilter);

            var request = _fake.Requests.Single();
            Assert.That(request.Header("Authorization"), Is.EqualTo("Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("webuser:webpass"))));
            Assert.That(request.Header("X-Desknets-Auth"), Is.EqualTo(TestConnections.AccessKey));
        }

        [Test]
        public async Task Windows版のexeのURLでも拡張子のままモジュールを置き換える()
        {
            var connection = new DeskNetsConnection(DeskNetsConnectionSettings.FromDataSource(new Codeer.LowCode.Blazor.SystemSettings.DataSource
            {
                Name = "DN",
                ConnectionString = $"Provider=DeskNets;Url=https://example.com/scripts/dneo/dneo.exe;AccessKey=k;Apps={TestApps.Apps}",
            })!, _fake);
            await connection.CountAsync("Customer", NoFilter);
            Assert.That(_fake.Requests.Single().Url, Is.EqualTo("https://example.com/scripts/dneo/appsr.exe"));
        }

        // ---------------------------------------------------------------- 応答の判定

        [Test]
        public void statusがngならエラー番号とメッセージを例外に入れる()
        {
            _fake.Override(e => e.Is("count_data"), _ => FakeDeskNets.Ng("1234", "権限がありません。", "app_id"));

            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().CountAsync("Customer", NoFilter))!;
            Assert.That((e.Kind, e.ErrorNo, e.ErrorMessage, e.ErrorMessageAdd, e.IsStatusNg, e.StatusCode),
                Is.EqualTo((DeskNetsErrorKind.Unknown, "1234", "権限がありません。", "app_id", true, (HttpStatusCode?)HttpStatusCode.OK)));
            Assert.That(e.Message, Does.Contain("権限がありません。").And.Contain("1234"));
            //ng は送り直さない (desknet's NEO が受け付けて断った)
            Assert.That(_fake.Requests, Has.Count.EqualTo(1));
        }

        [TestCase("""{"status":"ok"}""")]
        [TestCase("""{"status":"ok","allcnt":"x"}""")]
        public void 件数が読めなければ0にせずエラー(string body)
        {
            _fake.Override(e => e.Is("count_data"), _ => FakeDeskNets.Status(HttpStatusCode.OK, body));
            Assert.That(() => Create().CountAsync("Customer", NoFilter), Throws.InstanceOf<DeskNetsException>().With.Message.Contains("allcnt"));
        }

        [TestCase("not json")]
        [TestCase("""{"list":{}}""")]
        [TestCase("""{"status":"maybe"}""")]
        public void 読み出しの読めない応答はUnknown(string body)
        {
            _fake.Override(e => e.Is("count_data"), _ => FakeDeskNets.Status(HttpStatusCode.OK, body));
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().CountAsync("Customer", NoFilter))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.Unknown));
        }

        [TestCase(HttpStatusCode.Unauthorized, DeskNetsErrorKind.Authentication)]
        [TestCase(HttpStatusCode.Forbidden, DeskNetsErrorKind.Authentication)]
        [TestCase(HttpStatusCode.NotFound, DeskNetsErrorKind.NotFound)]
        [TestCase(HttpStatusCode.BadRequest, DeskNetsErrorKind.InvalidRequest)]
        [TestCase(HttpStatusCode.Found, DeskNetsErrorKind.InvalidRequest)]
        [TestCase(HttpStatusCode.InternalServerError, DeskNetsErrorKind.ServiceUnavailable)]
        public void HTTPのエラーの種類(HttpStatusCode status, DeskNetsErrorKind kind)
        {
            _fake.Override(e => e.Is("count_data"), _ => FakeDeskNets.Status(status));
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().CountAsync("Customer", NoFilter))!;
            Assert.That((e.Kind, e.StatusCode), Is.EqualTo((kind, (HttpStatusCode?)status)));
            //ホスト名・アクセスキーはメッセージに入れない
            Assert.That(e.Message, Does.Not.Contain("example.com").And.Not.Contain(TestConnections.AccessKey));
            Assert.That(_fake.Requests, Has.Count.EqualTo(1));
        }

        // ---------------------------------------------------------------- 再試行

        [Test]
        public async Task 読み出しの429は10秒待って送り直す()
        {
            _fake.Override(e => e.Is("count_data"), _ => FakeDeskNets.Status(HttpStatusCode.TooManyRequests), 2);

            Assert.That(await Create().CountAsync("Customer", NoFilter), Is.EqualTo(0));
            Assert.That(_fake.Requests, Has.Count.EqualTo(3));
            Assert.That(_delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10) }));
        }

        [TestCase(HttpStatusCode.BadGateway)]
        [TestCase(HttpStatusCode.ServiceUnavailable)]
        [TestCase(HttpStatusCode.GatewayTimeout)]
        public async Task 読み出しの502と503と504は送り直す(HttpStatusCode status)
        {
            _fake.Override(e => e.Is("count_data"), _ => FakeDeskNets.Status(status), 1);
            Assert.That(await Create().CountAsync("Customer", NoFilter), Is.EqualTo(0));
            Assert.That(_fake.Requests, Has.Count.EqualTo(2));
            Assert.That(_delays, Has.Count.EqualTo(1));
        }

        [Test]
        public void 読み出しの再試行は3回まで()
        {
            _fake.Override(e => e.Is("count_data"), _ => FakeDeskNets.Status(HttpStatusCode.TooManyRequests), 10);
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().CountAsync("Customer", NoFilter))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.ServiceUnavailable));
            Assert.That(_fake.Requests, Has.Count.EqualTo(4));
        }

        [Test]
        public async Task 読み出しの通信の失敗は送り直す()
        {
            _fake.Throw(e => e.Is("count_data"), () => new HttpRequestException("connection refused by example.com"), 2);
            Assert.That(await Create().CountAsync("Customer", NoFilter), Is.EqualTo(0));
            Assert.That(_fake.Requests, Has.Count.EqualTo(3));
        }

        [Test]
        public void 読み出しの通信の失敗が続けばServiceUnavailableでホスト名を出さない()
        {
            _fake.Throw(e => e.Is("count_data"), () => new HttpRequestException("connection refused by example.com"), 10);
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().CountAsync("Customer", NoFilter))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.ServiceUnavailable));
            Assert.That(e.Message, Does.Not.Contain("example.com"));
        }

        static List<KeyValuePair<string, string>> Values() => new() { new("{{Name}}", "x") };

        [Test]
        public void 書き込みの429は送り直さずServiceUnavailable()
        {
            _fake.Override(e => e.Is("insert_data"), _ => FakeDeskNets.Status(HttpStatusCode.TooManyRequests), 5);
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().InsertAsync("Customer", Values(), new()))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.ServiceUnavailable));
            Assert.That(e.Message, Does.Contain("not processed"));
            Assert.That(_fake.WriteRequests, Has.Count.EqualTo(1));
            Assert.That(_delays, Is.Empty);
        }

        [TestCase("500")]
        [TestCase("503")]
        [TestCase("throw")]
        [TestCase("timeout")]
        [TestCase("notjson")]
        [TestCase("noid")]
        public void 書き込みの結果が分からなければ送り直さずWriteResultUnknown(string kind)
        {
            Func<RecordedRequest, HttpResponseMessage> respond = kind switch
            {
                "500" => _ => FakeDeskNets.Status(HttpStatusCode.InternalServerError),
                "503" => _ => FakeDeskNets.Status(HttpStatusCode.ServiceUnavailable),
                "throw" => _ => throw new HttpRequestException("reset"),
                "timeout" => _ => throw new TaskCanceledException("timeout"),
                "notjson" => _ => FakeDeskNets.Status(HttpStatusCode.OK, "<html>"),
                _ => _ => FakeDeskNets.Status(HttpStatusCode.OK, """{"status":"ok"}"""),
            };
            _fake.Override(e => e.Is("insert_data"), respond, 5);
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().InsertAsync("Customer", Values(), new()))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.WriteResultUnknown));
            Assert.That(_fake.WriteRequests, Has.Count.EqualTo(1));
        }

        [Test]
        public void 書き込みのngはWriteResultUnknownでなく応答のエラー()
        {
            _fake.Override(e => e.Is("update_data"), _ => FakeDeskNets.Ng("5", "入力が正しくありません。"));
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().UpdateAsync("Customer", "1", "0", Values(), new()))!;
            Assert.That((e.Kind, e.IsStatusNg, e.ErrorNo), Is.EqualTo((DeskNetsErrorKind.Unknown, true, "5")));
        }

        [Test]
        public async Task 同時に送るのは接続ごとに4つまで()
        {
            var running = 0;
            var max = 0;
            _fake.Override(e => e.Is("count_data"), _ =>
            {
                var now = Interlocked.Increment(ref running);
                lock (_delays) max = Math.Max(max, now);
                Thread.Sleep(50);
                Interlocked.Decrement(ref running);
                return FakeDeskNets.Ok(new System.Text.Json.Nodes.JsonObject { ["allcnt"] = "0" });
            }, 10);
            var connection = Create();

            await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Task.Run(() => connection.CountAsync("Customer", NoFilter))));

            Assert.That(max, Is.InRange(1, 4));
        }

        // ---------------------------------------------------------------- 定義

        [Test]
        public async Task 定義はアプリごとに最初の1回だけget_appを読む()
        {
            var connection = Create();
            var a = await connection.GetTableDefinitionAsync("Customer");
            var b = await connection.GetTableDefinitionAsync("Customer");
            var ids = await connection.GetFieldIdsAsync("Customer");
            Assert.That(b, Is.SameAs(a));
            Assert.That(ids["Name"], Is.EqualTo("102"));
            Assert.That(_fake.Requests.Count(e => e.Is("get_app")), Is.EqualTo(1));
        }

        [Test]
        public void get_appの失敗はV9_6の案内を足し応答のエラーも残す()
        {
            _fake.Override(e => e.Is("get_app"), _ => FakeDeskNets.Ng("9", "不正なアクションです。"));
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().GetTableDefinitionAsync("Customer"))!;
            Assert.That(e.Message, Does.Contain("V9.6").And.Contain("不正なアクションです。"));
            Assert.That((e.ErrorNo, e.ErrorMessage, e.IsStatusNg), Is.EqualTo(("9", "不正なアクションです。", true)));
        }

        [Test]
        public void アクセス権が無い応答はAuthenticationでV9_6の案内を足さない()
        {
            //実物 (V9.7) の W10008
            _fake.Override(e => e.Is("get_app"), _ => FakeDeskNets.Ng("-10008", "W:アクセス権がありません。[W10008]"));
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().GetTableDefinitionAsync("Customer"))!;
            Assert.That((e.Kind, e.ErrorNo, e.IsStatusNg), Is.EqualTo((DeskNetsErrorKind.Authentication, "-10008", true)));
            Assert.That(e.Message, Does.Not.Contain("V9.6").And.Contain("'Customer'"), "どの表かは出す");
        }

        [Test]
        public void get_appの認証の失敗にはV9_6の案内を足さない()
        {
            //実物はアクセスキーの誤りを本文なしの HTTP 403 で返す
            _fake.Override(e => e.Is("get_app"), _ => new HttpResponseMessage(System.Net.HttpStatusCode.Forbidden));
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().GetTableDefinitionAsync("Customer"))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.Authentication));
            Assert.That(e.Message, Does.Not.Contain("V9.6").And.Contain("'Customer'"), "どの表かは出す");
        }

        [Test]
        public void Appsに無い表はNotFound()
        {
            var e = Assert.ThrowsAsync<DeskNetsException>(() => Create().GetTableDefinitionAsync("Nothing"))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.NotFound));
        }

        // ---------------------------------------------------------------- ログインの確認

        [Test]
        public async Task ログインできればuser_idと名前を返し発行されたキーをすぐ捨てる()
        {
            var result = await Create(";BasicUser=webuser;BasicPassword=webpass").VerifyAccountAsync("taro", "secret");

            Assert.That((result.Status, result.Succeeded, result.UserId, result.Name), Is.EqualTo((DeskNetsAccountStatus.Succeeded, true, "7", "テスト利用者")));
            var requests = _fake.Requests;
            Assert.That(requests, Has.Count.EqualTo(2));
            var login = requests[0];
            Assert.That(login.Url, Is.EqualTo("https://example.com/cgi-bin/dneo/dneor.cgi"));
            Assert.That(login.Form, Is.EqualTo(new[] { new KeyValuePair<string, string>("action", "login"), new("login_id", "taro"), new("password", "secret") }));
            //連携用のアクセスキーは付けない。Basic 認証は付ける
            Assert.That(login.Header("X-Desknets-Auth"), Is.Null);
            Assert.That(login.Header("Authorization"), Does.StartWith("Basic "));
            var logout = requests[1];
            Assert.That(logout.Action, Is.EqualTo("logout"));
            Assert.That(logout.Header("X-Desknets-Auth"), Is.EqualTo("fake-session-key"));
        }

        [Test]
        public async Task Parameterならログアウトはフォームのaccess_keyで捨てる()
        {
            await Create(";AccessKeyIn=Parameter").VerifyAccountAsync("taro", "secret");
            Assert.That(_fake.Requests[0].Param("access_key"), Is.Null);
            Assert.That(_fake.Requests[1].Param("access_key"), Is.EqualTo("fake-session-key"));
        }

        [Test]
        public async Task ngはInvalidCredentialsで送り直さない()
        {
            _fake.Override(e => e.Is("login"), _ => FakeDeskNets.Ng("11", "ログインできません。"));
            var result = await Create().VerifyAccountAsync("taro", "bad");
            Assert.That((result.Status, result.Succeeded, result.UserId), Is.EqualTo((DeskNetsAccountStatus.InvalidCredentials, false, string.Empty)));
            Assert.That(_fake.Requests, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task 通信の失敗はFailedで送り直さない()
        {
            _fake.Throw(e => e.Is("login"), () => new HttpRequestException("example.com"), 5);
            var result = await Create().VerifyAccountAsync("taro", "secret");
            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.Failed));
            Assert.That(result.Message, Does.Not.Contain("example.com"));
            Assert.That(_fake.Requests, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task ログアウトの失敗は結果を変えない()
        {
            _fake.Override(e => e.Is("logout"), _ => FakeDeskNets.Status(HttpStatusCode.InternalServerError));
            var result = await Create().VerifyAccountAsync("taro", "secret");
            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.Succeeded));
        }

        [TestCase("", "p")]
        [TestCase("u", "")]
        public async Task 空のIDかパスワードは送らずInvalidCredentials(string id, string password)
        {
            var result = await Create().VerifyAccountAsync(id, password);
            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.InvalidCredentials));
            Assert.That(_fake.Requests, Is.Empty);
        }
    }
}
