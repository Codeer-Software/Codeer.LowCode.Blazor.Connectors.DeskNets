using Codeer.LowCode.Blazor.Aggregation;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Globalization;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// 結合 (受注 → 顧客の LinkField = 顧客ID を顧客の $id に結ぶ)・一覧 (顧客の受注) をまたぐ条件・集計。
    /// AppSuite に結合・集計の API は無いので、相手の表を別に読んでメモリで突き合わせ・行を読んでメモリで集計する。期待値はモックの中身から SQL の意味で計算する。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockJoinAggregateTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync(editDesign: d =>
        {
            //顧客の受注の一覧 (受注の Customer = 顧客の Id)
            d.Modules.Find("Customer")!.Fields.Add(new ListFieldDesign
            {
                Name = "Orders",
                SearchCondition = new SearchCondition("Order")
                {
                    Condition = MultiMatchCondition.And(new FieldVariableMatchCondition { SearchTargetVariable = "Customer.Value", Comparison = MatchComparison.Equal, Variable = "Id.Value" }),
                },
            });
        });

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        IReadOnlyList<JsonObject> Orders => _h.Records(MockHarness.OrderApp);
        IReadOnlyList<JsonObject> Customers => _h.Records(MockHarness.CustomerApp);

        JsonObject? CustomerOf(JsonObject order) => order.Val("顧客ID") is { } id ? _h.Record(MockHarness.CustomerApp, long.Parse(id, CultureInfo.InvariantCulture)) : null;

        IEnumerable<JsonObject> OrdersOf(JsonObject customer) => Orders.Where(e => e.Val("顧客ID") == customer.DataId().ToString(CultureInfo.InvariantCulture));

        static List<string> Desc(IEnumerable<JsonObject> records) => records.Select(e => e.DataId()).OrderByDescending(e => e).Select(e => e.ToString(CultureInfo.InvariantCulture)).ToList();

        static decimal? N(JsonObject? r, string key) => r?.Val(key) is { } v ? decimal.Parse(v, CultureInfo.InvariantCulture) : null;

        async Task<List<string>> IdsAsync(string module, MatchConditionBase? condition, params SortCondition[] sorts)
        {
            var search = new SearchCondition(module) { LimitCount = null };
            if (condition != null) search.Condition = condition;
            search.SortConditions.AddRange(sorts);
            return (await _h.IO.GetListAsync(search, 0)).Items.Select(Id).ToList();
        }

        // ---------------------------------------------------------------- 結合

        [Test]
        public async Task リンク先の列を表示し相手の無いリンクは空()
        {
            var rows = (await _h.IO.GetListAsync(new SearchCondition("Order") { LimitCount = null }, 0)).Items;

            foreach (var row in rows)
            {
                var customer = CustomerOf(_h.Record(MockHarness.OrderApp, long.Parse(Id(row), CultureInfo.InvariantCulture))!);
                Assert.That(Text(row, "Customer.Name"), Is.EqualTo(customer?.Val("顧客名")), Id(row));
                Assert.That(Field<LinkFieldData>(row, "Customer")!.DisplayText, Is.EqualTo(customer?.Val("顧客名") ?? string.Empty), Id(row));
            }
            Assert.That(Text(rows.Single(e => Id(e) == "20"), "Customer.Name"), Is.Null, "顧客ID 999 の顧客は無い");
        }

        [Test]
        public async Task リンク先の列の条件と否定()
        {
            Assert.That(await IdsAsync("Order", Match("Customer.Rank.Value", MatchComparison.Equal, "A")),
                Is.EqualTo(Desc(Orders.Where(e => CustomerOf(e)?.Val("ランク") == "A"))));
            //否定は相手の無い行 (null) を含まない
            Assert.That(await IdsAsync("Order", Match("Customer.Rank.Value", MatchComparison.NotEqual, "A")),
                Is.EqualTo(Desc(Orders.Where(e => CustomerOf(e)?.Val("ランク") is { } r && r != "A"))));
            Assert.That(await IdsAsync("Order", Match("Customer.Name.Value", MatchComparison.Like, "株式会社")),
                Is.EqualTo(Desc(Orders.Where(e => CustomerOf(e)?.Val("顧客名")?.Contains("株式会社", StringComparison.Ordinal) == true))));
        }

        [Test]
        public async Task リンク先の列の空との一致は相手の無い行も返す()
        {
            var ids = await IdsAsync("Order", Match("Customer.Credit.Value", MatchComparison.Equal, null));

            Assert.That(ids, Is.EqualTo(Desc(Orders.Where(e => N(CustomerOf(e), "与信限度額") == null))));
            Assert.That(ids, Does.Contain("20"));
        }

        [Test]
        public async Task リンクの値の一致と自分の列の組み合わせ()
        {
            var ids = await IdsAsync("Order", MultiMatchCondition.And(Match("Customer.Value", MatchComparison.Equal, "2"), Match("Status.Value", MatchComparison.Equal, "受注")));

            Assert.That(ids, Is.EqualTo(Desc(Orders.Where(e => e.Val("顧客ID") == "2" && e.Val("状態") == "受注"))));
            Assert.That(ids, Is.EqualTo(new[] { "17", "2" }));
        }

        [TestCase(false)]
        [TestCase(true)]
        public async Task リンク先の列で並べる(bool descending)
        {
            var ids = await IdsAsync("Order", null, new SortCondition { Variable = "Customer.Credit.Value", IsDescending = descending });

            //PostgreSQL と同じく空は昇順で後・降順で先 (並びの列が 1 つだけなので同じ値の順は決めない)
            var credits = Orders.ToDictionary(e => e.DataId().ToString(CultureInfo.InvariantCulture), e => N(CustomerOf(e), "与信限度額"));
            var expected = (descending
                    ? credits.Values.OrderBy(e => e == null ? 0 : 1).ThenByDescending(e => e)
                    : credits.Values.OrderBy(e => e == null ? 1 : 0).ThenBy(e => e)).ToList();
            Assert.That(ids.Select(e => credits[e]), Is.EqualTo(expected));
            Assert.That(ids, Is.EquivalentTo(credits.Keys));
        }

        // ---------------------------------------------------------------- 一覧 (顧客の受注) をまたぐ条件

        [Test]
        public async Task 一覧の条件で顧客を絞り否定は受注の無い顧客も返す()
        {
            var ids = await IdsAsync("Customer", Match("Orders.Status.Value", MatchComparison.Equal, "完了"));
            var not = await IdsAsync("Customer", Not(Match("Orders.Status.Value", MatchComparison.Equal, "完了")));

            Assert.That(ids, Is.EqualTo(Desc(Customers.Where(c => OrdersOf(c).Any(o => o.Val("状態") == "完了")))).And.Not.Empty);
            Assert.That(not, Is.EqualTo(Desc(Customers.Where(c => !OrdersOf(c).Any(o => o.Val("状態") == "完了")))));
        }

        [Test]
        public async Task 一覧が存在する存在しない()
        {
            _h.Mock.DeleteRecord("@orders", 3);
            _h.Mock.DeleteRecord("@orders", 18);

            var exists = await IdsAsync("Customer", new FieldValueMatchCondition { SearchTargetVariable = "Orders", Comparison = MatchComparison.Exists });
            var notExists = await IdsAsync("Customer", new FieldValueMatchCondition { SearchTargetVariable = "Orders", Comparison = MatchComparison.NotExists });

            Assert.That(exists, Is.EqualTo(Desc(Customers.Where(c => OrdersOf(c).Any()))));
            Assert.That(notExists, Is.EqualTo(new[] { "3" }));
        }

        [Test]
        public async Task 一覧の日付の条件()
        {
            var ids = await IdsAsync("Customer", Match("Orders.OrderDate.Value", MatchComparison.GreaterThanOrEqual, new DateOnly(2026, 9, 1)));

            Assert.That(ids, Is.EqualTo(Desc(Customers.Where(c => OrdersOf(c).Any(o => o.Val("受注日") is { } d && string.CompareOrdinal(d, "2026-09-01") >= 0)))));
        }

        [Test]
        public async Task 顧客の受注の一覧を読む()
        {
            var customer = (await _h.IO.GetListAsync(new SearchCondition("Customer") { Condition = Match("Id.Value", MatchComparison.Equal, "1") }, 0)).Items.Single();

            Assert.That(Field<ListFieldData>(customer, "Orders")?.Children.Select(Id) ?? Enumerable.Empty<string>(), Is.Empty.Or.EquivalentTo(new[] { "16", "1" }));
            Assert.That(await IdsAsync("Order", Match("Customer.Value", MatchComparison.Equal, Id(customer))), Is.EqualTo(new[] { "16", "1" }));
        }

        // ---------------------------------------------------------------- 集計

        async Task<AggregateResult> AggregateAsync(AggregateCondition condition) => (await _h.IO.AggregateAsync([condition])).Single();

        static decimal? Sum(IEnumerable<decimal?> values) => values.Any(e => e != null) ? values.Where(e => e != null).Sum() : null;

        [Test]
        public async Task 軸ごとの件数と合計を集計後の条件と並びと上限で()
        {
            var condition = new AggregateCondition("Customer") { LimitCount = 2, Condition = Match("Category.Value", MatchComparison.Equal, "法人") };
            condition.Groups.Add(new ValueGroup { Variable = "Rank.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Sum, Variable = "Credit.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Max, Variable = "Since.Value" });
            condition.Having.Add(new AggregateHaving { MeasureIndex = 0, Comparison = MatchComparison.GreaterThan, Value = 1 });
            condition.SortConditions.Add(new AggregateSort { Target = AggregateSortTarget.Measure, Index = 1, IsDescending = true });

            var result = await AggregateAsync(condition);

            var rows = Customers.Where(e => e.Val("区分") == "法人").ToList();
            var groups = rows.GroupBy(e => e.Val("ランク"))
                .Select(g => (g.Key, Count: (decimal?)g.Count(), Sum: Sum(g.Select(e => N(e, "与信限度額"))), Max: g.Select(e => e.Val("取引開始日")).Where(e => e != null).Max(StringComparer.Ordinal)))
                .Where(e => e.Count > 1).OrderByDescending(e => e.Sum).ToList();
            Assert.That(result.Rows.Select(e => (string?)e.Key(0)), Is.EqualTo(groups.Take(2).Select(e => e.Key)));
            Assert.That(result.Rows.Select(e => e.Number(0)), Is.EqualTo(groups.Take(2).Select(e => e.Count)));
            Assert.That(result.Rows.Select(e => e.Number(1)), Is.EqualTo(groups.Take(2).Select(e => e.Sum)));
            Assert.That(result.Rows.Select(e => KeyText(e.Value(2))), Is.EqualTo(groups.Take(2).Select(e => e.Max == null ? null : KeyText(DateOnly.ParseExact(e.Max, "yyyy-MM-dd", CultureInfo.InvariantCulture)))));
            Assert.That(result.TotalCount, Is.EqualTo(rows.Count));
            Assert.That(result.GroupCount, Is.EqualTo(groups.Count));
            //条件は AppSuite に送る
            Assert.That(_h.Reads("list_data", "@customers").Select(e => e.Get("filter")), Has.All.Contains("法人"));
        }

        [Test]
        public async Task 軸なしの件数と合計と平均と最小と最大と重ならない件数()
        {
            var condition = new AggregateCondition("Customer");
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Sum, Variable = "Credit.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Avg, Variable = "Credit.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Min, Variable = "Since.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Max, Variable = "Code.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.CountDistinct, Variable = "Category.Value" });

            var row = (await AggregateAsync(condition)).Rows.Single();

            var credits = Customers.Select(e => N(e, "与信限度額")).Where(e => e != null).Select(e => e!.Value).ToList();
            Assert.That(row.Number(0), Is.EqualTo(Customers.Count));
            Assert.That(row.Number(1), Is.EqualTo(credits.Sum()));
            Assert.That(row.Number(2), Is.EqualTo(credits.Sum() / credits.Count).Within(0.0001m));
            Assert.That(KeyText(row.Value(3)), Is.EqualTo(KeyText(new DateOnly(2015, 12, 1))));
            Assert.That(row.Value(4), Is.EqualTo("C-015"));
            Assert.That(row.Number(5), Is.EqualTo(3));
        }

        [Test]
        public async Task 空の値は1つの軸にまとまりリンクの軸は表示名つき()
        {
            var condition = new AggregateCondition("Order");
            condition.Groups.Add(new ValueGroup { Variable = "Customer.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });

            var result = await AggregateAsync(condition);

            var expected = Orders.GroupBy(e => e.Val("顧客ID")).ToDictionary(g => g.Key!, g => (decimal?)g.Count());
            Assert.That(result.Rows.ToDictionary(e => KeyText(e.Key(0))!, e => e.Number(0)), Is.EquivalentTo(expected));
            Assert.That(result.Rows.Single(e => KeyText(e.Key(0)) == "2").Keys[0].DisplayText, Is.EqualTo("港南物産"));

            var category = new AggregateCondition("Customer");
            category.Groups.Add(new ValueGroup { Variable = "Category.Value" });
            category.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            var byCategory = (await AggregateAsync(category)).Rows.ToDictionary(e => (string?)e.Key(0) ?? "(空)", e => e.Number(0));
            Assert.That(byCategory, Is.EquivalentTo(Customers.GroupBy(e => e.Val("区分") ?? "(空)").ToDictionary(g => g.Key, g => (decimal?)g.Count())));
        }

        [Test]
        public async Task 日付の軸の月と年度()
        {
            var month = new AggregateCondition("Order");
            month.Groups.Add(new DateGroup { Variable = "OrderDate.Value", Bucket = DateBucket.Month });
            month.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            var byMonth = (await AggregateAsync(month)).Rows.ToDictionary(e => KeyText(e.Key(0)) ?? "(空)", e => e.Number(0));
            Assert.That(byMonth, Is.EquivalentTo(Orders.GroupBy(e => e.Val("受注日") is { } d ? KeyText(DateOnly.ParseExact(d[..7] + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture))! : "(空)")
                .ToDictionary(g => g.Key, g => (decimal?)g.Count())));

            //年度は 4 月始まり
            var year = new AggregateCondition("Customer");
            year.Groups.Add(new DateGroup { Variable = "Since.Value", Bucket = DateBucket.Year, FiscalYearStartMonth = 4 });
            year.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Sum, Variable = "Credit.Value" });
            var byYear = (await AggregateAsync(year)).Rows.ToDictionary(e => KeyText(e.Key(0)) ?? "(空)", e => e.Number(0));
            Assert.That(byYear, Is.EquivalentTo(Customers.GroupBy(e => e.Val("取引開始日") is { } d
                    ? KeyText(new DateOnly(DateOnly.ParseExact(d, "yyyy-MM-dd", CultureInfo.InvariantCulture).AddMonths(-3).Year, 4, 1))!
                    : "(空)")
                .ToDictionary(g => g.Key, g => Sum(g.Select(e => N(e, "与信限度額"))))));
        }

        [Test]
        public async Task 日時の軸の日()
        {
            var day = new AggregateCondition("Order");
            day.Groups.Add(new DateGroup { Variable = "DueAt.Value", Bucket = DateBucket.Day });
            day.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });

            var rows = (await AggregateAsync(day)).Rows;

            Assert.That(rows.Sum(e => e.Number(0)), Is.EqualTo(Orders.Count));
            Assert.That(rows.Count, Is.EqualTo(Orders.Select(e => e.Val("納期日時")?[..10]).Distinct().Count()));
        }

        [Test]
        public void 複数選択の列は集計の軸に使えない()
        {
            var condition = new AggregateCondition("Order");
            condition.Groups.Add(new ValueGroup { Variable = "Conditions.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });

            var e = Assert.ThrowsAsync<DeskNetsException>(() => AggregateAsync(condition))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported));
        }
    }
}
