using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Harness;
using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject;
using OpenQA.Selenium;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Scenario;

/// <summary>
/// 受注 (AppSuite の 受注 アプリ・部品名): 一覧のリンク越しの顧客名 (検索と並び)・参照部品・表部品の明細の表示と編集。
/// 保存の結果はモックのデータで確かめる。一覧と検索はモックの初期データ (mock-data.json) を前提にする。
/// </summary>
public class OrderTest
{
    const string App = "@orders";
    IWebDriver _driver = default!;

    [SetUp]
    public void SetUp() => _driver = WebDriverManager.Driver;

    [TearDown]
    public void TearDown() => WebDriverManager.FailedCleanup();

    [Test]
    public void 一覧はリンク越しの顧客名で並び_顧客名で検索できる()
    {
        WebDriverManager.Navigate("/Main/Order");
        var page = _driver.AttachOrderListPage();
        var count = WebDriverManager.Mock.Mock.GetRecords(App).Count;
        _driver.WaitUntil(() => page.List.Items.Count == count);

        //並び: 顧客名の昇順 (顧客の無い受注は空で最後)・同じ顧客の中は受注日の降順 (メニューの一覧の並びの設定)
        var rows = Rows(page);
        var names = rows.Select(e => e.CustomerName.Text).ToList();
        names.Last().Is(string.Empty);
        names.Take(names.Count - 1).All(e => e.Length > 0).IsTrue();
        names.Take(names.Count - 1).Is(names.Take(names.Count - 1).OrderBy(e => e, StringComparer.Ordinal));
        var aoba = rows.Where(e => e.CustomerName.Text == "青葉商事株式会社").Select(e => e.OrderNo.Element.Text).ToList();
        aoba.Is("O-2026-0016", "O-2026-0001");

        //リンク越しの項目 (顧客の顧客名) で検索
        page.Search.Fields.CustomerName.Text.Edit("港南物産");
        page.Search.Search.Click();
        _driver.WaitUntil(() => page.List.Items.Count == 3);
        Rows(page).Select(e => (e.CustomerName.Text, e.OrderNo.Element.Text)).Is(
            ("港南物産", "O-2026-0017"), ("港南物産", "O-2026-0002"), ("港南物産 第二営業所", "O-2026-0015"));
    }

    [Test]
    public void 詳細に参照部品の顧客名と表部品の明細が出る()
    {
        var detail = OpenDetail("O-2026-0002");
        detail.Customer.Input.Text.Is("港南物産");
        //参照部品・自動計算は表示だけ
        _driver.WaitUntil(() => detail.CustomerNameRef.Element.Text == "港南物産");
        detail.Total.Element.Text.Is("101600");
        _driver.WaitUntil(() => detail.Lines.Items.Count == 2);
        var first = detail.Lines.Items.GetItem(0);
        first.ItemName.Input.Text.Is("ボールペン 黒 10 本");
        first.Quantity.Input.Text.Is("2");
        first.UnitPrice.Input.Text.Is("800");
    }

    [Test]
    public void 明細の数量の変更_行の追加_行の削除がdesknetsに反映される()
    {
        var mock = WebDriverManager.Mock;
        var record = mock.FindRecord(App, "受注番号", "O-2026-0011")!;
        var id = MockServer.DataId(record);
        var before = MockServer.Rows(record, "明細");
        before.Count.Is(2);
        var keptRowId = MockServer.Text(before[0], "表部品のデータID");

        //数量の変更
        var update = OpenDetail("O-2026-0011");
        _driver.WaitUntil(() => update.Lines.Items.Count == 2);
        update.Lines.Items.GetItem(0).Quantity.Input.Edit("7");
        update.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => MockServer.Text(Lines(id)[0], "数量") == "7");
        //行のデータ ID はそのまま (行を置き換えずに書き換えた)
        MockServer.Text(Lines(id)[0], "表部品のデータID").Is(keptRowId);
        Lines(id).Count.Is(2);

        //行の追加
        var add = OpenDetail("O-2026-0011");
        _driver.WaitUntil(() => add.Lines.Items.Count == 2);
        add.Lines.Create.Click();
        _driver.WaitUntil(() => add.Lines.Items.Count == 3);
        var line = add.Lines.Items.GetItem(2);
        line.ProductCode.Select.Edit("付箋 75mm 角");
        line.ItemName.Input.Edit("付箋 (Selenium)");
        line.Quantity.Input.Edit("3");
        line.UnitPrice.Input.Edit("280");
        add.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => Lines(id).Count == 3);
        var added = Lines(id)[2];
        MockServer.Text(added, "商品コード").Is("P-008");
        MockServer.Text(added, "品名").Is("付箋 (Selenium)");
        MockServer.Text(added, "数量").Is("3");
        MockServer.Text(added, "単価").Is("280");
        //自動計算の金額は保存のあとで読み直すと出る
        var reopened = OpenDetail("O-2026-0011");
        _driver.WaitUntil(() => reopened.Lines.Items.Count == 3 && reopened.Lines.Items.GetItem(2).Amount.Element.Text.Contains("840"));

        //行の削除 (2 行目)
        reopened.Lines.Items.GetItem(1).Delete.Click();
        _driver.WaitUntil(() => reopened.Lines.Items.Count == 2 || HasMessageBox());
        if (HasMessageBox()) _driver.ClickMessageBoxButton(0);
        _driver.WaitUntil(() => reopened.Lines.Items.Count == 2);
        reopened.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => Lines(id).Count == 2);
        Lines(id).Select(e => MockServer.Text(e, "品名")).Is(MockServer.Text(before[0], "品名"), "付箋 (Selenium)");
    }

    [Test]
    public void 受注の楽観ロック_開いている間に明細を別の経路で更新されると保存は競合になる()
    {
        var mock = WebDriverManager.Mock;
        var id = MockServer.DataId(mock.FindRecord(App, "受注番号", "O-2026-0012")!);
        var detail = OpenDetail("O-2026-0012");
        _driver.WaitUntil(() => detail.Lines.Items.Count > 0);

        mock.Mock.UpdateRecord(App, id, new JsonObject { ["備考"] = "別の経路で更新" });
        detail.Title.Input.Edit("画面からの更新");

        _driver.WaitErrorMessage(() => detail.SubmitButton.Submit.Click()).Contains("他のユーザーが更新しています").IsTrue();
        _driver.CloseErrorToasts();
        var record = mock.Mock.GetRecord(App, id)!;
        MockServer.Text(record, "件名").Is("ひばり市役所 向け 案件 12");
        MockServer.Text(record, "備考").Is("別の経路で更新");
    }

    bool HasMessageBox() => _driver.FindElements(By.CssSelector(".modal.show[data-system='message-box']")).Count != 0;

    static List<OrderListLayout> Rows(OrderListPage page)
        => Enumerable.Range(0, page.List.Items.Count).Select(i => page.List.Items.GetItem(i)).ToList();

    static List<JsonObject> Lines(long id) => MockServer.Rows(WebDriverManager.Mock.Mock.GetRecord(App, id)!, "明細");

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
