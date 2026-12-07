using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using DeskNets.Mock;
using System.Globalization;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// モックを相手に、本体の ModuleDataIO の保存 (作成・更新・削除・楽観ロック・論理削除) と、書き込みの失敗 (権限・結果不明・429)。
    /// 書いた値はモックのレコードで確かめ、読み直して同じ値になることも確かめる。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockWriteTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        async Task<ModuleData> ReadAsync(MockHarness h, string module, string id)
            => (await h.IO.GetListAsync(new SearchCondition(module) { Condition = Match("Id.Value", MatchComparison.Equal, id) }, 0)).Items.Single();

        Task<ModuleData> ReadAsync(string module, string id) => ReadAsync(_h, module, id);

        JsonObject Customer(long id) => _h.Record(MockHarness.CustomerApp, id)!;

        JsonObject Order(long id) => _h.Record(MockHarness.OrderApp, id)!;

        static string? Param(MockRecordedRequest request, string name) => request.Get(name);

        // ---------------------------------------------------------------- 作成

        [Test]
        public async Task 作成は採番したIDを返し値は種類ごとに書いて読める()
        {
            var add = Add("Customer",
                ("Code", new TextFieldData { Value = "C-900" }),
                ("Name", new TextFieldData { Value = "新規 \"商会\" + & = 100%" }),
                ("Category", new TextFieldData { Value = "官公庁" }),
                ("Rank", new TextFieldData { Value = "B" }),
                ("Tags", new TextFieldData { Value = "[\"製造\",\"独自の業種\"]" }),
                ("Address", new TextFieldData { Value = "1 行目\n2 行目\tタブ" }),
                ("Phone", new TextFieldData { Value = "+81-3-0000-0900" }),
                ("Credit", new NumberFieldData { Value = 12345.67m }),
                ("Since", new DateFieldData { Value = new DateOnly(2026, 12, 24) }),
                ("Owner", new TextFieldData { Value = "[{\"id\":\"2\"},{\"id\":\"5\"}]" }),
                ("Department", new TextFieldData { Value = "[\"3\",\"6\"]" }));

            var result = (await _h.SubmitAsync(add)).Single();

            AssertSucceeded(result);
            var id = long.Parse(result.DestinationId, CultureInfo.InvariantCulture);
            Assert.That(id, Is.EqualTo(_h.Mock.GetDataIds("@customers").Max()));
            var record = Customer(id);
            Assert.That(record.Val("顧客名"), Is.EqualTo("新規 \"商会\" + & = 100%"));
            Assert.That(record.Val("業種タグ"), Is.EqualTo("製造\t独自の業種"));
            Assert.That(record.Val("住所"), Is.EqualTo("1 行目\n2 行目\tタブ"));
            Assert.That(record.Val("電話番号"), Is.EqualTo("+81-3-0000-0900"));
            Assert.That(record.Val("与信限度額"), Is.EqualTo("12345.67"));
            Assert.That(record.Val("取引開始日"), Is.EqualTo("2026-12-24"));
            Assert.That(record.Ids("担当者", "users"), Is.EqualTo(new[] { "2", "5" }));
            Assert.That(record.Ids("担当部署", "groups"), Is.EqualTo(new[] { "3", "6" }));
            //値が null の列 (ふりがな) は送らない
            var insert = _h.Requests("insert_data").Single();
            Assert.That(insert.Parameters.Select(e => e.Key), Does.Not.Contain("{{ふりがな}}"));
            Assert.That(insert.ContentType, Does.StartWith("application/x-www-form-urlencoded"));

            var read = await ReadAsync("Customer", result.DestinationId);
            Assert.That(Text(read, "Name"), Is.EqualTo("新規 \"商会\" + & = 100%"));
            Assert.That(Text(read, "Tags"), Is.EqualTo("[\"製造\",\"独自の業種\"]"));
            Assert.That(Text(read, "Address"), Is.EqualTo("1 行目\n2 行目\tタブ"));
            Assert.That(Field<NumberFieldData>(read, "Credit")!.Value, Is.EqualTo(12345.67m));
            Assert.That(Text(read, "Owner"), Is.EqualTo("[{\"id\":\"2\",\"name\":\"山田 太郎\"},{\"id\":\"5\",\"name\":\"佐藤 美咲\"}]"));
            Assert.That(Text(read, "Department"), Is.EqualTo("[{\"id\":\"3\",\"name\":\"東京営業課\"},{\"id\":\"6\",\"name\":\"経理課\"}]"));
            Assert.That(Text(read, "Kana"), Is.Null);
        }

        [Test]
        public async Task 作成でリンクは数値の部品に書き部品識別子のアプリは識別子で書く()
        {
            var order = (await _h.SubmitAsync(Add("Order", ("OrderNo", new TextFieldData { Value = "O-NEW" }), ("Customer", new LinkFieldData { Value = "7" })))).Single();
            var product = (await _h.SubmitAsync(Add("Product", ("Code", new TextFieldData { Value = "P-900" }), ("UnitPrice", new NumberFieldData { Value = 990m })))).Single();

            AssertSucceeded(order);
            AssertSucceeded(product);
            Assert.That(Order(long.Parse(order.DestinationId, CultureInfo.InvariantCulture)).Val("顧客ID"), Is.EqualTo("7"));
            Assert.That(Order(long.Parse(order.DestinationId, CultureInfo.InvariantCulture)).Val("顧客名"), Is.EqualTo("みなと印刷"), "参照部品は AppSuite が引く");
            Assert.That(_h.Requests("insert_data").Last().Parameters.Select(e => e.Key), Does.Contain("{{product_code}}").And.Contain("{{unit_price}}"));
            Assert.That(_h.Record(MockHarness.ProductApp, long.Parse(product.DestinationId, CultureInfo.InvariantCulture))!.Val("margin"), Is.EqualTo("990"));
        }

        [Test]
        public async Task 作成で読み取り専用の列に値があればエラー()
        {
            var result = (await _h.SubmitAsync(Add("Order", ("OrderNo", new TextFieldData { Value = "O-RO" }), ("Total", new TextFieldData { Value = "1" })))).Single();

            Assert.That(result.ExceptionMessage, Does.Contain("合計金額"));
            Assert.That(_h.WriteRequests, Is.Empty);
        }

        [Test]
        public async Task 必須の部品が無い作成はAppSuiteのエラー()
        {
            var result = (await _h.SubmitAsync(Add("Customer", ("Name", new TextFieldData { Value = "コードなし" })))).Single();

            Assert.That(result.ExceptionMessage, Is.Not.Empty);
            Assert.That(_h.Mock.GetDataIds("@customers"), Has.Count.EqualTo(15));
        }

        // ---------------------------------------------------------------- 更新

        [Test]
        public async Task 更新は変えた列だけ送り日時時刻選択利用者を往復する()
        {
            var result = (await _h.SubmitAsync(Update("Order", "2",
                ("DueAt", new DateTimeFieldData { Value = new DateTime(2026, 12, 24, 13, 45, 30) }),
                ("VisitTime", new TimeFieldData { Value = new TimeOnly(13, 45) }),
                ("OrderDate", new DateFieldData { Value = new DateOnly(2026, 12, 1) }),
                ("Status", new TextFieldData { Value = "完了" }),
                ("Conditions", new TextFieldData { Value = "[\"急ぎ\",\"その他の条件\"]" }),
                ("Assignee", new TextFieldData { Value = "[{\"id\":\"3\",\"name\":\"無視される名前\"},{\"id\":\"5\"}]" }),
                ("Note", new TextFieldData { Value = "1 行目\n\"引用\" + 'single' & 終わり" })))).Single();

            AssertSucceeded(result);
            var update = _h.Requests("update_data").Single();
            Assert.That(update.Parameters.Where(e => e.Key.StartsWith("{{", StringComparison.Ordinal)).Select(e => e.Key),
                Is.EquivalentTo(new[] { "{{revision}}", "{{納期日時}}", "{{訪問時刻}}", "{{受注日}}", "{{状態}}", "{{条件}}", "{{担当}}", "{{備考}}" }));
            Assert.That(Param(update, "{{revision}}"), Is.EqualTo("0"), "版の条件の無い更新");
            Assert.That(Param(update, "{{納期日時}}"), Is.EqualTo("2026-12-24T13:45"), "秒は切り捨て");
            Assert.That(Param(update, "{{訪問時刻}}"), Is.EqualTo("49500"), "0:00:00 からの秒数");
            var record = Order(2);
            Assert.That((record.Val("納期日時"), record.Val("訪問時刻"), record.Val("受注日"), record.Val("状態"), record.Val("条件")),
                Is.EqualTo(("2026-12-24T13:45:00", "49500", "2026-12-01", "完了", "急ぎ\tその他の条件")));
            Assert.That(record.Ids("担当", "users"), Is.EqualTo(new[] { "3", "5" }));
            Assert.That(record.Val("件名"), Is.EqualTo("港南物産 向け 案件 2"), "送らなかった部品はそのまま");

            var read = await ReadAsync("Order", "2");
            Assert.That(Field<DateTimeFieldData>(read, "DueAt")!.Value, Is.EqualTo(new DateTime(2026, 12, 24, 13, 45, 0)));
            Assert.That(Field<TimeFieldData>(read, "VisitTime")!.Value, Is.EqualTo(new TimeOnly(13, 45)));
            Assert.That(Text(read, "Conditions"), Is.EqualTo("[\"急ぎ\",\"その他の条件\"]"));
            Assert.That(Text(read, "Assignee"), Is.EqualTo("[{\"id\":\"3\",\"name\":\"鈴木 花子\"},{\"id\":\"5\",\"name\":\"佐藤 美咲\"}]"));
            Assert.That(Text(read, "Note"), Is.EqualTo("1 行目\n\"引用\" + 'single' & 終わり"));
        }

        [Test]
        public async Task 値を空にする()
        {
            var result = (await _h.SubmitAsync(Update("Customer", "7",
                ("Credit", new NumberFieldData { Value = null }),
                ("Since", new DateFieldData { Value = null }),
                ("Category", new TextFieldData { Value = null }),
                ("Tags", new TextFieldData { Value = null }),
                ("Owner", new TextFieldData { Value = null }),
                ("Address", new TextFieldData { Value = "" })))).Single();

            AssertSucceeded(result);
            var update = _h.Requests("update_data").Single();
            Assert.That(new[] { "{{与信限度額}}", "{{取引開始日}}", "{{区分}}", "{{業種タグ}}", "{{担当者}}", "{{住所}}" }.Select(e => Param(update, e)), Is.All.Empty);
            var record = Customer(7);
            Assert.That(new[] { "与信限度額", "取引開始日", "区分", "業種タグ", "住所" }.Select(e => record.Val(e)), Is.All.Null);
            Assert.That(record.Ids("担当者", "users"), Is.Empty);
            var read = await ReadAsync("Customer", "7");
            Assert.That(Field<NumberFieldData>(read, "Credit")?.Value, Is.Null);
            Assert.That(new[] { Text(read, "Category"), Text(read, "Tags"), Text(read, "Owner"), Text(read, "Address") }, Is.All.Null);
        }

        [Test]
        public async Task 読み取り専用の列の更新はエラーで送らない()
        {
            var result = (await _h.SubmitAsync(Update("Order", "1", ("CustomerName", new TextFieldData { Value = "x" })))).Single();

            Assert.That(result.ExceptionMessage, Does.Contain("顧客名"));
            Assert.That(_h.WriteRequests, Is.Empty);
        }

        [Test]
        public async Task 無いレコードの更新は更新の失敗()
        {
            var result = (await _h.SubmitAsync(Update("Customer", "999", ("Name", new TextFieldData { Value = "x" })))).Single();

            Assert.That(result.ExceptionMessage, Is.EqualTo("Update failed"));
            Assert.That(_h.DataRequests.Select(e => (e.Action, e.ErrorNo)),
                Is.EqualTo(new (string?, int?)[] { ("update_data", MockErrorNo.DataNotFound), ("get_data", MockErrorNo.DataNotFound), ("list_data", null) }));
        }

        [Test]
        public async Task 選択肢に無い値の更新はAppSuiteのエラーをそのまま返す()
        {
            var result = (await _h.SubmitAsync(Update("Customer", "1", ("Rank", new TextFieldData { Value = "Z" })))).Single();

            Assert.That(result.ExceptionMessage, Does.Contain(MockErrorNo.InvalidValue.ToString(CultureInfo.InvariantCulture)));
            Assert.That(Customer(1).Val("ランク"), Is.EqualTo("A"));
        }

        // ---------------------------------------------------------------- 楽観ロック

        async Task<ModuleSubmitResult> UpdateLockedAsync(string id, string name)
        {
            var row = await ReadAsync("CustomerLocked", id);
            _h.Mock.ClearRequests();
            return (await _h.SubmitAsync(Update("CustomerLocked", id,
                ("Name", new TextFieldData { Value = name }),
                (SystemFieldNames.OptimisticLocking, row.Fields[SystemFieldNames.OptimisticLocking])))).Single();
        }

        [Test]
        public async Task 楽観ロックの版はrevisionで送り続けて保存しても版が合う()
        {
            Assert.That(Customer(2).Revision(), Is.EqualTo(3));

            AssertSucceeded(await UpdateLockedAsync("2", "一度目"));
            Assert.That(Param(_h.Requests("update_data").Single(), "{{revision}}"), Is.EqualTo("3"));
            Assert.That(Customer(2).Revision(), Is.EqualTo(4));

            //読み直さずに続けて保存する画面と同じ: 本体が進めた版 (IncrementVersion) と AppSuite の版が同じ
            var row = await ReadAsync("CustomerLocked", "2");
            var version = row.Fields[SystemFieldNames.OptimisticLocking];
            AssertSucceeded((await _h.SubmitAsync(Update("CustomerLocked", "2", ("Name", new TextFieldData { Value = "二度目" }), (SystemFieldNames.OptimisticLocking, version)))).Single());
            var next = new OptimisticLockingFieldData { Value = MultiTypeValue.Create(Convert.ToInt64(((OptimisticLockingFieldData)version).GetValue(), CultureInfo.InvariantCulture) + 1) };
            AssertSucceeded((await _h.SubmitAsync(Update("CustomerLocked", "2", ("Name", new TextFieldData { Value = "三度目" }), (SystemFieldNames.OptimisticLocking, next)))).Single());
            Assert.That((Customer(2).Val("顧客名"), Customer(2).Revision()), Is.EqualTo(("三度目", 6L)));
        }

        [Test]
        public async Task 間に別の更新があれば競合で書かない()
        {
            var row = await ReadAsync("CustomerLocked", "2");
            _h.Mock.UpdateRecord("@customers", 2, new JsonObject { ["電話番号"] = "03-9999-9999" });

            var result = (await _h.SubmitAsync(Update("CustomerLocked", "2",
                ("Name", new TextFieldData { Value = "上書き" }),
                (SystemFieldNames.OptimisticLocking, row.Fields[SystemFieldNames.OptimisticLocking])))).Single();

            Assert.That(result.ExceptionMessage, Is.EqualTo("The record has been updated by another user. Reload it and try again"));
            Assert.That((Customer(2).Val("顧客名"), Customer(2).Val("電話番号")), Is.EqualTo(("港南物産", "03-9999-9999")));
            Assert.That(_h.Requests("update_data").Single().ErrorNo, Is.EqualTo(MockErrorNo.RevisionMismatch));
        }

        [Test]
        public async Task 楽観ロックつきのモジュールの削除は版を確かめずに消す()
        {
            //本体は物理削除にキーだけを渡す (版は来ない)。読んだあとに版が進んだ行でも消える
            var row = (await _h.IO.GetListAsync(new SearchCondition("CustomerLocked") { Condition = Match("Id.Value", MatchComparison.Equal, "2") }, 0)).Items.Single();
            _h.Mock.UpdateRecord("@customers", 2, new JsonObject { ["電話番号"] = "03-9999-9999" });
            var delete = Delete("CustomerLocked", "2");
            delete.Delete[0].OptimisticLockingFieldData = Field<OptimisticLockingFieldData>(row, SystemFieldNames.OptimisticLocking);

            AssertSucceeded((await _h.SubmitAsync(delete)).Single());

            Assert.That(_h.Commands.Deletes.Single().Key.Select(e => e.ColumnName), Is.EqualTo(new[] { "$id" }));
            Assert.That(_h.Mock.GetDataIds("@customers"), Does.Not.Contain(2L));
        }

        // ---------------------------------------------------------------- 削除・論理削除

        [Test]
        public async Task 削除はdelete_dataで消す()
        {
            AssertSucceeded((await _h.SubmitAsync(Delete("Customer", "5"))).Single());

            Assert.That(_h.Mock.GetDataIds("@customers"), Does.Not.Contain(5L));
            Assert.That(_h.WriteRequests.Single().Get("data_id"), Is.EqualTo("5"));
        }

        [Test]
        public async Task 無いレコードの削除は消さずに何もしない()
        {
            await _h.Connector.DeleteAsync(Parts.Delete("Customer", 999m));

            Assert.That(_h.Mock.GetDataIds("@customers"), Has.Count.EqualTo(15));
        }

        [Test]
        public async Task 部品を足してもモックの参照データ一覧の部品は重ならない()
        {
            var mock = MockDeskNets.FromFile(MockHarness.DataPath);
            mock.AddField("@customers", new JsonObject { ["name"] = "追加1", ["type"] = "number" });
            mock.AddField("@customers", new JsonObject { ["name"] = "追加2", ["type"] = "number" });
            await using var h = await MockHarness.StartAsync(mock);

            var orders = (await h.Connector.GetDefinitionAsync("Customer")).FindColumn("受注一覧")!;
            Assert.That(orders.Children!.Select(e => e.Name), Is.EqualTo(new[] { "受注番号", "件名", "状態", "受注日" }));
        }

        static Task<MockHarness> StartWithSoftDeleteAsync()
        {
            var mock = MockDeskNets.FromFile(MockHarness.DataPath);
            mock.AddField("@customers", new JsonObject { ["name"] = "削除", ["alias"] = "deleted", ["type"] = "number" });
            mock.UpdateRecord("@customers", 3, new JsonObject { ["削除"] = 1 });
            return MockHarness.StartAsync(mock, editDesign: d =>
            {
                var soft = new ModuleDesign { Name = "CustomerSoft", DataSourceName = TestConnections.DataSourceName, DbTable = "Customer", CanCreate = true, CanUpdate = true, CanDelete = true };
                soft.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
                soft.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "顧客名" });
                soft.Fields.Add(new BooleanFieldDesign { Name = SystemFieldNames.LogicalDelete, DbColumn = "削除" });
                ((IEditableModuleDesign)d.Modules).Add(soft);
            });
        }

        [Test]
        public async Task 論理削除のモジュールは消えた行を読まず更新もしない()
        {
            await using var h = await StartWithSoftDeleteAsync();

            var ids = (await h.IO.GetListAsync(new SearchCondition("CustomerSoft") { LimitCount = null }, 0)).Items.Select(Id).ToList();
            Assert.That(ids, Has.Count.EqualTo(14).And.Not.Contain("3"));

            h.Mock.ClearRequests();
            var deleted = (await h.SubmitAsync(Update("CustomerSoft", "3", ("Name", new TextFieldData { Value = "x" })))).Single();
            Assert.That(deleted.ExceptionMessage, Is.EqualTo("Update failed"));
            Assert.That(h.WriteRequests, Is.Empty, "論理削除の条件を先に読んで確かめる");

            AssertSucceeded((await h.SubmitAsync(Update("CustomerSoft", "4", ("Name", new TextFieldData { Value = "更新" })))).Single());
            Assert.That(h.Record(MockHarness.CustomerApp, 4)!.Val("顧客名"), Is.EqualTo("更新"));
        }

        [Test]
        public async Task 論理削除の削除は印を書く()
        {
            await using var h = await StartWithSoftDeleteAsync();

            AssertSucceeded((await h.SubmitAsync(Delete("CustomerSoft", "4"))).Single());

            Assert.That(h.Record(MockHarness.CustomerApp, 4)!.Val("削除"), Is.EqualTo("1"));
            Assert.That(h.Requests("delete_data"), Is.Empty);
        }

        // ---------------------------------------------------------------- 権限

        [Test]
        public async Task 書く権限の無いキーの更新と作成はエラーで0行にしない()
        {
            var (_, io) = _h.CreateIO(MockHarness.DefaultConnectionString(MockHarness.ReadOnlyKey));

            var update = (await io.SubmitWithTransactionAsync(new() { Update("Customer", "1", ("Name", new TextFieldData { Value = "x" })) })).Single();
            var add = (await io.SubmitWithTransactionAsync(new() { Add("Customer", ("Code", new TextFieldData { Value = "C-901" })) })).Single();

            Assert.That(update.ExceptionMessage, Does.Contain(MockErrorNo.NoPermission.ToString(CultureInfo.InvariantCulture)));
            Assert.That(add.ExceptionMessage, Does.Contain(MockErrorNo.NoPermission.ToString(CultureInfo.InvariantCulture)));
            Assert.That(Customer(1).Val("顧客名"), Is.EqualTo("青葉商事株式会社"));
        }

        [Test]
        public async Task 削除の権限の無いキーの削除はエラーで0行にしない()
        {
            var (connector, io) = _h.CreateIO(MockHarness.DefaultConnectionString(MockHarness.NoDeleteKey));

            var result = (await io.SubmitWithTransactionAsync(new() { Delete("Customer", "1") })).Single();
            var e = Assert.ThrowsAsync<DeskNetsException>(() => connector.DeleteAsync(Parts.Delete("Customer", 1m)))!;

            Assert.That(result.ExceptionMessage, Does.Contain(MockErrorNo.NoPermission.ToString(CultureInfo.InvariantCulture)));
            Assert.That(e.ErrorNo, Is.EqualTo(MockErrorNo.NoPermission.ToString(CultureInfo.InvariantCulture)));
            Assert.That(_h.Mock.GetDataIds("@customers"), Does.Contain(1L));
            //更新はできる
            AssertSucceeded((await io.SubmitWithTransactionAsync(new() { Update("Customer", "1", ("Name", new TextFieldData { Value = "佐藤が更新" })) })).Single());
        }

        [Test]
        public async Task 部品の権限で書けない部品の更新はエラー()
        {
            var (_, io) = _h.CreateIO(MockHarness.DefaultConnectionString(MockHarness.NoDeleteKey));

            var result = (await io.SubmitWithTransactionAsync(new() { Update("Product", "1", ("UnitPrice", new NumberFieldData { Value = 1m })) })).Single();

            Assert.That(result.ExceptionMessage, Is.Not.Empty.And.Not.EqualTo("Update failed"));
            Assert.That(_h.Record(MockHarness.ProductApp, 1)!.Val("unit_price"), Is.EqualTo("480"));
        }

        // ---------------------------------------------------------------- 書き込みの失敗

        [Test]
        public async Task 書いたあとに接続が切れたら結果不明で送り直さない()
        {
            _h.Mock.DisconnectAfterWrite(e => e.Action == "update_data");

            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.UpdateAsync(Parts.Update("Customer", "$id", 1m, ("顧客名", "切れた"))))!;

            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.WriteResultUnknown));
            Assert.That(_h.Requests("update_data"), Has.Count.EqualTo(1));
            Assert.That(Customer(1).Val("顧客名"), Is.EqualTo("切れた"), "モックでは書けている");
            Assert.That(_h.Delays, Is.Empty);
        }

        [Test]
        public async Task 作成のあとに500なら結果不明で送り直さない()
        {
            _h.Mock.FailAfterWrite(500, when: e => e.Action == "insert_data");

            var result = (await _h.SubmitAsync(Add("Customer", ("Code", new TextFieldData { Value = "C-902" }), ("Name", new TextFieldData { Value = "結果不明" })))).Single();

            Assert.That(result.ExceptionMessage, Does.Contain("unknown"));
            Assert.That(_h.Requests("insert_data"), Has.Count.EqualTo(1));
            Assert.That(_h.Records(MockHarness.CustomerApp).Count(e => e.Val("顧客コード") == "C-902"), Is.EqualTo(1));
        }

        [Test]
        public void 書き込みの429は処理されていないので送り直さずServiceUnavailable()
        {
            _h.Mock.FailNext(429, when: e => e.Action == "delete_data");

            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.DeleteAsync(Parts.Delete("Customer", 1m)))!;

            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.ServiceUnavailable));
            Assert.That(_h.Requests("delete_data"), Has.Count.EqualTo(1));
            Assert.That(_h.Delays, Is.Empty);
            Assert.That(_h.Mock.GetDataIds("@customers"), Does.Contain(1L));
        }
    }
}
