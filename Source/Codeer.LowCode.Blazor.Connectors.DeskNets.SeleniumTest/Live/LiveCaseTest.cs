using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Harness;
using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.SeleniumDrivers;
using Codeer.LowCode.Blazor.SystemSettings;
using OpenQA.Selenium;
using System.Globalization;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Live;

/// <summary>
/// 実物の desknet's NEO (テスト環境の AppSuite のアプリ ID 1・部品名で読み書き) を相手に、Example の Web アプリを画面で操作する。
/// DESKNETS_RUN_LIVE=1 のときだけ動かす (接続先の dneo.cgi の URL は環境変数 DESKNETS_TEST_URL、キーは DESKNETS_TEST_ACCESS_KEY。公開リポなので実物の値はコードに書かない)。
/// Example/Design を一時フォルダに写し、実機のアプリを指すモジュール LiveCase (Live/LiveCase.mod.json) とメニューを足したデザインで起動する (Example/Design は変えない)。
/// Example の Web アプリは表の定義をデザインのメタ情報のファイルから読むので、写しのメタ情報は起動の前に実機の get_app から作り直す (DeskNetsMetadataFile.UpdateAsync)。
/// 基準行 (CLB-SEED-A/B/C) は読むだけ。書き込みは実行ごとに作る CLB-RUN-&lt;GUID&gt; の行だけで、途中で失敗しても消す (後始末はコネクターを直接使う)。
/// </summary>
[Category(Category)]
[NonParallelizable]
public class LiveCaseTest
{
    public const string Category = "DeskNetsLive";
    const string Table = "LiveCases";
    const string RunPrefix = "CLB-RUN-";
    static readonly string[] SeedCodes = ["CLB-SEED-A", "CLB-SEED-B", "CLB-SEED-C"];
    //基準行の値 (実機のテスト環境の手順書のとおり)
    static readonly (string Code, string Category, decimal Quantity)[] Seeds = [("CLB-SEED-A", "東", 10m), ("CLB-SEED-B", "西", 20m), ("CLB-SEED-C", "西", 30m)];

    string _url = string.Empty;
    string _key = string.Empty;
    DeskNetsConnector _connector = default!;
    AppServer? _app;
    IWebDriver? _driver;
    readonly List<string> _tempFiles = new();

    IWebDriver Driver => _driver!;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        if (Environment.GetEnvironmentVariable("DESKNETS_RUN_LIVE") != "1") Assert.Ignore("DESKNETS_RUN_LIVE=1 のときだけ実機に接続する");
        _url = Environment.GetEnvironmentVariable("DESKNETS_TEST_URL") ?? string.Empty;
        _key = Environment.GetEnvironmentVariable("DESKNETS_TEST_ACCESS_KEY") ?? string.Empty;
        var missing = new[] { ("DESKNETS_TEST_URL", _url), ("DESKNETS_TEST_ACCESS_KEY", _key) }.Where(e => string.IsNullOrWhiteSpace(e.Item2)).Select(e => e.Item1).ToList();
        if (missing.Count != 0) Assert.Fail($"設定不足: DESKNETS_RUN_LIVE=1 なのに環境変数 {string.Join(" / ", missing)} がない");

        Selenium.StandardControls.Settings.DefaultWaitTime = WebDriverManager.WaitTimeout;
        var connectionString = $"Provider=DeskNets;Url={_url};AccessKey={_key};Apps={Table}:1:Name";
        var connection = new DeskNetsConnection(DeskNetsConnectionSettings.FromDataSource(new DataSource { Name = "DeskNets", ConnectionString = connectionString })!);
        _connector = new DeskNetsConnector(connection);

        //基準行が元の値のままか (書き換わっていたら、このテストの前提が崩れている)
        (await ReadSeedsAsync()).Is(Seeds);

