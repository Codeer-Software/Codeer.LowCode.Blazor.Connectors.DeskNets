using Codeer.LowCode.Blazor.SeleniumDrivers;
using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Harness;
using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject;
using OpenQA.Selenium;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Scenario;

/// <summary>
/// 顧客 (AppSuite の 顧客 アプリ・部品名) の一覧・検索・作成・更新・削除・楽観ロックの競合。保存の結果はモックのデータで確かめる。
/// 一覧と検索はモックの初期データ (mock-data.json) を前提にする。
/// </summary>
public class CustomerTest
{
    const string App = "@customers";
    IWebDriver _driver = default!;

    [SetUp]
    public void SetUp()
    {
        _driver = WebDriverManager.Driver;
        WebDriverManager.Navigate("/Main/Customer");
    }

    [TearDown]
    public void TearDown() => WebDriverManager.FailedCleanup();

    [Test]
    public void 一覧にdesknetsのデータが出る()
    {
        var page = _driver.AttachCustomerListPage();
        var count = WebDriverManager.Mock.Mock.GetRecords(App).Count;
        _driver.WaitUntil(() => page.List.Items.Count == count);

        var row = FindRow(page, "C-001");
        row.CustomerName.Element.Text.Is("青葉商事株式会社");
        row.Category.Element.Text.Is("法人");
        row.Rank.Element.Text.Is("A");
    }

    [Test]
    public void 顧客名の部分一致と区分で検索できる()
    {
        var page = _driver.AttachCustomerListPage();
        _driver.WaitUntil(() => page.List.Items.Count > 0);

        page.Search.Fields.CustomerName.Text.Edit("港南");
        page.Search.Search.Click();
        _driver.WaitUntil(() => page.List.Items.Count == 2);
        Codes(page).OrderBy(e => e).Is("C-002", "C-015");

        WebDriverManager.Navigate("/Main/Customer");
        page = _driver.AttachCustomerListPage();
        _driver.WaitUntil(() => page.List.Items.Count > 2);
        page.Search.Fields.Category.Select.Edit("官公庁");
        page.Search.Search.Click();
        _driver.WaitUntil(() => page.List.Items.Count == 1);
        page.List.Items.GetItem(0).CustomerName.Element.Text.Is("ひばり市役所");
    }

    [Test]
    public void 作成_更新_削除がdesknetsに反映される()
    {
        var code = "C-SEL-" + Guid.NewGuid().ToString("N")[..8];

        //作成
        _driver.AttachCustomerListPage().Create.Click();
        var create = _driver.AttachCustomerDetailPage().Detail;
        create.Code.Input.Edit(code);
        create.CustomerName.Input.Edit("Selenium 商事");
        create.Category.Select.Edit("法人");
        create.CreditLimit.Input.Edit("1000");
        create.SubmitButton.Submit.Click();

        var created = _driver.WaitUntil(() => WebDriverManager.Mock.FindRecord(App, "顧客コード", code))!;
        MockServer.Text(created, "顧客名").Is("Selenium 商事");
        MockServer.Text(created, "区分").Is("法人");
        MockServer.Text(created, "与信限度額").Is("1000");

        //更新
        var update = OpenDetail(code);
        update.CreditLimit.Input.Edit("2500");
        update.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => MockServer.Text(WebDriverManager.Mock.FindRecord(App, "顧客コード", code)!, "与信限度額") == "2500");

        //削除
        WebDriverManager.Navigate("/Main/Customer");
        var list = SearchByName("Selenium 商事", code);
        list.List.Items.GetItem(0).Delete.Click();
        _driver.ClickMessageBoxButton(0);
        _driver.WaitUntil(() => WebDriverManager.Mock.FindRecord(App, "顧客コード", code) == null);
    }

    [Test]
    public void 開いている間に別の経路で更新されたレコードを保存すると競合のエラーになり上書きしない()
    {
        var mock = WebDriverManager.Mock;
        var id = MockServer.DataId(mock.FindRecord(App, "顧客コード", "C-004")!);
        var detail = OpenDetail("C-004");

        //画面で開いたあとに、別の利用者が desknet's NEO で更新した (版が進む)
        mock.Mock.UpdateRecord(App, id, new JsonObject { ["電話番号"] = "045-999-0004" });
        var revision = MockServer.Revision(mock.Mock.GetRecord(App, id)!);

        detail.CreditLimit.Input.Edit("999999");

        //競合のメッセージが出て、desknet's NEO のデータは別の経路の更新のまま
        _driver.WaitErrorMessage(() => detail.SubmitButton.Submit.Click()).Contains("他のユーザーが更新しています").IsTrue();
        _driver.CloseErrorToasts();
        var record = mock.Mock.GetRecord(App, id)!;
        MockServer.Revision(record).Is(revision);
        MockServer.Text(record, "電話番号").Is("045-999-0004");
        MockServer.Text(record, "与信限度額").Is("300000");
    }

    static CustomerListLayout FindRow(CustomerListPage page, string code)
    {
        var items = page.List.Items;
        for (var i = 0; i < items.Count; i++)
        {
            var row = items.GetItem(i);
            if (row.Code.Element.Text == code) return row;
        }
        throw new AssertionException($"No row '{code}'.");
    }

    static List<string> Codes(CustomerListPage page)
        => Enumerable.Range(0, page.List.Items.Count).Select(i => page.List.Items.GetItem(i).Code.Element.Text).ToList();

    CustomerListPage SearchByName(string name, string code)
    {
        var page = _driver.AttachCustomerListPage();
        page.Search.Fields.CustomerName.Text.Edit(name);
        page.Search.Search.Click();
        _driver.WaitUntil(() => page.List.Items.Count == 1 && page.List.Items.GetItem(0).Code.Element.Text == code);
        return page;
    }

    //一覧から詳細を開く (顧客名で検索できない行もあるので、一覧の全件から顧客コードで探す)
    CustomerDetailLayout OpenDetail(string code)
    {
        WebDriverManager.Navigate("/Main/Customer");
        var page = _driver.AttachCustomerListPage();
        _driver.WaitUntil(() => page.List.Items.Count > 0);
        FindRow(page, code).NavigateToDetail.Click();
        var detail = _driver.AttachCustomerDetailPage().Detail;
        _driver.WaitUntil(() => detail.Code.Input.Text == code);
        return detail;
    }
}
