using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.DeskNetsHarness;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>書き込み (本体の ModuleDataIO が渡す作成・更新・削除の部品 → insert_data / update_data / delete_data)。</summary>
    [SetUICulture("en-US")]
    public class WriteTest
    {
        DeskNetsHarness _h = null!;

        [SetUp]
        public void SetUp() => _h = new DeskNetsHarness();

        [TearDown]
        public void TearDown() => _h.Dispose();

        static T? Field<T>(ModuleData data, string name) where T : FieldDataBase
            => data.Fields.TryGetValue(name, out var f) ? f as T : null;

        static Dictionary<string, string> Values(RecordedRequest request)
            => request.Form.Where(e => e.Key.StartsWith("{{", StringComparison.Ordinal)).ToDictionary(e => e.Key, e => e.Value);

        // ---------------------------------------------------------------- 作成

        [Test]
        public async Task 作成は部品のキーのフォームで送り作成されたIDを返す()
        {
            var tempId = IdFieldData.NewId();
            var add = new ModuleData { Name = "Customer" };
            add.Fields["Id"] = tempId;
            add.Fields["Name"] = new TextFieldData { Value = "新規" };
            add.Fields["Note"] = new TextFieldData { Value = null };
            add.Fields["Credit"] = new NumberFieldData { Value = 12.50m };
            add.Fields["StartDate"] = new DateFieldData { Value = new DateOnly(2026, 3, 4) };
            add.Fields["OpenTime"] = new TimeFieldData { Value = new TimeOnly(9, 30) };
            add.Fields["LastContact"] = new DateTimeFieldData { Value = new DateTime(2026, 3, 4, 5, 6, 7) };
            add.Fields["Tags"] = new TextFieldData { Value = """["VIP","新規"]""" };
            add.Fields["Owner"] = new TextFieldData { Value = """[{"id":"3","name":"太郎"},{"id":"4"}]""" };
            add.Fields["Region"] = new LinkFieldData { Value = "R1" };

            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Id = tempId.Value!, Add = new() { add } })).Single();

            Assert.That(result.ExceptionMessage, Is.Empty);
            Assert.That(result.DestinationId, Is.EqualTo("101"));
            Assert.That(_h.Commands.Inserts.Single().KeyColumnNames, Is.EqualTo(new[] { "$id" }));
            var insert = _h.Fake.WriteRequests.Single();
            Assert.That((insert.Action, insert.App, insert.IsMultipart), Is.EqualTo(("insert_data", "11", false)));
            //null (Note) は送らない (アプリの初期値を潰さない)
            Assert.That(Values(insert), Is.EquivalentTo(new Dictionary<string, string>
            {
                ["{{Name}}"] = "新規",
                ["{{Credit}}"] = "12.5",
                ["{{StartDate}}"] = "2026-03-04",
                ["{{OpenTime}}"] = "34200",
                //日時は分まで
                ["{{LastContact}}"] = "2026-03-04T05:06",
                ["{{Tags}}"] = "VIP\t新規",
                ["{{Owner}}"] = "3\t4",
                ["{{RegionCode}}"] = "R1",
            }));
        }

        [Test]
        public async Task 部品識別子のアプリは識別子で送る()
        {
            var add = new ModuleData { Name = "Task" };
            add.Fields["Title"] = new TextFieldData { Value = "件名" };
            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Task", Add = new() { add } })).Single();
            Assert.That(result.ExceptionMessage, Is.Empty);
            Assert.That(Values(_h.Fake.WriteRequests.Single()), Is.EquivalentTo(new Dictionary<string, string> { ["{{title}}"] = "件名" }));
        }

        [Test]
        public async Task 作成のngは結果のExceptionMessageになる()
        {
            _h.Fake.Override(e => e.Is("insert_data"), _ => FakeDeskNets.Ng("21", "必須項目が入力されていません。", "Name"));
            var add = new ModuleData { Name = "Customer" };
            add.Fields["Note"] = new TextFieldData { Value = "x" };

            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Add = new() { add } })).Single();

            Assert.That(result.ExceptionMessage, Does.Contain("必須項目が入力されていません。").And.Contain("21"));
            Assert.That(_h.Fake.WriteRequests, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task 読み取り専用の列は作成でnullなら送らず値があればエラー()
        {
            var add = new ModuleData { Name = "Customer" };
            add.Fields["Name"] = new TextFieldData { Value = "A" };
            add.Fields["Total"] = new TextFieldData { Value = null };
            Assert.That((await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Add = new() { add } })).Single().ExceptionMessage, Is.Empty);
            Assert.That(Values(_h.Fake.WriteRequests.Single()).Keys, Is.EqualTo(new[] { "{{Name}}" }));

            _h.Fake.ClearRequests();
            add.Fields["Total"] = new TextFieldData { Value = "5" };
            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Add = new() { add } })).Single();
            Assert.That(result.ExceptionMessage, Does.Contain("read-only").And.Contain("Total"));
            Assert.That(_h.Fake.WriteRequests, Is.Empty);
        }

        [Test]
        public async Task タブを含む複数選択の値は送らずエラー()
        {
            var add = new ModuleData { Name = "Customer" };
            add.Fields["Tags"] = new TextFieldData { Value = "[\"a\\tb\"]" };
            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Add = new() { add } })).Single();
            Assert.That(result.ExceptionMessage, Does.Contain("tab"));
            Assert.That(_h.Fake.WriteRequests, Is.Empty);
        }

        [Test]
        public async Task 一括の作成は1件ずつ送り途中で失敗したら作成済みの行を結果に載せる()
        {
            var threshold = ModuleDataIO.BulkAddThreshold;
            ModuleDataIO.BulkAddThreshold = 1;
            try
            {
                _h.Fake.Override(e => e.Is("insert_data") && e.Param("{{Name}}") == "B", _ => FakeDeskNets.Ng("21", "失敗しました。"));
                var adds = new[] { "A", "B", "C" }.Select(name =>
                {
                    var data = new ModuleData { Name = "Customer" };
                    data.Fields["Name"] = new TextFieldData { Value = name };
                    return data;
                }).ToList();

                var results = await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Add = adds, NoTemporaryIdResolution = true });

                //本体はコネクターのデータソースには一括で足さず 1 件ずつ渡し、失敗までに書けた行を結果の UnrevertedRecords に載せる
                var result = results.Single();
                Assert.That(result.ExceptionMessage, Does.Contain("失敗しました。"));
                Assert.That(result.UnrevertedRecords.Select(e => (e.ModuleName, e.Id, e.Kind)), Is.EqualTo(new[] { ("Customer", "101", ChangedRecordKind.Add) }));
                Assert.That(_h.Fake.WriteRequests.Select(e => e.Param("{{Name}}")), Is.EqualTo(new[] { "A", "B" }));
                Assert.That(_h.Commands.Inserts, Has.Count.EqualTo(2));
            }
            finally
            {
                ModuleDataIO.BulkAddThreshold = threshold;
            }
        }

        // ---------------------------------------------------------------- 更新

        [Test]
        public async Task 更新はdata_idと版0と変えた項目だけを送る()
        {
            var update = new ModuleData { Name = "Customer" };
            update.Fields["Id"] = new IdFieldData { Value = "5" };
            update.Fields["Name"] = new TextFieldData { Value = null };
            update.Fields["Credit"] = new NumberFieldData { Value = 0 };

            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Id = "5", Update = new() { update } })).Single();

            Assert.That(result.ExceptionMessage, Is.Empty);
            var request = _h.Fake.DataRequests.Single();
            Assert.That(request.Form, Is.EqualTo(new KeyValuePair<string, string>[]
            {
                new("action", "update_data"), new("app_id", "11"), new("data_id", "5"), new("{{revision}}", "0"), new("{{Name}}", ""), new("{{Credit}}", "0"),
            }));
        }

        [Test]
        public async Task 読み取り専用の列の更新はエラー()
        {
            var update = new ModuleData { Name = "Customer" };
            update.Fields["Id"] = new IdFieldData { Value = "5" };
            update.Fields["Total"] = new TextFieldData { Value = "1" };
            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Id = "5", Update = new() { update } })).Single();
            Assert.That(result.ExceptionMessage, Does.Contain("read-only"));
            Assert.That(_h.Fake.WriteRequests, Is.Empty);
        }

        [Test]
        public async Task 同じ値でデータIDを書くのは送らず違う値はエラー()
        {
            var updated = await _h.Connector.UpdateAsync(Parts.Update("Customer", "$id", 5m, ("$id", 5m), ("Name", "B")));
            Assert.That(updated.IsUpdated, Is.True);
            Assert.That(Values(_h.Fake.WriteRequests.Single()), Is.EquivalentTo(new Dictionary<string, string> { ["{{revision}}"] = "0", ["{{Name}}"] = "B" }));

            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.UpdateAsync(Parts.Update("Customer", "$id", 5m, ("$id", 6m))))!;
            Assert.That(e.Message, Does.Contain("read-only"));
        }

        [Test]
        public void データID以外の列をキーにした書き込みはエラー()
        {
            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.UpdateAsync(Parts.Update("Customer", "Name", "A", ("Name", "B"))))!;
            Assert.That(e.Message, Does.Contain("cannot be identified by column 'Name'"));
            Assert.That(_h.Fake.DataRequests, Is.Empty);
        }

        [Test]
        public async Task 更新のngで行が無ければ更新の失敗()
        {
            _h.Fake.Override(e => e.Is("update_data"), _ => FakeDeskNets.Ng("31", "データが見つかりません。"));
            var update = new ModuleData { Name = "Customer" };
            update.Fields["Id"] = new IdFieldData { Value = "9" };
            update.Fields["Name"] = new TextFieldData { Value = "X" };

            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Id = "9", Update = new() { update } })).Single();

            Assert.That(result.ExceptionMessage, Is.EqualTo("Update failed"));
            //読み直して確かめる (エラー番号で決めない)。get_data の ng は list_data (データ ID の部品 = その ID・limit 1) で無いことを確かめる
            Assert.That(_h.Fake.DataRequests.Select(e => e.Action), Is.EqualTo(new[] { "update_data", "get_data", "list_data" }));
            var check = _h.Fake.DataRequests[2];
            Assert.That((check.FilterItems.Single(), check.Param("limit"), check.Fields), Is.EqualTo(("101 = 9", "1", new List<string> { TestApps.IdKey })));
        }

        [Test]
        public void 更新のngの読み直しが失敗したら更新のエラー()
        {
            _h.SetCustomers(CustomerRecord(5, "A"));
            _h.Fake.Override(e => e.Is("update_data"), _ => FakeDeskNets.Ng("32", "入力が正しくありません。"));
            //読み直しの get_data も list_data も ng (アクセスキーの誤りなど)
            _h.Fake.Override(e => e.Is("get_data") || e.Is("list_data"), _ => FakeDeskNets.Ng("1", "アクセスキーが正しくありません。"), 2);

            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.UpdateAsync(Parts.Update("Customer", "$id", 5m, ("Name", "X"))))!;

            Assert.That(e.ErrorNo, Is.EqualTo("32"));
            Assert.That(_h.Fake.DataRequests.Select(r => r.Action), Is.EqualTo(new[] { "update_data", "get_data", "list_data" }));
        }

        [Test]
        public void 削除のngの読み直しでget_dataだけがngなら削除のエラー()
        {
            _h.SetCustomers(CustomerRecord(5, "A"));
            _h.Fake.Override(e => e.Is("delete_data"), _ => FakeDeskNets.Ng("51", "削除できません。"));
            _h.Fake.Override(e => e.Is("get_data"), _ => FakeDeskNets.Ng("3", "参照できません。"));

            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.DeleteAsync(Parts.Delete("Customer", 5m)))!;

            //list_data では 1 件ある = 無いとは言えない
            Assert.That(e.ErrorNo, Is.EqualTo("51"));
            Assert.That(_h.Fake.DataRequests.Select(r => r.Action), Is.EqualTo(new[] { "delete_data", "get_data", "list_data" }));
        }

        [Test]
        public async Task 更新のngで行があればngのメッセージ()
        {
            _h.SetCustomers(CustomerRecord(5, "A"));
            _h.Fake.Override(e => e.Is("update_data"), _ => FakeDeskNets.Ng("32", "入力が正しくありません。"));
            var update = new ModuleData { Name = "Customer" };
            update.Fields["Id"] = new IdFieldData { Value = "5" };
            update.Fields["Name"] = new TextFieldData { Value = "X" };

            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Id = "5", Update = new() { update } })).Single();

            Assert.That(result.ExceptionMessage, Does.Contain("入力が正しくありません。"));
        }

        //楽観ロックつきのモジュールを読んで、名前を変えて送る
        async Task<ModuleSubmitResult> UpdateLockedAsync(string name)
        {
            var row = (await _h.IO.GetListAsync(new SearchCondition("CustomerLocked") { Condition = Value("Id.Value", MatchComparison.Equal, "5") }, 0)).Items.Single();
            var update = new ModuleData { Name = "CustomerLocked" };
            update.Fields["Id"] = row.Fields["Id"];
            update.Fields["Name"] = new TextFieldData { Value = name };
            update.Fields[SystemFieldNames.OptimisticLocking] = row.Fields[SystemFieldNames.OptimisticLocking];
            _h.Fake.ClearRequests();
            _h.Commands.Clear();
            return (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "CustomerLocked", Id = "5", Update = new() { update } })).Single();
        }

        [Test]
        public async Task 楽観ロックの版はrevisionで送りSETの版は送らない()
        {
            _h.SetCustomers(CustomerRecord(5, "A", null, 3));

            var result = await UpdateLockedAsync("X");

            Assert.That(result.ExceptionMessage, Is.Empty);
            //本体は読んだときの版を ExpectedVersion に、進めた版を書く値に入れて渡す (書く値の版は送らない)
            var command = _h.Commands.Updates.Single();
            Assert.That((command.ExpectedVersion!.ColumnName, MockTestUtil.KeyText(command.ExpectedVersion.Value)), Is.EqualTo(("$revision", "3")));
            Assert.That(command.Values.Select(e => e.ColumnName), Does.Contain("$revision"));
            var request = _h.Fake.DataRequests.Single();
            Assert.That(Values(request), Is.EquivalentTo(new Dictionary<string, string> { ["{{revision}}"] = "3", ["{{Name}}"] = "X" }));
        }

        [Test]
        public async Task 版が違えば本体の楽観ロックのエラー()
        {
            _h.SetCustomers(CustomerRecord(5, "A", null, 3));
            _h.Fake.Override(e => e.Is("update_data"), _ =>
            {
                _h.Fake.Records[TestApps.CustomerApp][0]["revision"] = FakeDeskNets.Val("4");
                return FakeDeskNets.Ng("41", "他のユーザーが更新しています。");
            });

            var result = await UpdateLockedAsync("X");

            Assert.That(result.ExceptionMessage, Is.EqualTo("The record has been updated by another user. Reload it and try again"));
        }

        [Test]
        public async Task 版が0の行の更新は今の版を読んで確かめる()
        {
            _h.SetCustomers(CustomerRecord(5, "A", null, 0));

            var result = await UpdateLockedAsync("X");

            Assert.That(result.ExceptionMessage, Is.Empty);
            Assert.That(_h.Fake.DataRequests.Select(e => e.Action), Is.EqualTo(new[] { "get_data", "update_data" }));
        }

        [Test]
        public async Task 版0のはずが進んでいれば送らない()
        {
            _h.SetCustomers(CustomerRecord(5, "A", null, 0));
            _h.Fake.Override(e => e.Is("get_data"), _ => FakeDeskNets.Ok(new JsonObject { ["record"] = CustomerRecord(5, "A", null, 2) }), 2);

            //版 0 で読んだ行の更新 (送る前の確かめで今の版 2 を読む)
            var command = Parts.Update("Customer", "$id", 5m, ("Name", "X"));
            command.ExpectedVersion = Parts.Value("$revision", 0m);
            var updated = await _h.Connector.UpdateAsync(command);

            Assert.That(updated.IsUpdated, Is.False);
            Assert.That(_h.Fake.WriteRequests, Is.Empty);
        }

        // ---------------------------------------------------------------- 削除

        [Test]
        public async Task 削除はdelete_dataだけ()
        {
            var results = await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Delete = new() { new ModuleDeleteInfo { ModuleName = "Customer", Id = "5" } } });

            Assert.That(results.Single().ExceptionMessage, Is.Empty);
            var delete = _h.Fake.DataRequests.Single();
            Assert.That(delete.Form, Is.EqualTo(new KeyValuePair<string, string>[] { new("action", "delete_data"), new("app_id", "11"), new("data_id", "5") }));
            Assert.That(_h.Commands.Deletes.Single().Key.Select(e => (e.ColumnName, MockTestUtil.KeyText(e.Value))), Is.EqualTo(new[] { ("$id", "5") }));
        }

        [Test]
        public async Task 削除のngで行が無ければ何もせず行があればngのメッセージ()
        {
            _h.Fake.Override(e => e.Is("delete_data"), _ => FakeDeskNets.Ng("51", "削除できません。"), 2);
            await _h.Connector.DeleteAsync(Parts.Delete("Customer", 5m));
            Assert.That(_h.Fake.DataRequests.Select(r => r.Action), Is.EqualTo(new[] { "delete_data", "get_data", "list_data" }));

            _h.SetCustomers(CustomerRecord(5, "A"));
            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.DeleteAsync(Parts.Delete("Customer", 5m)))!;
            Assert.That(e.Message, Does.Contain("削除できません。"));
        }

        [Test]
        public async Task 楽観ロックつきのモジュールの削除も版を確かめずにキーだけで消す()
        {
            //本体は削除にキーだけを渡す (版・ほかの条件は来ない)。古い版で読んだ行でも削除は送られる
            _h.SetCustomers(CustomerRecord(5, "A", null, 3));
            var results = await _h.SubmitAsync(new ModuleSubmitData
            {
                ModuleName = "CustomerLocked",
                Delete = new() { new ModuleDeleteInfo { ModuleName = "CustomerLocked", Id = "5", OptimisticLockingFieldData = new OptimisticLockingFieldData { Value = Codeer.LowCode.Blazor.Repository.MultiTypeValue.Create(2) } } },
            });

            Assert.That(results.Single().ExceptionMessage, Is.Empty);
            Assert.That(_h.Commands.Deletes.Single().Key.Select(e => e.ColumnName), Is.EqualTo(new[] { "$id" }));
            Assert.That(_h.Fake.WriteRequests.Single().Action, Is.EqualTo("delete_data"));
        }

        [Test]
        public async Task 論理削除は条件に合う行を数えてから更新する()
        {
            _h.SetCustomers(CustomerRecord(5, "A"));

            var results = await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "CustomerSoft", Delete = new() { new ModuleDeleteInfo { ModuleName = "CustomerSoft", Id = "5" } } });

            Assert.That(results.Single().ExceptionMessage, Is.Empty);
            var write = _h.Fake.WriteRequests.Single();
            Assert.That(write.Action, Is.EqualTo("update_data"));
            Assert.That(Values(write), Is.EquivalentTo(new Dictionary<string, string> { ["{{revision}}"] = "0", ["{{Deleted}}"] = "1" }));
        }

        [Test]
        public async Task 論理削除済みの行の論理削除は送らずに失敗()
        {
            _h.SetCustomers(CustomerRecord(5, "A", null, 1, ("Deleted", "1")));

            var results = await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "CustomerSoft", Delete = new() { new ModuleDeleteInfo { ModuleName = "CustomerSoft", Id = "5" } } });

            Assert.That(results.Single().ExceptionMessage, Is.EqualTo("Update failed"));
            Assert.That(_h.Fake.WriteRequests, Is.Empty);
        }

        // ---------------------------------------------------------------- 表部品 (ListField の DbColumn + 行モジュールの JsonField)

        static JsonObject OrderRecord(long id)
            => FakeDeskNets.Record(TestApps.IdKey, id, 4,
                ("OrderNo", "S-1"),
                ("Lines", JsonNode.Parse("""
                    {"child_records":{"item":[
                      {"表部品のデータID":{"val":"17"},"Product":{"val":"椅子"},"Qty":{"val":"3"},"ShipDate":{"val":"2026-04-10"},"Amount":{"val":"300"}},
                      {"表部品のデータID":{"val":"18"},"Product":{"val":"机"},"Qty":{"val":""},"ShipDate":{"val":""},"Amount":{"val":""}}
                    ]}}
                    """)));

        async Task<ModuleData> ReadOrderAsync()
            => (await _h.IO.GetListAsync(new SearchCondition("Order") { Condition = Value("Id.Value", MatchComparison.Equal, "1") }, 0)).Items.Single();

        [Test]
        public async Task 表部品は行モジュールの一覧で読み行のデータIDをJSONに持つ()
        {
            _h.Fake.Records[TestApps.OrderApp] = new() { OrderRecord(1) };

            var lines = Field<ListFieldData>(await ReadOrderAsync(), "Lines")!.Children;

            Assert.That(lines, Has.Count.EqualTo(2));
            Assert.That(Field<TextFieldData>(lines[0], "Product")!.Value, Is.EqualTo("椅子"));
            Assert.That(Field<NumberFieldData>(lines[0], "Qty")!.Value, Is.EqualTo(3m));
            Assert.That(Field<DateFieldData>(lines[0], "ShipDate")!.Value, Is.EqualTo(new DateOnly(2026, 4, 10)));
            Assert.That(Field<TextFieldData>(lines[0], "Amount")!.Value, Is.EqualTo("300"));
            Assert.That(Field<NumberFieldData>(lines[1], "Qty")?.Value, Is.Null);
            Assert.That(JsonNode.Parse(Field<JsonFieldData>(lines[0], "Json")!.Value!)!["$id"]!.GetValue<string>(), Is.EqualTo("17"));
            Assert.That(_h.Fake.DataRequests.Count(e => e.App == TestApps.OrderApp), Is.EqualTo(1));
        }

        [Test]
        public async Task 表部品の更新は残す行のデータIDと新しい行を送り読み取り専用の項目は送らない()
        {
            _h.Fake.Records[TestApps.OrderApp] = new() { OrderRecord(1) };
            var order = await ReadOrderAsync();
            var items = Field<ListFieldData>(order, "Lines")!;
            Field<NumberFieldData>(items.Children[0], "Qty")!.Value = 4;
            items.Children.RemoveAt(1);
            var added = new ModuleData { Name = "OrderLine" };
            added.Fields["Product"] = new TextFieldData { Value = "棚" };
            added.Fields["Qty"] = new NumberFieldData { Value = 2 };
            added.Fields["ShipDate"] = new DateFieldData { Value = new DateOnly(2026, 5, 1) };
            items.Children.Add(added);

            var update = new ModuleData { Name = "Order" };
            update.Fields["Id"] = new IdFieldData { Value = "1" };
            update.Fields["Lines"] = items;
            _h.Fake.ClearRequests();
            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Order", Id = "1", Update = new() { update } })).Single();

            Assert.That(result.ExceptionMessage, Is.Empty);
            var write = _h.Fake.WriteRequests.Single();
            var rows = JsonNode.Parse(write.Param("{{Lines}}")!)!.AsArray();
            Assert.That(rows, Has.Count.EqualTo(2));
            //残す行は行のデータ ID の部品のキーつき。自動計算 (Amount)・添付 (Doc) は送らない。値は文字
            static Dictionary<string, string> Row(JsonNode? row) => row!.AsObject().ToDictionary(e => e.Key, e => e.Value!.GetValue<string>());
            Assert.That(Row(rows[0]), Is.EquivalentTo(new Dictionary<string, string> { ["表部品のデータID"] = "17", ["Product"] = "椅子", ["Qty"] = "4", ["ShipDate"] = "2026-04-10" }));
            Assert.That(Row(rows[1]), Is.EquivalentTo(new Dictionary<string, string> { ["Product"] = "棚", ["Qty"] = "2", ["ShipDate"] = "2026-05-01" }));
        }

        // ---------------------------------------------------------------- 添付

        static string Addition(string name, string text) => new JsonObject
        {
            ["name"] = name,
            ["contentType"] = "text/plain",
            ["base64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
        }.ToJsonString();

        [Test]
        public async Task 作成の添付はmultipartのファイルで送る()
        {
            var add = new ModuleData { Name = "Customer" };
            add.Fields["Name"] = new TextFieldData { Value = "A" };
            add.Fields["Files"] = new TestAttachmentsFieldData { Value = $"[{Addition("メモ.txt", "abc")},{Addition("b.txt", "de")},{{\"id\":\"9\",\"deleted\":true}}]" };

            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Add = new() { add } })).Single();

            Assert.That(result.ExceptionMessage, Is.Empty);
            var write = _h.Fake.WriteRequests.Single();
            Assert.That(write.IsMultipart, Is.True);
            Assert.That(write.Param("{{Name}}"), Is.EqualTo("A"));
            //2 つ目も同じ名前 (実機は {{key#2}} を部品が無いとして断る)。作成では消す指定は見ない
            Assert.That(write.Files.Select(e => (e.Name, e.FileName, e.ContentType, Encoding.UTF8.GetString(e.Content))),
                Is.EqualTo(new[] { ("{{Files}}", "メモ.txt", "text/plain", "abc"), ("{{Files}}", "b.txt", "text/plain", "de") }));
            //Content-Disposition が先 (Content-Type が先だと実機は本文なしの HTTP 409)
            Assert.That(write.Files.Select(e => e.HeaderNames.Take(2)), Has.All.EqualTo(new[] { "Content-Disposition", "Content-Type" }));
            Assert.That(write.Form.Any(e => e.Key.Contains("del_attachment_id")), Is.False);
        }

        [Test]
        public async Task 更新の添付の削除は今のレコードにあるIDだけ送る()
        {
            _h.SetCustomers(CustomerRecord(5, "A", null, 1,
                ("Files", JsonNode.Parse("""{"attach":{"item":[{"id":"900","attachdisp":"a.pdf","mimetype":"application/pdf","size":"1"},{"id":"901","attachdisp":"b.pdf","mimetype":"application/pdf","size":"2"}]}}"""))));
            var update = new ModuleData { Name = "Customer" };
            update.Fields["Id"] = new IdFieldData { Value = "5" };
            update.Fields["Files"] = new TestAttachmentsFieldData { Value = $"[{{\"id\":\"901\",\"deleted\":true}},{{\"id\":\"999\",\"deleted\":true}},{{\"id\":\"900\",\"deleted\":true}},{Addition("c.txt", "x")}]" };

            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Id = "5", Update = new() { update } })).Single();

            Assert.That(result.ExceptionMessage, Is.Empty);
            var write = _h.Fake.WriteRequests.Single();
            Assert.That(write.Form.Where(e => e.Key.Contains("del_attachment_id")), Is.EqualTo(new KeyValuePair<string, string>[]
            {
                new("{{Files}}.del_attachment_id", "901"), new("{{Files}}.del_attachment_id", "900"),
            }));
            Assert.That(write.Files.Single().Name, Is.EqualTo("{{Files}}"));
        }

        [Test]
        public async Task 添付の値の形の誤りは送らずエラー()
        {
            var add = new ModuleData { Name = "Customer" };
            add.Fields["Files"] = new TestAttachmentsFieldData { Value = """[{"name":"a.txt","base64":"!!"}]""" };
            var result = (await _h.SubmitAsync(new ModuleSubmitData { ModuleName = "Customer", Add = new() { add } })).Single();
            Assert.That(result.ExceptionMessage, Is.Not.Empty);
            Assert.That(_h.Fake.WriteRequests, Is.Empty);
        }

        // ---------------------------------------------------------------- 添付のダウンロード

        void SetCustomerWithFile(string url)
            => _h.SetCustomers(CustomerRecord(5, "A", null, 1,
                ("Files", new JsonObject { ["attach"] = new JsonObject { ["item"] = new JsonArray(new JsonObject
                {
                    ["id"] = "900", ["attachdisp"] = "見積.pdf", ["mimetype"] = "application/pdf", ["size"] = "3", ["url"] = url,
                }) } })));

        [Test]
        public async Task 添付は権限つきで読んだ値のIDで応答のURLをUrlのディレクトリに付け替えて読む()
        {
            SetCustomerWithFile("https://other.example.com/x/zdownload.cgi?cmd=get&id=900");
            _h.Fake.Downloads["/cgi-bin/dneo/zdownload.cgi?cmd=get&id=900"] = new byte[] { 1, 2, 3 };

            var file = await DeskNetsAttachments.GetAttachmentAsync(_h.Accessor, _h.IO, _h.Design, "Customer", "5", "Files", "900");

            Assert.That(file, Is.Not.Null);
            Assert.That((file!.FileName, file.Content), Is.EqualTo(("見積.pdf", new byte[] { 1, 2, 3 })));
            var get = _h.Fake.Requests.Single(e => e.Method == HttpMethod.Get);
            Assert.That(get.Url, Is.EqualTo("https://example.com/cgi-bin/dneo/zdownload.cgi?cmd=get&id=900"));
            Assert.That(get.Header("X-Desknets-Auth"), Is.EqualTo(TestConnections.AccessKey));
        }

        [TestCase("Customer", "5", "Files", "901")]
        [TestCase("Customer", "6", "Files", "900")]
        [TestCase("Customer", "5", "Name", "900")]
        [TestCase("Region", "5", "Files", "900")]
        [TestCase("Nothing", "5", "Files", "900")]
        [TestCase("Customer", "5", "Files", "../900")]
        [TestCase("Customer", "5", "Files", "")]
        public async Task 添付の読み出しは満たせなければnull(string module, string id, string field, string attachmentId)
        {
            SetCustomerWithFile("https://example.com/cgi-bin/dneo/zdownload.cgi?id=900");
            _h.Fake.Downloads["/cgi-bin/dneo/zdownload.cgi?id=900"] = new byte[] { 1 };

            Assert.That(await DeskNetsAttachments.GetAttachmentAsync(_h.Accessor, _h.IO, _h.Design, module, id, field, attachmentId), Is.Null);
            Assert.That(_h.Fake.Requests.Where(e => e.Method == HttpMethod.Get), Is.Empty);
        }

        [Test]
        public async Task 添付のダウンロードのngはnull()
        {
            SetCustomerWithFile("https://example.com/cgi-bin/dneo/zdownload.cgi?id=900");
            _h.Fake.Override(e => e.Method == HttpMethod.Get, _ => FakeDeskNets.Ng("61", "権限がありません。"));
            Assert.That(await DeskNetsAttachments.GetAttachmentAsync(_h.Accessor, _h.IO, _h.Design, "Customer", "5", "Files", "900"), Is.Null);
        }

        [Test]
        public void ダウンロードのURLはUrlのディレクトリから出なければ付け替える()
        {
            var connection = TestConnections.Create(_h.Fake);
            Assert.That(connection.ToDownloadUrl("https://evil.example.net/a/b/file.cgi?x=1")!.AbsoluteUri, Is.EqualTo("https://example.com/cgi-bin/dneo/file.cgi?x=1"));
            Assert.That(connection.ToDownloadUrl("https://example.com/cgi-bin/dneo/"), Is.Null);
            Assert.That(connection.ToDownloadUrl("relative/file.cgi"), Is.Null);
        }

        [Test]
        public async Task Parameterのダウンロードはクエリの項目を順にデコードしてフォームに移す()
        {
            var connection = TestConnections.Create(_h.Fake, extra: ";AccessKeyIn=Parameter");
            _h.Fake.Downloads["/cgi-bin/dneo/f.cgi?action=download_data_file&name=a%20b&q=c%20d&flag=&id=1&id=2"] = new byte[] { 1 };
            Assert.That(await connection.DownloadAsync(new Uri("https://example.com/cgi-bin/dneo/f.cgi?action=download_data_file&name=a%20b&q=c+d&flag&id=1&id=2")), Is.EqualTo(new byte[] { 1 }));
            var request = _h.Fake.Requests.Last();
            Assert.That(request.Url, Is.EqualTo("https://example.com/cgi-bin/dneo/f.cgi"));
            Assert.That(request.Form.Select(e => (e.Key, e.Value)), Is.EqualTo(new[]
            {
                ("action", "download_data_file"), ("name", "a b"), ("q", "c d"), ("flag", ""), ("id", "1"), ("id", "2"), ("access_key", "fake-access-key"),
            }));
        }

        [Test]
        public async Task ParameterならダウンロードはアクセスキーをフォームでPOSTしURLとヘッダーに書かない()
        {
            var connection = TestConnections.Create(_h.Fake, extra: ";AccessKeyIn=Parameter");
            _h.Fake.Downloads["/cgi-bin/dneo/f.cgi?id=1"] = new byte[] { 7 };
            Assert.That(await connection.DownloadAsync(new Uri("https://example.com/cgi-bin/dneo/f.cgi?id=1")), Is.EqualTo(new byte[] { 7 }));
            var request = _h.Fake.Requests.Last();
            Assert.That(request.Method, Is.EqualTo(HttpMethod.Post));
            Assert.That(request.Url, Is.EqualTo("https://example.com/cgi-bin/dneo/f.cgi"), "クエリはフォームに移す");
            Assert.That(request.Param("id"), Is.EqualTo("1"));
            Assert.That(request.Param("access_key"), Is.EqualTo("fake-access-key"));
            Assert.That(request.Header("X-Desknets-Auth"), Is.Null);
        }
    }
}