        try
        {
            _app = await AppServer.StartAsync(connectionString, editDesign: async dir =>
            {
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Live", "LiveCase.mod.json"), Path.Combine(dir, "Modules", "LiveCase.mod.json"));
                AddMenu(dir);
                //写しのメタ情報を実機の get_app から作り直す (Apps は LiveCases だけなので、モックのアプリの定義はファイルから消える)
                var warnings = await DeskNetsMetadataFile.UpdateAsync(connection, dir);
                foreach (var warning in warnings) TestContext.Out.WriteLine("メタ情報の警告: " + warning);
            });
            _driver = WebDriverManager.CreateChrome();
            Driver.Url = _app.BaseUrl;
            Driver.AttachLoginForm().Login("admin", "admin");
            Driver.WaitUntil(() => !Driver.Url.Contains("login.html", StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception e)
        {
            //接続先の URL とキーを出力に出さない
            throw new InvalidOperationException(Redact(e.ToString()));
        }
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _driver?.Quit();
        _driver?.Dispose();
        _app?.Dispose();
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var file in _tempFiles) File.Delete(file);
        _tempFiles.Clear();
        if (TestContext.CurrentContext.Result.Outcome.Status != NUnit.Framework.Interfaces.TestStatus.Failed) return;
        try
        {
            if (_driver is ITakesScreenshot shot)
            {
                var dir = Path.Combine(AppContext.BaseDirectory, "TestResults");
                Directory.CreateDirectory(dir);
                var path = Path.Combine(dir, $"{TestContext.CurrentContext.Test.Name}_{DateTime.Now:yyyyMMdd_HHmmss}.png");
                shot.GetScreenshot().SaveAsFile(path);
                TestContext.AddTestAttachment(path);
            }
        }
        catch (WebDriverException) { }
        //サーバーの出力は接続先の URL とキーを伏せて出す
        if (_app != null) TestContext.Out.WriteLine(Redact(_app.Log));
    }

    // ---------------------------------------------------------------- シナリオ

    [Test, Order(1)]
    public void 基準行を一覧し_分類で検索し_数量で並べ替えられる()
    {
        //メニューの一覧の並び (数量の降順。サーバーに任せる並び)
        var page = Search("CLB-SEED", null);
        Driver.WaitUntil(() => page.List.Items.Count == 3);
        Rows(page).Is(("CLB-SEED-C", "西", "30"), ("CLB-SEED-B", "西", "20"), ("CLB-SEED-A", "東", "10"));

        //分類 = 西 (部分一致) で絞る
        page = Search("CLB-SEED", "西");
        Driver.WaitUntil(() => page.List.Items.Count == 2);
        Rows(page).Select(e => e.Code).Is("CLB-SEED-C", "CLB-SEED-B");

        //見出しを押して数量の昇順に並べ替える
        page = Search("CLB-SEED", null);
        Driver.WaitUntil(() => page.List.Items.Count == 3 && Rows(page)[0].Code == "CLB-SEED-C");
        ClickHeader("数量");
        Driver.WaitUntil(() => Rows(page).Select(e => e.Code).SequenceEqual(new[] { "CLB-SEED-A", "CLB-SEED-B", "CLB-SEED-C" }));
    }

    [Test, Order(2)]
    public async Task 一時行を作成_更新し_添付を足してダウンロードし_消してから行を削除する()
    {
        var code = RunPrefix + Guid.NewGuid().ToString("N");
        try
        {
            //作成
            WebDriverManager.Navigate(Driver, _app!.BaseUrl, "/Main/LiveCase");
            Driver.AttachLiveCaseListPage().Create.Click();
            var create = Driver.AttachLiveCaseDetailPage().Detail;
            create.Code.Input.Edit(code);
            create.Category.Input.Edit("試験");
            create.Quantity.Input.Edit("1");
            create.SubmitButton.Submit.Click();
            var created = await WaitLiveAsync(async () => (await ReadRunRowsAsync(code)).SingleOrDefault());
            created.Category.Is("試験");
            created.Quantity.Is(1m);

            //更新 (版つき)
            var update = OpenDetail(code);
            update.Quantity.Input.Edit("2");
            update.SubmitButton.Submit.Click();
            await WaitLiveAsync(async () => (await ReadRunRowsAsync(code)).Single().Quantity == 2m ? true : (bool?)null);

            //添付を足す (テキストとバイナリを 1 回で)
            var text = NewTempFile("added from selenium (desknet's NEO)");
            var binary = NewTempFile(null);
            var textName = Path.GetFileName(text);
            var binaryName = Path.GetFileName(binary);
            var detail = OpenDetail(code);
            Files.FindElement(By.CssSelector("input[type='file']")).SendKeys(text + "\n" + binary);
            Driver.WaitUntil(() => Files.Text.Contains(textName) && Files.Text.Contains(binaryName) && Files.Text.Contains("未保存"));
            detail.SubmitButton.Submit.Click();
            var attached = await WaitLiveAsync(async () => (await ReadRunRowsAsync(code)).Single().Files is { Count: 2 } f ? f : null);
            attached.OrderBy(e => e).Is(new[] { textName, binaryName }.OrderBy(e => e));

            //開き直すとダウンロードのリンクになり、中身が同じ
            OpenDetail(code);
            Driver.WaitUntil(() => LinkNames().Contains(textName) && LinkNames().Contains(binaryName));
            Driver.Fetch(Href(textName)).Is((200L, "added from selenium (desknet's NEO)"));
            Driver.FetchBytes(Href(binaryName)).Is(File.ReadAllBytes(binary));

            //添付を消す (2 つとも)
            foreach (var name in new[] { textName, binaryName })
            {
                Files.FindElements(By.CssSelector("div.d-flex")).Single(e => e.Text.Contains(name)).FindElement(By.CssSelector("button[title='削除する']")).Click();
                Driver.WaitUntil(() => Files.FindElements(By.CssSelector("div.d-flex")).Single(e => e.Text.Contains(name)).Text.Contains("削除"));
            }
            Driver.AttachLiveCaseDetailPage().Detail.SubmitButton.Submit.Click();
            await WaitLiveAsync(async () => (await ReadRunRowsAsync(code)).Single().Files.Count == 0 ? true : (bool?)null);

            //行を削除 (一覧の削除)
            var list = Search(code, null);
            Driver.WaitUntil(() => list.List.Items.Count == 1);
            list.List.Items.GetItem(0).Delete.Click();
            Driver.ClickMessageBoxButton(0);
            await WaitLiveAsync(async () => (await ReadRunRowsAsync(code)).Count == 0 ? true : (bool?)null);
        }
        finally
        {
            await CleanupAsync(code);
        }
        //基準行は書き換わっていない
        (await ReadSeedsAsync()).Is(Seeds);
    }

