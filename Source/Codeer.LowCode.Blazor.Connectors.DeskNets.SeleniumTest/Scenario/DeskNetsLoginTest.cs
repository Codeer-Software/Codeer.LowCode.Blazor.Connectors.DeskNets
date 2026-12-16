using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Harness;
using Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.PageObject;
using DeskNets.Mock;
using OpenQA.Selenium;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Scenario;

/// <summary>
/// desknet's NEO のアカウントでアプリにログインする (Example の AccountController.LoginDeskNets → コネクターの VerifyAccountAsync)。
/// モックの yamada (山田 太郎・ユーザー ID 2) は Example/Data/main.sql の AppUser に desknet's NEO のユーザー ID の行がある。suzuki (3) は無い。
/// ほかのテストのログイン (admin) を崩さないよう、Chrome をこのクラスで別に立てる (モックと Web アプリは共有)。
/// </summary>
[NonParallelizable]
public class DeskNetsLoginTest
{
    IWebDriver _driver = default!;

    [OneTimeSetUp]
    public void OneTimeSetUp() => _driver = WebDriverManager.CreateChrome();

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _driver?.Quit();
        _driver?.Dispose();
    }

    [TearDown]
    public void TearDown() => WebDriverManager.FailedCleanup(_driver, WebDriverManager.Server);

    //ログアウトした状態でログイン画面を開く
    LoginForm OpenLoginPage()
    {
        _driver.Url = WebDriverManager.BaseUrl + "/login.html";
        _driver.Manage().Cookies.DeleteAllCookies();
        _driver.Url = WebDriverManager.BaseUrl + "/login.html";
        return _driver.AttachLoginForm();
    }

    //「desknet's NEO のアカウントでログイン」にチェックを付けてログインする
    LoginForm LoginWithDeskNets(string loginId, string password)
    {
        var form = OpenLoginPage();
        var check = _driver.WaitUntil(() => _driver.FindElement(By.Id("UseDeskNets")));
        _driver.WaitUntil(() => _driver.FindElement(By.Id("DeskNetsOption")).Displayed);
        if (!check.Selected) check.Click();
        form.Login(loginId, password);
        return form;
    }

    //Home のログイン中のユーザーの表示
    string WaitCurrentUserName()
    {
        _driver.WaitUntil(() => !_driver.Url.Contains("login.html", StringComparison.OrdinalIgnoreCase));
        return _driver.WaitUntil(() =>
        {
            var text = _driver.FindElement(By.CssSelector("[data-name='CurrentUserName']")).Text;
            return string.IsNullOrEmpty(text) ? null : text;
        })!;
    }

    [Test]
    public void AppUserに行があるdesknetsのユーザーはログインでき_発行されたアクセスキーは捨てられる()
    {
        var mock = WebDriverManager.Mock.Mock;
        mock.ClearRequests();
        LoginWithDeskNets("yamada", "mock-yamada-pass");
        WaitCurrentUserName().Is("ログイン中: 山田 太郎");

        //desknet's NEO へは login と logout を 1 回ずつ。login で発行されたアクセスキーは logout で無効になっている
        var account = mock.Requests.Where(e => e.Module == "dneor").Select(e => e.Action).ToList();
        account.Is("login", "logout");
        mock.IssuedAccessKeys.Count.Is(0);
    }

    [Test]
    public void パスワードが違うとログインできない()
    {
        var form = LoginWithDeskNets("yamada", "wrong-password");
        _driver.WaitUntil(() => form.ErrorMessage.Displayed && form.ErrorMessage.Text == "ログインに失敗しました");
        _driver.Url.Contains("login.html", StringComparison.OrdinalIgnoreCase).IsTrue();
    }

    [Test]
    public void AppUserに行が無いdesknetsのユーザーはログインできない()
    {
        var form = LoginWithDeskNets("suzuki", "mock-suzuki-pass");
        _driver.WaitUntil(() => form.ErrorMessage.Displayed && form.ErrorMessage.Text == "ログインに失敗しました");
        _driver.Url.Contains("login.html", StringComparison.OrdinalIgnoreCase).IsTrue();
    }

    [Test]
    public void チェックを付けなければパスワードのログインになる()
    {
        var form = OpenLoginPage();
        form.Login("admin", "admin");
        WaitCurrentUserName().Is("ログイン中: 管理者");
    }
}

