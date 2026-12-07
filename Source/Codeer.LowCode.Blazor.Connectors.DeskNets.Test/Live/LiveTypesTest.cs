using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>T. 部品の種類の読み書き (P2「CLB実機試験・全部品」)。</summary>
    public class LiveTypesTest : LiveBase
    {
        protected override DesignData CreateDesign()
        {
            var d = new DesignData();
            LiveDesigns.AddAllParts(d);
            return d;
        }

        static readonly Dictionary<string, string> AllIds = new() { ["ALL-1"] = "1", ["ALL-2"] = "2", ["ALL-3"] = "3", ["ALL-4"] = "4" };

        static ListFieldData Lines(ModuleData data) => Field<ListFieldData>(data, "Lines") ?? new ListFieldData();

        static JsonObject LineJson(ModuleData line) => JsonNode.Parse(Field<JsonFieldData>(line, "Json")!.Value!)!.AsObject();

        static string? RowId(ModuleData line) => LineJson(line)["$id"]?.GetValue<string>();

        static string? Json(JsonNode? node) => node?.ToJsonString();

        static List<string?> Ids(JsonNode? array) => array?.AsArray().Select(e => e!["id"]?.GetValue<string>()).ToList() ?? new();

        /// <summary>基準行の全部品の値を、準備の値と比べる (詳細でも一覧でも同じ値になるはずの部品)。</summary>
        static void AssertScalars(ModuleData r, string code)
        {
            var actual = (Text(r, "Text"), Text(r, "Radio"), Text(r, "Select"), Json(JsonOf(r, "Check")), Num(r, "Num"),
                Field<DateFieldData>(r, "Date")?.Value, Field<TimeFieldData>(r, "Time")?.Value, Field<DateTimeFieldData>(r, "DateTime")?.Value, Text(r, "CalcNum"), Text(r, "CalcText"));
            var expected = code switch
            {
                "ALL-1" => ("abc", "赤", "A", """["x","y"]""", (decimal?)10m, (DateOnly?)new DateOnly(2026, 1, 10), (TimeOnly?)new TimeOnly(9, 0), (DateTime?)new DateTime(2026, 1, 10, 9, 0, 0), "20", "abc赤"),
                "ALL-2" => ("ABC", "青", "B", null, 20m, new DateOnly(2026, 1, 20), new TimeOnly(9, 30), new DateTime(2026, 1, 10, 9, 30, 0), "40", "ABC青"),
                "ALL-3" => (null, null, "D", """["z"]""", null, null, null, null, null, null),
                "ALL-4" => ("abc", "赤", "A", """["x"]""", 10m, new DateOnly(2026, 1, 10), new TimeOnly(18, 15), new DateTime(2026, 1, 10, 18, 15, 0), "20", "abc赤"),
                _ => throw new ArgumentException(code),
            };
            Assert.That(actual, Is.EqualTo(expected), code + " の値 (文字・ラジオ・プルダウン・チェック・数値・日付・時刻・日時・計算数値・計算文字)");
            if (code == "ALL-1")
            {
                Assert.That((Text(r, "Multi"), Text(r, "Rich"), Json(JsonOf(r, "List"))), Is.EqualTo(("テスト本文", "テスト装飾", """["p"]""")));
                Assert.That(Ids(JsonOf(r, "Users")), Is.EqualTo(new[] { TestUserId }));
                Assert.That(JsonOf(r, "Users")![0]!["name"]!.GetValue<string>(), Is.EqualTo(TestUserName));
                Assert.That(Ids(JsonOf(r, "Groups")), Is.EqualTo(new[] { TestGroupId }));
            }
            else
            {
                Assert.That((Text(r, "Multi"), Text(r, "Rich"), Text(r, "List"), Text(r, "Users"), Text(r, "Groups")), Is.EqualTo(((string?)null, (string?)null, (string?)null, (string?)null, (string?)null)), code + " の空の部品");
            }
        }

        async Task<ModuleData> DetailAsync(string code) => (await ByIdAsync("All", AllIds[code])).Single();

        // ---------------------------------------------------------------- T1

        [Test, Order(1)]
        public async Task T1_定義は型の表どおりの列になる()
        {
            var columns = (await Connector.GetTableDefinitionAsync("AllParts"))!.Columns.ToDictionary(e => e.Name);
            var parts = (await Connection.GetTableDefinitionAsync("AllParts")).Columns.ToDictionary(e => e.Name);
            foreach (var c in parts.Values) Record("T1 列", $"{c.Name} {c.PartType} {columns[c.Name].NetTypeFullName} {columns[c.Name].RawDbTypeName} 読み取り専用={c.IsReadOnly}");

            var expected = new (string Name, Type Type, bool ReadOnly)[]
            {
                ("$id", typeof(decimal), true), ("$revision", typeof(decimal), true),
                ("登録日時", typeof(DateTime), true), ("登録者", typeof(string), true), ("更新日時", typeof(DateTime), true), ("更新者", typeof(string), true),
                ("試験コード", typeof(string), false), ("文字", typeof(string), false), ("複数行", typeof(string), false), ("リッチ", typeof(string), false),
                ("ラジオ", typeof(string), false), ("プルダウン", typeof(string), false), ("チェック", typeof(string), false), ("リスト", typeof(string), false),
                ("数値", typeof(decimal), false), ("日付", typeof(DateOnly), false), ("時刻", typeof(TimeOnly), false), ("日時", typeof(DateTime), false),
                ("ユーザー", typeof(string), false), ("組織", typeof(string), false), ("添付", typeof(string), false), ("明細", typeof(string), false),
                ("計算数値", typeof(string), true), ("計算文字", typeof(string), true), ("子一覧", typeof(string), true),
            };
            Assert.That(parts.Keys, Is.EquivalentTo(expected.Select(e => e.Name)));
            foreach (var (name, type, readOnly) in expected)
            {
                Assert.That(columns[name].NetTypeFullName, Is.EqualTo(type.FullName), name + " の型");
                Assert.That(parts[name].IsReadOnly, Is.EqualTo(readOnly), name + " の読み取り専用");
            }
            Assert.That(columns["添付"].RawDbTypeName, Is.EqualTo("desknets_files"));
            Assert.That(parts["チェック"].Options, Is.EqualTo(new[] { "x", "y", "z" }));
            Assert.That(parts["ラジオ"].Options, Is.EqualTo(new[] { "赤", "青", "緑" }));
            Assert.That(parts["時刻"].TimeUnit, Is.EqualTo(1));
            Assert.That(parts["明細"].Children!.Select(e => (e.Name, e.Kind)), Is.SupersetOf(new[]
            {
                ("品名", DeskNetsColumnKind.String), ("数量", DeskNetsColumnKind.Number), ("納期", DeskNetsColumnKind.Date), ("資料", DeskNetsColumnKind.Files),
            }));
        }

        // ---------------------------------------------------------------- T2

        [Test, Order(2)]
        public async Task T2_基準行を詳細で読むと準備の値と一致する()
        {
            foreach (var code in AllCodes)
            {
                var r = await DetailAsync(code);
                Assert.That(Text(r, "Code"), Is.EqualTo(code));
                AssertScalars(r, code);
            }

            var all1 = await DetailAsync("ALL-1");
            var files = JsonOf(all1, "Files")!.AsArray();
            Record("T2 ALL-1 添付", files.ToJsonString());
            Assert.That(files.Select(e => (e!["name"]!.GetValue<string>(), e["size"]!.GetValue<long>())), Is.EqualTo(new[] { ("CLB-test-attachment.txt", 24L) }));
            Assert.That(files[0]!["id"]!.GetValue<string>(), Is.Not.Empty);
            Assert.That(files[0]!.AsObject().ContainsKey("url"), Is.False, "url は列の値に入れない");

            var lines1 = Lines(all1).Children;
            Assert.That(lines1.Select(e => (Text(e, "ItemName"), Num(e, "Qty"), Field<DateFieldData>(e, "Due")?.Value)),
                Is.EqualTo(new[] { ("りんご", (decimal?)3m, (DateOnly?)new DateOnly(2026, 2, 1)), ("みかん", 5m, null) }));
            Assert.That(lines1.Select(RowId), Has.All.Not.Null.And.All.Not.Empty);
            Record("T2 ALL-1 明細の行の $id", string.Join(",", lines1.Select(RowId)));

            var lines2 = Lines(await DetailAsync("ALL-2")).Children;
            Assert.That(lines2.Select(e => (Text(e, "ItemName"), Num(e, "Qty"), Field<DateFieldData>(e, "Due")?.Value)),
                Is.EqualTo(new[] { ("ぶどう", (decimal?)1m, (DateOnly?)new DateOnly(2026, 3, 1)) }));

            Assert.That(Lines(await DetailAsync("ALL-3")).Children, Is.Empty);
            Assert.That(Lines(await DetailAsync("ALL-4")).Children, Is.Empty);

            //参照データ一覧 (子一覧) は詳細で値が入る
            var children = JsonOf(all1, "Children");
            Record("T2 ALL-1 子一覧", children?.ToJsonString() ?? "null");
            Assert.That(children!.AsArray().Select(e => e!["試験コード"]?.GetValue<string>()), Is.EquivalentTo(new[] { "REF-1", "REF-2" }));
            //登録者は [{"id","name"}]
            Assert.That(Ids(JsonOf(all1, "CreatedBy")), Has.Count.EqualTo(1));
        }

        // ---------------------------------------------------------------- T3

        [Test, Order(3)]
        public async Task T3_一覧で読むと詳細と同じ値で一覧が返さない部品は空()
        {
            //部分一致 (includes) はサーバーに任せるので list_data で読む
            var rows = await ListAsync("All", Match("Code.Value", MatchComparison.Like, "ALL-"), new SortCondition { Variable = "Code.Value" });
            Assert.That(ListRequests(), Has.Some.Contains("action=list_data"));
            Assert.That(HttpLines(), Has.None.Contains("action=get_data"));
            Assert.That(rows.Select(e => Text(e, "Code")), Is.EqualTo(AllCodes));
            foreach (var r in rows)
            {
                var code = Text(r, "Code")!;
                AssertScalars(r, code);
                Record($"T3 一覧 {code}", $"明細の行={Lines(r).Children.Count} 添付={JsonOf(r, "Files")?.ToJsonString() ?? "null"} 子一覧={Text(r, "Children") ?? "null"}");
            }
            var all1 = rows[0];
            //添付は一覧でも返る (LiveTest で確かめた)
            Assert.That(JsonOf(all1, "Files")!.AsArray().Select(e => e!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "CLB-test-attachment.txt" }));
            //参照データ一覧は詳細 (get_data) でだけ値が入る (CLAUDE.md の型の表)
            Assert.That(Text(all1, "Children"), Is.Null, "一覧では子一覧は空");
            //表部品は一覧で返れば詳細と同じ行、返らなければ空 (記録)
            var lines = Lines(all1).Children;
            Assert.That(lines.Count, Is.EqualTo(0).Or.EqualTo(2));
            if (lines.Count == 2) Assert.That(lines.Select(e => Text(e, "ItemName")), Is.EqualTo(new[] { "りんご", "みかん" }));
        }

        // ---------------------------------------------------------------- T4 / T5 / T8

        static DeskNetsAttachmentsFieldData FilesData(params JsonObject[] items) => new() { Value = new JsonArray(items.Select(e => (JsonNode?)e).ToArray()).ToJsonString() };

        static JsonObject Addition(string name, byte[] content) => new() { ["name"] = name, ["base64"] = Convert.ToBase64String(content), ["contentType"] = "text/plain" };

        [Test, Order(4)]
        public async Task T4_T5_T8_全部の書ける部品に書いて読み直し1つずつ空にする()
        {
            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync("All", code,
                    ("Text", new TextFieldData { Value = "T4文字" }),
                    ("Multi", new TextFieldData { Value = "1行目\n2行目" }),
                    ("Rich", new TextFieldData { Value = "<p>リッチ</p>" }),
                    ("Radio", new TextFieldData { Value = "緑" }),
                    ("Select", new TextFieldData { Value = "C" }),
                    ("Check", new TextFieldData { Value = """["y","z"]""" }),
                    ("List", new TextFieldData { Value = """["q","r"]""" }),
                    ("Num", new NumberFieldData { Value = 12.34m }),
                    ("Date", new DateFieldData { Value = new DateOnly(2026, 2, 3) }),
                    ("Time", new TimeFieldData { Value = new TimeOnly(13, 45) }),
                    ("DateTime", new DateTimeFieldData { Value = new DateTime(2026, 2, 3, 4, 5, 6) }),
                    ("Users", new TextFieldData { Value = $$"""[{"id":"{{TestUserId}}"}]""" }),
                    ("Groups", new TextFieldData { Value = $$"""["{{TestGroupId}}"]""" }));

                var r = (await ByIdAsync("All", id)).Single();
                Record("T4 複数行", Text(r, "Multi") ?? "null");
                Record("T4 リッチ", Text(r, "Rich") ?? "null");
                Assert.That(Text(r, "Text"), Is.EqualTo("T4文字"));
                Assert.That(Text(r, "Multi")?.ReplaceLineEndings("\n"), Is.EqualTo("1行目\n2行目"));
                Assert.That(Text(r, "Rich"), Does.Contain("リッチ"));
                Assert.That((Text(r, "Radio"), Text(r, "Select"), Json(JsonOf(r, "Check")), Json(JsonOf(r, "List"))), Is.EqualTo(("緑", "C", """["y","z"]""", """["q","r"]""")));
                Assert.That(Num(r, "Num"), Is.EqualTo(12.34m));
                Assert.That(Field<DateFieldData>(r, "Date")?.Value, Is.EqualTo(new DateOnly(2026, 2, 3)));
                Assert.That(Field<TimeFieldData>(r, "Time")?.Value, Is.EqualTo(new TimeOnly(13, 45)));
                Assert.That(Field<DateTimeFieldData>(r, "DateTime")?.Value, Is.EqualTo(new DateTime(2026, 2, 3, 4, 5, 0)), "日時は分まで (秒は切り捨て)");
                Assert.That(Ids(JsonOf(r, "Users")), Is.EqualTo(new[] { TestUserId }));
                Assert.That(Ids(JsonOf(r, "Groups")), Is.EqualTo(new[] { TestGroupId }));
                Assert.That(Text(r, "CalcNum"), Is.EqualTo("24.68").Or.EqualTo("24.6800"), "計算数値 = 数値 × 2");
                Record("T4 計算数値", Text(r, "CalcNum") ?? "null");
                Assert.That(Text(r, "CalcText"), Is.EqualTo("T4文字緑"));

                //T8 登録日時・更新日時の秒
                var created = Field<DateTimeFieldData>(r, "Created")?.Value;
                var updated = Field<DateTimeFieldData>(r, "Updated")?.Value;
                Record("T8 登録日時", created?.ToString("yyyy-MM-ddTHH:mm:ss") ?? "null");
                Record("T8 更新日時", updated?.ToString("yyyy-MM-ddTHH:mm:ss") ?? "null");
                Assert.That(created, Is.Not.Null);
                Assert.That(updated, Is.Not.Null);

                //T5 1 つずつ空にする
                var empties = new (string Name, FieldDataBase Data)[]
                {
                    ("Text", new TextFieldData()), ("Multi", new TextFieldData()), ("Rich", new TextFieldData()), ("Num", new NumberFieldData()),
                    ("Date", new DateFieldData()), ("Time", new TimeFieldData()), ("DateTime", new DateTimeFieldData()), ("Radio", new TextFieldData()),
                    ("Select", new TextFieldData()), ("Check", new TextFieldData()), ("List", new TextFieldData()), ("Users", new TextFieldData()), ("Groups", new TextFieldData()),
                };
                var failures = new List<string>();
                foreach (var (name, data) in empties)
                {
                    var result = (await SubmitAsync(Update("All", id, (name, data)))).Single();
                    var after = (await ByIdAsync("All", id)).Single();
                    var value = after.Fields.TryGetValue(name, out var f) ? f switch
                    {
                        TextFieldData t => t.Value,
                        NumberFieldData n => n.Value?.ToString(),
                        DateFieldData d => d.Value?.ToString(),
                        TimeFieldData t => t.Value?.ToString(),
                        DateTimeFieldData t => t.Value?.ToString(),
                        _ => f.ToString(),
                    } : null;
                    Record($"T5 {name} を空に", $"結果={(string.IsNullOrEmpty(result.ExceptionMessage) ? "ok" : result.ExceptionMessage)} 読み直し={value ?? "null"}");
                    if (!string.IsNullOrEmpty(result.ExceptionMessage) || value != null) failures.Add($"{name}: {result.ExceptionMessage} / {value}");
                }
                Assert.That(failures, Is.Empty, "空にできなかった部品");
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }

        // ---------------------------------------------------------------- T6 / T7

        static ModuleData NewLine(string name, decimal? qty, DateOnly? due)
        {
            var line = new ModuleData { Name = "AllLine" };
            line.Fields["ItemName"] = new TextFieldData { Value = name };
            line.Fields["Qty"] = new NumberFieldData { Value = qty };
            line.Fields["Due"] = new DateFieldData { Value = due };
            return line;
        }

        [Test, Order(6)]
        public async Task T6_表部品の行を足し変え消すと行のデータIDが保たれる()
        {
            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync("All", code);
                var lines = new ListFieldData();
                lines.Children.Add(NewLine("一", 1m, new DateOnly(2026, 4, 1)));
                lines.Children.Add(NewLine("二", 2m, null));
                AssertSucceeded((await SubmitAsync(Update("All", id, ("Lines", lines)))).Single());

                var read = Lines((await ByIdAsync("All", id)).Single());
                Assert.That(read.Children.Select(e => (Text(e, "ItemName"), Num(e, "Qty"))), Is.EqualTo(new[] { ("一", (decimal?)1m), ("二", 2m) }));
                var firstId = RowId(read.Children[0]);
                Record("T6 足した行の $id", string.Join(",", read.Children.Select(RowId)));

                read.Children[0].Fields["Qty"] = new NumberFieldData { Value = 10m };
                read.Children.RemoveAt(1);
                read.Children.Add(NewLine("三", 3m, new DateOnly(2026, 4, 3)));
                AssertSucceeded((await SubmitAsync(Update("All", id, ("Lines", read)))).Single());

                var after = Lines((await ByIdAsync("All", id)).Single()).Children;
                Record("T6 変えた後の $id", string.Join(",", after.Select(RowId)));
                Assert.That(after.Select(e => (Text(e, "ItemName"), Num(e, "Qty"), Field<DateFieldData>(e, "Due")?.Value)),
                    Is.EqualTo(new[] { ("一", (decimal?)10m, (DateOnly?)new DateOnly(2026, 4, 1)), ("三", 3m, new DateOnly(2026, 4, 3)) }));
                Assert.That(RowId(after[0]), Is.EqualTo(firstId), "変えた行のデータ ID は保たれる");
                Assert.That(RowId(after[1]), Is.Not.EqualTo(firstId).And.Not.Null);
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }

        [Test, Order(7)]
        public async Task T7_表の中の添付は読めて書く値は使われない()
        {
            var line = Lines(await DetailAsync("ALL-2")).Children.Single();
            var files = LineJson(line)["資料"];
            Record("T7 ALL-2 明細の資料", files?.ToJsonString() ?? "null");
            Assert.That(files!.AsArray().Select(e => e!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "CLB-test-attachment.txt" }));
            Assert.That(files[0]!["id"]!.GetValue<string>(), Is.Not.Empty);

            //表の中の添付に足す値を渡す: 読むだけ (送らない) なので添付は増えない
            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync("All", code);
                var lines = new ListFieldData();
                var newLine = NewLine("添付つき", 1m, null);
                var json = new JsonObject { ["品名"] = "添付つき", ["数量"] = 1, ["資料"] = new JsonArray(Addition("row.txt", Encoding.UTF8.GetBytes("row"))) };
                newLine.Fields["Json"] = new JsonFieldData { Value = json.ToJsonString() };
                lines.Children.Add(newLine);
                var result = (await SubmitAsync(Update("All", id, ("Lines", lines)))).Single();
                Record("T7 表の中の添付に書く値を渡した保存", string.IsNullOrEmpty(result.ExceptionMessage) ? "ok" : result.ExceptionMessage);
                var after = Lines((await ByIdAsync("All", id)).Single()).Children;
                Record("T7 保存後の行", string.Join(" | ", after.Select(e => LineJson(e).ToJsonString())));
                foreach (var row in after)
                    Assert.That(LineJson(row)["資料"]?.AsArray().Count ?? 0, Is.EqualTo(0), "表の中の添付は書かない");
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }

        // ---------------------------------------------------------------- T9 / T10

        [Test, Order(9)]
        public async Task T9_選択肢に無い値はエラーで返る()
        {
            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync("All", code);
                var radio = (await SubmitAsync(Update("All", id, ("Radio", new TextFieldData { Value = "黄" })))).Single();
                Record("T9 ラジオに 黄", string.IsNullOrEmpty(radio.ExceptionMessage) ? "ok" : radio.ExceptionMessage);
                var afterRadio = (await ByIdAsync("All", id)).Single();
                Record("T9 ラジオの読み直し", Text(afterRadio, "Radio") ?? "null");
                Assert.That(radio.ExceptionMessage, Is.Not.Empty, "選択肢に無いラジオの値はエラー");
                Assert.That(Text(afterRadio, "Radio"), Is.Not.EqualTo("黄"));

                //プルダウンの選択肢に無い値 (その他を許すかはアプリの設定。この版は設定が無い) は記録だけ
                var select = (await SubmitAsync(Update("All", id, ("Select", new TextFieldData { Value = "D" })))).Single();
                var afterSelect = (await ByIdAsync("All", id)).Single();
                Record("T9 プルダウンに D", $"{(string.IsNullOrEmpty(select.ExceptionMessage) ? "ok" : select.ExceptionMessage)} 読み直し={Text(afterSelect, "Select") ?? "null"}");
                if (string.IsNullOrEmpty(select.ExceptionMessage)) Assert.That(Text(afterSelect, "Select"), Is.EqualTo("D"), "成功したなら書いた値が読める");
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }

        [Test, Order(10)]
        public async Task T10_同じ名前のファイルを足すと保存が失敗する()
        {
            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync("All", code);
                var first = FilesData(Addition("dup.txt", Encoding.UTF8.GetBytes("1")));
                AssertSucceeded((await SubmitAsync(Update("All", id, ("Files", first)))).Single());
                var again = FilesData(Addition("dup.txt", Encoding.UTF8.GetBytes("2")));
                var second = (await SubmitAsync(Update("All", id, ("Files", again)))).Single();
                Record("T10 同じ名前のファイル", second.ExceptionMessage);
                Assert.That(second.ExceptionMessage, Is.Not.Empty);
                Assert.That(second.ExceptionMessage, Does.Contain("8000128"));
                var files = JsonOf((await ByIdAsync("All", id)).Single(), "Files")!.AsArray();
                Assert.That(files.Select(e => e!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "dup.txt" }));
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }
    }
}