    [Test, Order(3)]
    public async Task 一時行が残っておらず基準行は元の値のまま()
    {
        var result = await _connector.SelectAsync(new ConnectorSelectQuery
        {
            Source = new ConnectorRowSource { TableName = Table, Where = new ConnectorContainsCondition { Column = new ConnectorColumnRef { Name = "試験コード" }, Text = RunPrefix } },
            Columns = [new ConnectorColumnRef { Name = "試験コード" }],
        });
        result.Rows.Count.Is(0);
        (await ReadSeedsAsync()).Is(Seeds);
    }

    // ---------------------------------------------------------------- 画面の道具

    IWebElement Files => Driver.FindElement(By.CssSelector("[data-name='Files']"));

    List<string> LinkNames() => Files.FindElements(By.TagName("a")).Select(e => e.Text).ToList();

    string Href(string name) => Files.FindElements(By.TagName("a")).Single(e => e.Text == name).GetAttribute("href")!;

    //メニューの「実機の試験」の一覧を開いて、試験コード (部分一致) と分類 (部分一致) で検索する
    LiveCaseListPage Search(string code, string? category)
    {
        WebDriverManager.Navigate(Driver, _app!.BaseUrl, "/Main/LiveCase");
        var page = Driver.AttachLiveCaseListPage();
        page.Search.Fields.Code.Text.Edit(code);
        if (category != null) page.Search.Fields.Category.Text.Edit(category);
        page.Search.Search.Click();
        WebDriverManager.WaitLoading(Driver);
        return page;
    }

    static List<(string Code, string Category, string Quantity)> Rows(LiveCaseListPage page)
        => Enumerable.Range(0, page.List.Items.Count).Select(i => page.List.Items.GetItem(i))
            .Select(e => (e.Code.Element.Text, e.Category.Element.Text, e.Quantity.Element.Text.Trim())).ToList();

    void ClickHeader(string text)
    {
        var header = Driver.WaitUntil(() => Driver.FindElements(By.CssSelector("th")).FirstOrDefault(e => e.Text.Trim().StartsWith(text, StringComparison.Ordinal)))!;
        header.Click();
        WebDriverManager.WaitLoading(Driver);
    }

    LiveCaseDetailLayout OpenDetail(string code)
    {
        var page = Search(code, null);
        Driver.WaitUntil(() => page.List.Items.Count == 1 && page.List.Items.GetItem(0).Code.Element.Text == code);
        page.List.Items.GetItem(0).NavigateToDetail.Click();
        var detail = Driver.AttachLiveCaseDetailPage().Detail;
        Driver.WaitUntil(() => detail.Code.Input.Text == code);
        return detail;
    }

    string NewTempFile(string? text)
    {
        var path = Path.Combine(Path.GetTempPath(), $"clb-live-{Guid.NewGuid():N}{(text == null ? ".bin" : ".txt")}");
        if (text == null) File.WriteAllBytes(path, Enumerable.Range(0, 300).Select(e => (byte)e).ToArray());
        else File.WriteAllText(path, text);
        _tempFiles.Add(path);
        return path;
    }

