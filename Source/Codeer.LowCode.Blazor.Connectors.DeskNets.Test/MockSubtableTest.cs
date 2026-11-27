using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Globalization;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// 表部品 (受注の明細・商品の価格履歴) = ListField の DbColumn + 行モジュールの JsonField。読む・行を直す・足す・消す・並べ替える・全部消す・親と一緒に作る。
    /// 送らない項目 (自動計算・表の中の添付) は残る。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockSubtableTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        async Task<ModuleData> ReadAsync(string module, long id)
            => (await _h.IO.GetListAsync(new SearchCondition(module) { Condition = Match("Id.Value", MatchComparison.Equal, id.ToString(CultureInfo.InvariantCulture)) }, 0)).Items.Single();

        //行が無い表部品は列が null で、本体は null の列のフィールドのデータを作らない
        static ListFieldData Lines(ModuleData data, string field = "Lines") => Field<ListFieldData>(data, field) ?? new ListFieldData();

        static string? RowId(ModuleData line) => JsonNode.Parse(Field<JsonFieldData>(line, "Json")!.Value!)!["$id"]?.GetValue<string>();

        async Task<ModuleSubmitResult> SaveAsync(string module, long id, string field, ListFieldData lines)
        {
            _h.Mock.ClearRequests();
            return (await _h.SubmitAsync(Update(module, id.ToString(CultureInfo.InvariantCulture), (field, lines)))).Single();
        }

        static ModuleData NewLine(string product, decimal? quantity, decimal? price)
        {
            var line = new ModuleData { Name = "OrderLine" };
            line.Fields["Product"] = new TextFieldData { Value = product };
            line.Fields["Quantity"] = new NumberFieldData { Value = quantity };
            line.Fields["UnitPrice"] = new NumberFieldData { Value = price };
            return line;
        }

        static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        JsonObject Order(long id) => _h.Record(MockHarness.OrderApp, id)!;

        static List<string> RowIds(JsonObject record, string key = "明細", string idKey = "表部品のデータID") => record.Rows(key).Select(e => e.Val(idKey)!).ToList();

        // ---------------------------------------------------------------- 読む

        [Test]
        public async Task 表部品の行を詳細でも一覧でも読む()
        {
            var detail = Lines(await ReadAsync("Order", 3)).Children;
            var list = Lines((await _h.IO.GetListAsync(new SearchCondition("Order") { Condition = Match("OrderNo.Value", MatchComparison.Equal, "O-2026-0003") }, 0)).Items.Single()).Children;

            var rows = Order(3).Rows("明細");
            foreach (var lines in new[] { detail, list })
            {
                Assert.That(lines.Select(RowId), Is.EqualTo(RowIds(Order(3))));
                Assert.That(lines.Select(e => Text(e, "Product")), Is.EqualTo(rows.Select(e => e.Val("商品コード"))));
                Assert.That(lines.Select(e => Field<NumberFieldData>(e, "Quantity")!.Value), Is.EqualTo(new decimal?[] { 3, 6, 9 }));
                Assert.That(lines.Select(e => Text(e, "Amount")), Is.EqualTo(new[] { "1050", "228000", "142200" }));
            }
            //行の添付は行の JSON に入る (読むだけ)
            var withFile = JsonNode.Parse(Field<JsonFieldData>(Lines(await ReadAsync("Order", 1)).Children[0], "Json")!.Value!)!;
            Assert.That(withFile["添付"]![0]!["name"]!.GetValue<string>(), Is.EqualTo("仕様書.txt"));
            Assert.That(withFile["添付"]![0]!.AsObject().ContainsKey("url"), Is.False);
        }

        [Test]
        public async Task 部品識別子のアプリの表部品()
        {
            var prices = Lines(await ReadAsync("Product", 1), "Prices").Children;

            Assert.That(prices.Select(e => (Field<DateFieldData>(e, "AppliedOn")!.Value, Field<NumberFieldData>(e, "Price")!.Value, Text(e, "Note"))),
                Is.EqualTo(new (DateOnly?, decimal?, string?)[] { (new DateOnly(2025, 4, 1), 432m, "改定前"), (new DateOnly(2026, 4, 1), 480m, "現行") }));
            Assert.That(prices.Select(RowId), Is.EqualTo(RowIds(_h.Record(MockHarness.ProductApp, 1)!, "price_history", "data_id")));

            var line = new ModuleData { Name = "PriceLine" };
            line.Fields["AppliedOn"] = new DateFieldData { Value = new DateOnly(2027, 4, 1) };
            line.Fields["Price"] = new NumberFieldData { Value = 500.5m };
            line.Fields["Note"] = new TextFieldData { Value = "改定\n予定" };
            var lines = Lines(await ReadAsync("Product", 1), "Prices");
            lines.Children.Add(line);
            AssertSucceeded(await SaveAsync("Product", 1, "Prices", lines));

            var rows = _h.Record(MockHarness.ProductApp, 1)!.Rows("price_history");
            Assert.That(rows.Select(e => (e.Val("applied_on"), e.Val("price"), e.Val("note"))),
                Is.EqualTo(new (string?, string?, string?)[] { ("2025-04-01", "432", "改定前"), ("2026-04-01", "480", "現行"), ("2027-04-01", "500.5", "改定\n予定") }));
        }

        // ---------------------------------------------------------------- 書く

        [Test]
        public async Task 行を直すと行IDはそのままで送らない項目は残る()
        {
            var lines = Lines(await ReadAsync("Order", 1));
            var ids = RowIds(Order(1));
            Field<NumberFieldData>(lines.Children[0], "Quantity")!.Value = 10;

            AssertSucceeded(await SaveAsync("Order", 1, "Lines", lines));

            var row = Order(1).Rows("明細").Single();
            Assert.That(RowIds(Order(1)), Is.EqualTo(ids));
            Assert.That((row.Val("数量"), row.Val("金額")), Is.EqualTo(("10", "4800")));
            Assert.That(Order(1).Val("合計金額"), Is.EqualTo("4800"));
            //行の添付は送らないので残る
            Assert.That(row.Files("添付").Select(e => e.Name), Is.EqualTo(new[] { "仕様書.txt" }));
            var sent = _h.Requests("update_data").Single().Parameters.Select(e => e.Key).ToList();
            Assert.That(sent, Has.None.Contains("金額").And.None.Contains("添付"));
            //読み直しても同じ
            var reread = Lines(await ReadAsync("Order", 1)).Children.Single();
            Assert.That((Field<NumberFieldData>(reread, "Quantity")!.Value, Text(reread, "Amount")), Is.EqualTo(((decimal?)10m, "4800")));
        }

        [Test]
        public async Task 行を足す()
        {
            var lines = Lines(await ReadAsync("Order", 1));
            var ids = RowIds(Order(1));
            lines.Children.Add(NewLine("P-004", 2, 1200));

            AssertSucceeded(await SaveAsync("Order", 1, "Lines", lines));

            var rows = Order(1).Rows("明細");
            Assert.That(rows, Has.Count.EqualTo(2));
            Assert.That(RowIds(Order(1))[0], Is.EqualTo(ids[0]));
            Assert.That((rows[1].Val("商品コード"), rows[1].Val("金額")), Is.EqualTo(("P-004", "2400")));
            Assert.That(Order(1).Val("合計金額"), Is.EqualTo("2880"));
            var reread = Lines(await ReadAsync("Order", 1)).Children;
            Assert.That(RowId(reread[1]), Is.EqualTo(RowIds(Order(1))[1]));
        }

        [Test]
        public async Task 空の項目のある行を足す()
        {
            var lines = Lines(await ReadAsync("Order", 7));
            lines.Children.Add(NewLine("数量なし", null, null));

            AssertSucceeded(await SaveAsync("Order", 7, "Lines", lines));

            var row = Order(7).Rows("明細")[1];
            Assert.That((row.Val("商品コード"), row.Val("数量"), row.Val("単価")), Is.EqualTo(("数量なし", (string?)null, (string?)null)));
            var reread = Lines(await ReadAsync("Order", 7)).Children[1];
            Assert.That(Field<NumberFieldData>(reread, "Quantity")?.Value, Is.Null);
        }

        [Test]
        public async Task 行を消す()
        {
            var lines = Lines(await ReadAsync("Order", 3));
            var ids = RowIds(Order(3));
            lines.Children.RemoveAt(1);

            AssertSucceeded(await SaveAsync("Order", 3, "Lines", lines));

            Assert.That(RowIds(Order(3)), Is.EqualTo(new[] { ids[0], ids[2] }));
            Assert.That(Order(3).Val("合計金額"), Is.EqualTo((1050 + 142200).ToString(CultureInfo.InvariantCulture)));
        }

        [Test]
        public async Task 行の並びを変える()
        {
            var lines = Lines(await ReadAsync("Order", 3));
            var ids = RowIds(Order(3));
            lines.Children.Reverse();

            AssertSucceeded(await SaveAsync("Order", 3, "Lines", lines));

            Assert.That(RowIds(Order(3)), Is.EqualTo(ids.AsEnumerable().Reverse()));
            Assert.That(Order(3).Rows("明細").Select(e => e.Val("商品コード")), Is.EqualTo(new[] { "P-009", "P-006", "P-003" }));
            Assert.That(Lines(await ReadAsync("Order", 3)).Children.Select(e => Text(e, "Product")), Is.EqualTo(new[] { "P-009", "P-006", "P-003" }));
        }

        [Test]
        public async Task 行を全部消す()
        {
            var lines = Lines(await ReadAsync("Order", 3));
            lines.Children.Clear();

            AssertSucceeded(await SaveAsync("Order", 3, "Lines", lines));

            Assert.That(Order(3).Rows("明細"), Is.Empty);
            Assert.That(Lines(await ReadAsync("Order", 3)).Children, Is.Empty);
        }

        [Test]
        public async Task 表部品を送らない更新では行はそのまま()
        {
            var ids = RowIds(Order(3));

            AssertSucceeded((await _h.SubmitAsync(Update("Order", "3", ("Title", new TextFieldData { Value = "件名だけ" })))).Single());

            Assert.That(RowIds(Order(3)), Is.EqualTo(ids));
            Assert.That(_h.Requests("update_data").Single().Parameters.Select(e => e.Key), Has.None.Contains("明細"));
        }

        [Test]
        public async Task 親と一緒に行を作る()
        {
            var lines = new ListFieldData();
            lines.Children.Add(NewLine("P-008", 3, 280));
            lines.Children.Add(NewLine("P-012", 2, 720));

            var result = (await _h.SubmitAsync(Add("Order", ("OrderNo", new TextFieldData { Value = "O-LINES" }), ("Lines", lines)))).Single();

            AssertSucceeded(result);
            var id = long.Parse(result.DestinationId, CultureInfo.InvariantCulture);
            Assert.That(Order(id).Rows("明細").Select(e => e.Val("商品コード")), Is.EqualTo(new[] { "P-008", "P-012" }));
            Assert.That(Order(id).Val("合計金額"), Is.EqualTo("2280"));
            var reread = Lines(await ReadAsync("Order", id)).Children;
            Assert.That(reread.Select(RowId), Is.EqualTo(RowIds(Order(id))));
        }
    }
}
