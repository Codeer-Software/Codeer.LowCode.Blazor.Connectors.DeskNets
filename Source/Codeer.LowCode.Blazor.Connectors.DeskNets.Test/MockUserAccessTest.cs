using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using DeskNets.Mock;
using System.Globalization;
using System.Net;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// ログインした人のアクセスキーで読み書きする (LoginAsync / LogoutAsync / ForUser)。
    /// モックの利用者: clb_api (1・連携用のキー)・yamada (2・全権限)・tanaka (4・閲覧だけ)。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockUserAccessTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        sealed class Auth : IAuthenticationContext
        {
            public Task<string> GetCurrentUserIdAsync() => Task.FromResult("U1");
        }

        sealed class UserIO
        {
            public required DeskNetsConnection Connection { get; init; }
            public required DeskNetsConnector Connector { get; init; }
            public required TestDbAccessor Accessor { get; init; }
            public required ModuleDataIO IO { get; init; }
        }

        //ForUser の写しで ModuleDataIO を作る (デザインはハーネスと同じ)
        static UserIO CreateUserIO(MockHarness h, DeskNetsConnection source, Func<Task<string?>> key)
        {
            var connection = source.ForUser(key);
            var connector = new DeskNetsConnector(connection, null);
            var accessor = new TestDbAccessor([]) { Connectors = [connector] };
            return new UserIO { Connection = connection, Connector = connector, Accessor = accessor, IO = new ModuleDataIO(h.Design, new Auth(), accessor, null!) };
        }

        UserIO CreateUserIO(string? key) => CreateUserIO(_h, _h.Connection, () => Task.FromResult(key));

        async Task<string> LoginAsync(string loginId, string password)
        {
            var result = await _h.Connection.LoginAsync(loginId, password);
            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.Succeeded), result.Message);
            return result.AccessKey;
        }

        static Task<ModuleData> ReadAsync(ModuleDataIO io, string module, string id)
            => io.GetListAsync(new SearchCondition(module) { Condition = Match("Id.Value", MatchComparison.Equal, id) }, 0).ContinueWith(e => e.Result.Items.Single());

        static async Task<int> CountAsync(ModuleDataIO io, string module)
            => (await io.GetListAsync(new SearchCondition(module), 0)).Items.Count;

        static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        static Task<List<ModuleSubmitResult>> SubmitAsync(ModuleDataIO io, params ModuleSubmitData[] data) => io.SubmitWithTransactionAsync(data.ToList());

        //受けた要求のうち desknet's NEO のデータ・定義の要求 (dneor 以外)
        List<MockRecordedRequest> ApiRequests => _h.Mock.Requests.Where(e => e.Module != "dneor").ToList();

        static string Text(long n) => n.ToString(CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------- LoginAsync / LogoutAsync

        [Test]
        public async Task LoginAsyncは発行されたキーを返し捨てない()
        {
            var result = await _h.Connection.LoginAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.Succeeded, result.UserId, result.Name, result.Message),
                Is.EqualTo((DeskNetsAccountStatus.Succeeded, true, "2", "山田 太郎", string.Empty)));
            Assert.That(result.AccessKey, Does.StartWith("mock-login-"));
            Assert.That(_h.Mock.IssuedAccessKeys, Is.EqualTo(new[] { result.AccessKey }), "logout を送らない");
            Assert.That(_h.Mock.Requests.Select(e => (e.Module, e.Action)), Is.EqualTo(new[] { ("dneor", "login") }));
            Assert.That(_h.Mock.Requests[0].AccessKey, Is.Null.Or.Empty, "login にはアクセスキーを付けない");
            //ToString にキーを出さない
            Assert.That(result.ToString(), Does.Not.Contain(result.AccessKey).And.Contain("2"));
        }

        [Test]
        public async Task LoginAsyncのパスワード違いはキーなしで送り直さない()
        {
            var result = await _h.Connection.LoginAsync("yamada", "wrong");

            Assert.That((result.Status, result.UserId, result.AccessKey), Is.EqualTo((DeskNetsAccountStatus.InvalidCredentials, string.Empty, string.Empty)));
            Assert.That(result.Message, Does.Not.Contain("wrong"));
            Assert.That(_h.Mock.Requests.Select(e => e.Action), Is.EqualTo(new[] { "login" }));
            Assert.That(_h.Mock.IssuedAccessKeys, Is.Empty);
        }

        [Test]
        public async Task LoginAsyncの空の入力は送らない()
        {
            Assert.That((await _h.Connection.LoginAsync("", "x")).Status, Is.EqualTo(DeskNetsAccountStatus.InvalidCredentials));
            Assert.That((await _h.Connection.LoginAsync("yamada", "")).Status, Is.EqualTo(DeskNetsAccountStatus.InvalidCredentials));
            Assert.That(_h.Mock.Requests, Is.Empty);
        }

        [Test]
        public async Task LoginAsyncが届かなければFailedでキーなし()
        {
            _h.Mock.DisconnectNext();

            var result = await _h.Connection.LoginAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.AccessKey), Is.EqualTo((DeskNetsAccountStatus.Failed, string.Empty)));
            Assert.That(_h.Mock.Requests.Count(e => e.Action == "login"), Is.EqualTo(1));
            Assert.That(_h.Mock.IssuedAccessKeys, Is.Empty);
        }

        [Test]
        public async Task LoginAsyncのサーバーのエラーはFailed()
        {
            _h.Mock.FailNext(503);

            var result = await _h.Connection.LoginAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.AccessKey), Is.EqualTo((DeskNetsAccountStatus.Failed, string.Empty)));
            Assert.That(_h.Mock.Requests.Count(e => e.Action == "login"), Is.EqualTo(1));
        }

        [Test]
        public async Task LoginAsyncでuser_idの無い応答はキーをlogoutしてFailed()
        {
            _h.Mock.FailNext(200, """{"status":"ok","access_key":"key-without-user","name":"x"}""", e => e.Action == "login");

            var result = await _h.Connection.LoginAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.UserId, result.AccessKey), Is.EqualTo((DeskNetsAccountStatus.Failed, string.Empty, string.Empty)));
            Assert.That(result.Message, Does.Contain("user_id").And.Not.Contain("key-without-user"));
            Assert.That(_h.Mock.Requests.Select(e => (e.Action, e.AccessKey)), Is.EqualTo(new[] { ("login", (string?)null), ("logout", "key-without-user") }));
        }

        [TestCase("""{"status":"ok","user_id":"2","name":"山田 太郎"}""")]
        [TestCase("""{"status":"ok","access_key":"","user_id":"2","name":"山田 太郎"}""")]
        public async Task LoginAsyncでaccess_keyの無い応答はFailedでlogoutしない(string body)
        {
            _h.Mock.FailNext(200, body, e => e.Action == "login");

            var result = await _h.Connection.LoginAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.UserId, result.AccessKey), Is.EqualTo((DeskNetsAccountStatus.Failed, string.Empty, string.Empty)));
            Assert.That(result.Message, Does.Contain("access_key"));
            Assert.That(_h.Mock.Requests.Select(e => e.Action), Is.EqualTo(new[] { "login" }));
        }

        [TestCase("""{"status":"ok","user_id":"2","name":"山田 太郎"}""")]
        [TestCase("""{"status":"ok","access_key":"","user_id":"2","name":"山田 太郎"}""")]
        public async Task VerifyAccountAsyncはaccess_keyの無い応答でも成功(string body)
        {
            _h.Mock.FailNext(200, body, e => e.Action == "login");

            var result = await _h.Connection.VerifyAccountAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.UserId, result.AccessKey), Is.EqualTo((DeskNetsAccountStatus.Succeeded, "2", string.Empty)));
            Assert.That(_h.Mock.Requests.Select(e => e.Action), Is.EqualTo(new[] { "login" }), "捨てるキーが無いので logout を送らない");
        }

        [Test]
        public async Task VerifyAccountAsyncの結果にキーは入らずlogoutで捨てる()
        {
            var result = await _h.Connection.VerifyAccountAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.UserId, result.AccessKey), Is.EqualTo((DeskNetsAccountStatus.Succeeded, "2", string.Empty)));
            Assert.That(_h.Mock.Requests.Select(e => e.Action), Is.EqualTo(new[] { "login", "logout" }));
            Assert.That(_h.Mock.IssuedAccessKeys, Is.Empty);
            var issued = _h.Mock.Requests[1].AccessKey!;
            Assert.That(result.ToString(), Does.Not.Contain(issued));
        }

        [Test]
        public async Task LogoutAsyncは発行されたキーを捨ててtrue()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            _h.Mock.ClearRequests();

            Assert.That(await _h.Connection.LogoutAsync(key), Is.True);

            Assert.That(_h.Mock.IssuedAccessKeys, Is.Empty);
            var logout = _h.Mock.Requests.Single();
            Assert.That((logout.Module, logout.Action, logout.AccessKey, logout.AccessKeyIn), Is.EqualTo(("dneor", "logout", key, "Header")));
        }

        [Test]
        public async Task LogoutAsyncはパラメーターの接続ならフォームでキーを送る()
        {
            await using var h = await MockHarness.StartAsync(connectionString: MockHarness.DefaultConnectionString() + ";AccessKeyIn=Parameter");
            var key = (await h.Connection.LoginAsync("yamada", "mock-yamada-pass")).AccessKey;
            h.Mock.ClearRequests();

            Assert.That(await h.Connection.LogoutAsync(key), Is.True);

            var logout = h.Mock.Requests.Single();
            Assert.That((logout.AccessKey, logout.AccessKeyIn), Is.EqualTo((key, "Parameter")));
            Assert.That(h.Mock.IssuedAccessKeys, Is.Empty);
        }

        [Test]
        public async Task LogoutAsyncは空のキーなら送らずfalse()
        {
            Assert.That(await _h.Connection.LogoutAsync(""), Is.False);
            Assert.That(await _h.Connection.LogoutAsync(null!), Is.False);
            Assert.That(_h.Mock.Requests, Is.Empty);
        }

        [Test]
        public async Task LogoutAsyncは失敗しても例外を投げずfalse()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");

            _h.Mock.NgNext(when: e => e.Action == "logout");
            Assert.That(await _h.Connection.LogoutAsync(key), Is.False);

            _h.Mock.DisconnectNext(e => e.Action == "logout");
            Assert.That(await _h.Connection.LogoutAsync(key), Is.False);

            _h.Mock.FailNext(500, when: e => e.Action == "logout");
            Assert.That(await _h.Connection.LogoutAsync(key), Is.False);

            Assert.That(_h.Mock.IssuedAccessKeys, Is.EqualTo(new[] { key }), "捨てられなかったキーは残る (期限で切れる)");
            //知らないキー (モックは ng) も例外にしない
            Assert.That(await _h.Connection.LogoutAsync("unknown-key"), Is.False);
        }

        // ---------------------------------------------------------------- ForUser: どのキーで送るか

        [Test]
        public void ForUserにnullの関数は渡せない()
        {
            Assert.Throws<ArgumentNullException>(() => _h.Connection.ForUser(null!));
        }

        [Test]
        public async Task 読み書きはログインした人のキーでget_appは連携用のキー()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            var user = CreateUserIO(key);
            _h.Mock.ClearRequests();

            //list / count
            Assert.That(await CountAsync(user.IO, "Customer"), Is.EqualTo(15));
            var paged = await user.IO.GetListAsync(new SearchCondition("Customer") { LimitCount = 5 }, 0);
            Assert.That(paged.Items, Has.Count.EqualTo(5));
            //get
            var definition = await user.Connection.GetTableDefinitionAsync("Customer");
            Assert.That(await user.Connection.GetDataAsync(definition, "1"), Is.Not.Null);
            //insert / update / delete
            var add = Add("Customer", ("Code", new TextFieldData { Value = "C-USER" }), ("Name", new TextFieldData { Value = "ログインした人の作成" }));
            AssertSucceeded((await SubmitAsync(user.IO, add)).Single());
            var created = _h.Mock.GetRecords("@customers").Single(e => e.Val("顧客コード") == "C-USER").DataId();
            AssertSucceeded((await SubmitAsync(user.IO, Update("Customer", Text(created), ("Name", new TextFieldData { Value = "更新" })))).Single());
            AssertSucceeded((await SubmitAsync(user.IO, Delete("Customer", Text(created)))).Single());
            //添付のダウンロード
            var file = await DeskNetsAttachments.GetAttachmentAsync(user.Accessor, user.IO, _h.Design, "Order", "1", "Documents", "2");
            Assert.That(file, Is.Not.Null);

            var requests = ApiRequests;
            Assert.That(requests.Select(e => e.Action).Distinct(),
                Is.SupersetOf(new[] { "get_app", "list_data", "count_data", "get_data", "insert_data", "update_data", "delete_data", "download_data_file" }));
            var data = requests.Where(e => e.Action != "get_app").ToList();
            Assert.That(data.Select(e => (e.Action, e.AccessKey, e.AccessKeyIn)), Is.All.Matches<(string?, string?, string?)>(e => e.Item2 == key && e.Item3 == "Header"),
                string.Join("\n", data.Select(e => $"{e.Action} {e.AccessKey}")));
            var getApp = requests.Where(e => e.Action == "get_app").ToList();
            Assert.That(getApp, Is.Not.Empty);
            Assert.That(getApp.Select(e => e.AccessKey), Is.All.EqualTo(MockHarness.AccessKey));
        }

        [Test]
        public async Task パラメーターの接続でもログインした人のキーをフォームで送りget_appは連携用()
        {
            await using var h = await MockHarness.StartAsync(connectionString: MockHarness.DefaultConnectionString() + ";AccessKeyIn=Parameter");
            var key = (await h.Connection.LoginAsync("yamada", "mock-yamada-pass")).AccessKey;
            var user = CreateUserIO(h, h.Connection, () => Task.FromResult<string?>(key));
            h.Mock.ClearRequests();

            Assert.That(await CountAsync(user.IO, "Customer"), Is.EqualTo(15));
            var add = Add("Customer", ("Code", new TextFieldData { Value = "C-PARAM" }), ("Name", new TextFieldData { Value = "C-PARAM の顧客" }));
            AssertSucceeded((await SubmitAsync(user.IO, add)).Single());
            var file = await DeskNetsAttachments.GetAttachmentAsync(user.Accessor, user.IO, h.Design, "Order", "1", "Documents", "2");
            Assert.That(file, Is.Not.Null);

            var requests = h.Mock.Requests.Where(e => e.Module != "dneor").ToList();
            Assert.That(requests.Select(e => e.AccessKeyIn), Is.All.EqualTo("Parameter"));
            Assert.That(requests.Where(e => e.Action == "get_app").Select(e => e.AccessKey), Is.All.EqualTo(MockHarness.AccessKey));
            var data = requests.Where(e => e.Action != "get_app").ToList();
            Assert.That(data.Select(e => e.Action), Does.Contain("download_data_file").And.Contain("insert_data").And.Contain("list_data"));
            Assert.That(data.Select(e => e.AccessKey), Is.All.EqualTo(key));
        }

        [TestCase(null)]
        [TestCase("")]
        public async Task キーがnullか空なら連携用のキーで送る(string? key)
        {
            var user = CreateUserIO(key);

            Assert.That(await CountAsync(user.IO, "Customer"), Is.EqualTo(15));
            var add = Add("Customer", ("Code", new TextFieldData { Value = "C-NULL" }), ("Name", new TextFieldData { Value = "C-NULL の顧客" }));
            AssertSucceeded((await SubmitAsync(user.IO, add)).Single());

            Assert.That(ApiRequests.Select(e => e.AccessKey), Is.All.EqualTo(MockHarness.AccessKey));
            //登録者は連携用の利用者
            Assert.That(_h.Mock.GetRecords("@customers").Single(e => e.Val("顧客コード") == "C-NULL").Ids("登録者", "users"), Is.EqualTo(new[] { "1" }));
        }

        [Test]
        public async Task キーは送るたびに関数から取る()
        {
            var yamada = await LoginAsync("yamada", "mock-yamada-pass");
            string? current = yamada;
            var calls = 0;
            var user = CreateUserIO(_h, _h.Connection, () =>
            {
                calls++;
                return Task.FromResult(current);
            });
            //定義を先に読んでおく (get_app は関数を呼ばない)
            await user.Connection.GetTableDefinitionAsync("Customer");
            Assert.That(calls, Is.EqualTo(0), "get_app ではキーの関数を呼ばない");
            _h.Mock.ClearRequests();

            await CountAsync(user.IO, "Customer");
            current = null;
            await CountAsync(user.IO, "Customer");
            current = yamada;
            await CountAsync(user.IO, "Customer");

            var lists = _h.Mock.Requests.Where(e => e.Action == "list_data").Select(e => e.AccessKey).ToList();
            Assert.That(lists, Is.EqualTo(new[] { yamada, MockHarness.AccessKey, yamada }));
            Assert.That(calls, Is.EqualTo(3));
        }

        [Test]
        public async Task 元の接続は連携用のキーのまま()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            CreateUserIO(key);
            _h.Mock.ClearRequests();

            Assert.That(await CountAsync(_h.IO, "Customer"), Is.EqualTo(15));

            Assert.That(ApiRequests.Select(e => e.AccessKey), Is.All.EqualTo(MockHarness.AccessKey));
        }

        // ---------------------------------------------------------------- 権限と記録

        [Test]
        public async Task 登録者と更新者はログインした人になる()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            var user = CreateUserIO(key);

            AssertSucceeded((await SubmitAsync(user.IO, Add("Customer", ("Code", new TextFieldData { Value = "C-YAMADA" }), ("Name", new TextFieldData { Value = "C-YAMADA の顧客" })))).Single());
            var created = _h.Mock.GetRecords("@customers").Single(e => e.Val("顧客コード") == "C-YAMADA");
            Assert.That((created.Ids("登録者", "users"), created.Ids("更新者", "users")), Is.EqualTo((new List<string> { "2" }, new List<string> { "2" })));

            //連携用の利用者 (1) が作ったレコードを更新すると、更新者だけログインした人になる
            var before = _h.Record(MockHarness.CustomerApp, 1)!;
            var createdBy = before.Ids("登録者", "users");
            AssertSucceeded((await SubmitAsync(user.IO, Update("Customer", "1", ("Name", new TextFieldData { Value = "山田が更新" })))).Single());
            var after = _h.Record(MockHarness.CustomerApp, 1)!;
            Assert.That((after.Val("顧客名"), after.Ids("登録者", "users"), after.Ids("更新者", "users")),
                Is.EqualTo(("山田が更新", createdBy, new List<string> { "2" })));

            //画面に読んだ値でも登録者はログインした人
            var read = await ReadAsync(user.IO, "Customer", Text(created.DataId()));
            Assert.That(MockTestUtil.Text(read, "CreatedBy"), Does.Contain("\"id\":\"2\""));
        }

        [Test]
        public async Task 閲覧だけの人のキーでは読めて書き込みは断られ連携用のキーで送り直さない()
        {
            var key = await LoginAsync("tanaka", "mock-tanaka-pass");
            var user = CreateUserIO(key);

            Assert.That(await CountAsync(user.IO, "Customer"), Is.EqualTo(15));
            _h.Mock.ClearRequests();

            var update = (await SubmitAsync(user.IO, Update("Customer", "1", ("Name", new TextFieldData { Value = "田中が更新" })))).Single();
            var add = (await SubmitAsync(user.IO, Add("Customer", ("Code", new TextFieldData { Value = "C-TANAKA" }), ("Name", new TextFieldData { Value = "C-TANAKA の顧客" })))).Single();
            var delete = (await SubmitAsync(user.IO, Delete("Customer", "2"))).Single();

            //権限が無い = errorno -10008 (実物 V9.7 と同じ番号)
            var noPermission = MockErrorNo.NoPermission.ToString(CultureInfo.InvariantCulture);
            Assert.That(update.ExceptionMessage, Does.Contain(noPermission));
            Assert.That(add.ExceptionMessage, Does.Contain(noPermission));
            Assert.That(delete.ExceptionMessage, Does.Contain(noPermission));
            Assert.That(_h.Record(MockHarness.CustomerApp, 1)!.Val("顧客名"), Is.EqualTo("青葉商事株式会社"));
            Assert.That(_h.Mock.GetRecords("@customers").Any(e => e.Val("顧客コード") == "C-TANAKA"), Is.False);
            Assert.That(_h.Mock.GetDataIds("@customers"), Does.Contain(2L));
            Assert.That(_h.WriteRequests, Is.Not.Empty);
            Assert.That(ApiRequests.Select(e => e.AccessKey), Is.All.EqualTo(key), "連携用のキーで送り直さない");
        }

        [Test]
        public async Task 実物と同じW10008の応答ならAuthentication()
        {
            var key = await LoginAsync("tanaka", "mock-tanaka-pass");
            var user = CreateUserIO(key);
            await user.Connection.GetTableDefinitionAsync("Customer");
            _h.Mock.NgNext(-10008, "W:アクセス権がありません。[W10008]", when: e => e.Action == "update_data");

            var e = Assert.ThrowsAsync<DeskNetsException>(() => user.Connector.UpdateAsync(Parts.Update("Customer", "$id", 1m, ("顧客名", "x"))))!;

            Assert.That((e.Kind, e.ErrorNo, e.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, "-10008", false)), "権限が無いのはログインし直しでは直らない");
            Assert.That(_h.WriteRequests.Select(r => r.AccessKey), Is.EqualTo(new[] { key }));
        }

        // ---------------------------------------------------------------- キーが断られたとき

        [TestCase(HttpStatusCode.Unauthorized)]
        [TestCase(HttpStatusCode.Forbidden)]
        public async Task ログインした人のキーが401か403ならログインし直しを求め連携用のキーで送り直さない(HttpStatusCode status)
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            var user = CreateUserIO(key);
            await user.Connection.GetTableDefinitionAsync("Customer");
            _h.Mock.ClearRequests();
            _h.Mock.FailNext((int)status, when: e => e.AccessKey == key, count: 10);

            var read = Assert.ThrowsAsync<DeskNetsException>(() => user.Connection.CountAsync("Customer", Array.Empty<FilterItem>()))!;
            Assert.That((read.Kind, read.StatusCode, read.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, (HttpStatusCode?)status, true)));
            Assert.That(read.Message, Does.Contain("Sign out and sign in").And.Not.Contain(key).And.Not.Contain(MockHarness.AccessKey));

            //書き込みも結果不明 (WriteResultUnknown) でなくログインし直し
            var write = Assert.ThrowsAsync<DeskNetsException>(() => user.Connector.UpdateAsync(Parts.Update("Customer", "$id", 1m, ("顧客名", "x"))))!;
            Assert.That((write.Kind, write.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, true)));
            Assert.That(write.Message, Does.Contain("Sign out and sign in"));

            //ModuleDataIO の一覧も同じ例外で止まる
            var list = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => user.IO.GetListAsync(new SearchCondition("Customer"), 0))!;
            Assert.That((FindDeskNetsException(list)?.Kind, FindDeskNetsException(list)?.RequiresSignIn), Is.EqualTo(((DeskNetsErrorKind?)DeskNetsErrorKind.Authentication, (bool?)true)));

            Assert.That(ApiRequests, Is.Not.Empty);
            Assert.That(ApiRequests.Select(e => e.AccessKey), Is.All.EqualTo(key), "連携用のキーで送り直さない");
            Assert.That(_h.Record(MockHarness.CustomerApp, 1)!.Val("顧客名"), Is.EqualTo("青葉商事株式会社"));
        }

        [Test]
        public async Task ダウンロードでログインした人のキーが403ならログインし直し()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            var user = CreateUserIO(key);
            _h.Mock.FailNext(403, when: e => e.Action == "download_data_file", count: 2);

            //ホストの口 (GetAttachmentAsync) は失敗を null で返す (見つからないと同じ扱い)
            Assert.That(await DeskNetsAttachments.GetAttachmentAsync(user.Accessor, user.IO, _h.Design, "Order", "1", "Documents", "2"), Is.Null);

            //接続のダウンロードは、ログインし直しを求める Authentication
            var definition = await user.Connection.GetTableDefinitionAsync("Order");
            var record = (await user.Connection.GetDataAsync(definition, "1"))!.Value;
            var url = user.Connection.ToDownloadUrl(DeskNetsValues.ReadAttachmentUrls(record.GetProperty("資料"))["2"])!;
            var error = Assert.ThrowsAsync<DeskNetsException>(() => user.Connection.DownloadAsync(url))!;
            Assert.That((error.Kind, error.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, true)));
            Assert.That(error.Message, Does.Contain("Sign out and sign in"));

            Assert.That(_h.Mock.Requests.Where(r => r.Action == "download_data_file").Select(r => r.AccessKey), Is.EqualTo(new[] { key, key }), "連携用のキーで送り直さない");
        }

        [Test]
        public async Task 連携用のキーの403はログインし直しの文言にしない()
        {
            await _h.Connection.GetTableDefinitionAsync("Customer");
            //ForUser でない接続
            _h.Mock.FailNext(403, when: e => e.Action == "count_data");
            var plain = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connection.CountAsync("Customer", Array.Empty<FilterItem>()))!;
            Assert.That((plain.Kind, plain.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, false)));
            Assert.That(plain.Message, Does.Not.Contain("Sign out and sign in"));

            //ForUser でもキーが null (連携用のキー) なら同じ
            var user = CreateUserIO(null);
            _h.Mock.FailNext(403, when: e => e.Action == "count_data");
            var fallback = Assert.ThrowsAsync<DeskNetsException>(() => user.Connection.CountAsync("Customer", Array.Empty<FilterItem>()))!;
            Assert.That((fallback.Kind, fallback.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, false)));
            Assert.That(fallback.Message, Does.Not.Contain("Sign out and sign in"));
        }

        [Test]
        public async Task get_appの403は連携用のキーなのでログインし直しの文言にしない()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            var user = CreateUserIO(key);
            _h.Mock.FailNext(403, when: e => e.Action == "get_app");

            var e = Assert.ThrowsAsync<DeskNetsException>(() => user.Connection.GetTableDefinitionAsync("Customer"))!;

            Assert.That((e.Kind, e.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, false)));
            Assert.That(e.Message, Does.Not.Contain("Sign out and sign in"));
            Assert.That(_h.Mock.Requests.Where(r => r.Action == "get_app").Select(r => r.AccessKey), Is.All.EqualTo(MockHarness.AccessKey));
        }

        [Test]
        public async Task ログアウトしたキーでは読めず連携用のキーに落ちない()
        {
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            var user = CreateUserIO(key);
            Assert.That(await CountAsync(user.IO, "Customer"), Is.EqualTo(15));
            Assert.That(await _h.Connection.LogoutAsync(key), Is.True);
            _h.Mock.ClearRequests();

            //ログアウトしたキーは HTTP 403 (実物 V9.7 と同じ) = ログインし直しを求める
            var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => user.IO.GetListAsync(new SearchCondition("Customer"), 0))!;
            Assert.That((FindDeskNetsException(e)?.Kind, FindDeskNetsException(e)?.RequiresSignIn), Is.EqualTo((DeskNetsErrorKind.Authentication, true)));
            var write = (await SubmitAsync(user.IO, Update("Customer", "1", ("Name", new TextFieldData { Value = "ログアウト後" })))).Single();
            Assert.That(write.ExceptionMessage, Is.Not.Empty);

            Assert.That(ApiRequests, Is.Not.Empty);
            Assert.That(ApiRequests.Select(r => r.AccessKey), Is.All.EqualTo(key));
            Assert.That(_h.Record(MockHarness.CustomerApp, 1)!.Val("顧客名"), Is.EqualTo("青葉商事株式会社"));
        }

        // ---------------------------------------------------------------- 定義の控えの共有

        [Test]
        public async Task 定義の控えは元の接続と写しで共有する()
        {
            var yamada = await LoginAsync("yamada", "mock-yamada-pass");
            var tanaka = await LoginAsync("tanaka", "mock-tanaka-pass");
            _h.Mock.ClearRequests();

            //写しで先に読む → 元の接続・別の写しは get_app を送らない
            var first = CreateUserIO(yamada);
            Assert.That(await CountAsync(first.IO, "Customer"), Is.EqualTo(15));
            var second = CreateUserIO(tanaka);
            Assert.That(await CountAsync(second.IO, "Customer"), Is.EqualTo(15));
            Assert.That(await CountAsync(_h.IO, "Customer"), Is.EqualTo(15));
            Assert.That(ReferenceEquals(await first.Connection.GetTableDefinitionAsync("Customer"), await _h.Connection.GetTableDefinitionAsync("Customer")), Is.True);

            var getApp = _h.Requests("get_app").Where(e => e.Get("app_id") == "@customers").ToList();
            Assert.That(getApp, Has.Count.EqualTo(1));
            Assert.That(getApp[0].AccessKey, Is.EqualTo(MockHarness.AccessKey));
        }

        [Test]
        public async Task 元の接続で読んだ定義を写しが使う()
        {
            Assert.That(await CountAsync(_h.IO, "Order"), Is.GreaterThan(0));
            var key = await LoginAsync("yamada", "mock-yamada-pass");
            _h.Mock.ClearRequests();

            var user = CreateUserIO(key);
            Assert.That(await CountAsync(user.IO, "Order"), Is.GreaterThan(0));

            Assert.That(_h.Requests("get_app"), Is.Empty);
        }
    }
}
