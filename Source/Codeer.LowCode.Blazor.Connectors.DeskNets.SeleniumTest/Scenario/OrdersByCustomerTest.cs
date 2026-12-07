using OpenQA.Selenium;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Scenario;

/// <summary>
/// 顧客別の受注 (受注の件数を 顧客 × 状態 でクロス集計し、件数の多い 5 社を出す。集計はコネクターが行を読んでメモリで行う)。
/// モックの初期データでは、受注が 2 件ある顧客は 青葉商事株式会社・港南物産・北星工業株式会社・すずらん文具店 の 4 社で、ほかは 1 件。
/// </summary>
public class OrdersByCustomerTest
{
    IWebDriver _driver = default!;

    [SetUp]
    public void SetUp() => _driver = WebDriverManager.Driver;

    [TearDown]
    public void TearDown() => WebDriverManager.FailedCleanup();

    [Test]
    public void 顧客と状態のクロス集計に件数の多い顧客が出る()
    {
        WebDriverManager.Navigate("/");
        _driver.WaitUntil(() => _driver.FindElements(By.LinkText("顧客別の受注")).FirstOrDefault())!.Click();
        WebDriverManager.WaitLoading();

        var table = _driver.WaitUntil(() => _driver.FindElement(By.CssSelector("[data-name='Orders'] table")));
        _driver.WaitUntil(() => table.Text.Contains("青葉商事株式会社"));
        TestContext.Out.WriteLine(table.Text);

        //行の見出し (顧客) は 5 社。件数が 2 件の 4 社は必ず入る
        var text = table.Text;
        foreach (var name in new[] { "青葉商事株式会社", "港南物産", "北星工業株式会社", "すずらん文具店" }) text.Contains(name).IsTrue(name);
        //列の見出し (状態) は 5 社の受注の状態
        foreach (var status in new[] { "見積中", "受注", "出荷済", "完了" }) text.Contains(status).IsTrue(status);
    }
}
