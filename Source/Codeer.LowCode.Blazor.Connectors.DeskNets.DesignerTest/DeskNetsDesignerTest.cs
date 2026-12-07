using Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest.Drivers;
using Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest.Harness;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest
{
    /// <summary>
    /// デザイナ (Example/LowCodeApp.Designer) を起動して、Tools &gt; desknet's NEO のメタ情報を更新 を利用者と同じ流れで通す:
    /// Example/Design の写しを開く → メニューで更新 → メタ情報のファイルがモックのアプリの定義どおりに書かれる → 表と列がデザイナに出る → 表からモジュールを作る。
    /// 相手はモック (このプロセスの中で Kestrel に立てる)。
    /// </summary>
    [NonParallelizable]
    public class DeskNetsDesignerTest
    {
        const string DataSource = DesignProject.DataSourceName;
        static readonly string[] UpdateMenu = { "desknet's NEO のメタ情報を更新", "Update desknet's NEO Metadata" };
        static readonly string[] UpdatedMessage = { "desknet's NEO のメタ情報を更新しました。", "desknet's NEO metadata has been updated." };
        static readonly string[] WarningHeader =
        {
            "メタ情報を更新しました。次の部品は列にしていないか、扱いを変えています。",
            "The metadata has been updated. The following parts are not columns, or are handled differently.",
        };
        static readonly string[] ExampleTables = { "Customers", "Products", "Orders" };
        static readonly TimeSpan LaunchLimit = TimeSpan.FromSeconds(120);
        static readonly TimeSpan Timeout = DesignerDriver.DefaultTimeout;

        MockServer _mock = null!;
        DesignProject _project = null!;
        readonly List<DesignerDriver> _designers = new();

        [SetUp]
        public async Task SetUp()
        {
            _mock = await MockServer.StartAsync();
            _project = new DesignProject();
            _project.WriteConnectionString(DesignProject.MockConnectionString(_mock.Url));
        }

        [TearDown]
        public async Task TearDown()
        {
            //このテストが起動したデザイナだけを止める
            foreach (var designer in _designers) designer.Dispose();
            _designers.Clear();
            await _mock.DisposeAsync();
            _project.Dispose();
            Assert.That(File.Exists(_project.SettingsFile), Is.False, "the settings file of the temporary copy is deleted");
        }

        DesignerDriver Launch()
        {
            _project.CleanIdeState();
            var designer = DesignerDriver.Launch(_project.ProjectFile, LaunchLimit);
            _designers.Add(designer);
            return designer;
        }

        void Close(DesignerDriver designer)
        {
            designer.Dispose();
            _designers.Remove(designer);
        }

        /// <summary>
        /// メニューで更新して、成功のトーストを待つ。
        /// 商品 (Products) が Apps にあれば、識別子の無い「社内メモ」を外した警告だけが出る (閉じる)。無ければ警告は出ない。
        /// </summary>
        static void UpdateMetadata(DesignerDriver designer, bool withProducts = true)
        {
            var previous = designer.CurrentToast;
            designer.ClickExtensionMenu(UpdateMenu);
            var toast = designer.WaitForNewToast(previous, Timeout);
            Assert.That(toast.IsSuccess, Is.True, toast.Message);
            Assert.That(UpdatedMessage, Does.Contain(toast.Message));
            if (!withProducts) return;
            var lines = designer.WaitForMessageWindowAndClose(Timeout).Split(Environment.NewLine.ToCharArray(), StringSplitOptions.RemoveEmptyEntries);
            Assert.That(WarningHeader, Does.Contain(lines[0]));
            Assert.That(lines.Skip(1).ToList(), Has.Count.EqualTo(1).And.All.Contains("'社内メモ'").And.All.Contains("no identifier"));
        }

        /// <summary>メニューで更新して、エラーの MessageWindow の文言を返す (成功のトーストは出ない)。</summary>
        static string UpdateMetadataExpectingError(DesignerDriver designer, TimeSpan timeout)
        {
            var previous = designer.CurrentToast;
            designer.ClickExtensionMenu(UpdateMenu);
            var message = designer.WaitForMessageWindowAndClose(timeout);
            Assert.That(designer.HasNewToast(previous), Is.False, "no toast (the update did not succeed)");
            return message;
        }

        /// <summary>メインウィンドウとトースト以外のウィンドウが出ていない。MessageWindow が出ていれば、その文言で失敗にする。</summary>
        static void AssertNoOtherWindow(DesignerDriver designer)
        {
            var windows = designer.GetOtherVisibleWindows();
            if (windows.Contains("Codeer.LowCode.Blazor.Designer.Views.Windows.MessageWindow"))
                Assert.Fail("Unexpected MessageWindow: " + designer.WaitForMessageWindowAndClose(Timeout));
            Assert.That(windows, Is.Empty, "no other window");
        }

        static DesignerDriver.TableInfo Table(List<DesignerDriver.TableInfo> tables, string name)
            => tables.Single(e => e.Name == name);

        static DesignerDriver.ColumnInfo Column(DesignerDriver.TableInfo table, string name)
            => table.Columns.Single(e => e.Name == name);

        static JsonNode ReadJson(string path) => JsonNode.Parse(File.ReadAllText(path))!;

        static JsonObject FileTable(JsonNode file, string name)
            => file["Tables"]!.AsArray().Single(e => (string?)e!["Name"] == name)!.AsObject();

        static JsonObject FileColumn(JsonObject table, string name)
            => table["Columns"]!.AsArray().Single(e => (string?)e!["Name"] == name)!.AsObject();

        static List<string> FileColumnNames(JsonObject table)
            => table["Columns"]!.AsArray().Select(e => (string)e!["Name"]!).ToList();

        // ---------------------------------------------------------------- 開く

        [Test]
        public void OpenProject_WithoutMetadataFile_HasNoDeskNetsTablesAndSendsNoRequest()
        {
            _project.DeleteMetadataFile();
            var designer = Launch();
            //開いた直後の非同期の処理が落ち着くのを待つ
            Thread.Sleep(2000);

            Assert.That(designer.GetTables(DataSource), Is.Empty);
            Assert.That(_mock.RequestCount, Is.EqualTo(0), "the designer must not call desknet's NEO when opening a project");
            AssertNoOtherWindow(designer);
            Assert.That(File.Exists(_project.MetadataFile), Is.False);
            Assert.That(designer.GetExtensionMenuHeaders().Intersect(UpdateMenu), Is.Not.Empty);
        }

        [Test]
        public void OpenProject_WithMetadataFile_ShowsTablesWithoutRequests()
        {
            var designer = Launch();
            Thread.Sleep(2000);

            var tables = designer.GetTables(DataSource);
            Assert.That(tables.Select(e => e.Name), Is.EquivalentTo(ExampleTables));
            Assert.That(_mock.RequestCount, Is.EqualTo(0), "the designer reads the metadata file, not desknet's NEO");
            AssertNoOtherWindow(designer);
        }

        // ---------------------------------------------------------------- 更新

        [Test]
        public void UpdateMetadata_WritesFileAsMockDefinitions_AndShowsTables()
        {
            _project.DeleteMetadataFile();
            var designer = Launch();
            Thread.Sleep(2000);
            Assert.That(designer.GetTables(DataSource), Is.Empty);

            UpdateMetadata(designer);
            Assert.That(_mock.RequestCount, Is.GreaterThan(0));
            Assert.That(File.Exists(_project.MetadataFile), Is.True);
            //列にしなかった部品は商品の「社内メモ」(識別子が無い) だけで、UpdateMetadata が警告を確かめて閉じている
            Thread.Sleep(1000);
            AssertNoOtherWindow(designer);

            var file = ReadJson(_project.MetadataFile);
            //Example/Design のファイルはモックの定義から作ったもの。同じ内容になる
            Assert.That(JsonNode.DeepEquals(file, ReadJson(DesignProject.ExampleMetadataFile)), Is.True,
                "the updated file equals Example/Design/ServerFiles/desknets.DeskNets.metadata.json");
            Assert.That(file["Tables"]!.AsArray().Select(e => (string?)e!["Name"]), Is.EqualTo(ExampleTables), "in the order of Apps");

            var customers = FileTable(file, "Customers");
            Assert.That((string?)customers["FieldKey"], Is.EqualTo("Name"));
            Assert.That((string?)customers["IdKey"], Is.EqualTo("ID"));
            Assert.That(FileColumnNames(customers), Is.EqualTo(new[]
            {
                "$id", "$revision", "登録日時", "更新日時", "登録者", "更新者",
                "顧客コード", "顧客名", "ふりがな", "区分", "ランク", "業種タグ", "住所", "電話番号", "与信限度額", "取引開始日", "担当者", "担当部署", "受注一覧",
            }));
            Assert.That((string?)FileColumn(customers, "$id")["Kind"], Is.EqualTo("Number"));
            Assert.That((bool?)FileColumn(customers, "$id")["ReadOnly"], Is.True);
            Assert.That((string?)FileColumn(customers, "$revision")["Kind"], Is.EqualTo("Number"));
            Assert.That((string?)FileColumn(customers, "顧客コード")["Kind"], Is.EqualTo("String"));
            Assert.That((string?)FileColumn(customers, "顧客コード")["Alias"], Is.EqualTo("code"));
            Assert.That((string?)FileColumn(customers, "区分")["Kind"], Is.EqualTo("String"));
            Assert.That(FileColumn(customers, "区分")["Options"]!.AsArray().Select(e => (string?)e), Is.EqualTo(new[] { "法人", "個人", "官公庁" }));
            Assert.That((string?)FileColumn(customers, "業種タグ")["Kind"], Is.EqualTo("Choices"));
            Assert.That((string?)FileColumn(customers, "与信限度額")["Kind"], Is.EqualTo("Number"));
            Assert.That((string?)FileColumn(customers, "取引開始日")["Kind"], Is.EqualTo("Date"));
            Assert.That((string?)FileColumn(customers, "担当者")["Kind"], Is.EqualTo("Entities"));
            Assert.That((string?)FileColumn(customers, "登録日時")["Kind"], Is.EqualTo("DateTime"));
            Assert.That((bool?)FileColumn(customers, "登録日時")["ReadOnly"], Is.True);

            var products = FileTable(file, "Products");
            Assert.That((string?)products["FieldKey"], Is.EqualTo("Alias"));
            Assert.That((string?)products["IdKey"], Is.EqualTo("id"));
            Assert.That(FileColumnNames(products), Does.Contain("product_code").And.Contain("price_history").And.Contain("margin"));
            Assert.That(FileColumnNames(products), Does.Not.Contain("社内メモ"), "a part without an identifier in an Alias app is not a column");
            Assert.That((string?)FileColumn(products, "price_history")["Kind"], Is.EqualTo("Rows"));
            Assert.That(FileColumn(products, "price_history")["Fields"]!.AsArray().Select(e => (string?)e!["Name"]), Does.Contain("applied_on").And.Contain("price").And.Contain("note"));
            Assert.That((bool?)FileColumn(products, "margin")["ReadOnly"], Is.True);

            var orders = FileTable(file, "Orders");
            Assert.That((string?)FileColumn(orders, "資料")["Kind"], Is.EqualTo("Files"));
            Assert.That((string?)FileColumn(orders, "訪問時刻")["Kind"], Is.EqualTo("Time"));
            Assert.That((string?)FileColumn(orders, "納期日時")["Kind"], Is.EqualTo("DateTime"));
            Assert.That((bool?)FileColumn(orders, "顧客名")["ReadOnly"], Is.True, "a reference part is read-only");
            //接続の情報・部品 ID は入らない
            var text = File.ReadAllText(_project.MetadataFile);
            Assert.That(text, Does.Not.Contain(DesignProject.MockAccessKey).And.Not.Contain("127.0.0.1").And.Not.Contain("@customers"));

            //デザイナに表と列が出る
            var tables = designer.GetTables(DataSource);
            Assert.That(tables.Select(e => e.Name), Is.EquivalentTo(ExampleTables));
            var customerTable = Table(tables, "Customers");
            Assert.That(customerTable.Columns.Select(e => e.Name), Is.EqualTo(FileColumnNames(customers)));
            Assert.That(Column(customerTable, "$id").NetTypeFullName, Is.EqualTo(typeof(decimal).FullName));
            Assert.That(Column(customerTable, "顧客コード").NetTypeFullName, Is.EqualTo(typeof(string).FullName));
            Assert.That(Column(customerTable, "与信限度額").NetTypeFullName, Is.EqualTo(typeof(decimal).FullName));
            Assert.That(Column(customerTable, "取引開始日").NetTypeFullName, Is.EqualTo(typeof(DateOnly).FullName));
            Assert.That(Column(customerTable, "登録日時").NetTypeFullName, Is.EqualTo(typeof(DateTime).FullName));
            Assert.That(Column(Table(tables, "Orders"), "訪問時刻").NetTypeFullName, Is.EqualTo(typeof(TimeOnly).FullName));
        }

        [Test]
        public async Task UpdateMetadata_AfterPartAdded_FollowsMock()
        {
            var designer = Launch();
            UpdateMetadata(designer);
            Assert.That(Table(designer.GetTables(DataSource), "Customers").Columns.Select(e => e.Name), Does.Not.Contain("メールアドレス"));

            //AppSuite で部品を足した (部品名のアプリと部品識別子のアプリ。同じ URL で、データを差し替えたモックを立て直す)
            await _mock.RestartAsync(MockServer.DataWithFields(
                ("customers", """{"name": "メールアドレス", "alias": "email", "type": "textbox"}"""),
                ("products", """{"name": "重量", "alias": "weight", "type": "number"}""")));

            //更新するまではファイルの定義のまま
            Assert.That(Table(designer.GetTables(DataSource), "Customers").Columns.Select(e => e.Name), Does.Not.Contain("メールアドレス"));

            UpdateMetadata(designer);
            var file = ReadJson(_project.MetadataFile);
            Assert.That(FileColumnNames(FileTable(file, "Customers")).Last(), Is.EqualTo("メールアドレス"));
            Assert.That((string?)FileColumn(FileTable(file, "Customers"), "メールアドレス")["Kind"], Is.EqualTo("String"));
            Assert.That(FileColumnNames(FileTable(file, "Products")).Last(), Is.EqualTo("weight"));
            Assert.That((string?)FileColumn(FileTable(file, "Products"), "weight")["Kind"], Is.EqualTo("Number"));

            var tables = designer.GetTables(DataSource);
            Assert.That(Column(Table(tables, "Customers"), "メールアドレス").NetTypeFullName, Is.EqualTo(typeof(string).FullName));
            Assert.That(Column(Table(tables, "Products"), "weight").NetTypeFullName, Is.EqualTo(typeof(decimal).FullName));
            AssertNoOtherWindow(designer);
        }

        [Test]
        public async Task UpdateMetadata_AfterPartRemoved_FollowsMock()
        {
            var designer = Launch();
            UpdateMetadata(designer);
            Assert.That(Table(designer.GetTables(DataSource), "Customers").Columns.Select(e => e.Name), Does.Contain("電話番号"));

            //AppSuite で部品を消した (同じ URL で、データを差し替えたモックを立て直す)
            await _mock.RestartAsync(MockServer.DataWithoutField("customers", "電話番号"));
            UpdateMetadata(designer);

            Assert.That(FileColumnNames(FileTable(ReadJson(_project.MetadataFile), "Customers")), Does.Not.Contain("電話番号").And.Contain("住所"));
            Assert.That(Table(designer.GetTables(DataSource), "Customers").Columns.Select(e => e.Name), Does.Not.Contain("電話番号"));
            AssertNoOtherWindow(designer);
        }

        [Test]
        public void UpdateMetadata_WithOtherApps_WritesOnlyThoseApps()
        {
            var designer = Launch();
            UpdateMetadata(designer);
            Close(designer);

            //Apps をアプリ ID の指定の 1 つだけにする (表名も変える)
            _project.WriteConnectionString(DesignProject.MockConnectionString(_mock.Url, apps: "Clients:1:Name"));
            designer = Launch();
            Thread.Sleep(2000);
            //ファイルにあっても Apps に無い表は出ない
            Assert.That(designer.GetTables(DataSource), Is.Empty);

            UpdateMetadata(designer, withProducts: false);
            var file = ReadJson(_project.MetadataFile);
            Assert.That(file["Tables"]!.AsArray().Select(e => (string?)e!["Name"]), Is.EqualTo(new[] { "Clients" }));
            Assert.That(FileColumnNames(FileTable(file, "Clients")), Does.Contain("顧客コード"));
            Assert.That(designer.GetTables(DataSource).Select(e => e.Name), Is.EqualTo(new[] { "Clients" }));
            AssertNoOtherWindow(designer);
        }

        [Test]
        public async Task UpdateMetadata_WithPartsNotUsableAsColumns_ShowsWarnings()
        {
            //列にできない部品 (キーに '.')・読み取り専用にする部品 (キーに '{{')・識別子のアプリの識別子の無い部品
            //(モックは '#' と '}}' を扱わないので、'{{' で確かめる)
            await _mock.RestartAsync(MockServer.DataWithFields(
                ("customers", """{"name": "単価.税込", "type": "number"}"""),
                ("customers", """{"name": "メモ{{1", "type": "textbox"}"""),
                ("products", """{"name": "仕入先", "type": "textbox"}""")));

            var designer = Launch();
            var previous = designer.CurrentToast;
            designer.ClickExtensionMenu(UpdateMenu);
            //更新は済んでいる (成功のトースト) うえで、警告を見せる
            var toast = designer.WaitForNewToast(previous, Timeout);
            Assert.That(toast.IsSuccess, Is.True, toast.Message);
            var message = designer.WaitForMessageWindowAndClose(Timeout);
            TestContext.WriteLine("warnings: " + message);

            var lines = message.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
            Assert.That(WarningHeader, Does.Contain(lines[0]));
            var warnings = lines.Skip(1).ToList();
            Assert.That(warnings, Has.Count.EqualTo(4));
            Assert.That(warnings, Has.One.Contains("'単価.税込'").And.Contains("skipped"));
            Assert.That(warnings, Has.One.Contains("'メモ{{1'").And.Contains("read-only"));
            //識別子のアプリで識別子の無い部品は外して警告する
            Assert.That(warnings, Has.One.Contains("'仕入先'").And.Contains("no identifier"));
            Assert.That(warnings, Has.One.Contains("'社内メモ'").And.Contains("no identifier"));

            var customers = FileTable(ReadJson(_project.MetadataFile), "Customers");
            Assert.That(FileColumnNames(customers), Does.Not.Contain("単価.税込"));
            Assert.That((bool?)FileColumn(customers, "メモ{{1")["ReadOnly"], Is.True);
            Assert.That(FileColumnNames(FileTable(ReadJson(_project.MetadataFile), "Products")), Does.Not.Contain("仕入先"));
            AssertNoOtherWindow(designer);
        }

        // ---------------------------------------------------------------- エラー

        [Test]
        public async Task UpdateMetadata_WhenUnreachable_ShowsErrorAndKeepsFile()
        {
            var designer = Launch();
            UpdateMetadata(designer);
            var before = File.ReadAllText(_project.MetadataFile);

            await _mock.StopAsync();
            var message = UpdateMetadataExpectingError(designer, TimeSpan.FromSeconds(90));
            TestContext.WriteLine("error message: " + message);
            Assert.That(message, Is.Not.Empty);
            Assert.That(message, Does.Not.Contain(DesignProject.MockAccessKey));

            Assert.That(designer.HasExited, Is.False);
            Assert.That(File.ReadAllText(_project.MetadataFile), Is.EqualTo(before));
            Assert.That(designer.GetTables(DataSource).Select(e => e.Name), Is.EquivalentTo(ExampleTables));
            AssertNoOtherWindow(designer);
        }

        [Test]
        public void UpdateMetadata_WithWrongAccessKey_ShowsErrorAndKeepsFile()
        {
            const string wrongKey = "mock-key-wrong-0000000000000000000000";
            _project.WriteConnectionString(DesignProject.MockConnectionString(_mock.Url, accessKey: wrongKey));
            var before = File.ReadAllText(_project.MetadataFile);
            var designer = Launch();

            var message = UpdateMetadataExpectingError(designer, Timeout);
            TestContext.WriteLine("error message: " + message);
            Assert.That(message, Is.Not.Empty);
            Assert.That(message, Does.Not.Contain(wrongKey), "the access key is not in the message");
            Assert.That(_mock.RequestCount, Is.GreaterThan(0));

            Assert.That(designer.HasExited, Is.False);
            Assert.That(File.ReadAllText(_project.MetadataFile), Is.EqualTo(before));
            Assert.That(designer.GetTables(DataSource).Select(e => e.Name), Is.EquivalentTo(ExampleTables));
            AssertNoOtherWindow(designer);
        }

        [Test]
        public void UpdateMetadata_WithUnknownApp_ShowsErrorAndKeepsFile()
        {
            //Apps の 1 つが無いアプリ。ほかのアプリが読めてもファイルは変えない
            _project.WriteConnectionString(DesignProject.MockConnectionString(_mock.Url, apps: DesignProject.ExampleApps + ",Missing:@missing_app:Name"));
            var before = File.ReadAllText(_project.MetadataFile);
            var designer = Launch();

            var message = UpdateMetadataExpectingError(designer, Timeout);
            TestContext.WriteLine("error message: " + message);
            Assert.That(message, Is.Not.Empty);

            Assert.That(designer.HasExited, Is.False);
            Assert.That(File.ReadAllText(_project.MetadataFile), Is.EqualTo(before));
            AssertNoOtherWindow(designer);
        }

        [Test]
        public void UpdateMetadata_WithInvalidConnectionString_ShowsErrorWithoutRequests()
        {
            //必須の AccessKey が無い
            _project.WriteConnectionString($"Provider=DeskNets;Url={_mock.Url};Apps={DesignProject.ExampleApps}");
            var before = File.ReadAllText(_project.MetadataFile);
            var designer = Launch();
            Thread.Sleep(2000);
            Assert.That(designer.HasExited, Is.False, "the designer opens the project");
            AssertNoOtherWindow(designer);

            //誤りはデザインチェックに出る (接続は作らずに飛ばす)
            var check = designer.RunDesignCheck();
            foreach (var e in check) TestContext.WriteLine("design check: " + e);
            Assert.That(check.Where(e => e.Contains("AccessKey is required")).ToList(), Has.Count.EqualTo(1));

            var message = UpdateMetadataExpectingError(designer, Timeout);
            TestContext.WriteLine("error message: " + message);
            Assert.That(message, Does.Contain("AccessKey"));
            Assert.That(designer.HasExited, Is.False);
            Assert.That(File.ReadAllText(_project.MetadataFile), Is.EqualTo(before));
            Assert.That(_mock.RequestCount, Is.EqualTo(0));
            AssertNoOtherWindow(designer);
        }

        // ---------------------------------------------------------------- モジュール

        [Test]
        public async Task CreateModuleFromTable_AfterUpdate_FieldsFollowColumns()
        {
            var designer = Launch();
            designer.SuspendFileWatcher();
            await _mock.RestartAsync(MockServer.DataWithFields(
                ("customers", """{"name": "メールアドレス", "alias": "email", "type": "textbox"}"""),
                ("customers", """{"name": "資料", "alias": "documents", "type": "files"}""")));
            UpdateMetadata(designer);

            designer.CreateModuleFromTable("CustomerCopy", DataSource, "Customers");
            Assert.That(File.Exists(Path.Combine(_project.Directory, "Modules", "CustomerCopy.mod.json")), Is.True);
            using (var module = designer.GetModuleDesign("CustomerCopy"))
            {
                var root = module.RootElement;
                Assert.That(root.GetProperty("DataSourceName").GetString(), Is.EqualTo(DataSource));
                Assert.That(root.GetProperty("DbTable").GetString(), Is.EqualTo("Customers"));
                var fields = Fields(root);
                foreach (var e in fields) TestContext.WriteLine($"field: {e.Key} {e.Value.Name} {e.Value.Type}");
                Assert.That(fields.Keys, Does.Contain("$id").And.Contain("$revision").And.Contain("顧客コード").And.Contain("メールアドレス").And.Contain("与信限度額").And.Contain("取引開始日").And.Contain("資料"));
                //$id はシステムの Id、$revision はシステムの楽観ロック、添付ファイルの部品は添付のフィールド (コネクターの列の変換)
                Assert.That(fields["$id"], Is.EqualTo(new FieldInfo("Id", "IdFieldDesign", false)));
                Assert.That(fields["$revision"].Type, Is.EqualTo("OptimisticLockingFieldDesign"));
                var revision = root.GetProperty("Fields").EnumerateArray().Single(e => e.TryGetProperty("DbColumn", out var c) && c.GetString() == "$revision");
                Assert.That((revision.GetProperty("Name").GetString(), revision.GetProperty("IncrementVersion").GetBoolean()), Is.EqualTo(("OptimisticLocking", true)), "AppSuite は保存のたびに版を 1 進めるので IncrementVersion");
                Assert.That(fields["資料"].Type, Is.EqualTo("DeskNetsAttachmentsFieldDesign"));
                Assert.That(fields["顧客コード"].Type, Is.EqualTo("TextFieldDesign"));
                Assert.That(fields["メールアドレス"].Type, Is.EqualTo("TextFieldDesign"));
                Assert.That(fields["与信限度額"].Type, Is.EqualTo("NumberFieldDesign"));
                Assert.That(fields["取引開始日"].Type, Is.EqualTo("DateFieldDesign"));
                Assert.That(fields["登録日時"].Type, Is.EqualTo("DateTimeFieldDesign"));
                Assert.That(fields["登録日時"].SaveAsUtc, Is.False, "AppSuite date-times are not UTC instants");
            }

            designer.OpenModule("CustomerCopy");
            designer.WaitFor(() => designer.IsModuleEditorOpen("CustomerCopy"), Timeout, "module editor opened");

            var check = designer.RunDesignCheck();
            foreach (var e in check) TestContext.WriteLine("design check: " + e);
            //Example の desknet's NEO のモジュールには指摘が無い (更新したメタ情報で列が解決する)
            var modules = new[] { "Customer", "Product", "PriceHistoryLine", "Order", "OrderLine", "OrdersByCustomer" };
            Assert.That(check.Where(e => modules.Any(m => e.Contains($" {m}:") || e.Contains($" {m}."))), Is.Empty);
            //作ったモジュールにも指摘が無い (Id のフィールドがある)
            Assert.That(check.Where(e => e.Contains(" CustomerCopy")), Is.Empty);
            AssertNoOtherWindow(designer);
        }

        sealed record FieldInfo(string Name, string Type, bool SaveAsUtc);

        //DbColumn → フィールド
        static Dictionary<string, FieldInfo> Fields(JsonElement module)
        {
            var result = new Dictionary<string, FieldInfo>();
            foreach (var field in module.GetProperty("Fields").EnumerateArray())
            {
                if (!field.TryGetProperty("DbColumn", out var dbColumn) || dbColumn.ValueKind != JsonValueKind.String) continue;
                var type = field.GetProperty("TypeFullName").GetString()!.Split('.').Last();
                var saveAsUtc = field.TryGetProperty("SaveAsUtc", out var utc) && utc.ValueKind == JsonValueKind.True;
                result[dbColumn.GetString()!] = new FieldInfo(field.GetProperty("Name").GetString()!, type, saveAsUtc);
            }
            return result;
        }

        // ---------------------------------------------------------------- 実機

        /// <summary>
        /// 実物の desknet's NEO (DESKNETS_RUN_LIVE=1 のときだけ)。接続文字列は環境変数から一時コピーの設定に書き、メタ情報を更新するだけ (データは書かない)。
        /// キー・URL はテストの出力に出さない。
        /// </summary>
        [Test]
        [Category("DeskNetsLive")]
        public void Live_UpdateMetadata_WritesLiveApp()
        {
            if (Environment.GetEnvironmentVariable("DESKNETS_RUN_LIVE") != "1") Assert.Ignore("DESKNETS_RUN_LIVE=1 のときだけ実物につなぐ。");
            var url = Environment.GetEnvironmentVariable("DESKNETS_TEST_URL");
            var key = Environment.GetEnvironmentVariable("DESKNETS_TEST_ACCESS_KEY");
            if (string.IsNullOrEmpty(url) || string.IsNullOrEmpty(key)) Assert.Fail("設定不足: DESKNETS_TEST_URL と DESKNETS_TEST_ACCESS_KEY が要る。");

            string Mask(string text) => text.Replace(key!, "<access-key>").Replace(url!, "<url>").Replace(new Uri(url!).Host, "<host>");

            _project.WriteConnectionString($"Provider=DeskNets;Url={url};AccessKey={key};Apps=LiveCases:1:Name");
            _project.DeleteMetadataFile();
            var designer = Launch();
            var previous = designer.CurrentToast;
            designer.ClickExtensionMenu(UpdateMenu);
            //成功のトーストかエラーの MessageWindow を待つ
            DesignerDriver.Toast? toast = null;
            designer.WaitFor(() =>
            {
                if (designer.HasNewToast(previous))
                {
                    toast = designer.ReadCurrentToast();
                    return true;
                }
                return designer.GetOtherVisibleWindows().Count != 0;
            }, TimeSpan.FromSeconds(120), "toast or message");
            if (toast == null)
            {
                var error = designer.WaitForMessageWindowAndClose(Timeout);
                Assert.Fail("update failed: " + Mask(error));
            }
            Assert.That(toast!.IsSuccess, Is.True, Mask(toast.Message));
            Thread.Sleep(1000);
            if (designer.GetOtherVisibleWindows().Count != 0) TestContext.WriteLine("warnings: " + Mask(designer.WaitForMessageWindowAndClose(Timeout)));

            var text = File.ReadAllText(_project.MetadataFile);
            Assert.That(text.Contains(key!), Is.False, "the access key is not in the metadata file");
            Assert.That(text.Contains(new Uri(url!).Host), Is.False, "the host is not in the metadata file");
            var file = ReadJson(_project.MetadataFile);
            Assert.That(file["Tables"]!.AsArray().Select(e => (string?)e!["Name"]), Is.EqualTo(new[] { "LiveCases" }));
            var table = FileTable(file, "LiveCases");
            TestContext.WriteLine("columns: " + string.Join(", ", table["Columns"]!.AsArray().Select(e => $"{e!["Name"]}:{e["Kind"]}")));
            Assert.That((string?)table["FieldKey"], Is.EqualTo("Name"));
            Assert.That(FileColumnNames(table), Does.Contain("$id").And.Contain("$revision").And.Contain("試験コード").And.Contain("分類").And.Contain("数量").And.Contain("添付"));
            Assert.That((string?)FileColumn(table, "試験コード")["Kind"], Is.EqualTo("String"));
            Assert.That((string?)FileColumn(table, "分類")["Kind"], Is.EqualTo("String"));
            Assert.That((string?)FileColumn(table, "数量")["Kind"], Is.EqualTo("Number"));
            Assert.That((string?)FileColumn(table, "添付")["Kind"], Is.EqualTo("Files"));

            var tables = designer.GetTables(DataSource);
            Assert.That(tables.Select(e => e.Name), Is.EqualTo(new[] { "LiveCases" }));
            Assert.That(Column(Table(tables, "LiveCases"), "数量").NetTypeFullName, Is.EqualTo(typeof(decimal).FullName));
        }
    }
}
