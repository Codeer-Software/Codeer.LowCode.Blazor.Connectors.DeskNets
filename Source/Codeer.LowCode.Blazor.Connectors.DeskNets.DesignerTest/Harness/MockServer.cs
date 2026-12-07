using DeskNets.Mock;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest.Harness
{
    /// <summary>
    /// モックを Kestrel で 127.0.0.1 (http) に立てる。デザイナは別プロセスなので実ポートで待ち受ける。
    /// 受けた HTTP 要求を数える。同じポートで止めて立て直せる (設定の Url を変えずに済む)。
    /// </summary>
    public sealed class MockServer : IAsyncDisposable
    {
        WebApplication? _app;
        int _requestCount;

        public int Port { get; }
        /// <summary>コネクターの Url (ログインの URL)。</summary>
        public string Url => $"http://127.0.0.1:{Port}{MockDeskNets.BasePath}/dneo.cgi";
        public int RequestCount => Volatile.Read(ref _requestCount);
        public MockDeskNets Mock { get; private set; } = null!;

        MockServer(int port) => Port = port;

        /// <summary>付いている mock-data.json。</summary>
        public static string DefaultDataPath => Path.Combine(AppContext.BaseDirectory, "mock-data.json");

        public static async Task<MockServer> StartAsync(string? dataJson = null)
        {
            var server = new MockServer(GetFreePort());
            await server.RestartAsync(dataJson);
            return server;
        }

        /// <summary>止めてから、同じポートで (データを差し替えて) 立て直す。要求の数は 0 に戻す。</summary>
        public async Task RestartAsync(string? dataJson = null)
        {
            await StopAsync();
            Mock = MockDeskNets.FromJson(dataJson ?? File.ReadAllText(DefaultDataPath));
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.WebHost.UseUrls($"http://127.0.0.1:{Port}");
            builder.Logging.ClearProviders();
            var app = builder.Build();
            app.Use(async (context, next) =>
            {
                Interlocked.Increment(ref _requestCount);
                await next();
            });
            app.MapMockDeskNets(Mock);
            Interlocked.Exchange(ref _requestCount, 0);
            await app.StartAsync();
            _app = app;
        }

        public async Task StopAsync()
        {
            if (_app != null)
            {
                await _app.StopAsync();
                await _app.DisposeAsync();
                _app = null;
            }
        }

        public async ValueTask DisposeAsync() => await StopAsync();

        /// <summary>mock-data.json (コメントつき) を JSON の木で。</summary>
        public static JsonNode LoadDefaultData()
            => JsonNode.Parse(File.ReadAllText(DefaultDataPath), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })!;

        /// <summary>
        /// mock-data.json に部品を足した JSON (アプリの識別子と、mock-data.json の fields の 1 つと同じ形の JSON)。
        /// (MockDeskNets.AddField は使わない: 参照データ一覧のあるアプリで呼ぶと、その一覧の部品が呼ぶたびに重なって get_app に出る)
        /// </summary>
        public static string DataWithFields(params (string AppAlias, string FieldJson)[] fields)
        {
            var root = LoadDefaultData();
            foreach (var (appAlias, fieldJson) in fields)
            {
                var app = root["apps"]!.AsArray().Single(e => (string?)e!["alias"] == appAlias)!;
                app["fields"]!.AsArray().Add(JsonNode.Parse(fieldJson));
            }
            return root.ToJsonString();
        }

        /// <summary>mock-data.json から、アプリ (識別子) の部品 (部品名) を消した JSON。その部品の値もレコードから消す。</summary>
        public static string DataWithoutField(string appAlias, string fieldName)
        {
            var root = LoadDefaultData();
            var app = root["apps"]!.AsArray().Single(e => (string?)e!["alias"] == appAlias)!;
            var fields = app["fields"]!.AsArray();
            var field = fields.Single(e => (string?)e!["name"] == fieldName)!;
            var alias = (string?)field["alias"];
            fields.Remove(field);
            //レコードは部品名か部品識別子で書いてある
            foreach (var record in app["records"]?.AsArray() ?? new JsonArray())
            {
                var o = record!.AsObject();
                o.Remove(fieldName);
                if (alias != null) o.Remove(alias);
            }
            return root.ToJsonString();
        }

        static int GetFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            try
            {
                return ((IPEndPoint)listener.LocalEndpoint).Port;
            }
            finally
            {
                listener.Stop();
            }
        }
    }
}
