using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.DesignLogic.Check;
using Codeer.LowCode.Blazor.OperatingModel;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Reflection;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness
{
    /// <summary>
    /// 画面のフィールドのパッケージの DeskNetsAttachmentsFieldDesign の代わり (偽物の HTTP の単体テスト用。.Server が型の名前だけで見分けることを確かめる)。
    /// 型の名前 (TypeFullName) だけ本物と同じにする。クラス名は本物と重ならないようにしてある。モックの結合テスト (Mock*Test) は本物を使う。
    /// </summary>
    public class TestAttachmentsFieldDesign() : ValueFieldDesignBase("Codeer.LowCode.Blazor.Connectors.DeskNets.DeskNetsAttachmentsFieldDesign")
    {
        [DbColumn(nameof(TestAttachmentsFieldData.Value))]
        public string DbColumn { get; set; } = string.Empty;

        public override string GetWebComponentTypeFullName() => string.Empty;
        public override string GetSearchWebComponentTypeFullName() => string.Empty;
        public override string GetSearchControlTypeFullName() => string.Empty;
        public override FieldBase CreateField() => throw new NotSupportedException();
        public override FieldDataBase? CreateData() => new TestAttachmentsFieldData();
        public override List<DesignCheckInfo> CheckDesign(DesignCheckContext context) => new();
    }

    public class TestAttachmentsFieldData() : ValueFieldDataBase<string>(typeof(TestAttachmentsFieldData).FullName!), ICloneable<TestAttachmentsFieldData>
    {
        public TestAttachmentsFieldData Clone() => (TestAttachmentsFieldData)MemberwiseClone();
    }

    /// <summary>テスト用の設定・接続を作る。値は架空のもの。</summary>
    public static class TestConnections
    {
        public const string DataSourceName = "DN";
        public const string AccessKey = "fake-access-key";

        internal static string ConnectionString(string extra = "")
            => $"Provider=DeskNets;Url={FakeDeskNets.Url};AccessKey={AccessKey};Apps={TestApps.Apps}" + extra;

        internal static DeskNetsConnectionSettings CreateSettings(string extra = "", Action<DeskNetsConnectionSettings>? edit = null)
        {
            var settings = DeskNetsConnectionSettings.FromDataSource(new Codeer.LowCode.Blazor.SystemSettings.DataSource
            {
                Name = DataSourceName,
                ConnectionString = ConnectionString(extra),
            })!;
            edit?.Invoke(settings);
            return settings;
        }

        /// <summary>待ち時間を記録だけして待たない接続。</summary>
        internal static DeskNetsConnection Create(FakeDeskNets fake, List<TimeSpan>? delays = null, string extra = "", Action<DeskNetsConnectionSettings>? edit = null)
        {
            var connection = new DeskNetsConnection(CreateSettings(extra, edit), fake);
            connection.Delay = e =>
            {
                delays?.Add(e);
                return Task.CompletedTask;
            };
            return connection;
        }
    }

    /// <summary>
    /// 本体の ModuleDataIO を DeskNetsConnector (中身は FakeDeskNets) で動かす。データソース名は "DN"。
    /// モジュール: Customer (Id = $id・Region へのリンク・添付 Files) / CustomerLocked ($revision で楽観ロック) / CustomerSoft (Deleted で論理削除) /
    /// CustomerSoftLocked (論理削除 + 楽観ロック) / Region (Id = Code) / Order (表部品 Lines = ListField の DbColumn) / OrderLine (行モジュール) / Task (部品識別子のアプリ)
    /// </summary>
    public sealed class DeskNetsHarness : IDisposable
    {
        public FakeDeskNets Fake { get; } = new();
        public List<TimeSpan> Delays { get; } = new();
        internal DeskNetsConnection Connection { get; }
        public DeskNetsConnector Connector { get; }
        /// <summary>コネクターをそのまま渡したアクセサ (添付ファイルのダウンロードの口に渡す)。</summary>
        public TestDbAccessor Accessor { get; }
        /// <summary>本体が渡した問い合わせ・書き込みの部品の記録 (ModuleDataIO はこれを通して Connector を呼ぶ)。</summary>
        public RecordingConnector Commands { get; }
        public DesignData Design { get; }
        public ModuleDataIO IO { get; }

        class Auth : IAuthenticationContext
        {
            public Task<string> GetCurrentUserIdAsync() => Task.FromResult("U1");
        }

        /// <param name="extra">接続文字列に足すもの (";MaxRows=5" など)。</param>
        /// <param name="metadataFile">表の定義の出所 (null なら get_app から作る)。</param>
        public DeskNetsHarness(string extra = "", DeskNetsMetadataFile? metadataFile = null)
        {
            TestApps.AddApps(Fake);
            Connection = TestConnections.Create(Fake, Delays, extra);
            Connector = new DeskNetsConnector(Connection, metadataFile);
            //設定の DataSources と同じく desknet's NEO のデータソースも渡す (コネクターのデータソースは GetDataSource で返らない)
            var dataSource = new Codeer.LowCode.Blazor.SystemSettings.DataSource
            {
                Name = TestConnections.DataSourceName,
                DataSourceType = Codeer.LowCode.Blazor.SystemSettings.DataSourceType.Connector,
                ConnectionString = TestConnections.ConnectionString(extra),
            };
            Accessor = new TestDbAccessor([dataSource]) { Connectors = [Connector] };
            Commands = new RecordingConnector(Connector);
            Design = CreateDesign();
            IO = new ModuleDataIO(Design, new Auth(), new TestDbAccessor([]) { Connectors = [Commands] }, null!);
        }

        public void Dispose() => Fake.Dispose();

        static ModuleDesign Module(string name, string table)
            => new() { Name = name, DataSourceName = TestConnections.DataSourceName, DbTable = table, CanCreate = true, CanUpdate = true, CanDelete = true };

        static DesignData CreateDesign()
        {
            var d = new DesignData();
            var modules = (IEditableModuleDesign)d.Modules;

            var region = Module("Region", "Region");
            region.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "Code" });
            region.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "RegionName" });
            modules.Add(region);

            var customer = Module("Customer", "Customer");
            customer.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            customer.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "Name" });
            customer.Fields.Add(new TextFieldDesign { Name = "Note", DbColumn = "Note" });
            customer.Fields.Add(new TextFieldDesign { Name = "Rank", DbColumn = "Rank" });
            customer.Fields.Add(new NumberFieldDesign { Name = "Credit", DbColumn = "Credit" });
            customer.Fields.Add(new DateFieldDesign { Name = "StartDate", DbColumn = "StartDate" });
            customer.Fields.Add(new TimeFieldDesign { Name = "OpenTime", DbColumn = "OpenTime" });
            customer.Fields.Add(new DateTimeFieldDesign { Name = "LastContact", DbColumn = "LastContact" });
            customer.Fields.Add(new TextFieldDesign { Name = "Tags", DbColumn = "Tags" });
            customer.Fields.Add(new TextFieldDesign { Name = "Owner", DbColumn = "Owner" });
            customer.Fields.Add(new TextFieldDesign { Name = "Total", DbColumn = "Total" });
            customer.Fields.Add(new TestAttachmentsFieldDesign { Name = "Files", DbColumn = "Files" });
            customer.Fields.Add(new LinkFieldDesign
            {
                Name = "Region",
                DbColumn = "RegionCode",
                SearchCondition = new SearchCondition("Region"),
                ValueVariable = "Id.Value",
                DisplayTextVariable = "Name.Value",
            });
            modules.Add(customer);

            var locked = Module("CustomerLocked", "Customer");
            locked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            locked.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "Name" });
            locked.Fields.Add(new TestAttachmentsFieldDesign { Name = "Files", DbColumn = "Files" });
            locked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(locked);

            var soft = Module("CustomerSoft", "Customer");
            soft.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            soft.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "Name" });
            soft.Fields.Add(new BooleanFieldDesign { Name = SystemFieldNames.LogicalDelete, DbColumn = "Deleted" });
            modules.Add(soft);

            var softLocked = Module("CustomerSoftLocked", "Customer");
            softLocked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            softLocked.Fields.Add(new TextFieldDesign { Name = "Name", DbColumn = "Name" });
            softLocked.Fields.Add(new BooleanFieldDesign { Name = SystemFieldNames.LogicalDelete, DbColumn = "Deleted" });
            softLocked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(softLocked);

            var order = Module("Order", "Order");
            order.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            order.Fields.Add(new TextFieldDesign { Name = "OrderNo", DbColumn = "OrderNo" });
            order.Fields.Add(new NumberFieldDesign { Name = "CustomerId", DbColumn = "CustomerId" });
            order.Fields.Add(new ListFieldDesign
            {
                Name = "Lines",
                DbColumn = "Lines",
                SearchCondition = new SearchCondition("OrderLine") { LimitCount = null },
                CanCreate = true,
                CanUpdate = true,
                CanDelete = true,
            });
            modules.Add(order);

            var line = new ModuleDesign { Name = "OrderLine" };
            var json = new JsonFieldDesign { Name = "Json" };
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "Product", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "Qty", NodeType = JsonNodeType.Number });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "ShipDate", NodeType = JsonNodeType.Date });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "Amount", NodeType = JsonNodeType.Text });
            line.Fields.Add(json);
            line.Fields.Add(new TextFieldDesign { Name = "Product", DbColumn = "Product" });
            line.Fields.Add(new NumberFieldDesign { Name = "Qty", DbColumn = "Qty" });
            line.Fields.Add(new DateFieldDesign { Name = "ShipDate", DbColumn = "ShipDate" });
            line.Fields.Add(new TextFieldDesign { Name = "Amount", DbColumn = "Amount" });
            modules.Add(line);

            var task = Module("Task", "Tasks");
            task.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            task.Fields.Add(new TextFieldDesign { Name = "Title", DbColumn = "title" });
            modules.Add(task);

            //実行時のデザインの読み込み (DesignDataFileManager) と同じ正規化。本体の internal なので、テストだけリフレクションで呼ぶ
            var adjust = typeof(DesignData).Assembly.GetType("Codeer.LowCode.Blazor.DesignLogic.ModuleDesignConsistencyLogic")!
                .GetMethod("Adjust", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, new[] { typeof(DesignData) })!;
            adjust.Invoke(null, new object[] { d });
            return d;
        }

        /// <summary>顧客のレコード (応答の形)。</summary>
        public static JsonObject CustomerRecord(long id, string name, string? regionCode = null, long revision = 1, params (string Key, JsonNode? Value)[] parts)
        {
            var list = new List<(string, JsonNode?)> { ("Name", name) };
            if (regionCode != null) list.Add(("RegionCode", regionCode));
            list.AddRange(parts);
            return FakeDeskNets.Record(TestApps.IdKey, id, revision, list.ToArray());
        }

        public static JsonObject RegionRecord(long id, string code, string name)
            => FakeDeskNets.Record(TestApps.IdKey, id, 1, ("Code", code), ("RegionName", name));

        public void SetCustomers(params JsonObject[] records) => Fake.Records[TestApps.CustomerApp] = records.ToList();

        public List<JsonObject> Customers(int count) => Enumerable.Range(1, count).Select(i => CustomerRecord(i, $"n{i}")).ToList();

        public static FieldValueMatchCondition Value(string variable, MatchComparison comparison, object? value)
            => new() { SearchTargetVariable = variable, Comparison = comparison, Value = value == null ? new NullValue() : MultiTypeValue.Create(value) };

        /// <summary>本体が包んだ例外の中の DeskNetsException。</summary>
        public static DeskNetsException? FindDeskNetsException(Exception? e)
        {
            for (; e != null; e = e.InnerException) if (e is DeskNetsException d) return d;
            return null;
        }

        public Task<List<ModuleSubmitResult>> SubmitAsync(ModuleSubmitData data) => IO.SubmitWithTransactionAsync(new() { data });
    }
}
