using OpenQA.Selenium;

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
