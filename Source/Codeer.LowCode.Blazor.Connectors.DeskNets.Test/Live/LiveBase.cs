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
using System.Reflection;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>
    /// 追加の設定で確かめる実機テスト (Docs/DeskNets-Live-Test-Extended.md) の共通の道具。
    /// DESKNETS_RUN_LIVE=1 のときだけ接続する。項目に要る環境変数が無ければ「設定不足: P?」で失敗させる (黙って飛ばさない)。
    /// 接続先の URL・アクセスキー・ログイン ID・パスワードは環境変数からだけ読む (公開リポなので実物の値をコードに書かない)。
    /// </summary>
    [Category(LiveTest.Category)]
    [SetUICulture("en-US")]
    [NonParallelizable]
    public abstract class LiveBase
    {
        //準備した値 (Docs/DeskNets-Live-Test-Extended.md の「準備した値」。ID と部品名は秘密ではない)
        protected const int AllPartsApp = 3;
        protected const int AliasAppId = 4;
        protected const int RefAppId = 5;
        protected const int WideApp = 2;
        protected const string TestUserId = "2";
        protected const string TestUserName = "CLBコネクターテスト";
        protected const string TestGroupId = "1";
        protected static readonly string[] AllCodes = ["ALL-1", "ALL-2", "ALL-3", "ALL-4"];

        protected const string Apps = "LiveCases:1:Name,AllParts:3:Name,AliasApp:@clb_alias:Alias,AliasById:4:Alias,RefApp:5:Name,Wide:2:Name";
        protected const string RunPrefix = "CLB-RUN-";

        protected static string Url { get; private set; } = string.Empty;
        protected static string AccessKey { get; private set; } = string.Empty;

        protected readonly List<string> Http = new();

        protected DeskNetsConnection Connection = null!;
        protected DeskNetsConnector Connector = null!;
        protected TestDbAccessor Accessor = null!;
        protected DesignData Design = null!;
        protected ModuleDataIO IO = null!;

        sealed class Auth : IAuthenticationContext
        {
            public Task<string> GetCurrentUserIdAsync() => Task.FromResult("live");
        }

        [OneTimeSetUp]
        public void BaseOneTimeSetUp()
        {
            if (Environment.GetEnvironmentVariable("DESKNETS_RUN_LIVE") != "1") Assert.Ignore("DESKNETS_RUN_LIVE=1 のときだけ実機に接続する");
            Url = RequireEnv("DESKNETS_TEST_URL", "接続先");
            AccessKey = RequireEnv("DESKNETS_TEST_ACCESS_KEY", "接続先");
            Design = CreateDesign();
            AdjustDesign(Design);
            (Connection, Connector, Accessor, IO) = CreateIO();
        }

        [OneTimeTearDown]
        public void BaseOneTimeTearDown() => Accessor?.Dispose();

        [SetUp]
        public void BaseSetUp()
        {
            lock (Http) Http.Clear();
        }

        [TearDown]
        public void BaseTearDown()
        {
            if (TestContext.CurrentContext.Result.Outcome.Status == NUnit.Framework.Interfaces.TestStatus.Passed) return;
            TestContext.Out.WriteLine("送った要求 (操作 → HTTP の状態):");
            lock (Http) foreach (var e in Http) TestContext.Out.WriteLine("  " + e);
        }

        /// <summary>環境変数を読む。無ければ「設定不足」で失敗させる。</summary>
        protected static string RequireEnv(string name, string setup)
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (string.IsNullOrWhiteSpace(value)) Assert.Fail($"設定不足: {setup} (環境変数 {name} が無い)");
            return value!;
        }

        /// <summary>このテストのモジュール。派生で足す。</summary>
        protected virtual DesignData CreateDesign() => new();

        /// <summary>接続文字列 (Provider の後ろ)。url / key を省くと環境変数の値。</summary>
        protected static string ConnectionString(string extra = "", string? key = null, string? url = null, string apps = Apps)
            => $"Url={url ?? Url};AccessKey={key ?? AccessKey};Apps={apps}" + (extra.Length == 0 ? "" : ";" + extra);

        /// <summary>要求を記録する接続・コネクター・ModuleDataIO (同じデザイン)。</summary>
        protected (DeskNetsConnection Connection, DeskNetsConnector Connector, TestDbAccessor Accessor, ModuleDataIO IO) CreateIO(string? connectionString = null, List<string>? log = null)
        {
            var settings = MockHarness.CreateSettings(connectionString ?? ConnectionString());
            var connection = new DeskNetsConnection(settings, new StatusLogHandler(log ?? Http, new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }));
            var connector = new DeskNetsConnector(connection);
            var accessor = new TestDbAccessor([]) { Connectors = [connector] };
            return (connection, connector, accessor, new ModuleDataIO(Design, new Auth(), accessor, null!));
        }

        protected static ModuleDesign Module(string name, string table)
            => new() { Name = name, DataSourceName = TestConnections.DataSourceName, DbTable = table, CanCreate = true, CanUpdate = true, CanDelete = true };

        //実行時のデザインの読み込みと同じ正規化 (リンク越しのフィールドを合成する)。本体の internal なのでテストだけリフレクションで呼ぶ (MockHarness と同じ)
        static void AdjustDesign(DesignData d)
        {
            var adjust = typeof(DesignData).Assembly.GetType("Codeer.LowCode.Blazor.DesignLogic.ModuleDesignConsistencyLogic")!
                .GetMethod("Adjust", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, new[] { typeof(DesignData) })!;
            adjust.Invoke(null, new object[] { d });
        }

        // ---------------------------------------------------------------- 読む・書く

        protected Task<List<ModuleData>> ListAsync(string module, MatchConditionBase? condition, params SortCondition[] sorts)
            => ListAsync(IO, module, condition, null, 0, sorts);

        protected static async Task<List<ModuleData>> ListAsync(ModuleDataIO io, string module, MatchConditionBase? condition, int? limit = null, int page = 0, params SortCondition[] sorts)
        {
            var search = new SearchCondition(module) { LimitCount = limit };
            if (condition != null) search.Condition = condition;
            search.SortConditions.AddRange(sorts);
            return (await io.GetListAsync(search, page)).Items;
        }

        /// <summary>Id の 1 件読み (get_data になる)。</summary>
        protected Task<List<ModuleData>> ByIdAsync(string module, string id, ModuleDataIO? io = null)
            => ListAsync(io ?? IO, module, MultiMatchCondition.And(Match("Id.Value", MatchComparison.Equal, id)));

        protected static MatchConditionBase CodeIn(params string[] codes)
            => MultiMatchCondition.Or(codes.Select(e => (MatchConditionBase)Match("Code.Value", MatchComparison.Equal, e)).ToArray());

        protected Task<List<ModuleSubmitResult>> SubmitAsync(params ModuleSubmitData[] data) => IO.SubmitWithTransactionAsync(data.ToList());

        protected static Task<List<ModuleSubmitResult>> SubmitAsync(ModuleDataIO io, params ModuleSubmitData[] data) => io.SubmitWithTransactionAsync(data.ToList());

        protected static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        protected static string NewRunCode() => RunPrefix + Guid.NewGuid().ToString("N");

        /// <summary>一時行を作って Id を返す。結果が分からない失敗は試験コードで照合してから 1 回だけやり直す。</summary>
        protected async Task<string> AddRunRowAsync(string module, string code, params (string Name, FieldDataBase Data)[] fields)
        {
            var all = new List<(string, FieldDataBase)> { ("Code", new TextFieldData { Value = code }) };
            all.AddRange(fields);
            for (var attempt = 0; ; attempt++)
            {
                var result = (await SubmitAsync(Add(module, all.ToArray()))).Single();
                if (string.IsNullOrEmpty(result.ExceptionMessage)) return result.DestinationId;
                var existing = await ListAsync(module, CodeIn(code));
                if (existing.Count == 1) return Id(existing[0]);
                if (existing.Count > 1 || attempt > 0) Assert.Fail($"一時行の作成に失敗: {result.ExceptionMessage} (同じ試験コードの行 {existing.Count} 件)");
                TestContext.Out.WriteLine($"作成に失敗したので照合してやり直す: {result.ExceptionMessage}");
            }
        }

        /// <summary>その試験コードの行を全部消す (後始末。失敗しても例外にしない)。</summary>
        protected async Task CleanupAsync(string module, string code)
        {
            try
            {
                foreach (var row in await ListAsync(module, CodeIn(code)))
                {
                    var result = (await SubmitAsync(Delete(module, Id(row)))).Single();
                    if (!string.IsNullOrEmpty(result.ExceptionMessage)) TestContext.Out.WriteLine($"後始末の削除に失敗: {code} {Id(row)} {result.ExceptionMessage}");
                }
            }
            catch (Exception e)
            {
                TestContext.Out.WriteLine($"後始末に失敗: {code} {Describe(e)}");
            }
        }

        protected static string Describe(Exception e)
            => FindDeskNetsException(e) is { } d
                ? $"DeskNetsException Kind={d.Kind} HTTP={(d.StatusCode is { } s ? ((int)s).ToString(CultureInfo.InvariantCulture) : "-")} errorno={d.ErrorNo} message={d.ErrorMessage} add={d.ErrorMessageAdd} ({d.Message})"
                : $"{e.GetType().Name}: {e.Message}";

        /// <summary>実測値を出力に残す (成否にかかわらず)。</summary>
        protected static void Record(string item, string value) => TestContext.Out.WriteLine($"[記録] {item}: {value}");

        protected List<string> HttpLines()
        {
            lock (Http) return Http.ToList();
        }

        protected List<string> ListRequests() => HttpLines().Where(e => e.Contains("action=list_data", StringComparison.Ordinal) || e.Contains("action=count_data", StringComparison.Ordinal)).ToList();

        protected void ClearHttp()
        {
            lock (Http) Http.Clear();
        }

        /// <summary>
        /// コネクターを通さずに API へ POST する (応答の形を記録する項目用)。key が null なら連携用のキー、"" ならキーを付けない。応答の本文 (JSON) を返す。
        /// ログイン (dneor) の応答はアクセスキーが入るので、呼ぶ側で出力に出さない。
        /// </summary>
        protected static async Task<(int Status, string Body, TimeSpan Elapsed)> RawPostAsync(string module, string? key, params (string Name, string Value)[] form)
        {
            using var client = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(100) };
            using var request = new HttpRequestMessage(HttpMethod.Post, MockHarness.CreateSettings(ConnectionString()).GetApiUrl(module))
            {
                Content = new FormUrlEncodedContent(form.Select(e => new KeyValuePair<string, string>(e.Name, e.Value))),
            };
            key ??= AccessKey;
            if (key.Length != 0) request.Headers.TryAddWithoutValidation("X-Desknets-Auth", key);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            using var response = await client.SendAsync(request);
            return ((int)response.StatusCode, await response.Content.ReadAsStringAsync(), watch.Elapsed);
        }

        /// <summary>応答の status・errorno・errormessage (無ければ空)。</summary>
        protected static string StatusOf(string body)
        {
            try
            {
                var json = JsonNode.Parse(body)!.AsObject();
                return $"status={json["status"]} errorno={json["errorno"]} errormessage={json["errormessage"]} errmsgadd={json["errmsgadd"]}";
            }
            catch (Exception)
            {
                return "JSON でない応答 (" + body.Length.ToString(CultureInfo.InvariantCulture) + " 文字)";
            }
        }

        protected static decimal? Num(ModuleData data, string name) => Field<NumberFieldData>(data, name)?.Value;

        protected static JsonNode? JsonOf(ModuleData data, string name)
        {
            var text = data.Fields.TryGetValue(name, out var f) ? f switch
            {
                TextFieldData t => t.Value,
                DeskNetsAttachmentsFieldData a => a.Value,
                _ => throw new ArgumentException($"{name} は JSON の文字のフィールドではない"),
            } : null;
            return text is null ? null : JsonNode.Parse(text);
        }

        protected static long Revision(ModuleData data)
            => Convert.ToInt64(Field<OptimisticLockingFieldData>(data, SystemFieldNames.OptimisticLocking)!.GetValue(), CultureInfo.InvariantCulture);
    }
}