/// <summary>
/// DeskNetsLogin の UseUserAccess = true で起動した Web アプリ (このクラスだけで別に起動する。モックは共有)。
/// desknet's NEO のアカウントでログインした人の読み書きは、ログインで発行されたその人のアクセスキーで送る (ForUser)。
/// </summary>
[NonParallelizable]
public class DeskNetsUserAccessLoginTest
{
    const string CustomerApp = "@customers";
    AppServer _server = default!;
    IWebDriver _driver = default!;

    static MockDeskNets Mock => WebDriverManager.Mock.Mock;

    [OneTimeSetUp]
    public async Task OneTimeSetUp()
    {
        _server = await AppServer.StartAsync(WebDriverManager.Mock.ConnectionString,
            settings: new Dictionary<string, string> { ["DeskNetsLogin__UseUserAccess"] = "true" });
        _driver = WebDriverManager.CreateChrome();
    }

    [OneTimeTearDown]
    public void OneTimeTearDown()
    {
        _driver?.Quit();
        _driver?.Dispose();
        _server?.Dispose();
    }

    [TearDown]
    public void TearDown() => WebDriverManager.FailedCleanup(_driver, _server);

    LoginForm OpenLoginPage(bool keepCookies = false)
    {
        _driver.Url = _server.BaseUrl + "/login.html";
        if (!keepCookies)
        {
            _driver.Manage().Cookies.DeleteAllCookies();
            _driver.Url = _server.BaseUrl + "/login.html";
        }
        return _driver.AttachLoginForm();
    }

    LoginForm LoginWithDeskNets(string loginId, string password, bool keepCookies = false)
    {
        var form = OpenLoginPage(keepCookies);
        var check = _driver.WaitUntil(() => _driver.FindElement(By.Id("UseDeskNets")));
        _driver.WaitUntil(() => _driver.FindElement(By.Id("DeskNetsOption")).Displayed);
        if (!check.Selected) check.Click();
        form.Login(loginId, password);
        return form;
    }

    string WaitCurrentUserName()
    {
        _driver.WaitUntil(() => !_driver.Url.Contains("login.html", StringComparison.OrdinalIgnoreCase));
        return _driver.WaitUntil(() =>
        {
            var text = _driver.FindElement(By.CssSelector("[data-name='CurrentUserName']")).Text;
            return string.IsNullOrEmpty(text) ? null : text;
        })!;
    }

    //このテストの間に発行されて、まだ有効なキー (ほかのテストが残したキーは除く)
    static List<string> NewKeys(IReadOnlyCollection<string> before) => Mock.IssuedAccessKeys.Where(e => !before.Contains(e)).ToList();

    //ユーザー系の部品 (登録者・更新者) の利用者 ID
    static List<string> UserIds(JsonObject record, string key)
        => record[key]?["val"]?["users"]?["item"]?.AsArray().Select(e => e!["id"]!.ToString()).ToList() ?? new();

    [Test]
    public void ログインした人のキーで一覧を読み_保存の更新者はその人で_ログアウトでキーが消える()
    {
        var before = Mock.IssuedAccessKeys.ToList();
        Mock.ClearRequests();

        //ログイン: login だけで logout は送らず、発行されたキーが残る
        LoginWithDeskNets("yamada", "mock-yamada-pass");
        WaitCurrentUserName().Is("ログイン中: 山田 太郎");
        Mock.Requests.Where(e => e.Module == "dneor").Select(e => e.Action).ToList().Is("login");
        var key = NewKeys(before).Single();

        //一覧: データの読み出しはその人のキー
        Mock.ClearRequests();
        WebDriverManager.Navigate(_driver, _server.BaseUrl, "/Main/Customer");
        var list = _driver.AttachCustomerListPage();
        _driver.WaitUntil(() => list.List.Items.Count == Mock.GetRecords(CustomerApp).Count);
        var reads = Mock.Requests.Where(e => e.Action is "list_data" or "count_data" or "get_data").ToList();
        (reads.Count > 0).IsTrue();
        reads.All(e => e.AccessKey == key).IsTrue();

        //保存: 更新者がログインした人 (yamada = 2) になる
        var record = WebDriverManager.Mock.FindRecord(CustomerApp, "顧客コード", "C-010")!;
        var id = MockServer.DataId(record);
        var createdBy = UserIds(record, "登録者");
        var page = _driver.AttachCustomerListPage();
        FindRow(page, "C-010").NavigateToDetail.Click();
        var detail = _driver.AttachCustomerDetailPage().Detail;
        _driver.WaitUntil(() => detail.Code.Input.Text == "C-010");
        Mock.ClearRequests();
        detail.CreditLimit.Input.Edit("777777");
        detail.SubmitButton.Submit.Click();
        _driver.WaitUntil(() => MockServer.Text(Mock.GetRecord(CustomerApp, id)!, "与信限度額") == "777777");
        var updated = Mock.GetRecord(CustomerApp, id)!;
        UserIds(updated, "更新者").Is("2");
        UserIds(updated, "登録者").Is(createdBy.ToArray());
        Mock.Requests.Where(e => e.Action == "update_data").Select(e => e.AccessKey).ToList().Is(key);

        //ログアウト: desknet's NEO のログアウトでキーが消える
        Mock.ClearRequests();
        _driver.Logout();
        _driver.AttachLoginForm();
        _driver.WaitUntil(() => !Mock.IssuedAccessKeys.Contains(key));
        Mock.Requests.Where(e => e.Module == "dneor").Select(e => (e.Action, e.AccessKey)).ToList().Is(("logout", (string?)key));
        NewKeys(before).Count.Is(0);
    }

