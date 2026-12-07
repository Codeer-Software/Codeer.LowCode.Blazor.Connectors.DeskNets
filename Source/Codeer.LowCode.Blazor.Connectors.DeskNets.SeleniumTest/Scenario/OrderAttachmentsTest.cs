using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Harness;
using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject;
using OpenQA.Selenium;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Scenario;

/// <summary>
/// 受注の資料 (desknet's NEO の添付ファイルのフィールド): 一覧のファイル名・ダウンロード (ホストの口)・足す・消す。
/// 受注 O-2026-0001 には mock-data.json で 見積書.txt と 地図.txt が付いている。結果はモックのデータで確かめる。
/// </summary>
public class OrderAttachmentsTest
{
    const string App = "@orders";
    IWebDriver _driver = default!;
    readonly List<string> _tempFiles = new();

    [SetUp]
    public void SetUp() => _driver = WebDriverManager.Driver;

    [TearDown]
    public void TearDown()
    {
        WebDriverManager.FailedCleanup();
        foreach (var file in _tempFiles) File.Delete(file);
        _tempFiles.Clear();
    }

    IWebElement Documents => _driver.FindElement(By.CssSelector("[data-name='Documents']"));

    List<string> LinkNames() => Documents.FindElements(By.TagName("a")).Select(e => e.Text).ToList();

    string Href(string name) => Documents.FindElements(By.TagName("a")).Single(e => e.Text == name).GetAttribute("href")!;

    [Test]
    public void 一覧にファイル名が出て_詳細からダウンロードでき_ほかのレコードのファイルは取れない()
    {
        WebDriverManager.Navigate("/Main/Order");
        var page = _driver.AttachOrderListPage();
        page.Search.Fields.OrderNo.Text.Edit("O-2026-0001");
        page.Search.Search.Click();
        _driver.WaitUntil(() => page.List.Items.Count == 1 && page.List.Items.GetItem(0).OrderNo.Element.Text == "O-2026-0001");
        var listText = page.List.Items.GetItem(0).Documents.Text;
        listText.Contains("見積書.txt").IsTrue();
        listText.Contains("地図.txt").IsTrue();

        OpenDetail("O-2026-0001");
        _driver.WaitUntil(() => LinkNames().Count == 2);
        LinkNames().Is("見積書.txt", "地図.txt");

        var record = WebDriverManager.Mock.FindRecord(App, "受注番号", "O-2026-0001")!;
        var id = MockServer.DataId(record);
        var fileId = MockServer.Attachments(record, "資料").Single(e => e.Name == "見積書.txt").Id;
        var href = Href("見積書.txt");
        href.EndsWith($"api/desknets/attachments/download?module=Order&id={id}&field=Documents&attachmentId={fileId}", StringComparison.Ordinal).IsTrue();
        _driver.Fetch(href).Is((200L, "見積書 (モックの添付)\n合計 金額は明細のとおり"));

        //別の受注 (O-2026-0005) にはこのファイルは付いていない
        var other = MockServer.DataId(WebDriverManager.Mock.FindRecord(App, "受注番号", "O-2026-0005")!);
        _driver.Fetch(href.Replace($"&id={id}&", $"&id={other}&")).Item1.Is(404L);
    }

    [Test]
    public void ファイルを足して保存すると添付され_消して保存すると添付から外れる()
    {
        var mock = WebDriverManager.Mock;
        var id = MockServer.DataId(mock.FindRecord(App, "受注番号", "O-2026-0003")!);
        //ファイルの無いレコードで始める (消すと 1 個も無くなる場合を確かめる)
        Files(id).Count.Is(0);
        var text = NewTempFile("added from selenium");
        var binary = NewTempFile(null);
        var textName = Path.GetFileName(text);
        var binaryName = Path.GetFileName(binary);

        //足す (2 つを 1 回で)
        var detail = OpenDetail("O-2026-0003");
        Documents.FindElement(By.CssSelector("input[type='file']")).SendKeys(text + "\n" + binary);
        _driver.WaitUntil(() => Documents.Text.Contains(textName) && Documents.Text.Contains(binaryName) && Documents.Text.Contains("未保存"));
        detail.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => Files(id).Count == 2);
        Files(id).Select(e => e.Name).OrderBy(e => e).Is(new[] { textName, binaryName }.OrderBy(e => e));

        //開き直すとダウンロードのリンクになり、中身が同じ
        OpenDetail("O-2026-0003");
        _driver.WaitUntil(() => LinkNames().Contains(textName) && LinkNames().Contains(binaryName));
        _driver.Fetch(Href(textName)).Is((200L, "added from selenium"));
        _driver.FetchBytes(Href(binaryName)).Is(File.ReadAllBytes(binary));

        //消す (2 つとも)
        foreach (var name in new[] { textName, binaryName })
        {
            var row = Documents.FindElements(By.CssSelector("div.d-flex")).Single(e => e.Text.Contains(name));
            row.FindElement(By.CssSelector("button[title='削除する']")).Click();
            _driver.WaitUntil(() => Documents.FindElements(By.CssSelector("div.d-flex")).Single(e => e.Text.Contains(name)).Text.Contains("削除"));
        }
        _driver.AttachOrderDetailPage().Detail.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => Files(id).Count == 0);
        //読み直した画面にファイルは残らない
        _driver.WaitUntil(() => !Documents.Text.Contains(textName) && !Documents.Text.Contains(binaryName) && !Documents.Text.Contains("未保存"));
    }

    static List<(string Id, string Name)> Files(long id) => MockServer.Attachments(WebDriverManager.Mock.Mock.GetRecord(App, id)!, "資料");

    //一時ファイル (text が null ならバイナリ)
    string NewTempFile(string? text)
    {
        var path = Path.Combine(Path.GetTempPath(), $"clb-desknets-{Guid.NewGuid():N}{(text == null ? ".bin" : ".txt")}");
        if (text == null) File.WriteAllBytes(path, Enumerable.Range(0, 300).Select(e => (byte)e).ToArray());
        else File.WriteAllText(path, text);
        _tempFiles.Add(path);
        return path;
    }

    OrderDetailLayout OpenDetail(string orderNo)
    {
        WebDriverManager.Navigate("/Main/Order");
        var page = _driver.AttachOrderListPage();
        page.Search.Fields.OrderNo.Text.Edit(orderNo);
        page.Search.Search.Click();
        _driver.WaitUntil(() => page.List.Items.Count == 1 && page.List.Items.GetItem(0).OrderNo.Element.Text == orderNo);
        page.List.Items.GetItem(0).NavigateToDetail.Click();
        var detail = _driver.AttachOrderDetailPage().Detail;
        _driver.WaitUntil(() => detail.OrderNo.Input.Text == orderNo);
        return detail;
    }
}
