using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// 実物の desknet's NEO (テスト環境の AppSuite「CLBコネクター実機試験」・アプリ ID 1) を相手にした結合テスト。
    /// DESKNETS_RUN_LIVE=1 のときだけ接続する (接続先の dneo.cgi の URL は環境変数 DESKNETS_TEST_URL、キーは DESKNETS_TEST_ACCESS_KEY。公開リポなので実物の値はコードに書かない)。
    /// 基準行 (CLB-SEED-A/B/C) は読むだけ。書き込みは実行ごとに作る CLB-RUN-&lt;GUID&gt; の行だけで、途中で失敗しても消す。
    /// </summary>
    [Category(Category)]
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class LiveTest
    {
        public const string Category = "DeskNetsLive";
        const string Apps = "LiveCases:1:Name";
        const string Table = "LiveCases";
        const string RunPrefix = "CLB-RUN-";
        static readonly string[] SeedCodes = ["CLB-SEED-A", "CLB-SEED-B", "CLB-SEED-C"];

        DeskNetsConnector _connector = null!;
        TestDbAccessor _accessor = null!;
        DesignData _design = null!;
        ModuleDataIO _io = null!;
        readonly List<string> _http = new();

        class Auth : IAuthenticationContext
        {
            public Task<string> GetCurrentUserIdAsync() => Task.FromResult("live");
        }

        [OneTimeSetUp]
        public void OneTimeSetUp()
        {
            if (Environment.GetEnvironmentVariable("DESKNETS_RUN_LIVE") != "1") Assert.Ignore("DESKNETS_RUN_LIVE=1 のときだけ実機に接続する");
            var url = Environment.GetEnvironmentVariable("DESKNETS_TEST_URL");
            var key = Environment.GetEnvironmentVariable("DESKNETS_TEST_ACCESS_KEY");
            var missing = new[] { ("DESKNETS_TEST_URL", url), ("DESKNETS_TEST_ACCESS_KEY", key) }.Where(e => string.IsNullOrWhiteSpace(e.Item2)).Select(e => e.Item1).ToList();
            if (missing.Count != 0) Assert.Fail($"設定不足: DESKNETS_RUN_LIVE=1 なのに環境変数 {string.Join(" / ", missing)} がない");

            var settings = MockHarness.CreateSettings($"Url={url};AccessKey={key};Apps={Apps}");
            //送った要求の操作と HTTP の状態だけを記録する (キー・本文は残さない)
            var connection = new DeskNetsConnection(settings, new StatusLogHandler(_http, new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }));
            _connector = new DeskNetsConnector(connection);
            _accessor = new TestDbAccessor([]) { Connectors = [_connector] };
            _design = CreateDesign();
            _io = new ModuleDataIO(_design, new Auth(), _accessor, null!);
        }

        [OneTimeTearDown]
        public void OneTimeTearDown() => _accessor?.Dispose();

        [SetUp]
        public void SetUp() => _http.Clear();

        [TearDown]
        public void TearDown()
        {
            if (TestContext.CurrentContext.Result.Outcome.Status == NUnit.Framework.Interfaces.TestStatus.Passed) return;
            TestContext.Out.WriteLine("送った要求 (操作 → HTTP の状態):");
            lock (_http) foreach (var e in _http) TestContext.Out.WriteLine("  " + e);
        }

        static ModuleDesign Module(string name)
            => new() { Name = name, DataSourceName = TestConnections.DataSourceName, DbTable = Table, CanCreate = true, CanUpdate = true, CanDelete = true };

        static DesignData CreateDesign()
        {
            var d = new DesignData();
            var modules = (IEditableModuleDesign)d.Modules;
            var cases = Module("LiveCase");
            cases.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            cases.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            cases.Fields.Add(new TextFieldDesign { Name = "Category", DbColumn = "分類" });
            cases.Fields.Add(new NumberFieldDesign { Name = "Quantity", DbColumn = "数量" });
            cases.Fields.Add(new DeskNetsAttachmentsFieldDesign { Name = "Files", DbColumn = "添付" });
            modules.Add(cases);

            var locked = Module("LiveCaseLocked");
            locked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            locked.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            locked.Fields.Add(new NumberFieldDesign { Name = "Quantity", DbColumn = "数量" });
            locked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(locked);
            return d;
        }

        // ---------------------------------------------------------------- 道具

        static MatchConditionBase CodeIn(params string[] codes)
            => MultiMatchCondition.Or(codes.Select(e => (MatchConditionBase)Match("Code.Value", MatchComparison.Equal, e)).ToArray());

        static MatchConditionBase SeedRows() => CodeIn(SeedCodes);

        async Task<List<ModuleData>> ListAsync(string module, MatchConditionBase? condition, int? limit = null, int page = 0, params SortCondition[] sorts)
        {
            var search = new SearchCondition(module) { LimitCount = limit };
            if (condition != null) search.Condition = condition;
            search.SortConditions.AddRange(sorts);
            return (await _io.GetListAsync(search, page)).Items;
        }

        Task<List<ModuleData>> ByIdAsync(string module, string id) => ListAsync(module, MultiMatchCondition.And(Match("Id.Value", MatchComparison.Equal, id)));

        static decimal? Quantity(ModuleData data) => Field<NumberFieldData>(data, "Quantity")?.Value;

        static long Revision(ModuleData data) => Convert.ToInt64(Field<OptimisticLockingFieldData>(data, SystemFieldNames.OptimisticLocking)!.GetValue(), CultureInfo.InvariantCulture);

        static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        Task<List<ModuleSubmitResult>> SubmitAsync(params ModuleSubmitData[] data) => _io.SubmitWithTransactionAsync(data.ToList());

        static string NewRunCode() => RunPrefix + Guid.NewGuid().ToString("N");

        /// <summary>試験コードの一時行を作って Id を返す。結果が分からない失敗は同じ試験コードで照合してから 1 回だけやり直す。</summary>
        async Task<string> AddRunRowAsync(string code, decimal quantity, string category = "試験")
        {
            for (var attempt = 0; ; attempt++)
            {
                var result = (await SubmitAsync(Add("LiveCase",
                    ("Code", new TextFieldData { Value = code }),
                    ("Category", new TextFieldData { Value = category }),
                    ("Quantity", new NumberFieldData { Value = quantity })))).Single();
                if (string.IsNullOrEmpty(result.ExceptionMessage)) return result.DestinationId;

                var existing = await ListAsync("LiveCase", CodeIn(code));
                if (existing.Count == 1) return Id(existing[0]);
                if (existing.Count > 1 || attempt > 0) Assert.Fail($"一時行の作成に失敗: {result.ExceptionMessage} (同じ試験コードの行 {existing.Count} 件)");
                TestContext.Out.WriteLine($"作成に失敗したので照合してやり直す: {result.ExceptionMessage}");
            }
        }

        /// <summary>その試験コードの行を全部消す (後始末。失敗しても例外にしない)。</summary>
        async Task CleanupAsync(string code)
        {
            try
            {
                foreach (var row in await ListAsync("LiveCase", CodeIn(code)))
                {
                    var result = (await SubmitAsync(Delete("LiveCase", Id(row)))).Single();
                    if (!string.IsNullOrEmpty(result.ExceptionMessage)) TestContext.Out.WriteLine($"後始末の削除に失敗: {code} {Id(row)} {result.ExceptionMessage}");
                }
            }
            catch (Exception e)
            {
                TestContext.Out.WriteLine($"後始末に失敗: {code} {Describe(e)}");
            }
        }

        static string Describe(Exception e)
            => FindDeskNetsException(e) is { } d
                ? $"DeskNetsException Kind={d.Kind} HTTP={(d.StatusCode is { } s ? ((int)s).ToString(CultureInfo.InvariantCulture) : "-")} errorno={d.ErrorNo} message={d.ErrorMessage} add={d.ErrorMessageAdd} ({d.Message})"
                : $"{e.GetType().Name}: {e.Message}";

        // ---------------------------------------------------------------- 1. 接続と定義

        [Test, Order(1)]
        public async Task 定義はデータIDと4つの部品を返し読んだIDで同じ行を読める()
        {
            var definition = await _connector.GetTableDefinitionAsync(Table);

            Assert.That(definition, Is.Not.Null);
            var names = definition!.Columns.Select(e => e.Name).ToList();
            TestContext.Out.WriteLine("列: " + string.Join(", ", definition.Columns.Select(e => $"{e.Name}({e.NetTypeFullName})")));
            Assert.That(names.Take(2), Is.EqualTo(new[] { "$id", "$revision" }));
            Assert.That(names, Is.SupersetOf(new[] { "試験コード", "分類", "数量", "添付" }));

            var seedA = (await ListAsync("LiveCase", CodeIn("CLB-SEED-A"))).Single();
            var again = (await ByIdAsync("LiveCase", Id(seedA))).Single();
            Assert.That((Text(again, "Code"), Text(again, "Category"), Quantity(again)), Is.EqualTo(("CLB-SEED-A", "東", (decimal?)10m)));
            Assert.That(Field<DeskNetsAttachmentsFieldData>(again, "Files")?.Value ?? "[]", Is.EqualTo("[]"));
        }

        // ---------------------------------------------------------------- 2. 検索・並べ替え・集計

        [Test, Order(2)]
        public async Task 基準行を数量の降順で並べ飛ばして読み分類で絞って集計する()
        {
            var desc = new SortCondition { Variable = "Quantity.Value", IsDescending = true };

            var all = await ListAsync("LiveCase", SeedRows(), null, 0, desc);
            Assert.That(all.Select(e => (Text(e, "Code"), Text(e, "Category"), Quantity(e))),
                Is.EqualTo(new[] { ("CLB-SEED-C", "西", (decimal?)30m), ("CLB-SEED-B", "西", 20m), ("CLB-SEED-A", "東", 10m) }));

            var second = await ListAsync("LiveCase", SeedRows(), 1, 1, desc);
            Assert.That(second.Select(e => Text(e, "Code")), Is.EqualTo(new[] { "CLB-SEED-B" }));

            var west = MultiMatchCondition.And(SeedRows(), Match("Category.Value", MatchComparison.Equal, "西"));
            var westRows = await ListAsync("LiveCase", west, null, 0, new SortCondition { Variable = "Code.Value" });
            Assert.That(westRows.Select(e => Text(e, "Code")), Is.EqualTo(new[] { "CLB-SEED-B", "CLB-SEED-C" }));

            var aggregate = new AggregateCondition("LiveCase") { Condition = west };
            aggregate.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Count });
            aggregate.Measures.Add(new AggregateMeasure { Function = AggregateFunction.Sum, Variable = "Quantity.Value" });
            var row = (await _io.AggregateAsync([aggregate])).Single().Rows.Single();
            Assert.That((row.Number(0), row.Number(1)), Is.EqualTo(((decimal?)2m, (decimal?)50m)));
        }

        // ---------------------------------------------------------------- 3. 作成・更新・競合・削除

        [Test, Order(3)]
        public async Task 作成して版つきで更新し古い版は拒否され削除で消える()
        {
            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync(code, 1m);
                var created = (await ByIdAsync("LiveCaseLocked", id)).Single();
                Assert.That((Text(created, "Code"), Quantity(created)), Is.EqualTo((code, (decimal?)1m)));
                var first = Revision(created);
                TestContext.Out.WriteLine($"作成後の版: {first}");

                AssertSucceeded((await SubmitAsync(Update("LiveCaseLocked", id,
                    ("Quantity", new NumberFieldData { Value = 2m }),
                    (SystemFieldNames.OptimisticLocking, created.Fields[SystemFieldNames.OptimisticLocking])))).Single());
                var updated = (await ByIdAsync("LiveCaseLocked", id)).Single();
                TestContext.Out.WriteLine($"更新後の版: {Revision(updated)}");
                Assert.That(Quantity(updated), Is.EqualTo(2m));
                Assert.That(Revision(updated), Is.GreaterThan(first));

                var stale = (await SubmitAsync(Update("LiveCaseLocked", id,
                    ("Quantity", new NumberFieldData { Value = 3m }),
                    (SystemFieldNames.OptimisticLocking, created.Fields[SystemFieldNames.OptimisticLocking])))).Single();
                TestContext.Out.WriteLine($"古い版の更新: {stale.ExceptionMessage}");
                lock (_http) TestContext.Out.WriteLine("古い版の update_data: " + _http.LastOrDefault(e => e.Contains("action=update_data", StringComparison.Ordinal) || e.Contains("action=?", StringComparison.Ordinal)));
                Assert.That(stale.ExceptionMessage, Is.EqualTo("The record has been updated by another user. Reload it and try again"));
                Assert.That(Quantity((await ByIdAsync("LiveCaseLocked", id)).Single()), Is.EqualTo(2m));

                AssertSucceeded((await SubmitAsync(Delete("LiveCase", id))).Single());
                Assert.That(await ListAsync("LiveCase", CodeIn(code)), Is.Empty);
                Assert.That(await ByIdAsync("LiveCase", id), Is.Empty);
            }
            finally
            {
                await CleanupAsync(code);
            }
        }

        // ---------------------------------------------------------------- 4. 添付

        static string Addition(string name, byte[] content, string? contentType)
        {
            var o = new JsonObject { ["name"] = name, ["base64"] = Convert.ToBase64String(content) };
            if (contentType != null) o["contentType"] = contentType;
            return o.ToJsonString();
        }

        static DeskNetsAttachmentsFieldData Files(params string[] items) => new() { Value = "[" + string.Join(",", items) + "]" };

        async Task<JsonArray> ReadFilesAsync(string id)
            => JsonNode.Parse(Field<DeskNetsAttachmentsFieldData>((await ByIdAsync("LiveCase", id)).Single(), "Files")?.Value ?? "[]")!.AsArray();

        [Test, Order(4)]
        public async Task 日本語名のテキストとバイナリを一度に足して読み出し添付IDで消す()
        {
            var code = NewRunCode();
            var text = Encoding.UTF8.GetBytes("実機試験の添付です。\r\nCLB connector");
            var binary = Enumerable.Range(0, 256).Select(e => (byte)e).ToArray();
            const string textName = "試験メモ_日本語.txt";
            const string binaryName = "バイナリ試験.bin";
            try
            {
                var id = await AddRunRowAsync(code, 5m);

                AssertSucceeded((await SubmitAsync(Update("LiveCase", id,
                    ("Files", Files(Addition(textName, text, "text/plain"), Addition(binaryName, binary, null)))))).Single());

                var files = await ReadFilesAsync(id);
                TestContext.Out.WriteLine("添付: " + files.ToJsonString());
                Assert.That(files.Select(e => e!["name"]!.GetValue<string>()), Is.EquivalentTo(new[] { textName, binaryName }));
                var expected = new Dictionary<string, byte[]> { [textName] = text, [binaryName] = binary };
                foreach (var file in files)
                {
                    var name = file!["name"]!.GetValue<string>();
                    var attachmentId = file["id"]!.GetValue<string>();
                    Assert.That(attachmentId, Is.Not.Empty);
                    Assert.That(file["size"]?.GetValue<long>(), Is.EqualTo(expected[name].LongLength), name + " の大きさ");
                    var download = await DeskNetsAttachments.GetAttachmentAsync(_accessor, _io, _design, "LiveCase", id, "Files", attachmentId);
                    Assert.That(download, Is.Not.Null, name + " のダウンロード");
                    Assert.That(download!.FileName, Is.EqualTo(name));
                    Assert.That(download.Content, Is.EqualTo(expected[name]), name + " の中身");
                }

                var deletions = files.Select(e => new JsonObject { ["id"] = e!["id"]!.GetValue<string>(), ["deleted"] = true }.ToJsonString()).ToArray();
                AssertSucceeded((await SubmitAsync(Update("LiveCase", id, ("Files", Files(deletions))))).Single());
                Assert.That(await ReadFilesAsync(id), Is.Empty);
            }
            finally
            {
                await CleanupAsync(code);
            }
        }

        // ---------------------------------------------------------------- 5. 実機の差分

        [Test, Order(5)]
        public async Task 一覧で列を限定しても版を返す()
        {
            //複数行の一覧 (list_data) で、読む列を限定したときの $revision
            var rows = await ListAsync("LiveCaseLocked", SeedRows(), null, 0, new SortCondition { Variable = "Code.Value" });
            TestContext.Out.WriteLine("基準行の版: " + string.Join(", ", rows.Select(e => $"{Text(e, "Code")}={Field<OptimisticLockingFieldData>(e, SystemFieldNames.OptimisticLocking)?.GetValue()}")));
            Assert.That(rows.Select(e => Text(e, "Code")), Is.EqualTo(SeedCodes));
            Assert.That(rows.Select(Revision), Has.All.GreaterThan(0L));

            //1 行の読み出しと同じ版
            var single = (await ByIdAsync("LiveCaseLocked", Id(rows[0]))).Single();
            Assert.That(Revision(single), Is.EqualTo(Revision(rows[0])));
        }

        [Test, Order(6)]
        public async Task 存在しないIDは読めず更新は失敗し削除は何もしない()
        {
            const string missing = "999999999";

            Assert.That(await ByIdAsync("LiveCase", missing), Is.Empty);

            //実機の update_data は status = ng・errorno -110 (W110 該当データが存在しません)。コネクターは読み直して「無い」= 更新できなかった
            var update = (await SubmitAsync(Update("LiveCase", missing, ("Quantity", new NumberFieldData { Value = 1m })))).Single();
            TestContext.Out.WriteLine($"無い ID の更新 (ModuleDataIO): {update.ExceptionMessage}");
            Assert.That(update.ExceptionMessage, Is.EqualTo("Update failed"));

            //実機の delete_data は無い ID でも status = ok (delete_count は 1 が返る)。コネクターは無い行の削除を何もしないで終える
            await _connector.DeleteAsync(Parts.Delete(Table, 999999999m));
            Assert.That(await ByIdAsync("LiveCase", missing), Is.Empty);
            lock (_http) foreach (var e in _http) TestContext.Out.WriteLine("  " + e);
        }

        // ---------------------------------------------------------------- 後片付けの確認

        [Test, Order(100)]
        public async Task 基準行は元の値で一時行は残っていない()
        {
            var seeds = await ListAsync("LiveCase", SeedRows(), null, 0, new SortCondition { Variable = "Code.Value" });
            Assert.That(seeds.Select(e => (Text(e, "Code"), Text(e, "Category"), Quantity(e))),
                Is.EqualTo(new[] { ("CLB-SEED-A", "東", (decimal?)10m), ("CLB-SEED-B", "西", 20m), ("CLB-SEED-C", "西", 30m) }));

            var runs = await ListAsync("LiveCase", MultiMatchCondition.And(Match("Code.Value", MatchComparison.Like, RunPrefix)));
            Assert.That(runs.Select(e => Text(e, "Code")), Is.Empty);
        }
    }

    /// <summary>
    /// 送った要求の CGI と操作 (action) と HTTP の状態だけを記録する。キー・本文は記録しない。
    /// 一覧・件数の要求は、絞り込み条件の部品 ID と演算子 (値は書かない) と並びの部品 ID も記録する (サーバーに任せたかを確かめる)。
    /// </summary>
    sealed class StatusLogHandler(List<string> log, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var query = System.Web.HttpUtility.ParseQueryString(request.RequestUri!.Query);
            var action = query["action"];
            var detail = "";
            if (request.Content is FormUrlEncodedContent form)
            {
                var fields = System.Web.HttpUtility.ParseQueryString(await form.ReadAsStringAsync(cancellationToken));
                action ??= fields["action"];
                if (fields["filter"] is { } filter)
                {
                    var items = System.Text.Json.Nodes.JsonNode.Parse(filter)!["item"]!.AsArray();
                    detail += " filter=[" + string.Join(",", items.Select(e => $"{e!["field_id"]}:{e["operator"]}")) + "]";
                }
                if (fields["sort_field_id"] is { } sort) detail += $" sort={sort}:{fields["sort_order"]}";
                if (fields["offset"] is { } offset) detail += $" offset={offset} limit={fields["limit"]}";
            }
            var cgi = Path.GetFileName(request.RequestUri.AbsolutePath);
            var label = $"{request.Method} {cgi} action={action ?? "?"}{detail}";
            try
            {
                var response = await base.SendAsync(request, cancellationToken);
                var line = $"{label} → {(int)response.StatusCode}";
                //DESKNETS_LIVE_TRACE=1 のときは応答の本文の先頭も残す (調べるとき用。要求の本文・ヘッダーは残さない)
                //ログイン (dneor.cgi) の応答はアクセスキーが入るので残さない
                if (Environment.GetEnvironmentVariable("DESKNETS_LIVE_TRACE") == "1" && !cgi.StartsWith("dneor", StringComparison.OrdinalIgnoreCase))
                {
                    await response.Content.LoadIntoBufferAsync();
                    var body = await response.Content.ReadAsStringAsync(cancellationToken);
                    line += " " + (body.Length > 1500 ? body[..1500] + "…" : body).ReplaceLineEndings(" ");
                }
                lock (log) log.Add(line);
                return response;
            }
            catch (Exception e)
            {
                lock (log) log.Add($"{label} → {e.GetType().Name}");
                throw;
            }
        }
    }
}
