using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>表の定義 (get_app の解釈) と定義のファイル。</summary>
    [SetUICulture("en-US")]
    public class DefinitionTest
    {
        static DeskNetsTableDefinition Parse(string json, List<string> warnings, DeskNetsFieldKey fieldKey = DeskNetsFieldKey.Name)
        {
            using var doc = JsonDocument.Parse(json);
            return DeskNetsTableDefinition.ParseApp("T", fieldKey, doc.RootElement, warnings);
        }

        [Test]
        public void 部品の種類で列の種類と読み取り専用を決める()
        {
            var warnings = new List<string>();
            var t = Parse(TestApps.Customer, warnings);

            Assert.That(t.IdKey, Is.EqualTo(TestApps.IdKey));
            Assert.That(t.Columns.Take(2).Select(e => e.Name), Is.EqualTo(new[] { "$id", "$revision" }));
            (DeskNetsColumnKind, bool) Of(string name) { var c = t.FindColumn(name)!; return (c.Kind, c.IsReadOnly); }
            Assert.That(Of("Name"), Is.EqualTo((DeskNetsColumnKind.String, false)));
            Assert.That(Of("Credit"), Is.EqualTo((DeskNetsColumnKind.Number, false)));
            Assert.That(Of("StartDate"), Is.EqualTo((DeskNetsColumnKind.Date, false)));
            Assert.That(Of("OpenTime"), Is.EqualTo((DeskNetsColumnKind.Time, false)));
            Assert.That(Of("LastContact"), Is.EqualTo((DeskNetsColumnKind.DateTime, false)));
            Assert.That(Of("Tags"), Is.EqualTo((DeskNetsColumnKind.Choices, false)));
            Assert.That(Of("Owner"), Is.EqualTo((DeskNetsColumnKind.Entities, false)));
            Assert.That(Of("Depts"), Is.EqualTo((DeskNetsColumnKind.Entities, false)));
            Assert.That(Of("Files"), Is.EqualTo((DeskNetsColumnKind.Files, false)));
            Assert.That(Of("Total"), Is.EqualTo((DeskNetsColumnKind.String, true)));
            Assert.That(Of("登録者"), Is.EqualTo((DeskNetsColumnKind.Entities, true)));
            Assert.That(Of("RefName"), Is.EqualTo((DeskNetsColumnKind.String, true)));
            Assert.That(Of("Fixed"), Is.EqualTo((DeskNetsColumnKind.String, true)));
            Assert.That(t.FindColumn("Rank")!.Options, Is.EqualTo(new[] { "A", "B", "C" }));
            Assert.That(t.FindColumn("OpenTime")!.TimeUnit, Is.EqualTo(5));
            Assert.That(warnings, Is.Empty);
        }

        [Test]
        public void 表部品は行の部品を子に持ち表の中の添付は読み取り専用()
        {
            var t = Parse(TestApps.Order, new());
            var lines = t.FindColumn("Lines")!;
            Assert.That((lines.Kind, lines.IsReadOnly, lines.RowIdKey), Is.EqualTo((DeskNetsColumnKind.Rows, false, "表部品のデータID")));
            Assert.That(lines.Children!.Select(e => e.Name), Is.EqualTo(new[] { "Product", "Qty", "ShipDate", "Amount", "Doc" }));
            Assert.That(lines.FindChild("Doc")!.IsReadOnly, Is.True);
            Assert.That(lines.FindChild("Amount")!.IsReadOnly, Is.True);
        }

        [Test]
        public void パラメーターの名前に書けないキーの部品は読み取り専用にして警告する()
        {
            var warnings = new List<string>();
            var t = Parse("""
                {"fields":{"item":[
                  {"id":"1","name":"ID","type":"id","system":"on","readonly":"on","is_ref":"off"},
                  {"id":"2","name":"No","type":"textbox","system":"off","readonly":"off","is_ref":"off"},
                  {"id":"3","name":"No#2","type":"textbox","system":"off","readonly":"off","is_ref":"off"},
                  {"id":"4","name":"a}}b","type":"number","system":"off","readonly":"off","is_ref":"off"}
                ]}}
                """, warnings);
            Assert.That(t.FindColumn("No")!.IsReadOnly, Is.False);
            Assert.That(t.FindColumn("No#2")!.IsReadOnly, Is.True);
            Assert.That(t.FindColumn("a}}b")!.IsReadOnly, Is.True);
            Assert.That(warnings, Has.Count.EqualTo(2));
        }

        [Test]
        public void 行のデータIDの部品に参照部品を選ばない()
        {
            var t = Parse("""
                {"fields":{"item":[
                  {"id":"1","name":"ID","type":"id","system":"on","readonly":"on","is_ref":"off"},
                  {"id":"2","name":"Lines","type":"input_list","system":"off","readonly":"off","is_ref":"off","child":{"list":{"item":[
                    {"id":"3","name":"他アプリID","type":"id","system":"on","readonly":"on","is_ref":"on"},
                    {"id":"4","name":"表部品のデータID","type":"id","system":"on","readonly":"on","is_ref":"off"},
                    {"id":"5","name":"Qty","type":"number","system":"off","readonly":"off","is_ref":"off"}
                  ]}}}
                ]}}
                """, new());
            var lines = t.FindColumn("Lines")!;
            Assert.That(lines.RowIdKey, Is.EqualTo("表部品のデータID"));
            Assert.That(lines.FindChild("他アプリID")!.IsReadOnly, Is.True);
        }

        [Test]
        public void 列にできない部品は警告して外す()
        {
            var warnings = new List<string>();
            var t = Parse("""
                { "fields": { "item": [
                  { "id": "1", "name": "ID", "type": "id", "system": "on" },
                  { "id": "2", "name": "A", "type": "textbox" },
                  { "id": "3", "name": "A", "type": "number" },
                  { "id": "4", "name": "a.b", "type": "textbox" },
                  { "id": "5", "name": "Map", "type": "geo" },
                  { "id": "6", "name": "Rows", "type": "input_list", "child": { "list": { "item": [
                    { "id": "61", "name": "X", "type": "textbox" },
                    { "id": "62", "name": "Inner", "type": "input_list" }
                  ] } } }
                ] } }
                """, warnings);

            Assert.That(t.Columns.Select(e => e.Name), Is.EqualTo(new[] { "$id", "$revision", "Map", "Rows" }));
            Assert.That(t.FindColumn("Map")!.IsReadOnly, Is.True);
            //行のデータ ID の部品が無い表部品は読むだけ
            Assert.That(t.FindColumn("Rows")!.IsReadOnly, Is.True);
            Assert.That(t.FindColumn("Rows")!.Children!.Select(e => e.Name), Is.EqualTo(new[] { "X" }));
            Assert.That(warnings, Has.Count.EqualTo(6));
            Assert.That(warnings, Has.Some.Contains("unknown type 'geo'"));
            Assert.That(warnings, Has.Some.Contains("inside a table part"));
        }

        [Test]
        public void データIDの部品が無ければエラー()
        {
            Assert.That(() => Parse("""{ "fields": { "item": [ { "id": "2", "name": "A", "type": "textbox" } ] } }""", new()),
                Throws.InstanceOf<DeskNetsException>().With.Message.Contains("data ID part"));
        }

        [Test]
        public void 部品識別子のアプリは識別子の無い部品を外して警告しデータIDに識別子が無ければエラー()
        {
            var warnings = new List<string>();
            var t = Parse(TestApps.Task, warnings, DeskNetsFieldKey.Alias);
            Assert.That(t.Columns.Select(e => e.Name), Is.EqualTo(new[] { "$id", "$revision", "title" }));
            Assert.That(t.IdKey, Is.EqualTo("data_id"));
            //システムの部品 (登録日時) は警告しない
            Assert.That(warnings, Is.EqualTo(new[] { "The part 'メモ' of table 'T' is skipped: it has no identifier (an app read by identifier returns only parts that have one)." }));

            Assert.That(() => Parse(TestApps.Region, new(), DeskNetsFieldKey.Alias), Throws.InstanceOf<DeskNetsException>().With.Message.Contains("identifier"));
        }

        [Test]
        public void 部品識別子のアプリは表部品の中の識別子の無い部品も外して警告する()
        {
            var json = """
                { "fields": { "item": [
                  { "id": "1", "name": "データID", "field_alias": "data_id", "type": "id", "system": "on" },
                  { "id": "2", "name": "明細", "field_alias": "lines", "type": "input_list", "child": { "list": { "item": [
                    { "id": "21", "name": "表部品のデータID", "field_alias": "data_id", "type": "id", "system": "on" },
                    { "id": "22", "name": "品名", "field_alias": "item", "type": "textbox" },
                    { "id": "23", "name": "備考", "type": "textbox" }
                  ] } } }
                ] } }
                """;
            var warnings = new List<string>();
            var t = Parse(json, warnings, DeskNetsFieldKey.Alias);
            Assert.That(t.FindColumn("lines")!.Children!.Select(e => e.Name), Is.EqualTo(new[] { "item" }));
            Assert.That(warnings, Has.Count.EqualTo(1));
            Assert.That(warnings[0], Does.Contain("'備考'").And.Contain("'lines'").And.Contain("no identifier"));
        }

        [Test]
        public void 部品識別子のアプリのfieldsは識別子で書き版だけfield_nameで書く()
        {
            Assert.That(DeskNetsConnection.FieldsJson(DeskNetsFieldKey.Alias, new[] { "data_id", "code", DeskNetsTableDefinition.RevisionColumn }),
                Is.EqualTo("""[{"field_alias":"data_id"},{"field_alias":"code"},{"field_name":"revision"}]"""));
        }

        [Test]
        public void 部品IDはキーから引き重なるキーは入れない()
        {
            using var doc = JsonDocument.Parse("""{ "fields": { "item": [ { "id": "1", "name": "A" }, { "id": "2", "name": "B" }, { "id": "3", "name": "B" } ] } }""");
            Assert.That(DeskNetsTableDefinition.ParseFieldIds(DeskNetsFieldKey.Name, doc.RootElement), Is.EquivalentTo(new Dictionary<string, string> { ["A"] = "1" }));
        }

        // ---------------------------------------------------------------- 定義のファイル

        string _dir = null!;

        [SetUp]
        public void SetUp() => _dir = Path.Combine(Path.GetTempPath(), "DeskNetsTest_" + Guid.NewGuid().ToString("N"));

        [TearDown]
        public void TearDown()
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
        }

        [Test]
        public async Task 定義のファイルを書いて読み一覧は表の定義をファイルから取る()
        {
            using (var fake = new FakeDeskNets())
            {
                TestApps.AddApps(fake);
                var warnings = await DeskNetsMetadataFile.UpdateAsync(TestConnections.Create(fake), _dir);
                //Tasks (部品識別子のアプリ) の識別子の無いメモだけ警告
                Assert.That(warnings, Has.Count.EqualTo(1).And.All.Contains("'メモ' of table 'Tasks'"));
                Assert.That(fake.Requests.Count(e => e.Is("get_app")), Is.EqualTo(4));
            }
            var file = Directory.GetFiles(_dir, "desknets.DN.metadata.json", SearchOption.AllDirectories).Single();
            var json = JsonNode.Parse(File.ReadAllText(file))!;
            var customer = json["Tables"]!.AsArray().Single(e => e!["Name"]!.GetValue<string>() == "Customer")!;
            Assert.That((customer["FieldKey"]!.GetValue<string>(), customer["IdKey"]!.GetValue<string>()), Is.EqualTo(("Name", TestApps.IdKey)));
            Assert.That(customer["Columns"]![0]!["Name"]!.GetValue<string>(), Is.EqualTo("$id"));
            Assert.That(customer["Columns"]!.AsArray().Single(e => e!["Name"]!.GetValue<string>() == "Rank")!["Kind"]!.GetValue<string>(), Is.EqualTo("String"));

            using var h = new DeskNetsHarness(metadataFile: DeskNetsMetadataFile.FromProject(_dir));
            //今の get_app には Name などが無い (定義をここから作るなら Name の列が無くてエラーになる)
            h.Fake.Apps[TestApps.CustomerApp] = TestApps.Parse(TestApps.Region);
            h.SetCustomers(DeskNetsHarness.CustomerRecord(1, "A"));
            var rows = (await h.IO.GetListAsync(new SearchCondition("Customer"), 0)).Items;
            Assert.That(((Codeer.LowCode.Blazor.Repository.Data.TextFieldData)rows.Single().Fields["Name"]).Value, Is.EqualTo("A"));
            //部品 ID (並びの sort_field_id) はファイルに持たないので get_app から読む
            Assert.That(h.Fake.Lists(TestApps.CustomerApp).Single().Param("sort_field_id"), Is.EqualTo("201"));
        }

        [Test]
        public async Task 定義のファイルに無い表はどこを直すかを言うエラー()
        {
            Directory.CreateDirectory(_dir);
            using (var fake = new FakeDeskNets())
            {
                TestApps.AddApps(fake);
                fake.Apps.Remove(TestApps.OrderApp);
                //どれかが読めなければファイルを書かない
                Assert.That(() => DeskNetsMetadataFile.UpdateAsync(TestConnections.Create(fake), _dir), Throws.InstanceOf<DeskNetsException>());
            }
            Assert.That(Directory.GetFiles(_dir, "*.json", SearchOption.AllDirectories), Is.Empty);

            using var h = new DeskNetsHarness(metadataFile: DeskNetsMetadataFile.FromProject(_dir));
            var e = DeskNetsHarness.FindDeskNetsException(Assert.CatchAsync(() => h.IO.GetListAsync(new SearchCondition("Customer"), 0)))!;
            Assert.That(e.Message, Does.Contain("metadata").And.Contain("Customer"));
            await Task.CompletedTask;
        }
    }
}
