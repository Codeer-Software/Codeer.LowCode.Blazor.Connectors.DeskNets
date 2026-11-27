using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>利用者のアカウントの確認 (VerifyAccountAsync = dneor の login → すぐ logout)。モックの利用者のログイン ID・パスワードで確かめる。</summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockAccountTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        [Test]
        public async Task 正しいパスワードなら利用者IDと氏名で発行されたキーはログアウトで捨てる()
        {
            var result = await _h.Connection.VerifyAccountAsync("yamada", "mock-yamada-pass");

            Assert.That((result.Status, result.UserId, result.Name, result.Message), Is.EqualTo((DeskNetsAccountStatus.Succeeded, "2", "山田 太郎", string.Empty)));
            Assert.That(_h.Mock.Requests.Select(e => (e.Module, e.Action)), Is.EqualTo(new[] { ("dneor", "login"), ("dneor", "logout") }));
            Assert.That(_h.Mock.IssuedAccessKeys, Is.Empty);
            //login にはアクセスキーを付けない
            Assert.That(_h.Mock.Requests[0].AccessKey, Is.Null.Or.Empty);
        }

        [Test]
        public async Task パスワードが違えば資格情報の誤りで送り直さない()
        {
            var result = await _h.Connection.VerifyAccountAsync("yamada", "wrong");

            Assert.That((result.Status, result.Succeeded, result.UserId), Is.EqualTo((DeskNetsAccountStatus.InvalidCredentials, false, string.Empty)));
            Assert.That(result.Message, Does.Not.Contain("wrong"));
            Assert.That(_h.Mock.Requests.Select(e => e.Action), Is.EqualTo(new[] { "login" }));
        }

        [Test]
        public async Task 空の入力は送らない()
        {
            Assert.That((await _h.Connection.VerifyAccountAsync("", "x")).Status, Is.EqualTo(DeskNetsAccountStatus.InvalidCredentials));
            Assert.That((await _h.Connection.VerifyAccountAsync("yamada", "")).Status, Is.EqualTo(DeskNetsAccountStatus.InvalidCredentials));
            Assert.That(_h.Mock.Requests, Is.Empty);
        }

        [Test]
        public async Task 届かなければ確かめられないで送り直さない()
        {
            _h.Mock.DisconnectNext();

            var result = await _h.Connection.VerifyAccountAsync("yamada", "mock-yamada-pass");

            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.Failed));
            Assert.That(result.Message, Does.Not.Contain("localhost"));
            Assert.That(_h.Mock.Requests.Count(e => e.Action == "login"), Is.EqualTo(1));
            Assert.That(_h.Mock.IssuedAccessKeys, Is.Empty);
        }

        [Test]
        public async Task サーバーのエラーでも確かめられない()
        {
            _h.Mock.FailNext(503);

            var result = await _h.Connection.VerifyAccountAsync("yamada", "mock-yamada-pass");

            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.Failed));
            Assert.That(_h.Mock.Requests.Count(e => e.Action == "login"), Is.EqualTo(1));
        }

        [Test]
        public async Task ログアウトが失敗しても結果は成功()
        {
            _h.Mock.NgNext(when: e => e.Action == "logout");

            var result = await _h.Connection.VerifyAccountAsync("suzuki", "mock-suzuki-pass");

            Assert.That((result.Status, result.UserId), Is.EqualTo((DeskNetsAccountStatus.Succeeded, "3")));
            Assert.That(_h.Mock.IssuedAccessKeys, Has.Count.EqualTo(1), "捨てられなかったキーは期限で切れる");
        }

        [Test]
        public async Task パラメーターでキーを送る接続でもloginにはキーを付けずlogoutは発行されたキー()
        {
            await using var h = await MockHarness.StartAsync(connectionString: MockHarness.DefaultConnectionString() + ";AccessKeyIn=Parameter");

            var result = await h.Connection.VerifyAccountAsync("sato", "mock-sato-pass");

            Assert.That(result.Status, Is.EqualTo(DeskNetsAccountStatus.Succeeded));
            Assert.That(h.Mock.Requests[0].AccessKey, Is.Null.Or.Empty);
            Assert.That(h.Mock.Requests[1].AccessKey, Does.StartWith("mock-login-"));
            Assert.That(h.Mock.IssuedAccessKeys, Is.Empty);
        }
    }
}
