using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using DeskNets.Mock;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness
{
    /// <summary>
    /// モック (DeskNets.Mock) をプロセスの中で立て (実ポートは開かない)、本物のコネクターと本体の ModuleDataIO をつなぐ。
    /// データは mock-data.json (既定の架空のサンプル。テストごとに作り直すので互いに影響しない)。データソースは "DN" (全権限の連携用のアクセスキー)。
    /// 表: Customer (@customers・部品名) / Product (@products・部品識別子) / Order (@orders・部品名)。
    /// モジュール: Customer / CustomerLocked ($revision で楽観ロック) / Product / Order (顧客へのリンク Customer = 顧客ID・表部品 Lines = 明細・添付 Documents = 資料) /
    /// OrderLine (明細の行モジュール) / PriceLine (価格履歴の行モジュール) / OrderLocked
    /// </summary>
    public sealed class MockHarness : IAsyncDisposable
    {
        public const string Url = "http://localhost/cgi-bin/dneo/dneo.cgi";
        public const string AccessKey = "mock-key-clb-api-00000000000000000000";
        public const string ReadOnlyKey = "mock-key-tanaka-readonly-00000000000";
        public const string NoDeleteKey = "mock-key-sato-nodelete-000000000000";
        public const string Apps = "Customer:@customers:Name,Product:@products:Alias,Order:@orders:Name";
        public const long CustomerApp = 1;
        public const long ProductApp = 2;
        public const long OrderApp = 3;

        WebApplication _app = null!;
        public MockDeskNets Mock { get; private set; } = null!;
        /// <summary>モックへの HTTP。</summary>
        public HttpMessageHandler Handler { get; private set; } = null!;
        /// <summary>コネクターが送った要求の URL (TestServer はホストに依らずモックに届くので、どのホストへ送ったかはここで見る)。</summary>
        public List<Uri> SentUris { get; } = new();
        internal DeskNetsConnection Connection { get; private set; } = null!;
        /// <summary>読み出しのやり直しで待とうとした時間 (実際には待たない)。</summary>
        public List<TimeSpan> Delays { get; } = new();
        public DeskNetsConnector Connector { get; private set; } = null!;
        /// <summary>コネクターをそのまま渡したアクセサ (添付ファイルのダウンロードの口に渡す)。</summary>
        public TestDbAccessor Accessor { get; private set; } = null!;
        /// <summary>本体が渡した問い合わせ・書き込みの部品の記録 (ModuleDataIO はこれを通して Connector を呼ぶ)。</summary>
        public RecordingConnector Commands { get; private set; } = null!;
        public DesignData Design { get; private set; } = null!;
        public ModuleDataIO IO { get; private set; } = null!;

        MockHarness() { }

        class Auth : IAuthenticationContext
        {
            public Task<string> GetCurrentUserIdAsync() => Task.FromResult("U1");
        }

        public static string DataPath => Path.Combine(AppContext.BaseDirectory, "mock-data.json");

        /// <param name="mock">既定は mock-data.json。</param>
        /// <param name="connectionString">接続文字列 (Provider の後ろ。既定は全権限のキーで 3 つのアプリ)。</param>
        /// <param name="editDesign">モジュールを足す・変えるとき (ModuleDataIO を作る前に呼ぶ)。</param>
        /// <param name="metadataFile">表の定義の出所 (null なら get_app から作る)。</param>
        public static async Task<MockHarness> StartAsync(MockDeskNets? mock = null, string? connectionString = null, Action<DesignData>? editDesign = null,
            DeskNetsMetadataFile? metadataFile = null)
        {
            var h = new MockHarness { Mock = mock ?? MockDeskNets.FromFile(DataPath) };

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseTestServer();
            builder.Logging.ClearProviders();
            h._app = builder.Build();
            h._app.MapMockDeskNets(h.Mock);
            await h._app.StartAsync();
            h.Handler = new RecordingUriHandler(h.SentUris, new AbortAsHttpRequestExceptionHandler(h._app.GetTestServer().CreateHandler()));

            h.Connection = h.CreateConnection(CreateSettings(connectionString ?? DefaultConnectionString()));
            h.Connector = new DeskNetsConnector(h.Connection, metadataFile);
            h.Accessor = new TestDbAccessor([]) { Connectors = [h.Connector] };
            h.Commands = new RecordingConnector(h.Connector);
            h.Design = CreateDesign();
            editDesign?.Invoke(h.Design);
            AdjustDesign(h.Design);
            h.IO = new ModuleDataIO(h.Design, new Auth(), new TestDbAccessor([]) { Connectors = [h.Commands] }, null!);
            return h;
        }

        public static string DefaultConnectionString(string accessKey = AccessKey, string apps = Apps) => $"Url={Url};AccessKey={accessKey};Apps={apps}";

        internal static DeskNetsConnectionSettings CreateSettings(string connectionString)
            => DeskNetsConnectionSettings.FromDataSource(new Codeer.LowCode.Blazor.SystemSettings.DataSource
            {
                Name = TestConnections.DataSourceName,
                ConnectionString = "Provider=DeskNets;" + connectionString,
            })!;

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }

        /// <summary>このモックへの新しい接続 (定義のキャッシュを持たない)。やり直しは待たずに <see cref="Delays"/> に記録する。</summary>
        internal DeskNetsConnection CreateConnection(DeskNetsConnectionSettings settings)
            => new(settings, Handler)
            {
                Delay = e =>
                {
                    Delays.Add(e);
                    return Task.CompletedTask;
                },
            };

        /// <summary>同じモック・同じデザインで、別の接続文字列 (アクセスキーなど) の ModuleDataIO。</summary>
        internal (DeskNetsConnector Connector, ModuleDataIO IO) CreateIO(string connectionString, DeskNetsMetadataFile? metadataFile = null)
        {
            var connector = new DeskNetsConnector(CreateConnection(CreateSettings(connectionString)), metadataFile);
            return (connector, new ModuleDataIO(Design, new Auth(), new TestDbAccessor([]) { Connectors = [connector] }, null!));
        }

        static ModuleDesign Module(string name, string table)
            => new() { Name = name, DataSourceName = TestConnections.DataSourceName, DbTable = table, CanCreate = true, CanUpdate = true, CanDelete = true };

        static DesignData CreateDesign()
        {
            var d = new DesignData();
            var modules = (IEditableModuleDesign)d.Modules;

            //顧客 (部品名のアプリ)
            var customer = Module("Customer", "Customer");
            customer.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            customer.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "顧客コード" });
            customer.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "顧客名" });
            customer.Fields.Add(new TextFieldDesign { Name = "Kana", DbColumn = "ふりがな" });
            customer.Fields.Add(new TextFieldDesign { Name = "Category", DbColumn = "区分" });
            customer.Fields.Add(new TextFieldDesign { Name = "Rank", DbColumn = "ランク" });
            customer.Fields.Add(new TextFieldDesign { Name = "Tags", DbColumn = "業種タグ" });
            customer.Fields.Add(new TextFieldDesign { Name = "Address", DbColumn = "住所" });
            customer.Fields.Add(new TextFieldDesign { Name = "Phone", DbColumn = "電話番号" });
            customer.Fields.Add(new NumberFieldDesign { Name = "Credit", DbColumn = "与信限度額" });
            customer.Fields.Add(new DateFieldDesign { Name = "Since", DbColumn = "取引開始日" });
            customer.Fields.Add(new TextFieldDesign { Name = "Owner", DbColumn = "担当者" });
            customer.Fields.Add(new TextFieldDesign { Name = "Department", DbColumn = "担当部署" });
            customer.Fields.Add(new DateTimeFieldDesign { Name = "Created", DbColumn = "登録日時" });
            customer.Fields.Add(new TextFieldDesign { Name = "CreatedBy", DbColumn = "登録者" });
            modules.Add(customer);

            var locked = Module("CustomerLocked", "Customer");
            locked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            locked.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "顧客名" });
            locked.Fields.Add(new TextFieldDesign { Name = "Phone", DbColumn = "電話番号" });
            locked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(locked);

            //商品 (部品識別子のアプリ)
            var product = Module("Product", "Product");
            product.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            product.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "product_code" });
            product.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "product_name" });
            product.Fields.Add(new TextFieldDesign { Name = "Category", DbColumn = "category" });
            product.Fields.Add(new NumberFieldDesign { Name = "UnitPrice", DbColumn = "unit_price" });
            product.Fields.Add(new NumberFieldDesign { Name = "Cost", DbColumn = "cost" });
            product.Fields.Add(new NumberFieldDesign { Name = "Stock", DbColumn = "stock" });
            product.Fields.Add(new TextFieldDesign { Name = "Channels", DbColumn = "channels" });
            product.Fields.Add(new TextFieldDesign { Name = "Description", DbColumn = "description" });
            product.Fields.Add(new DateFieldDesign { Name = "ReleaseDate", DbColumn = "release_date" });
            product.Fields.Add(new TextFieldDesign { Name = "Margin", DbColumn = "margin" });
            product.Fields.Add(new ListFieldDesign
            {
                Name = "Prices",
                DbColumn = "price_history",
                SearchCondition = new SearchCondition("PriceLine") { LimitCount = null },
                CanCreate = true,
                CanUpdate = true,
                CanDelete = true,
            });
            modules.Add(product);

            //受注 (部品名のアプリ)。顧客へのリンクは 顧客ID (数値) を顧客の $id に結ぶ
            var order = Module("Order", "Order");
            order.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            order.Fields.Add(new TextFieldDesign { Name = "OrderNo", DbColumn = "受注番号" });
            order.Fields.Add(new TextFieldDesign { Name = "Title", DbColumn = "件名" });
            order.Fields.Add(new LinkFieldDesign
            {
                Name = "Customer",
                DbColumn = "顧客ID",
                SearchCondition = new SearchCondition("Customer"),
                ValueVariable = "Id.Value",
                DisplayTextVariable = "Name.Value",
            });
            order.Fields.Add(new TextFieldDesign { Name = "CustomerName", DbColumn = "顧客名" });
            order.Fields.Add(new TextFieldDesign { Name = "Status", DbColumn = "状態" });
            order.Fields.Add(new TextFieldDesign { Name = "Assignee", DbColumn = "担当" });
            order.Fields.Add(new DateFieldDesign { Name = "OrderDate", DbColumn = "受注日" });
            order.Fields.Add(new DateTimeFieldDesign { Name = "DueAt", DbColumn = "納期日時" });
            order.Fields.Add(new TimeFieldDesign { Name = "VisitTime", DbColumn = "訪問時刻" });
            order.Fields.Add(new TextFieldDesign { Name = "Conditions", DbColumn = "条件" });
            order.Fields.Add(new TextFieldDesign { Name = "Total", DbColumn = "合計金額" });
            order.Fields.Add(new TextFieldDesign { Name = "Note", DbColumn = "備考" });
            order.Fields.Add(new DeskNetsAttachmentsFieldDesign { Name = "Documents", DbColumn = "資料" });
            order.Fields.Add(new ListFieldDesign
            {
                Name = "Lines",
                DbColumn = "明細",
                SearchCondition = new SearchCondition("OrderLine") { LimitCount = null },
                CanCreate = true,
                CanUpdate = true,
                CanDelete = true,
            });
            //リンク越しの項目 (結合先の列)
            order.Fields.Add(new TextFieldDesign { Name = "Customer.Name", DbColumn = "顧客名" });
            order.Fields.Add(new TextFieldDesign { Name = "Customer.Rank", DbColumn = "ランク" });
            order.Fields.Add(new NumberFieldDesign { Name = "Customer.Credit", DbColumn = "与信限度額" });
            modules.Add(order);

            var orderLocked = Module("OrderLocked", "Order");
            orderLocked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            orderLocked.Fields.Add(new TextFieldDesign { Name = "Title", DbColumn = "件名" });
            orderLocked.Fields.Add(new DeskNetsAttachmentsFieldDesign { Name = "Documents", DbColumn = "資料" });
            orderLocked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(orderLocked);

            modules.Add(CreateLineModule());

            var price = new ModuleDesign { Name = "PriceLine" };
            var priceJson = new JsonFieldDesign { Name = "Json" };
            priceJson.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "applied_on", NodeType = JsonNodeType.Date });
            priceJson.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "price", NodeType = JsonNodeType.Number });
            priceJson.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "note", NodeType = JsonNodeType.Text });
            price.Fields.Add(priceJson);
            price.Fields.Add(new DateFieldDesign { Name = "AppliedOn", DbColumn = "applied_on" });
            price.Fields.Add(new NumberFieldDesign { Name = "Price", DbColumn = "price" });
            price.Fields.Add(new TextFieldDesign { Name = "Note", DbColumn = "note" });
            modules.Add(price);
            return d;
        }

        /// <summary>明細の行モジュール (ルートの JsonField "Json" とノードに結線したフィールド)。</summary>
        internal static ModuleDesign CreateLineModule()
        {
            var line = new ModuleDesign { Name = "OrderLine" };
            var json = new JsonFieldDesign { Name = "Json" };
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "商品コード", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "品名", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "数量", NodeType = JsonNodeType.Number });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "単価", NodeType = JsonNodeType.Number });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "金額", NodeType = JsonNodeType.Text });
            line.Fields.Add(json);
            line.Fields.Add(new TextFieldDesign { Name = "Product", DbColumn = "商品コード" });
            line.Fields.Add(new TextFieldDesign { Name = "ItemName", DbColumn = "品名" });
            line.Fields.Add(new NumberFieldDesign { Name = "Quantity", DbColumn = "数量" });
            line.Fields.Add(new NumberFieldDesign { Name = "UnitPrice", DbColumn = "単価" });
            line.Fields.Add(new TextFieldDesign { Name = "Amount", DbColumn = "金額" });
            return line;
        }

        //実行時のデザインの読み込み (DesignDataFileManager) と同じ正規化。リンク先のリンク (ドット名) のフィールドを合成する。
        //本体の internal なので、テストだけリフレクションで呼ぶ (DeskNetsHarness と同じ)
        static void AdjustDesign(DesignData d)
        {
            var adjust = typeof(DesignData).Assembly.GetType("Codeer.LowCode.Blazor.DesignLogic.ModuleDesignConsistencyLogic")!
                .GetMethod("Adjust", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, new[] { typeof(DesignData) })!;
            adjust.Invoke(null, new object[] { d });
        }

        // ---------------------------------------------------------------- 確かめる道具

        /// <summary>モックのレコード (データ ID の昇順・get_data の record の形)。</summary>
        public IReadOnlyList<JsonObject> Records(long app) => Mock.GetRecords(app);

        /// <summary>モックのレコード 1 件。</summary>
        public JsonObject? Record(long app, long id) => Mock.GetRecord(app, id);

        /// <summary>AppSuite (appsr) の要求のうち action が一致するもの。</summary>
        public List<MockRecordedRequest> Requests(string action) => Mock.Requests.Where(e => e.Action == action).ToList();

        /// <summary>アプリの定義の要求 (get_app) を除いた appsr の要求。</summary>
        public List<MockRecordedRequest> DataRequests => Mock.Requests.Where(e => e.Module == "appsr" && e.Action != "get_app").ToList();

        /// <summary>書き込みの要求。</summary>
        public List<MockRecordedRequest> WriteRequests => Mock.Requests.Where(e => e.Action is "insert_data" or "update_data" or "delete_data").ToList();

        /// <summary>読み出しの要求 (list_data / count_data / get_data) のうち、そのアプリのもの。</summary>
        public List<MockRecordedRequest> Reads(string action, string app) => Requests(action).Where(e => e.Get("app_id") == app).ToList();

        public Task<List<ModuleSubmitResult>> SubmitAsync(params ModuleSubmitData[] data) => IO.SubmitWithTransactionAsync(data.ToList());
    }

    /// <summary>
    /// TestServer はサーバーが接続を切ると (モックの DisconnectNext / DisconnectAfterWrite) OperationCanceledException を投げる。
    /// 実際の通信 (SocketsHttpHandler) で接続が切れたときと同じ HttpRequestException にする (呼び出し側の取り消し・タイムアウトはそのまま)。
    /// </summary>
    sealed class AbortAsHttpRequestExceptionHandler : DelegatingHandler
    {
        public AbortAsHttpRequestExceptionHandler(HttpMessageHandler inner) : base(inner) { }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            try
            {
                return await base.SendAsync(request, cancellationToken);
            }
            catch (Exception e) when (e is not HttpRequestException && !cancellationToken.IsCancellationRequested)
            {
                throw new HttpRequestException("The connection was closed by the server: " + e.Message, e);
            }
        }
    }

    /// <summary>送った要求の URL を記録する。</summary>
    sealed class RecordingUriHandler(List<Uri> uris, HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (uris) uris.Add(request.RequestUri!);
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>モックを相手にしたテストの共通の道具。</summary>
    public static class MockTestUtil
    {
        public static FieldValueMatchCondition Match(string variable, MatchComparison comparison, object? value)
            => new() { SearchTargetVariable = variable, Comparison = comparison, Value = value == null ? new NullValue() : value as MultiTypeValue ?? MultiTypeValue.Create(value) };

        public static MatchConditionBase Not(MatchConditionBase condition)
        {
            var not = MultiMatchCondition.And(condition);
            ((MultiMatchCondition)not).IsNot = true;
            return not;
        }

        public static string Id(ModuleData data) => ((IdFieldData)data.Fields["Id"]).Value!;

        public static T? Field<T>(ModuleData data, string name) where T : FieldDataBase
            => data.Fields.TryGetValue(name, out var value) ? (T)value : null;

        public static string? Text(ModuleData data, string name) => Field<TextFieldData>(data, name)?.Value;

        /// <summary>モックのレコードの部品の val (文字の値。空は null)。</summary>
        public static string? Val(this JsonObject record, string key)
            => record[key]?["val"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length != 0 ? s : null;

        /// <summary>データ ID (部品名のアプリは "ID"・部品識別子のアプリは "id")。</summary>
        public static long DataId(this JsonObject record) => long.Parse(record.Val("ID") ?? record.Val("id")!, CultureInfo.InvariantCulture);

        public static long Revision(this JsonObject record) => long.Parse(record.Val("revision")!, CultureInfo.InvariantCulture);

        /// <summary>users / groups の ID。</summary>
        public static List<string> Ids(this JsonObject record, string key, string kind)
            => (record[key]?["val"]?[kind]?["item"] as JsonArray ?? new()).Select(e => e!["id"]!.GetValue<string>()).ToList();

        /// <summary>添付ファイル (ID と名前)。</summary>
        public static List<(string Id, string Name)> Files(this JsonObject record, string key)
            => (record[key]?["val"]?["attach"]?["item"] as JsonArray ?? new()).Select(e => (e!["id"]!.GetValue<string>(), e["attachdisp"]!.GetValue<string>())).ToList();

        /// <summary>表部品の行 (行の部品のキー → 値の JSON)。</summary>
        public static List<JsonObject> Rows(this JsonObject record, string key)
            => (record[key]?["val"]?["child_records"]?["item"] as JsonArray ?? new()).Select(e => e!.AsObject()).ToList();

        public static string? KeyText(object? value) => value switch
        {
            null => null,
            decimal d => (d / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture),
            _ => Convert.ToString(value, CultureInfo.InvariantCulture),
        };

        public static DeskNetsException? FindDeskNetsException(Exception? e)
        {
            for (; e != null; e = e.InnerException) if (e is DeskNetsException d) return d;
            return null;
        }

        public static ModuleSubmitData Update(string module, string id, params (string Name, FieldDataBase Data)[] fields)
        {
            var data = new ModuleData { Name = module };
            data.Fields["Id"] = new IdFieldData { Value = id };
            foreach (var (name, value) in fields) data.Fields[name] = value;
            return new ModuleSubmitData { ModuleName = module, Id = id, Update = new() { data } };
        }

        public static ModuleSubmitData Add(string module, params (string Name, FieldDataBase Data)[] fields)
        {
            var data = new ModuleData { Name = module };
            var id = IdFieldData.NewId();
            data.Fields["Id"] = id;
            foreach (var (name, value) in fields) data.Fields[name] = value;
            return new ModuleSubmitData { ModuleName = module, Id = id.Value!, Add = new() { data } };
        }

        public static ModuleSubmitData Delete(string module, string id)
            => new() { ModuleName = module, Delete = new() { new ModuleDeleteInfo { ModuleName = module, Id = id } } };
    }
}
