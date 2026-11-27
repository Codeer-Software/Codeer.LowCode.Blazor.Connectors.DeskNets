using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.SystemSettings;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    [SetUICulture("en-US")]
    public class SettingsTest
    {
        static DeskNetsConnectionSettings? Read(string connectionString)
            => DeskNetsConnectionSettings.FromDataSource(new DataSource { Name = "DN", ConnectionString = connectionString });

        const string Base = "Provider=DeskNets;Url=https://example.com/cgi-bin/dneo/dneo.cgi;AccessKey=k;Apps=Projects:@projects,Tasks:15";

        [Test]
        public void 書いた値を読み省いた値は既定値()
        {
            var s = Read(Base)!;
            Assert.That(s.Name, Is.EqualTo("DN"));
            Assert.That(s.Url, Is.EqualTo("https://example.com/cgi-bin/dneo/dneo.cgi"));
            Assert.That(s.AccessKey, Is.EqualTo("k"));
            Assert.That(s.Apps.Select(e => (e.Name, e.App, e.FieldKey)), Is.EqualTo(new[] { ("Projects", "@projects", DeskNetsFieldKey.Name), ("Tasks", "15", DeskNetsFieldKey.Name) }));
            Assert.That((s.FieldKey, s.AccessKeyIn, s.BasicUser, s.MaxRows, s.MaxListFields, s.TimeoutSeconds),
                Is.EqualTo((DeskNetsFieldKey.Name, DeskNetsAccessKeyIn.Header, string.Empty, 10000, 50, 100)));
        }

        [Test]
        public void 全部の設定を読む()
        {
            var s = Read("Provider=deskNETS;Url=https://example.com/dneo/dneo.exe;AccessKey=k;Apps=A:1:Name,B:@b;FieldKey=alias;AccessKeyIn=Parameter;" +
                         "BasicUser=u;BasicPassword=p;MaxRows=20;MaxListFields=0;TimeoutSeconds=5")!;
            Assert.That(s.Apps.Select(e => e.FieldKey), Is.EqualTo(new[] { DeskNetsFieldKey.Name, DeskNetsFieldKey.Alias }));
            Assert.That((s.FieldKey, s.AccessKeyIn, s.BasicUser, s.BasicPassword, s.MaxRows, s.MaxListFields, s.TimeoutSeconds),
                Is.EqualTo((DeskNetsFieldKey.Alias, DeskNetsAccessKeyIn.Parameter, "u", "p", 20, 0, 5)));
        }

        [TestCase("Data Source=a.db")]
        [TestCase("Provider=Kintone;Host=https://example.com")]
        [TestCase("")]
        public void desknetsでなければnull(string connectionString) => Assert.That(Read(connectionString), Is.Null);

        [TestCase(";MaxRows=abc", "MaxRows")]
        [TestCase(";MaxRows=0", "MaxRows")]
        [TestCase(";MaxListFields=-1", "MaxListFields")]
        [TestCase(";TimeoutSeconds=0", "TimeoutSeconds")]
        [TestCase(";FieldKey=Code", "FieldKey")]
        [TestCase(";AccessKeyIn=Cookie", "AccessKeyIn")]
        [TestCase(";BasicUser=u", "BasicPassword")]
        [TestCase(";BasicUser=u:x;BasicPassword=p", "BasicUser")]
        public void 書き方の誤りは既定値にせずエラー(string extra, string key)
        {
            var e = Assert.Throws<DeskNetsException>(() => Read(Base + extra))!;
            Assert.That(e.Message, Does.Contain(key));
            Assert.That(e.Message, Does.Not.Contain("AccessKey=k"));
        }

        [TestCase("Provider=DeskNets;AccessKey=k;Apps=A:1", "Url")]
        [TestCase("Provider=DeskNets;Url=http://example.com/dneo.cgi;AccessKey=k;Apps=A:1", "https")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi?a=1;AccessKey=k;Apps=A:1", "query")]
        [TestCase("Provider=DeskNets;Url=https://u@example.com/dneo.cgi;AccessKey=k;Apps=A:1", "user name")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo/;AccessKey=k;Apps=A:1", "file name")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;Apps=A:1", "AccessKey")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k", "Apps")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A", "TableName:App")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A-1:1", "letters")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A:0", "application id")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A:@", "application id")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A:x", "application id")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A:1:Code", "Name or Alias")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A:1,A:2", "same table name")]
        [TestCase("Provider=DeskNets;Url=https://example.com/dneo.cgi;AccessKey=k;Apps=A:1,B:1", "same app")]
        public void 必須と形の誤りはエラー(string connectionString, string expected)
            => Assert.That(() => Read(connectionString), Throws.InstanceOf<DeskNetsException>().With.Message.Contains(expected));

        [TestCase("http://localhost:5000/dneo/dneo.cgi")]
        [TestCase("http://127.0.0.1/dneo.cgi")]
        public void httpはこのマシンだけ(string url)
            => Assert.That(Read($"Provider=DeskNets;Url={url};AccessKey=k;Apps=A:1"), Is.Not.Null);

        [TestCase("https://example.com/cgi-bin/dneo/dneo.cgi", "appsr", "https://example.com/cgi-bin/dneo/appsr.cgi")]
        [TestCase("https://example.com/cgi-bin/dneo/dneo.cgi", "dneor", "https://example.com/cgi-bin/dneo/dneor.cgi")]
        [TestCase("https://example.com/scripts/dneo/dneo.exe", "appsr", "https://example.com/scripts/dneo/appsr.exe")]
        [TestCase("https://example.com/dneo/dneo", "zrconst", "https://example.com/dneo/zrconst")]
        [TestCase("https://example.com:8443/a.b/dneo.cgi", "appsr", "https://example.com:8443/a.b/appsr.cgi")]
        public void APIのURLはファイル名の拡張子より前をモジュール名に置き換える(string url, string module, string expected)
            => Assert.That(Read($"Provider=DeskNets;Url={url};AccessKey=k;Apps=A:1")!.GetApiUrl(module), Is.EqualTo(expected));

        [Test]
        public void 同じ設定の接続は同じものを返す()
        {
            var sources = new[]
            {
                new DataSource { Name = "DN1", ConnectionString = TestConnections.ConnectionString() },
                new DataSource { Name = "Other", ConnectionString = "Data Source=a.db" },
            };
            var a = DeskNetsConnection.FromDataSources(sources);
            var b = DeskNetsConnection.FromDataSources(sources);
            Assert.That(a, Has.Count.EqualTo(1));
            Assert.That(b[0], Is.SameAs(a[0]));
            var changed = DeskNetsConnection.FromDataSources(new[] { new DataSource { Name = "DN1", ConnectionString = TestConnections.ConnectionString(";MaxRows=3") } });
            Assert.That(changed[0], Is.Not.SameAs(a[0]));
        }
    }
}
