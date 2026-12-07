using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using Codeer.LowCode.Blazor.Utils;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.DeskNetsHarness;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>読み出し (本体の ModuleDataIO が渡す読み出しの部品 → AppSuite の list_data / count_data / get_data)。</summary>
    [SetUICulture("en-US")]
    public class ReadTest
    {
        DeskNetsHarness _h = null!;

        [SetUp]
        public void SetUp() => _h = new DeskNetsHarness();

        [TearDown]
        public void TearDown() => _h.Dispose();

        static T? Field<T>(ModuleData data, string name) where T : FieldDataBase
            => data.Fields.TryGetValue(name, out var f) ? f as T : null;

        Task<List<ModuleData>> ReadAsync(string module, MatchConditionBase? condition = null, Action<SearchCondition>? edit = null, int page = 0)
            => ReadPageAsync(module, condition, edit, page).ContinueWith(e => e.Result.Items);

        async Task<Paging<ModuleData>> ReadPageAsync(string module, MatchConditionBase? condition = null, Action<SearchCondition>? edit = null, int page = 0)
        {
            var search = new SearchCondition(module);
            if (condition != null) search.Condition = condition;
            edit?.Invoke(search);
            return await _h.IO.GetListAsync(search, page);
        }

        List<RecordedRequest> CustomerLists => _h.Fake.Lists(TestApps.CustomerApp);

        // ---------------------------------------------------------------- 値の読み方

        [Test]
        public async Task 部品の値を列の種類の値で読む()
        {
            _h.SetCustomers(CustomerRecord(5, "顧客A", "R1", 3,
                ("Note", "複数\n行"),
                ("Rank", "B"),
                ("Credit", "12.50"),
                ("StartDate", "2026-03-04"),
                ("OpenTime", "34200"),
                ("LastContact", "2026-03-04T05:06:07"),
                ("Tags", "VIP\t新規"),
                ("Owner", JsonNode.Parse("""{"users":{"item":[{"id":"3","Name":"太郎"},{"id":"4","Name":"花子"}]}}""")),
                ("Files", JsonNode.Parse("""{"attach":{"item":[{"id":"900","attachdisp":"見積.pdf","mimetype":"application/pdf","size":"1234","url":"https://example.com/cgi-bin/dneo/zdownload.cgi?id=900"}]}}""")),
                ("Total", "99")));

            var row = (await ReadAsync("Customer")).Single();

            Assert.That(Field<IdFieldData>(row, "Id")!.Value, Is.EqualTo("5"));
            Assert.That(Field<TextFieldData>(row, "Name")!.Value, Is.EqualTo("顧客A"));
            Assert.That(Field<TextFieldData>(row, "Note")!.Value, Is.EqualTo("複数\n行"));
            Assert.That(Field<TextFieldData>(row, "Rank")!.Value, Is.EqualTo("B"));
            Assert.That(Field<NumberFieldData>(row, "Credit")!.Value, Is.EqualTo(12.5m));
            Assert.That(Field<DateFieldData>(row, "StartDate")!.Value, Is.EqualTo(new DateOnly(2026, 3, 4)));
            Assert.That(Field<TimeFieldData>(row, "OpenTime")!.Value, Is.EqualTo(new TimeOnly(9, 30)));
            Assert.That(Field<DateTimeFieldData>(row, "LastContact")!.Value, Is.EqualTo(new DateTime(2026, 3, 4, 5, 6, 7)));
            Assert.That(Field<TextFieldData>(row, "Tags")!.Value, Is.EqualTo("""["VIP","新規"]"""));
            Assert.That(Field<TextFieldData>(row, "Owner")!.Value, Is.EqualTo("""[{"id":"3","name":"太郎"},{"id":"4","name":"花子"}]"""));
            //添付: id は文字・size は数値・url は入れない
            Assert.That(Field<TestAttachmentsFieldData>(row, "Files")!.Value, Is.EqualTo("""[{"id":"900","name":"見積.pdf","contentType":"application/pdf","size":1234}]"""));
            Assert.That(Field<TextFieldData>(row, "Total")!.Value, Is.EqualTo("99"));
            Assert.That(Field<LinkFieldData>(row, "Region")!.Value, Is.EqualTo("R1"));
        }

        [Test]
        public async Task 空の値とエラーの付いた部品はnull()
        {
            _h.SetCustomers(CustomerRecord(5, "", null, 1,
                ("Credit", ""),
                ("StartDate", ""),
                ("Tags", ""),
                ("Owner", JsonNode.Parse("""{"users":{"item":[]}}""")),
                ("Total", new JsonObject { ["val"] = "", ["hint"] = "#DIV/0" }),
                ("Note", new JsonObject { ["error"] = "読み取り権限がありません。" })));

            var row = (await ReadAsync("Customer")).Single();

            foreach (var name in new[] { "Name", "Tags", "Owner", "Total", "Note" }) Assert.That(Field<TextFieldData>(row, name)?.Value, Is.Null, name);
            Assert.That(Field<NumberFieldData>(row, "Credit")?.Value, Is.Null);
            Assert.That(Field<DateFieldData>(row, "StartDate")?.Value, Is.Null);
        }

        [Test]
        public void 読めない値は推し量らずエラー()
        {
            _h.SetCustomers(CustomerRecord(5, "A", null, 1, ("Credit", "1,000")));
            var e = FindDeskNetsException(Assert.CatchAsync(() => ReadAsync("Customer")))!;
            Assert.That(e.Message, Does.Contain("Credit").And.Contain("1,000"));
        }

        [Test]
        public async Task 一覧は使う部品だけをfieldsで頼みデータIDと版を読む()
        {
            _h.SetCustomers(CustomerRecord(1, "A"));

            await ReadAsync("CustomerLocked");

            var list = CustomerLists.Single();
            //版は fields に revision と書いて頼む (書かないと実機の list_data は revision を返さない)
            Assert.That(list.Fields, Is.EquivalentTo(new[] { TestApps.IdKey, "Name", "Files", "revision" }));
            Assert.That(list.Param("offset"), Is.EqualTo("0"));
            //版は revision.val で読む
            var row = (await ReadAsync("CustomerLocked")).Single();
            Assert.That(Convert.ToInt64(Field<OptimisticLockingFieldData>(row, SystemFieldNames.OptimisticLocking)!.GetValue()), Is.EqualTo(1));
        }

        [Test]
        public async Task 部品識別子のアプリはfield_aliasで頼み識別子で読む()
        {
            _h.Fake.Records[TestApps.TaskApp] = new()
            {
                new JsonObject { ["data_id"] = FakeDeskNets.Val("8"), ["revision"] = FakeDeskNets.Val("1"), ["title"] = FakeDeskNets.Val("件名1") },
            };

            var row = (await ReadAsync("Task")).Single();

            Assert.That(Field<IdFieldData>(row, "Id")!.Value, Is.EqualTo("8"));
            Assert.That(Field<TextFieldData>(row, "Title")!.Value, Is.EqualTo("件名1"));
            var list = _h.Fake.Lists(TestApps.TaskApp).Single();
            Assert.That(list.Param("fields"), Is.EqualTo("""[{"field_alias":"data_id"},{"field_alias":"title"}]"""));
        }

        // ---------------------------------------------------------------- filter への写し

        [TestCase("Name.Value", MatchComparison.Equal, "A", new[] { "102 = A" })]
        [TestCase("Name.Value", MatchComparison.NotEqual, "A", new[] { "102 != A", "102 is_not_null" })]
        [TestCase("Name.Value", MatchComparison.Like, "bc", new[] { "102 includes bc", "102 is_not_null" })]
        [TestCase("Note.Value", MatchComparison.Like, "bc", new[] { "103 includes bc", "103 is_not_null" })]
        [TestCase("Rank.Value", MatchComparison.Equal, "B", new[] { "104 = B" })]
        [TestCase("Credit.Value", MatchComparison.Equal, 10, new[] { "105 = 10" })]
        [TestCase("Credit.Value", MatchComparison.GreaterThanOrEqual, 10.5, new[] { "105 >= 10.5", "105 is_not_null" })]
        [TestCase("Credit.Value", MatchComparison.LessThan, 10, new[] { "105 < 10", "105 is_not_null" })]
        [TestCase("Name.Value", MatchComparison.Equal, null, new[] { "102 is_null" })]
        [TestCase("Name.Value", MatchComparison.NotEqual, null, new[] { "102 is_not_null" })]
        public async Task 写せる条件は正確なfilterでページもサーバー(string variable, MatchComparison comparison, object? value, string[] expected)
        {
            await ReadAsync("Customer", Value(variable, comparison, value), e => e.LimitCount = 20);

            var list = CustomerLists.Single();
            Assert.That(list.FilterItems, Is.EqualTo(expected));
            //正確なのでページはサーバー (全部読まない)。並びは既定の $id の降順
            Assert.That((list.Param("offset"), list.Param("limit"), list.Param("sort_field_id"), list.Param("sort_order")), Is.EqualTo(("0", "20", "101", "desc")));
        }

        [Test]
        public async Task 日付の比較はyyyy_MM_ddで写す()
        {
            await ReadAsync("Customer", MultiMatchCondition.And(
                Value("StartDate.Value", MatchComparison.GreaterThanOrEqual, new DateOnly(2026, 4, 1)),
                Value("StartDate.Value", MatchComparison.LessThan, new DateOnly(2026, 5, 1))));

            //同じ項目は 1 つにまとめる
            Assert.That(CustomerLists.Single().FilterItems, Is.EqualTo(new[] { "106 >= 2026-04-01", "106 is_not_null", "106 < 2026-05-01" }));
        }

        [Test]
        public async Task 日時の秒が0の範囲は正確に写す()
        {
            _h.SetCustomers(CustomerRecord(1, "A", null, 1, ("LastContact", "2026-04-01T00:00:00")));
            var rows = await ReadAsync("Customer", MultiMatchCondition.And(
                Value("LastContact.Value", MatchComparison.GreaterThanOrEqual, new DateTime(2026, 4, 1)),
                Value("LastContact.Value", MatchComparison.LessThan, new DateTime(2026, 4, 2))));

            Assert.That(rows, Has.Count.EqualTo(1));
            Assert.That(CustomerLists.Single().FilterItems, Is.EqualTo(new[] { "108 >= 2026-04-01T00:00", "108 is_not_null", "108 < 2026-04-02T00:00" }));
        }

        [Test]
        public async Task 日時の秒のある等号は分の範囲で広めに頼みメモリで絞る()
        {
            _h.SetCustomers(
                CustomerRecord(1, "A", null, 1, ("LastContact", "2026-04-01T10:20:30")),
                CustomerRecord(2, "B", null, 1, ("LastContact", "2026-04-01T10:20:31")));

            var rows = await ReadAsync("Customer", Value("LastContact.Value", MatchComparison.Equal, new DateTime(2026, 4, 1, 10, 20, 30)));

            Assert.That(rows.Select(e => Field<TextFieldData>(e, "Name")!.Value), Is.EqualTo(new[] { "A" }));
            var list = CustomerLists.Single();
            Assert.That(list.FilterItems, Is.EqualTo(new[] { "108 >= 2026-04-01T10:20", "108 < 2026-04-01T10:21", "108 is_not_null" }));
            //正確でないので全部読む
            Assert.That(list.Param("limit"), Is.EqualTo("500"));
        }

        [Test]
        public async Task 写せない条件はfilterを緩めてメモリで評価する()
        {
            _h.SetCustomers(
                CustomerRecord(1, "Alpha", null, 1, ("Total", "10")),
                CustomerRecord(2, "alpha", null, 1, ("Total", "20")),
                CustomerRecord(3, "Beta", null, 1, ("Total", "10")));

            //自動計算は filter に書かない・大小の部分一致は区別する (本体は like を書く)
            var rows = await ReadAsync("Customer", MultiMatchCondition.And(
                Value("Total.Value", MatchComparison.Equal, "10"),
                Value("Name.Value", MatchComparison.Like, "Al")));

            Assert.That(rows.Select(e => Field<IdFieldData>(e, "Id")!.Value), Is.EqualTo(new[] { "1" }));
            var list = CustomerLists.Single();
            Assert.That(list.FilterItems, Is.EqualTo(new[] { "102 includes Al", "102 is_not_null" }));
            Assert.That(list.Param("limit"), Is.EqualTo("500"));
        }

        [Test]
        public async Task notは押し下げてから写す()
        {
            await ReadAsync("Customer", new MultiMatchCondition
            {
                IsNot = true,
                IsOrMatch = true,
                Children = { Value("Name.Value", MatchComparison.Equal, "A"), Value("Credit.Value", MatchComparison.GreaterThan, 5) },
            });

            //not (A or B) = (not A) and (not B)。数値の not > は <= (null は除く)
            Assert.That(CustomerLists.Single().FilterItems, Is.EqualTo(new[] { "102 != A", "102 is_not_null", "105 <= 5", "105 is_not_null" }));
        }

        [Test]
        public async Task 選択の部品の値のどれかはタブ区切りの等号()
        {
            await ReadAsync("Customer", MultiMatchCondition.Or(
                Value("Rank.Value", MatchComparison.Equal, "A"),
                Value("Rank.Value", MatchComparison.Equal, "C")));

            Assert.That(CustomerLists.Single().FilterItems, Is.EqualTo(new[] { "104 = A\tC" }));
        }

        [Test]
        public async Task 選択の部品でない列のorはfilterに書かずメモリで評価する()
        {
            _h.SetCustomers(CustomerRecord(1, "A"), CustomerRecord(2, "B"), CustomerRecord(3, "C"));

            var rows = await ReadAsync("Customer", MultiMatchCondition.Or(
                Value("Name.Value", MatchComparison.Equal, "A"),
                Value("Name.Value", MatchComparison.Equal, "C")));

            Assert.That(rows.Select(e => Field<TextFieldData>(e, "Name")!.Value), Is.EqualTo(new[] { "C", "A" }));
            var list = CustomerLists.Single();
            Assert.That(list.FilterItems, Is.Empty);
            Assert.That(list.Param("limit"), Is.EqualTo("500"));
        }

        [Test]
        public async Task 文字の値のNotInは選択の部品だけタブ区切りの不等号()
        {
            await ReadAsync("Customer", MultiMatchCondition.And(
                Value("Rank.Value", MatchComparison.NotEqual, "A"),
                Value("Rank.Value", MatchComparison.NotEqual, "B")));

            Assert.That(CustomerLists.Single().FilterItems, Is.EqualTo(new[] { "104 != A\tB", "104 is_not_null" }));
        }

        [Test]
        public void 部品の無い列の条件はNotFound()
        {
            var e = Assert.ThrowsAsync<DeskNetsException>(() => _h.Connector.SelectAsync(Parts.Select("Customer", Parts.Eq("Nothing", "x"), "$id")))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.NotFound));
        }

        // ---------------------------------------------------------------- $id

        [Test]
        public async Task データIDの等号はget_dataで1件読む()
        {
            _h.SetCustomers(CustomerRecord(5, "A"), CustomerRecord(6, "B"));

            var rows = await ReadAsync("Customer", Value("Id.Value", MatchComparison.Equal, "6"));

            Assert.That(rows.Select(e => Field<TextFieldData>(e, "Name")!.Value), Is.EqualTo(new[] { "B" }));
            var data = _h.Fake.DataRequests;
            Assert.That(data.Select(e => e.Action), Is.EqualTo(new[] { "get_data" }));
            Assert.That(data[0].Param("data_id"), Is.EqualTo("6"));
        }

        [Test]
        public async Task 無いデータIDは0行()
        {
            Assert.That(await ReadAsync("Customer", Value("Id.Value", MatchComparison.Equal, "99")), Is.Empty);
            //get_data の ng は、同じアプリの list_data (データ ID の部品 = その ID・limit 1) が 0 件のときだけ「無い」
            var check = _h.Fake.DataRequests.Single(e => e.Is("list_data"));
            Assert.That((check.FilterItems.Single(), check.Param("offset"), check.Param("limit")), Is.EqualTo(("101 = 99", "0", "1")));
        }

        [Test]
        public void get_dataのngでlist_dataもngならlist_dataのエラー()
        {
            _h.Fake.Override(e => e.Is("get_data"), _ => FakeDeskNets.Ng("1", "アクセスキーが正しくありません。"));
            _h.Fake.Override(e => e.Is("list_data"), _ => FakeDeskNets.Ng("2", "参照権がありません。"));

            var e = Assert.ThrowsAsync<DeskNetsException>(() => ReadPageAsync("Customer", Value("Id.Value", MatchComparison.Equal, "5")))!;

            Assert.That((e.ErrorNo, e.ErrorMessage), Is.EqualTo(("2", "参照権がありません。")));
        }

        [Test]
        public void get_dataのngでlist_dataに行があればget_dataのエラー()
        {
            _h.SetCustomers(CustomerRecord(5, "A"));
            _h.Fake.Override(e => e.Is("get_data"), _ => FakeDeskNets.Ng("3", "このデータは参照できません。"));

            var e = Assert.ThrowsAsync<DeskNetsException>(() => ReadPageAsync("Customer", Value("Id.Value", MatchComparison.Equal, "5")))!;

            Assert.That((e.ErrorNo, e.ErrorMessage), Is.EqualTo(("3", "このデータは参照できません。")));
        }

        [Test]
        public async Task データIDの値のどれかは値ごとに一覧で読む()
        {
            _h.SetCustomers(CustomerRecord(1, "A"), CustomerRecord(2, "B"), CustomerRecord(3, "C"));

            var rows = await ReadAsync("Customer", MultiMatchCondition.Or(
                Value("Id.Value", MatchComparison.Equal, "3"),
                Value("Id.Value", MatchComparison.Equal, "1")));

            //本体の既定の並びは $id の降順
            Assert.That(rows.Select(e => Field<TextFieldData>(e, "Name")!.Value), Is.EqualTo(new[] { "C", "A" }));
            Assert.That(CustomerLists.Select(e => e.FilterItems.Single()), Is.EquivalentTo(new[] { "101 = 3", "101 = 1" }));
        }

        // ---------------------------------------------------------------- 並び・ページ・件数

        [Test]
        public async Task 並べられる1列の並びはsort_field_idで頼みページはサーバー()
        {
            await ReadAsync("Customer", edit: e => e.SortConditions.Add(new SortCondition { Variable = "Credit.Value", IsDescending = true }));

            var list = CustomerLists.Single();
            Assert.That(list.Param("sort_field_id"), Is.EqualTo("105"));
            Assert.That(list.Param("sort_order"), Is.EqualTo("desc"));
        }

        [Test]
        public async Task 並べられない列の並びは全部読んでメモリで並べ空は後()
        {
            _h.SetCustomers(
                CustomerRecord(1, "A", null, 1, ("Total", "20")),
                CustomerRecord(2, "B"),
                CustomerRecord(3, "C", null, 1, ("Total", "10")));

            var rows = await ReadAsync("Customer", edit: e => e.SortConditions.Add(new SortCondition { Variable = "Total.Value" }));

            Assert.That(rows.Select(e => Field<TextFieldData>(e, "Name")!.Value), Is.EqualTo(new[] { "C", "A", "B" }));
            var list = CustomerLists.Single();
            Assert.That(list.Param("sort_field_id"), Is.Null.Or.EqualTo("101"));
            Assert.That(list.Param("limit"), Is.EqualTo("500"));
        }

        [Test]
        public async Task 全部読むときは500行ずつ続きを読む()
        {
            _h.Fake.Records[TestApps.CustomerApp] = _h.Customers(1100);

            var rows = await ReadAsync("Customer", Value("Total.Value", MatchComparison.Equal, null), e => e.LimitCount = null);

            Assert.That(rows, Has.Count.EqualTo(1100));
            Assert.That(CustomerLists.Select(e => (e.Param("offset"), e.Param("limit"))), Is.EqualTo(new[] { ("0", "500"), ("500", "500"), ("1000", "500") }));
        }

        [Test]
        public void 全部読むときMaxRowsを超えたらエラー()
        {
            using var h = new DeskNetsHarness(";MaxRows=3");
            h.Fake.Records[TestApps.CustomerApp] = h.Customers(4);
            var e = FindDeskNetsException(Assert.CatchAsync(() => h.IO.GetListAsync(new SearchCondition("Customer")
            {
                Condition = MultiMatchCondition.And(Value("Total.Value", MatchComparison.Equal, null)),
            }, 0)))!;
            Assert.That(e.Message, Does.Contain("MaxRows"));
        }

        [Test]
        public async Task 件数はcount_dataで読む()
        {
            _h.Fake.Records[TestApps.CustomerApp] = _h.Customers(3);
            var page = await ReadPageAsync("Customer", Value("Name.Value", MatchComparison.Equal, "n1"), e => e.LimitCount = 2);
            Assert.That(_h.Fake.Of("count_data"), Is.Not.Empty);
            Assert.That(_h.Fake.Of("count_data").Last().FilterItems, Is.EqualTo(new[] { "102 = n1" }));
            Assert.That(page.Items, Is.Not.Null);
        }

        [Test]
        public async Task サーバーのページはoffsetとlimitで頼む()
        {
            _h.Fake.Records[TestApps.CustomerApp] = _h.Customers(5);

            var page = await ReadPageAsync("Customer", edit: e => e.LimitCount = 2, page: 1);

            Assert.That(page.Items.Select(e => Field<IdFieldData>(e, "Id")!.Value), Is.EqualTo(new[] { "3", "2" }));
            var list = CustomerLists.Last();
            Assert.That((list.Param("offset"), list.Param("limit")), Is.EqualTo(("2", "2")));
        }

        [Test]
        public void 列が多すぎればNotSupported()
        {
            using var h = new DeskNetsHarness(";MaxListFields=2");
            var e = FindDeskNetsException(Assert.CatchAsync(() => h.IO.GetListAsync(new SearchCondition("Customer"), 0)))!;
            Assert.That(e.Message, Does.Contain("MaxListFields"));
        }

        [Test]
        public async Task 版もMaxListFieldsに数える()
        {
            //CustomerLocked の一覧は データ ID・Name・Files・版 の 4 要素 (実物は版も上限に数える)
            using (var fits = new DeskNetsHarness(";MaxListFields=4"))
            {
                await fits.IO.GetListAsync(new SearchCondition("CustomerLocked"), 0);
                var fields = fits.Fake.Requests.Last(r => r.Is("list_data")).Param("fields")!;
                Assert.That(fields, Does.EndWith("{\"field_name\":\"revision\"}]"));
            }
            using var over = new DeskNetsHarness(";MaxListFields=3");
            var e = FindDeskNetsException(Assert.CatchAsync(() => over.IO.GetListAsync(new SearchCondition("CustomerLocked"), 0)))!;
            Assert.That(e.Message, Does.Contain("MaxListFields"));
        }

        // ---------------------------------------------------------------- 結合・集計

        [Test]
        public async Task リンク先の表示は結合先の値をまとめて読む()
        {
            _h.SetCustomers(CustomerRecord(1, "A", "R1"), CustomerRecord(2, "B", "R2"), CustomerRecord(3, "C", "R1"));
            _h.Fake.Records[TestApps.RegionApp] = new() { RegionRecord(1, "R1", "東"), RegionRecord(2, "R2", "西") };

            var rows = await ReadAsync("Customer");

            Assert.That(rows.Select(e => Field<LinkFieldData>(e, "Region")!.DisplayText), Is.EqualTo(new[] { "東", "西", "東" }));
            var regionLists = _h.Fake.Lists(TestApps.RegionApp);
            Assert.That(regionLists, Has.Count.EqualTo(1));
        }

        [Test]
        public async Task 集計はメモリで数える()
        {
            _h.SetCustomers(
                CustomerRecord(1, "A", null, 1, ("Credit", "10")),
                CustomerRecord(2, "B", null, 1, ("Credit", "20")),
                CustomerRecord(3, "C"));

            var result = await _h.Connector.AggregateAsync(new ConnectorAggregateQuery
            {
                Source = new ConnectorRowSource { TableName = "Customer" },
                Measures =
                {
                    new ConnectorAggregateMeasure { Function = AggregateFunction.Count },
                    new ConnectorAggregateMeasure { Function = AggregateFunction.Sum, Column = Parts.Col("Credit") },
                    new ConnectorAggregateMeasure { Function = AggregateFunction.Max, Column = Parts.Col("Credit") },
                },
            });

            var values = result.Rows.Single().MeasureValues;
            Assert.That(values.Select(e => Convert.ToDecimal(e)), Is.EqualTo(new[] { 3m, 30m, 20m }));
            Assert.That((result.TotalCount, result.GroupCount), Is.EqualTo((3, 1)));
        }

        // ---------------------------------------------------------------- 振り分け・定義

        [Test]
        public async Task 表の定義は列の型を返しデータソースはSQLのデータソースとして見せない()
        {
            Assert.That(_h.Accessor.GetDataSource(TestConnections.DataSourceName), Is.Null);
            Assert.That(_h.Accessor.GetConnector(TestConnections.DataSourceName), Is.SameAs(_h.Connector));
            var table = (await _h.Connector.GetTableDefinitionAsync("Customer"))!;
            string Type(string name) => table.Columns.Single(e => e.Name == name).RawDbTypeName;
            Assert.That(new[] { Type("$id"), Type("$revision"), Type("Name"), Type("Credit"), Type("StartDate"), Type("OpenTime"), Type("LastContact"), Type("Files") },
                Is.EqualTo(new[] { "numeric", "numeric", "varchar", "numeric", "date", "time", "datetime", "desknets_files" }));
        }
    }
}
