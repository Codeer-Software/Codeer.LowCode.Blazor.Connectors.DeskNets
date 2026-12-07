using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Globalization;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>F. 絞り込み・並び (P2 の基準行 ALL-1〜4・P6 の CLB-BULK-0001〜1200)。</summary>
    public class LiveFilterTest : LiveBase
    {
        const string BulkPrefix = "CLB-BULK-";
        const int BulkCount = 1200;

        protected override DesignData CreateDesign()
        {
            var d = new DesignData();
            LiveDesigns.AddAllParts(d);
            return d;
        }

        Dictionary<string, string> _fieldIds = null!;

        [OneTimeSetUp]
        public async Task OneTimeSetUp() => _fieldIds = await Connection.GetFieldIdsAsync("AllParts");

        static MatchConditionBase AllRows() => Match("Code.Value", MatchComparison.Like, "ALL-");

        /// <summary>基準行 (ALL-) のうち条件に合う行の試験コード (試験コードの順)。</summary>
        async Task<List<string>> CodesAsync(MatchConditionBase condition)
        {
            ClearHttp();
            var rows = await ListAsync("All", MultiMatchCondition.And(AllRows(), condition));
            return rows.Select(e => Text(e, "Code")!).OrderBy(e => e, StringComparer.Ordinal).ToList();
        }

        /// <summary>直前の読み出しで、その部品の演算子を list_data / count_data の filter に書いたか。</summary>
        bool SentToServer(string key, string op) => ListRequests().Any(e => e.Contains($"{_fieldIds[key]}:{op}", StringComparison.Ordinal));

        bool SentToServer(string key) => ListRequests().Any(e => e.Contains($"[{_fieldIds[key]}:", StringComparison.Ordinal) || e.Contains($",{_fieldIds[key]}:", StringComparison.Ordinal));

        async Task AssertAsync(string item, MatchConditionBase condition, string[] expected, string key, string? op)
        {
            var codes = await CodesAsync(condition);
            Record(item, $"{string.Join(",", codes)} サーバー={(op == null ? SentToServer(key) : SentToServer(key, op))}");
            Assert.That(codes, Is.EqualTo(expected), item);
            if (op != null) Assert.That(SentToServer(key, op), Is.True, item + " はサーバーに任せる");
        }

        static string[] C(params int[] n) => n.Select(e => "ALL-" + e).ToArray();

        // ---------------------------------------------------------------- F1〜F4 文字

        [Test, Order(1)]
        public async Task F1_F2_文字の等しいと部分一致の大文字と小文字()
        {
            var eq = await CodesAsync(Match("Text.Value", MatchComparison.Equal, "abc"));
            Record("F1 文字 = abc (サーバー)", string.Join(",", eq));
            Assert.That(SentToServer("文字", "="), Is.True);
            Assert.That(eq, Is.EqualTo(C(1, 4)).Or.EqualTo(C(1, 2, 4)));

            //or の中はメモリ (序数 = 大文字と小文字を区別する)
            var memory = await CodesAsync(MultiMatchCondition.Or(Match("Text.Value", MatchComparison.Equal, "abc"), Match("Code.Value", MatchComparison.Equal, "none")));
            Record("F1 文字 = abc (メモリ)", string.Join(",", memory));
            Assert.That(memory, Is.EqualTo(C(1, 4)));

            foreach (var text in new[] { "b", "B" })
            {
                var like = await CodesAsync(Match("Text.Value", MatchComparison.Like, text));
                Record($"F2 文字 含む {text} (サーバー)", string.Join(",", like));
                Assert.That(SentToServer("文字", "includes"), Is.True);
                Assert.That(like, Is.EqualTo(C(1, 2, 4)), "実物 (V9.7) の includes は大文字と小文字を区別しない");

                //or の中はメモリ。サーバーと同じく区別しない
                var memoryLike = await CodesAsync(MultiMatchCondition.Or(Match("Text.Value", MatchComparison.Like, text), Match("Code.Value", MatchComparison.Equal, "none")));
                Record($"F2 文字 含む {text} (メモリ)", string.Join(",", memoryLike));
                Assert.That(memoryLike, Is.EqualTo(like));
            }
        }

        [Test, Order(3)]
        public async Task F3_F4_文字の等しくないと空の判定()
        {
            var ne = await CodesAsync(Match("Text.Value", MatchComparison.NotEqual, "abc"));
            Record("F3 文字 <> abc", string.Join(",", ne));
            Assert.That(ne, Does.Not.Contain("ALL-3"), "空の行は入らない (3 値の論理)");
            Assert.That(ne, Is.EqualTo(C(2)).Or.Empty);
            Assert.That(SentToServer("文字", "!="), Is.True);

            await AssertAsync("F4 文字 is null", Match("Text.Value", MatchComparison.Equal, null), C(3), "文字", "is_null");
            await AssertAsync("F4 文字 is not null", Match("Text.Value", MatchComparison.NotEqual, null), C(1, 2, 4), "文字", "is_not_null");
        }

        // ---------------------------------------------------------------- F5〜F7 数値・日付・時刻・日時

        [Test, Order(5)]
        public async Task F5_数値の大小で空の行は入らない()
        {
            await AssertAsync("F5 数値 > 10", Match("Num.Value", MatchComparison.GreaterThan, 10m), C(2), "数値", ">");
            await AssertAsync("F5 数値 >= 10", Match("Num.Value", MatchComparison.GreaterThanOrEqual, 10m), C(1, 2, 4), "数値", ">=");
            await AssertAsync("F5 数値 < 20", Match("Num.Value", MatchComparison.LessThan, 20m), C(1, 4), "数値", "<");
            await AssertAsync("F5 数値 <> 10", Match("Num.Value", MatchComparison.NotEqual, 10m), C(2), "数値", "!=");
            await AssertAsync("F5 数値 = 10", Match("Num.Value", MatchComparison.Equal, 10m), C(1, 4), "数値", "=");
        }

        [Test, Order(6)]
        public async Task F6_日付の大小と等しいと空()
        {
            var d10 = new DateOnly(2026, 1, 10);
            await AssertAsync("F6 日付 > 01-10", Match("Date.Value", MatchComparison.GreaterThan, d10), C(2), "日付", ">");
            await AssertAsync("F6 日付 = 01-10", Match("Date.Value", MatchComparison.Equal, d10), C(1, 4), "日付", "=");
            await AssertAsync("F6 日付 <= 01-20", Match("Date.Value", MatchComparison.LessThanOrEqual, new DateOnly(2026, 1, 20)), C(1, 2, 4), "日付", "<=");
            await AssertAsync("F6 日付 <> 01-10", Match("Date.Value", MatchComparison.NotEqual, d10), C(2), "日付", "!=");
            await AssertAsync("F6 日付 is null", Match("Date.Value", MatchComparison.Equal, null), C(3), "日付", "is_null");
        }

        [Test, Order(7)]
        public async Task F7_時刻と日時の比較は秒まで正しい()
        {
            //>= と < で秒が 0 → サーバー
            await AssertAsync("F7 時刻 >= 09:00 and < 09:30", MultiMatchCondition.And(
                Match("Time.Value", MatchComparison.GreaterThanOrEqual, new TimeOnly(9, 0)), Match("Time.Value", MatchComparison.LessThan, new TimeOnly(9, 30))), C(1), "時刻", ">=");
            Assert.That(SentToServer("時刻", "<"), Is.True);
            //= / <= / > はメモリで評価 (広めの範囲をサーバーに)
            await AssertAsync("F7 時刻 = 09:30", Match("Time.Value", MatchComparison.Equal, new TimeOnly(9, 30)), C(2), "時刻", null);
            await AssertAsync("F7 時刻 <= 09:30", Match("Time.Value", MatchComparison.LessThanOrEqual, new TimeOnly(9, 30)), C(1, 2), "時刻", null);
            await AssertAsync("F7 時刻 > 09:00", Match("Time.Value", MatchComparison.GreaterThan, new TimeOnly(9, 0)), C(2, 4), "時刻", null);
            await AssertAsync("F7 時刻 >= 09:00:30 (秒)", Match("Time.Value", MatchComparison.GreaterThanOrEqual, new TimeOnly(9, 0, 30)), C(2, 4), "時刻", null);

            var at = (int h, int m, int s) => new DateTime(2026, 1, 10, h, m, s);
            await AssertAsync("F7 日時 >= 09:00 and < 09:30", MultiMatchCondition.And(
                Match("DateTime.Value", MatchComparison.GreaterThanOrEqual, at(9, 0, 0)), Match("DateTime.Value", MatchComparison.LessThan, at(9, 30, 0))), C(1), "日時", ">=");
            Assert.That(SentToServer("日時", "<"), Is.True);
            await AssertAsync("F7 日時 = 18:15", Match("DateTime.Value", MatchComparison.Equal, at(18, 15, 0)), C(4), "日時", null);
            await AssertAsync("F7 日時 <= 09:30", Match("DateTime.Value", MatchComparison.LessThanOrEqual, at(9, 30, 0)), C(1, 2), "日時", null);
            await AssertAsync("F7 日時 > 09:00:30 (秒)", Match("DateTime.Value", MatchComparison.GreaterThan, at(9, 0, 30)), C(2, 4), "日時", null);
            await AssertAsync("F7 日時 < 09:00:30 (秒)", Match("DateTime.Value", MatchComparison.LessThan, at(9, 0, 30)), C(1), "日時", null);
        }

        // ---------------------------------------------------------------- F8〜F10 選択・JSON の列・自動計算

        [Test, Order(8)]
        public async Task F8_ラジオとプルダウンの等しいとInと否定()
        {
            await AssertAsync("F8 ラジオ = 赤", Match("Radio.Value", MatchComparison.Equal, "赤"), C(1, 4), "ラジオ", "=");
            await AssertAsync("F8 ラジオ In 赤,青", Match("Radio.Value", MatchComparison.In, new List<string> { "赤", "青" }), C(1, 2, 4), "ラジオ", "=");
            await AssertAsync("F8 ラジオ <> 赤", Match("Radio.Value", MatchComparison.NotEqual, "赤"), C(2), "ラジオ", "!=");
            await AssertAsync("F8 ラジオ Not In 赤", Match("Radio.Value", MatchComparison.NotIn, new List<string> { "赤" }), C(2), "ラジオ", "!=");
            await AssertAsync("F8 プルダウン = D (選択肢に無い値)", Match("Select.Value", MatchComparison.Equal, "D"), C(3), "プルダウン", "=");
        }

        [Test, Order(9)]
        public async Task F9_JSONの列は空の判定だけサーバーでほかはNotSupported()
        {
            await AssertAsync("F9 チェック is null", Match("Check.Value", MatchComparison.Equal, null), C(2), "チェック", "is_null");
            await AssertAsync("F9 チェック is not null", Match("Check.Value", MatchComparison.NotEqual, null), C(1, 3, 4), "チェック", "is_not_null");
            await AssertAsync("F9 ユーザー is null", Match("Users.Value", MatchComparison.Equal, null), C(2, 3, 4), "ユーザー", "is_null");
            await AssertAsync("F9 組織 is not null", Match("Groups.Value", MatchComparison.NotEqual, null), C(1), "組織", "is_not_null");

            //添付は本体の条件のフィールドにならないので、コネクターに部品で渡す
            ClearHttp();
            var files = await Connector.SelectAsync(Parts.Select("AllParts", Parts.And(Parts.Contains("試験コード", "ALL-"), Parts.IsNull("添付", true)), "試験コード"));
            var withFiles = files.Rows.Select(e => (string)e[0]!).OrderBy(e => e, StringComparer.Ordinal).ToList();
            Record("F9 添付 is not null", string.Join(",", withFiles));
            Assert.That(withFiles, Is.EqualTo(C(1)));
            Assert.That(SentToServer("添付", "is_not_null"), Is.True);

            foreach (var (name, condition) in new (string, MatchConditionBase)[]
            {
                ("チェック = x", Match("Check.Value", MatchComparison.Equal, "x")),
                ("ユーザー 含む 2", Match("Users.Value", MatchComparison.Like, "2")),
            })
            {
                var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => CodesAsync(condition))!;
                Record("F9 " + name, Describe(e));
                Assert.That(FindDeskNetsException(e)?.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported), name);
            }
        }

        [Test, Order(10)]
        public async Task F10_自動計算の比較はメモリで評価する()
        {
            //計算数値は文字の列 (計算結果の種類は定義から分からない)
            await AssertAsync("F10 計算数値 = 40", Match("CalcNum.Value", MatchComparison.Equal, "40"), C(2), "計算数値", null);
            Assert.That(SentToServer("計算数値"), Is.False, "自動計算は filter に書かない");
            await AssertAsync("F10 計算文字 含む 赤", Match("CalcText.Value", MatchComparison.Like, "赤"), C(1, 4), "計算文字", null);
            Assert.That(SentToServer("計算文字"), Is.False);
        }

        // ---------------------------------------------------------------- F11 並び

        [Test, Order(11)]
        public async Task F11_並びの空の位置をサーバーとメモリで記録する()
        {
            var failures = new List<string>();
            //空でない値の並び (数値・日付・時刻・日時は値で確かめる。文字・ラジオの照合順はサーバーのものなので記録だけ)
            static IComparable? Key(ModuleData r, string field) => field switch
            {
                "Num" => Num(r, "Num"),
                "Date" => Field<DateFieldData>(r, "Date")?.Value,
                "Time" => Field<TimeFieldData>(r, "Time")?.Value,
                "DateTime" => Field<DateTimeFieldData>(r, "DateTime")?.Value,
                _ => null,
            };
            static bool Sorted(List<ModuleData> rows, string field, bool desc)
            {
                var keys = rows.Select(e => Key(e, field)).Where(e => e != null).ToList();
                for (var i = 1; i < keys.Count; i++)
                {
                    var c = keys[i - 1]!.CompareTo(keys[i]);
                    if (desc ? c < 0 : c > 0) return false;
                }
                return true;
            }
            foreach (var (field, key) in new[] { ("Text", "文字"), ("Num", "数値"), ("Date", "日付"), ("Time", "時刻"), ("DateTime", "日時"), ("Radio", "ラジオ") })
            {
                foreach (var desc in new[] { false, true })
                {
                    ClearHttp();
                    var serverRows = await ListAsync("All", AllRows(), new SortCondition { Variable = field + ".Value", IsDescending = desc });
                    var server = serverRows.Select(e => Text(e, "Code")!).ToList();
                    var sentSort = ListRequests().Any(e => e.Contains($"sort={_fieldIds[key]}:{(desc ? "desc" : "asc")}", StringComparison.Ordinal));
                    var memoryRows = await ListAsync("All", AllRows(), new SortCondition { Variable = field + ".Value", IsDescending = desc }, new SortCondition { Variable = "Code.Value" });
                    var memory = memoryRows.Select(e => Text(e, "Code")!).ToList();
                    var order = desc ? "降順" : "昇順";
                    Record($"F11 {key} {order}", $"サーバー={string.Join(",", server)} (sort を送った={sentSort}) メモリ={string.Join(",", memory)}");
                    if (!sentSort) failures.Add($"{key} {order}: サーバーに並びを送っていない");
                    if (!Sorted(serverRows, field, desc)) failures.Add($"{key} {order}: サーバーの並びが値の順でない");
                    if (!Sorted(memoryRows, field, desc)) failures.Add($"{key} {order}: メモリの並びが値の順でない");
                    //メモリは空を昇順で後・降順で先
                    if (memory.IndexOf("ALL-3") != (desc ? 0 : 3)) failures.Add($"{key} {order}: メモリの空の位置 {memory.IndexOf("ALL-3")}");
                }
            }
            Assert.That(failures, Is.Empty);
        }

        // ---------------------------------------------------------------- F12〜F14 大量の行

        static bool _bulkReady;

        /// <summary>P6 の行 (CLB-BULK-0001〜1200。数値は 1・2・3 の繰り返し) が無ければ作る。作った行は消さない。</summary>
        async Task EnsureBulkRowsAsync()
        {
            if (_bulkReady) return;
            var existing = (await ListAsync(IO, "All", Match("Code.Value", MatchComparison.Like, BulkPrefix), null)).Select(e => Text(e, "Code")!).ToHashSet();
            var created = 0;
            for (var i = 1; i <= BulkCount; i++)
            {
                var code = BulkPrefix + i.ToString("0000", CultureInfo.InvariantCulture);
                if (existing.Contains(code)) continue;
                var result = (await SubmitAsync(Add("All", ("Code", new TextFieldData { Value = code }), ("Num", new NumberFieldData { Value = (i - 1) % 3 + 1 })))).Single();
                Assert.That(result.ExceptionMessage, Is.Empty, $"{code} の作成: {result.ExceptionMessage}");
                created++;
            }
            Record("P6 作った行", created.ToString(CultureInfo.InvariantCulture));
            _bulkReady = true;
        }

        static MatchConditionBase BulkRows() => Match("Code.Value", MatchComparison.Like, BulkPrefix);

        [Test, Order(12)]
        public async Task F12_同じ値の多い並びでページを区切って2回読んでも順が同じで重なりも飛びも無い()
        {
            await EnsureBulkRowsAsync();
            var sort = new SortCondition { Variable = "Num.Value" };
            var reads = new List<List<string>>();
            for (var round = 0; round < 2; round++)
            {
                ClearHttp();
                var codes = new List<string>();
                for (var page = 0; page < 3; page++)
                    codes.AddRange((await ListAsync(IO, "All", BulkRows(), 450, page, sort)).Select(e => Text(e, "Code")!));
                Assert.That(ListRequests(), Has.Some.Contains($"sort={_fieldIds["数値"]}:asc"), "並びはサーバー");
                reads.Add(codes);
            }
            Record("F12 1 回目の先頭 5 行", string.Join(",", reads[0].Take(5)));
            Record("F12 2 回目の先頭 5 行", string.Join(",", reads[1].Take(5)));
            foreach (var codes in reads)
            {
                Assert.That(codes, Has.Count.EqualTo(BulkCount));
                Assert.That(codes.Distinct().Count(), Is.EqualTo(BulkCount), "重なりが無い");
            }
            Assert.That(reads[1], Is.EqualTo(reads[0]), "2 回とも同じ順");
        }

        [Test, Order(13)]
        public async Task F13_ページなしの全件読みで1200行が重ならずに読める()
        {
            await EnsureBulkRowsAsync();
            foreach (var sorts in new[] { Array.Empty<SortCondition>(), new[] { new SortCondition { Variable = "Num.Value" } } })
            {
                ClearHttp();
                var codes = (await ListAsync(IO, "All", BulkRows(), null, 0, sorts)).Select(e => Text(e, "Code")!).ToList();
                var lists = ListRequests().Where(e => e.Contains("action=list_data", StringComparison.Ordinal)).ToList();
                Record($"F13 全件読み (並び {(sorts.Length == 0 ? "なし" : "数値")})", $"{codes.Count} 行・list_data {lists.Count} 回: {string.Join(" | ", lists.Select(e => e[(e.IndexOf("offset", StringComparison.Ordinal))..]))}");
                Assert.That(codes, Has.Count.EqualTo(BulkCount));
                Assert.That(codes.Distinct().Count(), Is.EqualTo(BulkCount));
            }
        }

        [Test, Order(14)]
        public async Task F14_MaxRowsを超える条件なしの読み出しは切らずにエラー()
        {
            await EnsureBulkRowsAsync();
            var log = new List<string>();
            var (_, _, accessor, io) = CreateIO(ConnectionString("MaxRows=1000"), log);
            using (accessor)
            {
                var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => ListAsync(io, "All", null, null))!;
                Record("F14 MaxRows=1000 で条件なしの全件読み", Describe(e));
                Assert.That(FindDeskNetsException(e)?.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported).Or.EqualTo(DeskNetsErrorKind.InvalidRequest));
                Assert.That(e.Message, Does.Contain("MaxRows"));
            }
        }
    }
}
