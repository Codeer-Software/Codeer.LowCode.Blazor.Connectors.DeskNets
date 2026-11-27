using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using DeskNets.Mock;
using System.Globalization;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// モック (mock-data.json) を相手に、本体の ModuleDataIO の読み出し (一覧・詳細・件数・ページ・並び) と値の読み方。
    /// 接続の設定 (アプリの指定・部品識別子・アクセスキーの渡し方・Basic 認証・.exe・部品の数の上限)・やり直しもここで確かめる。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockReadTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        static async Task<List<string>> IdsAsync(MockHarness h, string module, MatchConditionBase? condition = null, params SortCondition[] sorts)
        {
            var search = new SearchCondition(module) { LimitCount = null };
            if (condition != null) search.Condition = condition;
            search.SortConditions.AddRange(sorts);
            return (await h.IO.GetListAsync(search, 0)).Items.Select(Id).ToList();
        }

        Task<List<string>> IdsAsync(string module, MatchConditionBase? condition = null, params SortCondition[] sorts) => IdsAsync(_h, module, condition, sorts);

        async Task<ModuleData> ReadAsync(string module, string id)
            => (await _h.IO.GetListAsync(new SearchCondition(module) { Condition = Match("Id.Value", MatchComparison.Equal, id) }, 0)).Items.Single();

        static List<string> Desc(IEnumerable<long> ids) => ids.OrderByDescending(e => e).Select(e => e.ToString(CultureInfo.InvariantCulture)).ToList();

        // ---------------------------------------------------------------- 値の読み方

        [Test]
        public async Task 全件は既定でIdの降順で値は列の種類で返る()
        {
            var all = (await _h.IO.GetListAsync(new SearchCondition("Customer") { LimitCount = null }, 0)).Items;

            Assert.That(all.Select(Id), Is.EqualTo(Desc(_h.Mock.GetDataIds("1"))));
            var c7 = all.Single(e => Id(e) == "7");
            Assert.That(Text(c7, "Name"), Is.EqualTo("みなと印刷"));
            Assert.That(Text(c7, "Address"), Is.EqualTo("東京都中央区湊 7-7\n2 階"));
            Assert.That(Text(c7, "Tags"), Is.EqualTo("[\"製造\",\"サービス\"]"));
            Assert.That(Text(c7, "Owner"), Is.EqualTo("[{\"id\":\"2\",\"name\":\"山田 太郎\"},{\"id\":\"5\",\"name\":\"佐藤 美咲\"}]"));
            Assert.That(Text(c7, "Department"), Is.EqualTo("[{\"id\":\"3\",\"name\":\"東京営業課\"}]"));
            Assert.That(Text(c7, "CreatedBy"), Is.EqualTo("[{\"id\":\"1\",\"name\":\"CLB 連携\"}]"));
            Assert.That(Field<NumberFieldData>(c7, "Credit")!.Value, Is.EqualTo(2500000m));
            Assert.That(Field<DateFieldData>(c7, "Since")!.Value, Is.EqualTo(new DateOnly(2017, 6, 1)));
            Assert.That(Field<DateTimeFieldData>(c7, "Created")!.Value, Is.EqualTo(new DateTime(2026, 1, 7, 9, 0, 0)));
            //引用符・小数
            Assert.That(Text(all.Single(e => Id(e) == "6"), "Name"), Is.EqualTo("ダブル\"クォート\"商会"));
            Assert.That(Field<NumberFieldData>(all.Single(e => Id(e) == "13"), "Credit")!.Value, Is.EqualTo(4500000.5m));
            //空 (選択なし・空の配列・空の文字) は null
            var c8 = all.Single(e => Id(e) == "8");
            Assert.That(new[] { Text(c8, "Category"), Text(c8, "Tags"), Text(c8, "Owner"), Text(c8, "Department"), Text(c8, "Address") }, Is.All.Null);
            Assert.That(Field<NumberFieldData>(c8, "Credit")?.Value, Is.Null);
            //一覧は list_data だけ (詳細の get_data は使わない)
            Assert.That(_h.Requests("get_data"), Is.Empty);
        }

        [Test]
        public async Task 受注の日付時刻日時と自動計算と参照部品の値()
        {
            var order = await ReadAsync("Order", "1");

            Assert.That(Field<DateFieldData>(order, "OrderDate")!.Value, Is.EqualTo(new DateOnly(2026, 1, 1)));
            Assert.That(Field<DateTimeFieldData>(order, "DueAt")!.Value, Is.EqualTo(new DateTime(2026, 2, 1, 9, 0, 0)));
            Assert.That(Field<TimeFieldData>(order, "VisitTime")!.Value, Is.EqualTo(new TimeOnly(9, 0)));
            Assert.That(Text(order, "Total"), Is.EqualTo("480"));
            Assert.That(Text(order, "CustomerName"), Is.EqualTo("青葉商事株式会社"));
            Assert.That(Text(order, "Conditions"), Is.EqualTo("[\"急ぎ\"]"));
            Assert.That(Text(order, "Assignee"), Is.EqualTo("[{\"id\":\"2\",\"name\":\"山田 太郎\"}]"));
            //詳細は get_data で 1 件
            Assert.That(_h.Reads("get_data", "@orders").Single().Get("data_id"), Is.EqualTo("1"));
        }

        [Test]
        public async Task 部品識別子のアプリは識別子で読み識別子の無い部品は列にしない()
        {
            var product = await ReadAsync("Product", "1");

            Assert.That((Text(product, "Code"), Text(product, "Name"), Text(product, "Category")), Is.EqualTo(("P-001", "A4 コピー用紙 500 枚", "紙製品")));
            Assert.That(Field<NumberFieldData>(product, "UnitPrice")!.Value, Is.EqualTo(480m));
            Assert.That(Text(product, "Channels"), Is.EqualTo("[\"店舗\",\"通販\",\"法人営業\"]"));
            Assert.That(Text(product, "Description"), Is.EqualTo("<p>A4 コピー用紙 500 枚 の説明です。</p>"));
            Assert.That(Text(product, "Margin"), Is.EqualTo("180"));

            var definition = (await _h.Accessor.GetCustomTableDefinitionsAsync(TestConnections.DataSourceName, "Product"))!;
            var columns = definition.Columns.Select(e => e.Name).ToList();
            Assert.That(columns, Does.Contain("product_code").And.Contain("$id").And.Contain("$revision"));
            Assert.That(columns, Does.Not.Contain("社内メモ").And.Not.Contain("商品コード"));

            //一覧の fields は field_alias で書く
            var ids = await IdsAsync("Product", Match("Category.Value", MatchComparison.Equal, "家具"));
            Assert.That(ids, Is.EqualTo(new[] { "20", "15", "10", "6" }));
            Assert.That(_h.Reads("list_data", "@products").Last().Get("fields"), Does.Contain("\"field_alias\":\"product_code\"").And.Not.Contain("field_name"));
        }

        [Test]
        public async Task アプリはIDでも識別子でも同じに読める()
        {
            await using var h = await MockHarness.StartAsync(connectionString: MockHarness.DefaultConnectionString(apps: "Customer:1,Product:2:Alias,Order:3"));

            var ids = await IdsAsync(h, "Customer", Match("Rank.Value", MatchComparison.Equal, "A"));
            var byAlias = await IdsAsync("Customer", Match("Rank.Value", MatchComparison.Equal, "A"));

            Assert.That(ids, Is.EqualTo(byAlias).And.EqualTo(new[] { "13", "9", "7", "1" }));
            Assert.That(h.Mock.Requests.Where(e => e.Action == "list_data").Select(e => e.Get("app_id")), Is.All.EqualTo("1"));
            Assert.That(_h.Mock.Requests.Where(e => e.Action == "list_data").Select(e => e.Get("app_id")), Is.All.EqualTo("@customers"));
        }

        // ---------------------------------------------------------------- ページ・件数・並び

        [Test]
        public async Task ページと件数はサーバーで数える()
        {
            var search = new SearchCondition("Customer") { LimitCount = 4 };
            search.SortConditions.Add(new SortCondition { Variable = "Code.Value" });

            var page = await _h.IO.GetListAsync(search, 1);

            Assert.That(page.Items.Select(e => Text(e, "Code")), Is.EqualTo(new[] { "C-005", "C-006", "C-007", "C-008" }));
            Assert.That(page.TotalCount, Is.EqualTo(15));
            var list = _h.Reads("list_data", "@customers").Single();
            Assert.That((list.Get("offset"), list.Get("limit"), list.Get("sort_field_id"), list.Get("sort_order")), Is.EqualTo(("4", "4", "101", "asc")));
            Assert.That(_h.Reads("count_data", "@customers"), Has.Count.EqualTo(1));
        }

        [Test]
        public async Task 条件つきの件数もサーバーで数える()
        {
            var page = await _h.IO.GetListAsync(new SearchCondition("Customer") { Condition = Match("Rank.Value", MatchComparison.Equal, "B"), LimitCount = 2 }, 1);

            Assert.That(page.TotalCount, Is.EqualTo(7));
            Assert.That(page.Items.Select(Id), Is.EqualTo(new[] { "11", "8" }));
            Assert.That(_h.Reads("count_data", "@customers").Single().Get("filter"), Does.Contain("\"operator\":\"=\"").And.Contain("\"value\":\"B\""));
        }

        [Test]
        public async Task 写せない条件は全部読んでメモリで絞りページを切って数える()
        {
            var condition = MultiMatchCondition.Or(Match("Rank.Value", MatchComparison.Equal, "A"), Match("Category.Value", MatchComparison.Equal, "官公庁"));

            var page = await _h.IO.GetListAsync(new SearchCondition("Customer") { Condition = condition, LimitCount = 2 }, 1);

            Assert.That(page.TotalCount, Is.EqualTo(5));
            Assert.That(page.Items.Select(Id), Is.EqualTo(new[] { "9", "7" }));
            Assert.That(_h.Reads("count_data", "@customers"), Is.Empty);
            Assert.That(_h.Reads("list_data", "@customers").Select(e => (e.Get("offset"), e.Get("limit"), e.Get("filter"))),
                Is.All.Matches<(string?, string?, string?)>(e => e.Item2 == "500" && e.Item3 == null));
        }

        [Test]
        public async Task 大きなページは5000行ずつ続きを読む()
        {
            for (var i = 0; i < 5010; i++) _h.Mock.AddRecord("@customers", new JsonObject { ["顧客コード"] = $"X-{i:D5}", ["顧客名"] = "多" });
            _h.Mock.ClearRequests();

            var page = await _h.IO.GetListAsync(new SearchCondition("Customer") { Condition = Match("Name.Value", MatchComparison.Equal, "多"), LimitCount = 5005 }, 0);

            Assert.That(page.Items, Has.Count.EqualTo(5005));
            Assert.That(page.TotalCount, Is.EqualTo(5010));
            Assert.That(_h.Reads("list_data", "@customers").Select(e => (e.Get("offset"), e.Get("limit"))), Is.EqualTo(new[] { ("0", "5000"), ("5000", "5") }));
        }

        [Test]
        public async Task メモリで読む行がMaxRowsを超えたらエラーでサーバーのページなら読める()
        {
            await using var h = await MockHarness.StartAsync(connectionString: MockHarness.DefaultConnectionString() + ";MaxRows=10");
            var or = MultiMatchCondition.Or(Match("Rank.Value", MatchComparison.Equal, "A"), Match("Category.Value", MatchComparison.Equal, "法人"));

            var e = Assert.ThrowsAsync<DeskNetsException>(() => h.IO.GetListAsync(new SearchCondition("Customer") { Condition = or, LimitCount = 2 }, 0))!;
            Assert.That(e.Message, Does.Contain("MaxRows"));

            var page = await h.IO.GetListAsync(new SearchCondition("Customer") { LimitCount = 5 }, 2);
            Assert.That((page.Items.Count, page.TotalCount), Is.EqualTo((5, 15)));
        }

        [Test]
        public async Task 二つの項目の並びはメモリで並べ空は昇順で後()
        {
            var ids = await IdsAsync("Customer", null, new SortCondition { Variable = "Rank.Value" }, new SortCondition { Variable = "Credit.Value", IsDescending = true });

            //空 (null) は降順で先 (PostgreSQL と同じ = 昇順で後)
            var expected = _h.Records(MockHarness.CustomerApp)
                .OrderBy(e => e.Val("ランク"), StringComparer.Ordinal)
                .ThenBy(e => e.Val("与信限度額") == null ? 0 : 1)
                .ThenByDescending(e => e.Val("与信限度額") is { } v ? decimal.Parse(v, CultureInfo.InvariantCulture) : 0m)
                .ThenBy(e => e.DataId())
                .Select(e => e.DataId().ToString(CultureInfo.InvariantCulture)).ToList();
            Assert.That(ids, Is.EqualTo(expected));
            Assert.That(_h.Reads("list_data", "@customers").Select(e => e.Get("sort_field_id")), Is.All.EqualTo("1"));
        }

        [Test]
        public async Task 一つの項目の並びはサーバーに任せる()
        {
            var search = new SearchCondition("Customer") { LimitCount = null };
            search.SortConditions.Add(new SortCondition { Variable = "Since.Value", IsDescending = true });

            var rows = (await _h.IO.GetListAsync(search, 0)).Items;

            var values = rows.Select(e => Field<DateFieldData>(e, "Since")?.Value).Where(e => e != null).ToList();
            Assert.That(values, Is.EqualTo(values.OrderByDescending(e => e).ToList()));
            Assert.That(_h.Reads("list_data", "@customers").Single().Get("sort_field_id"), Is.EqualTo("110"));
            Assert.That(_h.Reads("list_data", "@customers").Single().Get("sort_order"), Is.EqualTo("desc"));
        }

        [Test]
        public async Task 詳細はget_dataで表部品の値も入る()
        {
            var order = await ReadAsync("Order", "3");

            Assert.That(Field<ListFieldData>(order, "Lines")!.Children.Select(e => Text(e, "Product")), Is.EqualTo(new[] { "P-003", "P-006", "P-009" }));
            Assert.That(_h.DataRequests.Select(e => e.Action), Is.EqualTo(new[] { "get_data", "list_data" }), "get_data と、リンク先の顧客の読み出し");
        }

        [Test]
        public async Task 無いデータIDの詳細は0行()
        {
            var rows = (await _h.IO.GetListAsync(new SearchCondition("Customer") { Condition = Match("Id.Value", MatchComparison.Equal, "999") }, 0)).Items;

            Assert.That(rows, Is.Empty);
            Assert.That(_h.DataRequests.Select(e => (e.Action, e.ErrorNo)), Is.EqualTo(new (string?, int?)[] { ("get_data", MockErrorNo.DataNotFound), ("list_data", null) }));
        }

        [Test]
        public async Task 読む権限が無いアクセスキーは0行でなくエラー()
        {
            //どのアプリの権限も無い利用者
            var kimura = _h.Mock.Users.Single(e => e.Id == 6);
            kimura.AccessKeys.Add("mock-key-kimura-nopermission-000000");
            kimura.Permissions = new Dictionary<long, MockPermission>();
            var (_, io) = _h.CreateIO(MockHarness.DefaultConnectionString("mock-key-kimura-nopermission-000000"));

            var e = Assert.ThrowsAsync<DeskNetsException>(() => io.GetListAsync(new SearchCondition("Customer") { Condition = Match("Id.Value", MatchComparison.Equal, "1") }, 0))!;

            Assert.That(e.ErrorNo, Is.EqualTo(MockErrorNo.NoPermission.ToString(CultureInfo.InvariantCulture)));
        }

        // ---------------------------------------------------------------- 定義のファイル・部品 ID

        static string NewDirectory()
        {
            var dir = Path.Combine(Path.GetTempPath(), "desknets-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        [Test]
        public async Task 定義のファイルから列の契約を読み実行時のget_appは部品IDのためだけ()
        {
            var dir = NewDirectory();
            try
            {
                var warnings = await DeskNetsMetadataFile.UpdateAsync(_h.Connection, dir);
                Assert.That(warnings, Is.Not.Null);
                await using var h = await MockHarness.StartAsync(metadataFile: DeskNetsMetadataFile.FromProject(dir));

                //条件・並びの無い詳細の読み出しは get_app を呼ばない
                var order = (await h.IO.GetListAsync(new SearchCondition("Order") { Condition = Match("Id.Value", MatchComparison.Equal, "2") }, 0)).Items.Single();
                Assert.That(Text(order, "OrderNo"), Is.EqualTo("O-2026-0002"));
                Assert.That(h.Requests("get_app").Select(e => e.Get("app_id")), Is.EqualTo(new[] { "@customers" }), "リンク先の顧客を $id の条件で読むので顧客の部品 ID だけ引く");

                var ids = await IdsAsync(h, "Customer", Match("Name.Value", MatchComparison.Like, "港南"));
                Assert.That(ids, Is.EqualTo(new[] { "15", "2" }));
                Assert.That(h.Requests("get_app").Count(e => e.Get("app_id") == "@customers"), Is.EqualTo(1), "部品 ID は接続が持つ");
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        //部品 ID だけ違う環境 (同じ部品名・識別子で、ID が 5000 ずれる)
        static MockDeskNets ShiftedMock(Func<string, string>? edit = null)
        {
            var json = File.ReadAllText(MockHarness.DataPath);
            json = System.Text.RegularExpressions.Regex.Replace(json, "\\{\"id\": (\\d{3}),", m => $"{{\"id\": {int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + 5000},");
            return MockDeskNets.FromJson(edit?.Invoke(json) ?? json);
        }

        [Test]
        public async Task 部品IDが定義を書いたときと違う環境でも条件と並びは同じ部品に当たる()
        {
            var dir = NewDirectory();
            try
            {
                await DeskNetsMetadataFile.UpdateAsync(_h.Connection, dir);
                await using var h = await MockHarness.StartAsync(ShiftedMock(), metadataFile: DeskNetsMetadataFile.FromProject(dir));

                var ids = await IdsAsync(h, "Customer", Match("Rank.Value", MatchComparison.Equal, "B"), new SortCondition { Variable = "Code.Value", IsDescending = true });

                Assert.That(ids, Is.EqualTo(new[] { "15", "14", "11", "8", "6", "4", "2" }));
                var list = h.Reads("list_data", "@customers").Single();
                Assert.That(list.Get("filter"), Does.Contain("\"field_id\":\"5105\""));
                Assert.That(list.Get("sort_field_id"), Is.EqualTo("5101"));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        [Test]
        public async Task 定義にある列が接続先に無ければ条件に使うとNotFoundで別の部品に当てない()
        {
            var dir = NewDirectory();
            try
            {
                await DeskNetsMetadataFile.UpdateAsync(_h.Connection, dir);
                //接続先では「ランク」が「格付」に変わっている
                await using var h = await MockHarness.StartAsync(ShiftedMock(e => e.Replace("\"name\": \"ランク\"", "\"name\": \"格付\"").Replace("\"ランク\": ", "\"格付\": ").Replace("\"field\": \"ランク\"", "\"field\": \"格付\"")),
                    metadataFile: DeskNetsMetadataFile.FromProject(dir));

                var e = Assert.ThrowsAsync<DeskNetsException>(() => IdsAsync(h, "Customer", Match("Rank.Value", MatchComparison.Equal, "B")))!;

                Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.NotFound));
                Assert.That(e.Message, Does.Contain("ランク"));
                Assert.That(h.Requests("list_data"), Is.Empty);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        // ---------------------------------------------------------------- 接続の設定

        [Test]
        public async Task 部品の数がMaxListFieldsを超える一覧は送る前に断る()
        {
            _h.Mock.Settings.CloudEdition = true;
            _h.Mock.Settings.CloudMaxFields = 5;
            await using var limited = await MockHarness.StartAsync(_h.Mock, MockHarness.DefaultConnectionString() + ";MaxListFields=5");
            _h.Mock.ClearRequests();

            var e = Assert.ThrowsAsync<DeskNetsException>(() => limited.IO.GetListAsync(new SearchCondition("Customer"), 0))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported));
            Assert.That(e.Message, Does.Contain("MaxListFields"));
            Assert.That(_h.Mock.Requests.Where(r => r.Action == "list_data"), Is.Empty);

            //上限なし (パッケージ版の設定) でクラウド版につなぐと、クラウド版のエラーがそのまま出る
            await using var unlimited = await MockHarness.StartAsync(_h.Mock, MockHarness.DefaultConnectionString() + ";MaxListFields=0");
            var cloud = Assert.ThrowsAsync<DeskNetsException>(() => unlimited.IO.GetListAsync(new SearchCondition("Customer"), 0))!;
            Assert.That(cloud.ErrorNo, Is.EqualTo(MockErrorNo.TooManyFields.ToString(CultureInfo.InvariantCulture)));
        }

        [Test]
        public async Task ヘッダーでキーを受け取れないサーバーはParameterで渡す()
        {
            _h.Mock.Settings.AcceptHeaderKey = false;

            //キーが届かない = アクセスキーの誤りの ng (エラー番号で種類を決めないので Kind は決め打ちしない)
            var header = Assert.ThrowsAsync<DeskNetsException>(() => IdsAsync("Customer"))!;
            Assert.That(header.ErrorNo, Is.EqualTo(MockErrorNo.InvalidAccessKey.ToString(CultureInfo.InvariantCulture)));

            await using var h = await MockHarness.StartAsync(_h.Mock, MockHarness.DefaultConnectionString() + ";AccessKeyIn=Parameter");
            _h.Mock.ClearRequests();
            Assert.That(await IdsAsync(h, "Customer"), Has.Count.EqualTo(15));
            Assert.That(_h.Mock.Requests.Select(e => e.AccessKeyIn), Is.All.EqualTo("Parameter"));
        }

        [Test]
        public async Task Basic認証のサーバー()
        {
            _h.Mock.Settings.BasicAuthUser = "web";
            _h.Mock.Settings.BasicAuthPassword = "web-pass";

            var none = Assert.ThrowsAsync<DeskNetsException>(() => IdsAsync("Customer"))!;
            Assert.That(none.Kind, Is.EqualTo(DeskNetsErrorKind.Authentication));

            await using var h = await MockHarness.StartAsync(_h.Mock, MockHarness.DefaultConnectionString() + ";BasicUser=web;BasicPassword=web-pass");
            _h.Mock.ClearRequests();
            Assert.That(await IdsAsync(h, "Customer"), Has.Count.EqualTo(15));
            Assert.That(_h.Mock.Requests.Select(e => e.BasicUser), Is.All.EqualTo("web"));
        }

        [Test]
        public async Task exeのURLはexeのAPIを呼ぶ()
        {
            await using var h = await MockHarness.StartAsync(connectionString: MockHarness.DefaultConnectionString().Replace("dneo.cgi", "dneo.exe", StringComparison.Ordinal));

            Assert.That(await IdsAsync(h, "Customer"), Has.Count.EqualTo(15));
            Assert.That(h.Mock.Requests.Select(e => e.Path), Is.All.EqualTo(MockDeskNets.BasePath + "/appsr.exe"));
        }

        // ---------------------------------------------------------------- やり直し

        [Test]
        public async Task 読み出しの429は10秒待ってやり直す()
        {
            _h.Mock.FailNext(429, when: e => e.Action == "list_data", count: 2);

            Assert.That(await IdsAsync("Customer"), Has.Count.EqualTo(15));
            Assert.That(_h.Delays, Is.EqualTo(new[] { TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(10) }));
            Assert.That(_h.Requests("list_data"), Has.Count.EqualTo(3));
        }

        [Test]
        public async Task 読み出しの通信の失敗と503はやり直し4回目で諦める()
        {
            _h.Mock.DisconnectNext(when: e => e.Action == "list_data");
            _h.Mock.FailNext(503, when: e => e.Action == "list_data");
            Assert.That(await IdsAsync("Customer"), Has.Count.EqualTo(15));
            Assert.That(_h.Delays, Has.Count.EqualTo(2));

            _h.Mock.FailNext(503, when: e => e.Action == "list_data", count: 4);
            var e = Assert.ThrowsAsync<DeskNetsException>(() => IdsAsync("Customer"))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.ServiceUnavailable));
        }
    }
}