    [Test]
    public void AppUserに行が無いdesknetsのユーザーはログインできず発行されたキーは捨てられる()
    {
        var before = Mock.IssuedAccessKeys.ToList();
        Mock.ClearRequests();

        var form = LoginWithDeskNets("suzuki", "mock-suzuki-pass");
        _driver.WaitUntil(() => form.ErrorMessage.Displayed && form.ErrorMessage.Text == "ログインに失敗しました");

        Mock.Requests.Where(e => e.Module == "dneor").Select(e => e.Action).ToList().Is("login", "logout");
        NewKeys(before).Count.Is(0);
    }

    [Test]
    public void ログインしたままログインし直すと前のキーは捨てられる()
    {
        var before = Mock.IssuedAccessKeys.ToList();

        LoginWithDeskNets("yamada", "mock-yamada-pass");
        WaitCurrentUserName().Is("ログイン中: 山田 太郎");
        var first = NewKeys(before).Single();

        //desknet's NEO のアカウントでもう一度 → 前のキーは消え、新しいキーだけ残る
        LoginWithDeskNets("yamada", "mock-yamada-pass", keepCookies: true);
        _driver.WaitUntil(() => !Mock.IssuedAccessKeys.Contains(first));
        WaitCurrentUserName().Is("ログイン中: 山田 太郎");
        var second = NewKeys(before).Single();
        (second != first).IsTrue();

        //ID とパスワードのログインに切り替え → desknet's NEO のキーは残らない
        var form = OpenLoginPage(keepCookies: true);
        var check = _driver.WaitUntil(() => _driver.FindElement(By.Id("UseDeskNets")));
        if (check.Selected) check.Click();
        form.Login("admin", "admin");
        WaitCurrentUserName().Is("ログイン中: 管理者");
        NewKeys(before).Count.Is(0);
    }

    [Test]
    public void ログイン中にキーが断られたら一覧でログインし直しを求める()
    {
        var before = Mock.IssuedAccessKeys.ToList();
        LoginWithDeskNets("yamada", "mock-yamada-pass");
        WaitCurrentUserName().Is("ログイン中: 山田 太郎");
        var key = NewKeys(before).Single();

        //desknet's NEO 側でキーが切れた (実物 V9.7 は本文なしの HTTP 403)
        Mock.ClearRequests();
        Mock.FailNext(403, when: e => e.AccessKey == key, count: 1000);
        try
        {
            var message = _driver.WaitErrorMessage(() => WebDriverManager.Navigate(_driver, _server.BaseUrl, "/Main/Customer"));
            message.Contains("desknet's NEO のログインの有効期限が切れました。ログアウトして、desknet's NEO のアカウントでログインし直してください。").IsTrue();
            _driver.CloseErrorToasts();
            //連携用のキーで送り直していない
            Mock.Requests.Where(e => e.Action is "list_data" or "count_data").All(e => e.AccessKey == key).IsTrue();
        }
        finally
        {
            Mock.ClearFaults();
        }

        _driver.Logout();
        _driver.AttachLoginForm();
        _driver.WaitUntil(() => !Mock.IssuedAccessKeys.Contains(key));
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
}
