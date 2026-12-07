using Codeer.LowCode.Blazor.Aggregation;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>J. 結び付き (P4「CLB実機試験・参照」の 親ID → P2 のデータ ID・参照部品・参照データ一覧)。</summary>
    public class LiveJoinTest : LiveBase
    {
        protected override DesignData CreateDesign()
        {
            var d = new DesignData();
            LiveDesigns.AddAllParts(d);
            LiveDesigns.AddRef(d);
            return d;
        }

        static MatchConditionBase RefRows() => Match("Code.Value", MatchComparison.Like, "REF-");

        static List<string> Codes(IEnumerable<ModuleData> rows) => rows.Select(e => Text(e, "Code")!).ToList();

        [Test, Order(1)]
        public async Task J1_リンク越しの項目を表示し絞り込み並べる()
        {
            var rows = await ListAsync("Ref", RefRows(), new SortCondition { Variable = "Code.Value" });
            Record("J1 リンク越しの 文字", string.Join(",", rows.Select(e => $"{Text(e, "Code")}={Text(e, "Parent.Text") ?? "null"}")));
            Assert.That(rows.Select(e => (Text(e, "Code"), Text(e, "Parent.Text"))),
                Is.EqualTo(new[] { ("REF-1", "abc"), ("REF-2", "abc"), ("REF-3", "ABC"), ("REF-4", (string?)null) }));

            var filtered = await ListAsync("Ref", MultiMatchCondition.And(RefRows(), Match("Parent.Text.Value", MatchComparison.Equal, "ABC")));
            Assert.That(Codes(filtered), Is.EqualTo(new[] { "REF-3" }));

            var sorted = await ListAsync("Ref", RefRows(), new SortCondition { Variable = "Parent.Text.Value" }, new SortCondition { Variable = "Code.Value" });
            Record("J1 リンク越しの 文字 の昇順", string.Join(",", Codes(sorted)));
            //メモリで並べる (序数・空は昇順で後)
            Assert.That(Codes(sorted), Is.EqualTo(new[] { "REF-3", "REF-1", "REF-2", "REF-4" }));
        }

        [Test, Order(2)]
        public async Task J2_一覧の項目での条件で子のある親を絞る()
        {
            var rows = await ListAsync("AllWithRefs", MultiMatchCondition.And(
                Match("Code.Value", MatchComparison.Like, "ALL-"),
                Match("Refs.Code.Value", MatchComparison.Equal, "REF-3")));
            Record("J2 子の試験コード = REF-3 の親", string.Join(",", Codes(rows)));
            Assert.That(Codes(rows), Is.EqualTo(new[] { "ALL-2" }));

            var exists = await ListAsync("AllWithRefs", MultiMatchCondition.And(
                Match("Code.Value", MatchComparison.Like, "ALL-"),
                new FieldValueMatchCondition { SearchTargetVariable = "Refs", Comparison = MatchComparison.Exists }), new SortCondition { Variable = "Code.Value" });
            Record("J2 子のある親", string.Join(",", Codes(exists)));
            Assert.That(Codes(exists), Is.EqualTo(new[] { "ALL-1", "ALL-2" }));
        }

        [Test, Order(3)]
        public async Task J3_参照部品は読み取り専用で値は参照先と一致し書くとエラー()
        {
            var definition = await Connection.GetTableDefinitionAsync("RefApp");
            var column = definition.FindColumn("親の文字")!;
            Assert.That((column.IsRef, column.IsReadOnly), Is.EqualTo((true, true)));

            var rows = await ListAsync("Ref", RefRows(), new SortCondition { Variable = "Code.Value" });
            Assert.That(rows.Select(e => Text(e, "ParentText")), Is.EqualTo(rows.Select(e => Text(e, "Parent.Text"))));

            var code = NewRunCode();
            try
            {
                var result = (await SubmitAsync(Add("Ref", ("Code", new TextFieldData { Value = code }), ("ParentText", new TextFieldData { Value = "書けない" })))).Single();
                Record("J3 参照部品に書く", result.ExceptionMessage);
                Assert.That(result.ExceptionMessage, Is.Not.Empty);
                Assert.That(await ListAsync("Ref", CodeIn(code)), Is.Empty, "行は作られない");
            }
            finally
            {
                await CleanupAsync("Ref", code);
            }
        }

        [Test, Order(4)]
        public async Task J4_参照データ一覧は詳細で入り一覧では空()
        {
            var detail = (await ByIdAsync("All", "1")).Single();
            Assert.That(JsonOf(detail, "Children")!.AsArray().Select(e => e!["試験コード"]!.GetValue<string>()), Is.EquivalentTo(new[] { "REF-1", "REF-2" }));
            var list = (await ListAsync("All", Match("Code.Value", MatchComparison.Like, "ALL-"), new SortCondition { Variable = "Code.Value" })).First();
            Record("J4 一覧の子一覧", Text(list, "Children") ?? "null");
            Assert.That(Text(list, "Children"), Is.Null);
        }

        [Test, Order(5)]
        public async Task J5_リンクの軸で件数を集計し表示名が付く()
        {
            var condition = new AggregateCondition("Ref") { Condition = RefRows() };
            condition.Groups.Add(new ValueGroup { Variable = "Parent.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            var result = (await IO.AggregateAsync([condition])).Single();
            //空の軸の表示名は本体が空の文字にする
            var groups = result.Rows.Select(e => (KeyText(e.Key(0)), string.IsNullOrEmpty(e.Keys[0].DisplayText) ? null : e.Keys[0].DisplayText, e.Number(0))).ToList();
            Record("J5 親ID の軸", string.Join(" | ", groups.Select(e => $"{e.Item1 ?? "null"}/{e.Item2 ?? "null"}/{e.Item3}")));
            Assert.That(groups, Is.EquivalentTo(new (string?, string?, decimal?)[] { ("1", "abc", 2m), ("2", "ABC", 1m), (null, null, 1m) }));
        }

        [Test, Order(6)]
        public async Task J6_日付の月とラジオの軸で数値を集計し空の軸は1つにまとまる()
        {
            var condition = new AggregateCondition("All") { Condition = Match("Code.Value", MatchComparison.Like, "ALL-") };
            condition.Groups.Add(new DateGroup { Variable = "Date.Value", Bucket = DateBucket.Month });
            condition.Groups.Add(new ValueGroup { Variable = "Radio.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Sum, Variable = "Num.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Avg, Variable = "Num.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Min, Variable = "Num.Value" });
            condition.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Max, Variable = "Num.Value" });
            var result = (await IO.AggregateAsync([condition])).Single();
            var rows = result.Rows.Select(e => (KeyText(e.Key(0)), KeyText(e.Key(1)), e.Number(0), e.Number(1), e.Number(2), e.Number(3), e.Number(4))).ToList();
            Record("J6 月 × ラジオ", string.Join(" | ", rows));
            var jan = KeyText(new DateOnly(2026, 1, 1));
            Assert.That(rows, Is.EquivalentTo(new (string?, string?, decimal?, decimal?, decimal?, decimal?, decimal?)[]
            {
                (jan, "赤", 2m, 20m, 10m, 10m, 10m),
                (jan, "青", 1m, 20m, 20m, 20m, 20m),
                (null, null, 1m, null, null, null, null),
            }));
            Assert.That(result.TotalCount, Is.EqualTo(4));
        }
    }
}
