using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Globalization;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// 検索条件をモックに送ったときの結果を、モックのレコードを全部読んで SQL の 3 値の論理で評価した結果 (参照) と突き合わせる。
    /// CLAUDE.md の「filter に写す葉」の 1 行ずつ・or / not・写せない条件・乱数の条件、と、モックの「実物で未確認の動き」の設定を切り替えても結果が変わらないこと。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockFilterTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        // ---------------------------------------------------------------- 参照の値 (モックのレコードから)

        static string? S(JsonObject r, string key) => r.Val(key);
        static decimal? N(JsonObject r, string key) => r.Val(key) is { } v ? decimal.Parse(v, CultureInfo.InvariantCulture) : null;
        static DateOnly? D(JsonObject r, string key) => r.Val(key) is { } v ? DateOnly.ParseExact(v, "yyyy-MM-dd", CultureInfo.InvariantCulture) : null;
        static DateTime? DT(JsonObject r, string key) => r.Val(key) is { } v ? DateTime.ParseExact(v, "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture) : null;
        static TimeOnly? T(JsonObject r, string key) => r.Val(key) is { } v ? TimeOnly.FromTimeSpan(TimeSpan.FromSeconds(int.Parse(v, CultureInfo.InvariantCulture))) : null;

        static bool? Cmp<TValue>(TValue? value, MatchComparison comparison, TValue operand) where TValue : struct, IComparable<TValue>
        {
            if (value == null) return null;
            var c = value.Value.CompareTo(operand);
            return comparison switch
            {
                MatchComparison.Equal => c == 0,
                MatchComparison.NotEqual => c != 0,
                MatchComparison.LessThan => c < 0,
                MatchComparison.LessThanOrEqual => c <= 0,
                MatchComparison.GreaterThan => c > 0,
                _ => c >= 0,
            };
        }

        static bool? Like(string? value, string text) => value == null ? null : value.Contains(text, StringComparison.Ordinal);

        static readonly MatchComparison[] Comparisons =
        {
            MatchComparison.Equal, MatchComparison.NotEqual, MatchComparison.LessThan, MatchComparison.LessThanOrEqual, MatchComparison.GreaterThan, MatchComparison.GreaterThanOrEqual,
        };

        static long AppOf(string module) => module switch { "Customer" => MockHarness.CustomerApp, "Product" => MockHarness.ProductApp, _ => MockHarness.OrderApp };

        static string AppText(string module) => module switch { "Customer" => "@customers", "Product" => "@products", _ => "@orders" };

        List<string> Expected(string module, Func<JsonObject, bool?> evaluate)
            => _h.Records(AppOf(module)).Where(e => evaluate(e) == true).Select(e => e.DataId()).OrderByDescending(e => e).Select(e => e.ToString(CultureInfo.InvariantCulture)).ToList();

        async Task<List<string>> IdsAsync(string module, MatchConditionBase condition)
            => (await _h.IO.GetListAsync(new SearchCondition(module) { Condition = condition, LimitCount = null }, 0)).Items.Select(Id).ToList();

        /// <summary>
        /// 全件の読み出しとページ (3 行) の読み出しの両方が参照と同じか。exact なら件数はサーバー (count_data)、そうでなければメモリで数える。
        /// filterContains はその表の list_data の filter に入っているはずの断片。
        /// </summary>
        async Task AssertLeafAsync(string module, MatchConditionBase condition, Func<JsonObject, bool?> evaluate, bool exact, params string[] filterContains)
        {
            var expected = Expected(module, evaluate);
            _h.Mock.ClearRequests();
            Assert.That(await IdsAsync(module, condition), Is.EqualTo(expected), "全件");
            var filters = _h.Reads("list_data", AppText(module)).Select(e => e.Get("filter") ?? string.Empty).ToList();
            foreach (var f in filterContains) Assert.That(filters, Has.Some.Contains(f), f);

            _h.Mock.ClearRequests();
            var page = await _h.IO.GetListAsync(new SearchCondition(module) { Condition = condition, LimitCount = 3 }, 0);
            Assert.That(page.Items.Select(Id), Is.EqualTo(expected.Take(3)), "ページ");
            Assert.That(page.TotalCount, Is.EqualTo(expected.Count), "件数");
            Assert.That(_h.Reads("count_data", AppText(module)).Any(), Is.EqualTo(exact), exact ? "サーバーで数える" : "メモリで数える");
        }

        static string Op(string op) => $"\"operator\":\"{op}\"";

        // ---------------------------------------------------------------- $id

        [Test]
        public async Task データIDの値のどれかは値ごとに読んで合わせる()
        {
            var ids = await IdsAsync("Customer", Match("Id.Value", MatchComparison.In, new List<string> { "3", "12", "99" }));

            Assert.That(ids, Is.EqualTo(new[] { "12", "3" }));
            Assert.That(_h.Reads("list_data", "@customers").Select(e => e.Get("filter")), Is.EquivalentTo(new[] { "3", "12", "99" }.Select(v => $"{{\"item\":[{{\"field_id\":\"1\",\"operator\":\"=\",\"value\":\"{v}\"}}]}}")));
        }

        // ---------------------------------------------------------------- 文字

        [Test]
        public async Task 文字の等しいは正確()
        {
            await AssertLeafAsync("Customer", Match("Name.Value", MatchComparison.Equal, "港南物産"), r => S(r, "顧客名") == "港南物産", true, Op("="));
            await AssertLeafAsync("Customer", Match("Name.Value", MatchComparison.Equal, "ダブル\"クォート\"商会"), r => S(r, "顧客名") == "ダブル\"クォート\"商会", true, "ダブル\\\"クォート\\\"商会");
        }

        [Test]
        public async Task 文字の等しくないは空の行を含まない()
            => await AssertLeafAsync("Customer", Match("Phone.Value", MatchComparison.NotEqual, "03-0000-0001"),
                r => S(r, "電話番号") is { } v ? v != "03-0000-0001" : null, true, Op("!="), Op("is_not_null"));

        [Test]
        public async Task 文字のlikeは含むで正確()
        {
            await AssertLeafAsync("Customer", Match("Name.Value", MatchComparison.Like, "港南"), r => Like(S(r, "顧客名"), "港南"), true, Op("includes"));
            //複数行の文字・改行を含む値
            await AssertLeafAsync("Customer", Match("Address.Value", MatchComparison.Like, "大阪"), r => Like(S(r, "住所"), "大阪"), true, Op("includes"));
            await AssertLeafAsync("Customer", Match("Address.Value", MatchComparison.Like, "7-7\n2"), r => Like(S(r, "住所"), "7-7\n2"), true, Op("includes"));
            //% と _ を含む値 (本体がエスケープしたものを戻して送る)
            var id = _h.Mock.AddRecord("@customers", new JsonObject { ["顧客コード"] = "C-100", ["顧客名"] = "50%オフ_店" });
            await AssertLeafAsync("Customer", Match("Name.Value", MatchComparison.Like, "%オフ_"), r => Like(S(r, "顧客名"), "%オフ_"), true, "%オフ_");
            Assert.That(await IdsAsync("Customer", Match("Name.Value", MatchComparison.Like, "%オフ_")), Is.EqualTo(new[] { id.ToString(CultureInfo.InvariantCulture) }));
            //リッチテキスト (部品識別子のアプリ)
            await AssertLeafAsync("Product", Match("Description.Value", MatchComparison.Like, "コピー用紙"), r => Like(S(r, "description"), "コピー用紙"), true, Op("includes"));
        }

        [Test]
        public async Task 文字のnot_likeは含まないで空の行を含まない()
            => await AssertLeafAsync("Customer", Not(Match("Address.Value", MatchComparison.Like, "東京")),
                r => Like(S(r, "住所"), "東京") is { } v ? !v : null, true, Op("not_includes"), Op("is_not_null"));

        async Task<List<string>> IdsBySqlAsync(string where, object? value, string type = "text")
        {
            var rows = await _h.Accessor.QueryAsync(TestConnections.DataSourceName, $"""select "$id" from "Customer" where {where}""",
                new() { ["@p0"] = new ParamAndRawDbTypeName { Value = value, RawDbTypeName = type } });
            return rows.Select(e => Convert.ToString(e["$id"], CultureInfo.InvariantCulture)!).ToList();
        }

        [Test]
        public async Task 前方一致と後方一致は正確()
        {
            //本体と同じ形 (like @p escape @p)
            async Task<List<string>> LikeAsync(string pattern)
                => (await _h.Accessor.QueryAsync(TestConnections.DataSourceName, """select "$id" from "Customer" where "顧客コード" like @p0 escape @p1""", new()
                {
                    ["@p0"] = new ParamAndRawDbTypeName { Value = pattern, RawDbTypeName = "text" },
                    ["@p1"] = new ParamAndRawDbTypeName { Value = "\\", RawDbTypeName = "text" },
                })).Select(e => Convert.ToString(e["$id"], CultureInfo.InvariantCulture)!).ToList();
            Assert.That(await LikeAsync("C-00%"), Is.EquivalentTo(Enumerable.Range(1, 9).Select(e => e.ToString(CultureInfo.InvariantCulture))));
            Assert.That(_h.Reads("list_data", "@customers").Last().Get("filter"), Does.Contain(Op("starts_with")));
            Assert.That(await LikeAsync("%5"), Is.EquivalentTo(new[] { "5", "15" }));
            Assert.That(_h.Reads("list_data", "@customers").Last().Get("filter"), Does.Contain(Op("ends_with")));
        }

        [Test]
        public async Task 文字のInはメモリで評価する()
            => await AssertLeafAsync("Customer", Match("Code.Value", MatchComparison.In, new List<string> { "C-001", "C-003", "C-099" }),
                r => S(r, "顧客コード") is "C-001" or "C-003", false);

        [Test]
        public async Task 自動計算の比較はメモリで評価する()
            => await AssertLeafAsync("Order", Match("Total.Value", MatchComparison.Equal, "480"), r => S(r, "合計金額") == "480", false);

        // ---------------------------------------------------------------- 選択

        [Test]
        public async Task 選択の等しいとInと等しくないとNotInは正確()
        {
            await AssertLeafAsync("Customer", Match("Rank.Value", MatchComparison.Equal, "A"), r => S(r, "ランク") == "A", true, Op("="));
            await AssertLeafAsync("Customer", Match("Category.Value", MatchComparison.In, new List<string> { "個人", "官公庁" }), r => S(r, "区分") is "個人" or "官公庁", true, "個人\\t官公庁");
            await AssertLeafAsync("Customer", Match("Category.Value", MatchComparison.NotEqual, "法人"), r => S(r, "区分") is { } v ? v != "法人" : null, true, Op("!="), Op("is_not_null"));
            await AssertLeafAsync("Customer", Match("Category.Value", MatchComparison.NotIn, new List<string> { "法人", "個人" }), r => S(r, "区分") is { } v ? v is not ("法人" or "個人") : null, true, Op("!="), Op("is_not_null"));
            //部品識別子のアプリ
            await AssertLeafAsync("Product", Match("Category.Value", MatchComparison.NotEqual, "文具"), r => S(r, "category") is { } v ? v != "文具" : null, true, Op("!="));
        }

        // ---------------------------------------------------------------- 数値・日付

        [Test]
        public async Task 数値の比較は正確で空の行を含まない([ValueSource(nameof(Comparisons))] MatchComparison comparison)
            => await AssertLeafAsync("Customer", Match("Credit.Value", comparison, 1200000m), r => Cmp(N(r, "与信限度額"), comparison, 1200000m), true,
                comparison == MatchComparison.Equal ? Op("=") : Op("is_not_null"));

        [Test]
        public async Task 小数の比較()
            => await AssertLeafAsync("Customer", Match("Credit.Value", MatchComparison.GreaterThan, 4500000.25m), r => Cmp(N(r, "与信限度額"), MatchComparison.GreaterThan, 4500000.25m), true);

        [Test]
        public async Task 日付の比較は正確で空の行を含まない([ValueSource(nameof(Comparisons))] MatchComparison comparison)
            => await AssertLeafAsync("Customer", Match("Since.Value", comparison, new DateOnly(2020, 7, 15)), r => Cmp(D(r, "取引開始日"), comparison, new DateOnly(2020, 7, 15)), true, "2020-07-15");

        [Test]
        public async Task 列の種類で表せない値はどの行とも一致しない()
        {
            Assert.That(await IdsBySqlAsync("\"与信限度額\" = @p0", "abc"), Is.Empty);
            Assert.That(await IdsBySqlAsync("\"取引開始日\" = @p0", "2020-13-45"), Is.Empty);
        }

        // ---------------------------------------------------------------- 日時・時刻

        [Test]
        public async Task 日時の秒が0の以上と未満は正確()
        {
            var at = new DateTime(2026, 6, 5, 13, 0, 0);
            await AssertLeafAsync("Order", Match("DueAt.Value", MatchComparison.GreaterThanOrEqual, at), r => Cmp(DT(r, "納期日時"), MatchComparison.GreaterThanOrEqual, at), true, "2026-06-05T13:00");
            await AssertLeafAsync("Order", Match("DueAt.Value", MatchComparison.LessThan, at), r => Cmp(DT(r, "納期日時"), MatchComparison.LessThan, at), true, "2026-06-05T13:00");
        }

        [TestCase(MatchComparison.Equal, 0)]
        [TestCase(MatchComparison.NotEqual, 0)]
        [TestCase(MatchComparison.LessThanOrEqual, 0)]
        [TestCase(MatchComparison.GreaterThan, 0)]
        [TestCase(MatchComparison.GreaterThanOrEqual, 30)]
        [TestCase(MatchComparison.LessThan, 30)]
        public async Task 日時のそれ以外の比較は広めに読んでメモリで評価する(MatchComparison comparison, int second)
        {
            var at = new DateTime(2026, 6, 5, 13, 0, second);
            await AssertLeafAsync("Order", Match("DueAt.Value", comparison, at), r => Cmp(DT(r, "納期日時"), comparison, at), false);
        }

        [Test]
        public async Task 時刻の秒が0の以上と未満は正確()
        {
            var at = new TimeOnly(12, 0);
            await AssertLeafAsync("Order", Match("VisitTime.Value", MatchComparison.GreaterThanOrEqual, at), r => Cmp(T(r, "訪問時刻"), MatchComparison.GreaterThanOrEqual, at), true, "12:00");
            await AssertLeafAsync("Order", Match("VisitTime.Value", MatchComparison.LessThan, at), r => Cmp(T(r, "訪問時刻"), MatchComparison.LessThan, at), true, "12:00");
        }

        [TestCase(MatchComparison.Equal)]
        [TestCase(MatchComparison.NotEqual)]
        [TestCase(MatchComparison.LessThanOrEqual)]
        [TestCase(MatchComparison.GreaterThan)]
        public async Task 時刻のそれ以外の比較は広めに読んでメモリで評価する(MatchComparison comparison)
        {
            var at = new TimeOnly(10, 15);
            await AssertLeafAsync("Order", Match("VisitTime.Value", comparison, at), r => Cmp(T(r, "訪問時刻"), comparison, at), false);
        }

        // ---------------------------------------------------------------- 空の判定

        [TestCase("Since", "取引開始日")]
        [TestCase("Credit", "与信限度額")]
        [TestCase("Category", "区分")]
        [TestCase("Address", "住所")]
        [TestCase("Tags", "業種タグ")]
        [TestCase("Owner", "担当者")]
        [TestCase("Department", "担当部署")]
        public async Task 空と空でないは正確(string field, string key)
        {
            await AssertLeafAsync("Customer", Match(field + ".Value", MatchComparison.Equal, null), r => S(r, key) == null && r[key]?["val"] is not JsonObject || IsEmptyList(r, key), true, Op("is_null"));
            await AssertLeafAsync("Customer", Match(field + ".Value", MatchComparison.NotEqual, null), r => !(S(r, key) == null && r[key]?["val"] is not JsonObject || IsEmptyList(r, key)), true, Op("is_not_null"));
        }

        //users / groups の値は {"users": {"item": [...]}} の形
        static bool IsEmptyList(JsonObject r, string key)
            => r[key]?["val"] is JsonObject o && o.Select(e => e.Value?["item"]).OfType<JsonArray>().All(e => e.Count == 0);

        [Test]
        public async Task 添付と自動計算の空の判定と表部品の拒否()
        {
            async Task<List<string>> OrdersBySqlAsync(string where)
                => (await _h.Accessor.QueryAsync(TestConnections.DataSourceName, $"""select "$id" from "Order" where {where}""", new()))
                    .Select(e => Convert.ToString(e["$id"], CultureInfo.InvariantCulture)!).ToList();

            //添付は is_null に写す
            Assert.That(await OrdersBySqlAsync("\"資料\" is not null"), Is.EquivalentTo(new[] { "1", "5" }));
            Assert.That(_h.Reads("list_data", "@orders").Last().Get("filter"), Does.Contain(Op("is_not_null")));
            //自動計算は写さない (メモリ)。表部品は一覧の応答に値が入るとは限らないので断る
            _h.Mock.ClearRequests();
            var e = Assert.ThrowsAsync<DeskNetsException>(() => OrdersBySqlAsync("\"明細\" is null"))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported));
            Assert.That(await OrdersBySqlAsync("\"合計金額\" is null"), Is.Empty);
            Assert.That(_h.Reads("list_data", "@orders").Select(e => e.Get("filter")), Is.All.Null);
        }

        [Test]
        public void 複数選択の値の比較は断る()
        {
            var e = Assert.ThrowsAsync<DeskNetsException>(() => IdsAsync("Customer", Match("Tags.Value", MatchComparison.Equal, "卸")))!;
            Assert.That(e.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported));
            var like = Assert.ThrowsAsync<DeskNetsException>(() => IdsAsync("Customer", Match("Owner.Value", MatchComparison.Like, "山田")))!;
            Assert.That(like.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported));
        }

        // ---------------------------------------------------------------- or / not / 組み合わせ

        [Test]
        public async Task orはメモリで評価しandの写せる子は送る()
        {
            var condition = MultiMatchCondition.And(
                Match("Category.Value", MatchComparison.Equal, "法人"),
                MultiMatchCondition.Or(Match("Rank.Value", MatchComparison.Equal, "A"), Match("Credit.Value", MatchComparison.LessThan, 1000000m)));

            await AssertLeafAsync("Customer", condition,
                r => S(r, "区分") is { } c && c == "法人" && (S(r, "ランク") == "A" || Cmp(N(r, "与信限度額"), MatchComparison.LessThan, 1000000m) == true), false, "法人");
        }

        [Test]
        public async Task notは比較まで押し下げる()
        {
            //not (rank = A and credit > 1000000) = rank != A or credit <= 1000000 (or なのでメモリ)
            var not = Not(MultiMatchCondition.And(Match("Rank.Value", MatchComparison.Equal, "A"), Match("Credit.Value", MatchComparison.GreaterThan, 1000000m)));
            await AssertLeafAsync("Customer", not, r =>
            {
                bool? a = S(r, "ランク") is { } rank ? rank == "A" : null;
                var b = Cmp(N(r, "与信限度額"), MatchComparison.GreaterThan, 1000000m);
                bool? and = a == false || b == false ? false : a == true && b == true ? true : null;
                return and == null ? null : !and;
            }, false);
            //not (rank = A or since < 2020-01-01) = rank != A and since >= 2020-01-01 (正確)
            var notOr = Not(MultiMatchCondition.Or(Match("Rank.Value", MatchComparison.Equal, "A"), Match("Since.Value", MatchComparison.LessThan, new DateOnly(2020, 1, 1))));
            await AssertLeafAsync("Customer", notOr, r => S(r, "ランク") is { } rank && rank != "A" && Cmp(D(r, "取引開始日"), MatchComparison.GreaterThanOrEqual, new DateOnly(2020, 1, 1)) == true, true,
                Op("!="), Op(">="));
            //否定の否定
            await AssertLeafAsync("Customer", Not(Not(Match("Rank.Value", MatchComparison.Equal, "C"))), r => S(r, "ランク") == "C", true);
        }

        // ---------------------------------------------------------------- 乱数の条件と SQL の 3 値の論理の突き合わせ

        sealed record Case(MatchConditionBase Condition, Func<JsonObject, bool?> Evaluate, string Text);

        sealed class Generator(int seed)
        {
            readonly Random _random = new(seed);

            public Case Next() => Node(0);

            Case Node(int depth)
            {
                var r = _random.Next(depth == 0 ? 3 : 5);
                if (depth >= 3 || r >= 3) return Leaf();
                if (r == 0)
                {
                    var child = Node(depth + 1);
                    return new Case(Not(child.Condition), row => !child.Evaluate(row), $"not ({child.Text})");
                }
                var children = Enumerable.Range(0, 2 + _random.Next(2)).Select(_ => Node(depth + 1)).ToList();
                if (r == 1)
                {
                    return new Case(MultiMatchCondition.And(children.Select(e => e.Condition).ToArray()), row =>
                    {
                        var values = children.Select(e => e.Evaluate(row)).ToList();
                        return values.Any(e => e == false) ? false : values.All(e => e == true) ? true : null;
                    }, "(" + string.Join(" and ", children.Select(e => e.Text)) + ")");
                }
                return new Case(MultiMatchCondition.Or(children.Select(e => e.Condition).ToArray()), row =>
                {
                    var values = children.Select(e => e.Evaluate(row)).ToList();
                    return values.Any(e => e == true) ? true : values.All(e => e == false) ? false : null;
                }, "(" + string.Join(" or ", children.Select(e => e.Text)) + ")");
            }

            T Pick<T>(params T[] values) => values[_random.Next(values.Length)];

            Case Leaf()
            {
                switch (_random.Next(9))
                {
                    case 0:
                        {
                            var c = Pick(Comparisons);
                            var n = Pick(0m, 600000m, 1200000m, 4500000.5m);
                            return new Case(Match("Credit.Value", c, n), row => Cmp(N(row, "与信限度額"), c, n), $"credit {c} {n}");
                        }
                    case 1:
                        {
                            var c = Pick(Comparisons);
                            var d = Pick(new DateOnly(2018, 11, 20), new DateOnly(2021, 1, 1), new DateOnly(2026, 2, 1));
                            return new Case(Match("Since.Value", c, d), row => Cmp(D(row, "取引開始日"), c, d), $"since {c} {d:yyyy-MM-dd}");
                        }
                    case 2:
                        {
                            var c = Pick(MatchComparison.Equal, MatchComparison.NotEqual);
                            var s = Pick("A", "B", "C");
                            return new Case(Match("Rank.Value", c, s), row => S(row, "ランク") is { } v ? (v == s) == (c == MatchComparison.Equal) : null, $"rank {c} {s}");
                        }
                    case 3:
                        {
                            var c = Pick(MatchComparison.In, MatchComparison.NotIn);
                            var values = Pick(new List<string> { "法人" }, new List<string> { "個人", "官公庁" });
                            return new Case(Match("Category.Value", c, values), row => S(row, "区分") is { } v ? values.Contains(v) == (c == MatchComparison.In) : null,
                                $"category {c} ({string.Join(",", values)})");
                        }
                    case 4:
                        {
                            var text = Pick("株式会社", "港南", "物産", "該当なし");
                            return new Case(Match("Name.Value", MatchComparison.Like, text), row => Like(S(row, "顧客名"), text), $"name like {text}");
                        }
                    case 5:
                        {
                            var text = Pick("東京", "大阪", "市");
                            return new Case(Match("Address.Value", MatchComparison.Like, text), row => Like(S(row, "住所"), text), $"address like {text}");
                        }
                    case 6:
                        {
                            var (field, key) = Pick(("Credit", "与信限度額"), ("Since", "取引開始日"), ("Category", "区分"), ("Address", "住所"), ("Phone", "電話番号"));
                            var isNull = _random.Next(2) == 0;
                            return new Case(Match(field + ".Value", isNull ? MatchComparison.Equal : MatchComparison.NotEqual, null), row => (S(row, key) == null) == isNull, $"{field} {(isNull ? "is null" : "is not null")}");
                        }
                    case 7:
                        {
                            var c = Pick(MatchComparison.Equal, MatchComparison.NotEqual);
                            var s = Pick("03-0000-0001", "06-0000-0003", "000");
                            return new Case(Match("Phone.Value", c, s), row => S(row, "電話番号") is { } v ? (v == s) == (c == MatchComparison.Equal) : null, $"phone {c} {s}");
                        }
                    default:
                        {
                            var c = Pick(MatchComparison.In, MatchComparison.NotIn);
                            var values = Pick(new List<decimal> { 0m, 300000m }, new List<decimal> { 5000000m, 8000000m, 150000m });
                            return new Case(Match("Credit.Value", c, values), row => N(row, "与信限度額") is { } v ? values.Contains(v) == (c == MatchComparison.In) : null,
                                $"credit {c} ({string.Join(",", values)})");
                        }
                }
            }
        }

        async Task<List<string>> RandomFailuresAsync(int seed, int count)
        {
            var generator = new Generator(seed);
            var failures = new List<string>();
            for (var i = 0; i < count; i++)
            {
                var c = generator.Next();
                var expected = Expected("Customer", c.Evaluate);
                try
                {
                    var ids = await IdsAsync("Customer", c.Condition);
                    if (!ids.SequenceEqual(expected)) failures.Add($"{c.Text}: expected [{string.Join(",", expected)}] but [{string.Join(",", ids)}]");
                    var page = await _h.IO.GetListAsync(new SearchCondition("Customer") { Condition = c.Condition, LimitCount = 4 }, 1);
                    if (page.TotalCount != expected.Count || !page.Items.Select(Id).SequenceEqual(expected.Skip(4).Take(4)))
                        failures.Add($"{c.Text}: page expected [{string.Join(",", expected.Skip(4).Take(4))}] / {expected.Count} but [{string.Join(",", page.Items.Select(Id))}] / {page.TotalCount}");
                }
                catch (Exception e)
                {
                    failures.Add($"{c.Text}: {e.GetType().Name} {e.Message}");
                }
            }
            return failures;
        }

        [TestCase(1)]
        [TestCase(2)]
        [TestCase(3)]
        public async Task 乱数の条件でもSQLの3値の論理と同じ結果(int seed)
        {
            var failures = await RandomFailuresAsync(seed, 60);
            Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
        }

        // ---------------------------------------------------------------- モックの「実物で未確認の動き」を切り替える

        [TestCase("EmptyMatchesNegation")]
        [TestCase("EmptyMatchesComparison")]
        [TestCase("EmptyFirstInAscending")]
        public async Task 空の行の扱いが違うサーバーでも結果は同じ(string setting)
        {
            switch (setting)
            {
                case "EmptyMatchesNegation": _h.Mock.Settings.EmptyMatchesNegation = !_h.Mock.Settings.EmptyMatchesNegation; break;
                case "EmptyMatchesComparison": _h.Mock.Settings.EmptyMatchesComparison = !_h.Mock.Settings.EmptyMatchesComparison; break;
                default: _h.Mock.Settings.EmptyFirstInAscending = !_h.Mock.Settings.EmptyFirstInAscending; break;
            }

            var failures = await RandomFailuresAsync(11, 60);
            Assert.That(failures, Is.Empty, string.Join(Environment.NewLine, failures));
            //否定・大小の比較の葉 (空の行が混ざりうるもの) を 1 つずつ
            await AssertLeafAsync("Customer", Match("Phone.Value", MatchComparison.NotEqual, "03-0000-0001"), r => S(r, "電話番号") is { } v ? v != "03-0000-0001" : null, true);
            await AssertLeafAsync("Customer", Not(Match("Address.Value", MatchComparison.Like, "東京")), r => Like(S(r, "住所"), "東京") is { } v ? !v : null, true);
            await AssertLeafAsync("Customer", Match("Category.Value", MatchComparison.NotIn, new List<string> { "法人" }), r => S(r, "区分") is { } v ? v != "法人" : null, true);
            foreach (var c in Comparisons)
            {
                await AssertLeafAsync("Customer", Match("Credit.Value", c, 1200000m), r => Cmp(N(r, "与信限度額"), c, 1200000m), true);
                await AssertLeafAsync("Customer", Match("Since.Value", c, new DateOnly(2020, 7, 15)), r => Cmp(D(r, "取引開始日"), c, new DateOnly(2020, 7, 15)), true);
            }
        }

        [Test]
        public async Task サーバーの並びで空が並ぶ位置はサーバーのもの()
        {
            async Task<List<DateOnly?>> SinceAsync()
            {
                var search = new SearchCondition("Customer") { LimitCount = null };
                search.SortConditions.Add(new SortCondition { Variable = "Since.Value" });
                return (await _h.IO.GetListAsync(search, 0)).Items.Select(e => Field<DateFieldData>(e, "Since")?.Value).ToList();
            }
            var nonEmpty = _h.Records(MockHarness.CustomerApp).Select(e => D(e, "取引開始日")).Where(e => e != null).OrderBy(e => e).ToList();
            var emptyCount = _h.Records(MockHarness.CustomerApp).Count(e => D(e, "取引開始日") == null);

            //既定のモック: 昇順で空が先
            var first = await SinceAsync();
            Assert.That(first, Is.EqualTo(Enumerable.Repeat<DateOnly?>(null, emptyCount).Concat(nonEmpty)));

            _h.Mock.Settings.EmptyFirstInAscending = false;
            var last = await SinceAsync();
            Assert.That(last, Is.EqualTo(nonEmpty.Concat(Enumerable.Repeat<DateOnly?>(null, emptyCount))));

            //メモリで並べるとき (2 つの項目) は PostgreSQL と同じく昇順で空が後
            var search = new SearchCondition("Customer") { LimitCount = null };
            search.SortConditions.Add(new SortCondition { Variable = "Since.Value" });
            search.SortConditions.Add(new SortCondition { Variable = "Code.Value" });
            _h.Mock.Settings.EmptyFirstInAscending = true;
            var memory = (await _h.IO.GetListAsync(search, 0)).Items.Select(e => Field<DateFieldData>(e, "Since")?.Value).ToList();
            Assert.That(memory, Is.EqualTo(nonEmpty.Concat(Enumerable.Repeat<DateOnly?>(null, emptyCount))));
        }

        [Test]
        public async Task 大文字小文字を区別しないサーバーではサーバーに任せた文字の比較がサーバーの意味になる()
        {
            //既定のモック (区別する) では序数の一致
            Assert.That(await IdsAsync("Customer", Match("Name.Value", MatchComparison.Like, "blue")), Is.EqualTo(new[] { "14" }));
            Assert.That(await IdsAsync("Customer", Match("Name.Value", MatchComparison.Equal, "blue harbor 物流")), Is.EqualTo(new[] { "14" }));

            _h.Mock.Settings.IgnoreCase = true;
            //サーバーに任せる比較 (正確に写せる条件) は AppSuite の比較の意味 (CLAUDE.md「AppSuite の「含む」の意味になる」)
            Assert.That(await IdsAsync("Customer", Match("Name.Value", MatchComparison.Like, "blue")), Is.EqualTo(new[] { "14", "13" }));
            //メモリで評価する比較 (or の中) は序数のまま
            var or = MultiMatchCondition.Or(Match("Name.Value", MatchComparison.Like, "blue"), Match("Credit.Value", MatchComparison.Equal, -1m));
            Assert.That(await IdsAsync("Customer", or), Is.EqualTo(new[] { "14" }));
        }
    }
}
