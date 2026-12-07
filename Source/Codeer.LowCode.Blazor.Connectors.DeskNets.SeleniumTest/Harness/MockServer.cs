using DeskNets.Mock;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest.Harness
{
    /// <summary>
    /// desknet's NEO のモックを Kestrel で 127.0.0.1 の空きポートに立てる (Web アプリは別プロセスなので実ポートで待ち受ける)。
    /// データはテストのプロセスの中 (Mock) にあり、テストは画面の操作の結果をここで確かめる。
    /// </summary>
    public sealed class MockServer : IAsyncDisposable
    {
        //モックの連携用の利用者 (clb_api) のアクセスキー (mock-data.json の架空の値)
        const string AccessKey = "mock-key-clb-api-00000000000000000000";

        readonly WebApplication _app;

        public MockDeskNets Mock { get; }
        public string ServiceUrl { get; }

        MockServer(WebApplication app, MockDeskNets mock, string serviceUrl)
        {
            _app = app;
            Mock = mock;
            ServiceUrl = serviceUrl;
        }

        /// <summary>付いている mock-data.json の初期データで起動する。</summary>
        public static async Task<MockServer> StartAsync()
        {
            var mock = MockDeskNets.FromFile(Path.Combine(AppContext.BaseDirectory, "mock-data.json"));
            var serviceUrl = $"http://127.0.0.1:{FreePort.Get()}";
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseUrls(serviceUrl);
            builder.Logging.ClearProviders();
            var app = builder.Build();
            app.MapMockDeskNets(mock);
            await app.StartAsync();
            return new MockServer(app, mock, serviceUrl);
        }

        /// <summary>Web アプリの desknet's NEO のデータソースの接続文字列 (Example/Design のモジュールの表名に合わせた Apps)。</summary>
        public string ConnectionString
            => $"Provider=DeskNets;Url={ServiceUrl}{MockDeskNets.BasePath}/dneo.cgi;AccessKey={AccessKey};Apps=Customers:@customers:Name,Products:@products:Alias,Orders:@orders:Name";

        /// <summary>そのアプリのデータのうち、部品 key の値が value の最初のもの (無ければ null)。</summary>
        public JsonObject? FindRecord(string app, string key, string value)
            => Mock.GetRecords(app).FirstOrDefault(e => Text(e, key) == value);

        /// <summary>そのアプリのデータのうち、部品 key の値が value のもの。</summary>
        public List<JsonObject> FindRecords(string app, string key, string value)
            => Mock.GetRecords(app).Where(e => Text(e, key) == value).ToList();

        /// <summary>データ (get_data の record の形) の部品の値を文字で。空は null。数値はカルチャに依らない形。</summary>
        public static string? Text(JsonObject record, string key)
        {
            var value = record[key]?["val"];
            if (value == null) return null;
            var text = value.GetValueKind() switch
            {
                JsonValueKind.String => value.GetValue<string>(),
                JsonValueKind.Number => value.GetValue<decimal>().ToString(CultureInfo.InvariantCulture),
                _ => value.ToJsonString(),
            };
            return string.IsNullOrEmpty(text) ? null : text;
        }

        /// <summary>表部品の行 (get_data の child_records の形。行の部品の値は <see cref="Text"/> で読む)。</summary>
        public static List<JsonObject> Rows(JsonObject record, string key)
            => record[key]?["val"]?["child_records"]?["item"]?.AsArray().Select(e => e!.AsObject()).ToList() ?? new();

        /// <summary>添付ファイルの部品のファイル (ID と名前)。</summary>
        public static List<(string Id, string Name)> Attachments(JsonObject record, string key)
            => record[key]?["val"]?["attach"]?["item"]?.AsArray().Select(e => (e!["id"]!.ToString(), e["attachdisp"]!.ToString())).ToList() ?? new();

        /// <summary>データ ID (システムの部品「ID」)。</summary>
        public static long DataId(JsonObject record) => long.Parse(Text(record, "ID")!, CultureInfo.InvariantCulture);

        /// <summary>データの版。</summary>
        public static long Revision(JsonObject record) => long.Parse(record["revision"]!["val"]!.ToString(), CultureInfo.InvariantCulture);

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
    }
}