    //メニューに LiveCase の一覧 (数量の降順) を足す
    static void AddMenu(string designDirectory)
    {
        var path = Path.Combine(designDirectory, "PageFrames", "Main.frm.json");
        var frame = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        frame["Left"]!["Links"]!.AsArray().Add(JsonNode.Parse("""
            {
              "Title": "実機の試験",
              "Module": "LiveCase",
              "ListPageDesign": {
                "ListFieldDesign": {
                  "CanNavigateToDetail": true,
                  "SearchCondition": { "LimitCount": 50, "SortConditions": [ { "Variable": "Quantity.Value", "IsDescending": true } ] },
                  "PagerPosition": "Bottom",
                  "CanDelete": true,
                  "Name": "",
                  "TypeFullName": "Codeer.LowCode.Blazor.Repository.Design.ListFieldDesign"
                }
              }
            }
            """));
        File.WriteAllText(path, frame.ToJsonString());
    }

    // ---------------------------------------------------------------- 実機を直接読む (確かめと後始末)

    /// <summary>結果が出るまで 2 秒おきに読む (実機への要求を増やしすぎない)。60 秒で失敗。</summary>
    static async Task<T> WaitLiveAsync<T>(Func<Task<T?>> read) where T : class
    {
        for (var start = DateTime.UtcNow; ; await Task.Delay(2000))
        {
            if (await read() is { } value) return value;
            if (DateTime.UtcNow - start > TimeSpan.FromSeconds(60)) throw new TimeoutException("desknet's NEO の値が 60 秒以内に期待どおりにならなかった");
        }
    }

    static async Task<bool> WaitLiveAsync(Func<Task<bool?>> read)
        => (await WaitLiveAsync<object>(async () => await read() == true ? true : null)) is true;

    sealed record RunRow(string Id, string? Category, decimal? Quantity, List<string> Files);

    async Task<List<RunRow>> ReadRunRowsAsync(string code)
    {
        var result = await _connector.SelectAsync(new ConnectorSelectQuery
        {
            Source = new ConnectorRowSource { TableName = Table, Where = new ConnectorCompareCondition { Column = new ConnectorColumnRef { Name = "試験コード" }, Comparison = ConnectorComparison.Equal, Value = code } },
            Columns = new[] { "$id", "分類", "数量", "添付" }.Select(e => new ConnectorColumnRef { Name = e }).ToList(),
        });
        return result.Rows.Select(e => new RunRow(
            Convert.ToString(e[0], CultureInfo.InvariantCulture)!,
            e[1] as string,
            e[2] == null ? null : Convert.ToDecimal(e[2], CultureInfo.InvariantCulture),
            e[3] is string files ? JsonNode.Parse(files)!.AsArray().Select(f => f!["name"]!.GetValue<string>()).ToList() : new())).ToList();
    }

    async Task<List<(string Code, string Category, decimal Quantity)>> ReadSeedsAsync()
    {
        var result = await _connector.SelectAsync(new ConnectorSelectQuery
        {
            Source = new ConnectorRowSource { TableName = Table, Where = new ConnectorInCondition { Column = new ConnectorColumnRef { Name = "試験コード" }, Values = SeedCodes.Cast<object>().ToList() } },
            Columns = new[] { "試験コード", "分類", "数量" }.Select(e => new ConnectorColumnRef { Name = e }).ToList(),
        });
        return result.Rows.Select(e => ((string)e[0]!, (string)e[1]!, Convert.ToDecimal(e[2], CultureInfo.InvariantCulture))).OrderBy(e => e.Item1, StringComparer.Ordinal).ToList();
    }

    /// <summary>その試験コードの行を全部消す (後始末。失敗しても例外にしない)。</summary>
    async Task CleanupAsync(string code)
    {
        try
        {
            foreach (var row in await ReadRunRowsAsync(code))
            {
                await _connector.DeleteAsync(new ConnectorDeleteCommand { TableName = Table, Key = { new ConnectorColumnValue { ColumnName = "$id", Value = decimal.Parse(row.Id, CultureInfo.InvariantCulture) } } });
                TestContext.Out.WriteLine($"後始末で一時行を消した: {code}");
            }
        }
        catch (Exception e)
        {
            TestContext.Out.WriteLine($"後始末に失敗: {code} {Redact(e.Message)}");
        }
    }

    //接続先の URL (ホスト)・キーを伏せる
    string Redact(string text)
    {
        foreach (var secret in new[] { _key, _url, Uri.TryCreate(_url, UriKind.Absolute, out var uri) ? uri.Host : string.Empty }.Where(e => e.Length > 0))
            text = text.Replace(secret, "***", StringComparison.OrdinalIgnoreCase);
        return text;
    }
}
