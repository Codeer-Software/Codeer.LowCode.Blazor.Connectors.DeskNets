using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System.Text;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>
    /// テストのプロセスの中の中継サーバー (Kestrel・http://127.0.0.1:空きポート)。受けた要求を実機 (DESKNETS_TEST_URL のホスト) へそのまま転送する。
    /// 動き: そのまま転送 / Basic 認証を求める (合えば Authorization を外して転送) / X-Desknets-Auth ヘッダーを捨てて転送 / 302 を返す (転送しない)。
    /// 要求ごとに、Basic 認証・アクセスキー (ヘッダー・パラメーター) が付いていたかを記録する (値は記録しない)。
    /// </summary>
    sealed class LiveRelay : IAsyncDisposable
    {
        public enum Modes { PassThrough, Basic, StripHeader, Redirect }

        public sealed record Entry(string Method, string File, string? Action, bool HasBasic, bool BasicOk, bool HasHeaderKey, bool HasParamKey, bool Forwarded, int Status);

        public Modes Mode { get; set; }
        public string BasicUser { get; } = "clb-relay";
        public string BasicPassword { get; } = Guid.NewGuid().ToString("N");
        public string Url { get; private set; } = string.Empty;

        readonly List<Entry> _entries = new();
        WebApplication _app = null!;
        readonly HttpClient _client = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
        Uri _target = null!;

        public List<Entry> Entries
        {
            get { lock (_entries) return _entries.ToList(); }
        }

        public void Clear()
        {
            lock (_entries) _entries.Clear();
        }

        public static async Task<LiveRelay> StartAsync(string realUrl, Modes mode)
        {
            var relay = new LiveRelay { Mode = mode, _target = new Uri(realUrl) };
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Testing" });
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            relay._app = builder.Build();
            relay._app.Run(relay.HandleAsync);
            await relay._app.StartAsync();
            var address = new Uri(relay._app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First());
            //ログインの URL のパスは実機と同じ
            relay.Url = new UriBuilder(relay._target) { Scheme = "http", Host = "127.0.0.1", Port = address.Port }.Uri.AbsoluteUri;
            return relay;
        }

        async Task HandleAsync(HttpContext context)
        {
            var request = context.Request;
            using var buffer = new MemoryStream();
            await request.Body.CopyToAsync(buffer);
            var body = buffer.ToArray();
            var bodyText = Encoding.UTF8.GetString(body);

            string? action = request.Query["action"];
            if (action == null && request.ContentType?.StartsWith("application/x-www-form-urlencoded", StringComparison.OrdinalIgnoreCase) == true)
                action = System.Web.HttpUtility.ParseQueryString(bodyText)["action"];
            var authorization = request.Headers.Authorization.ToString();
            var hasBasic = authorization.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase);
            var basicOk = hasBasic && Encoding.UTF8.GetString(Convert.FromBase64String(authorization[6..].Trim())) == BasicUser + ":" + BasicPassword;
            var hasHeaderKey = request.Headers.ContainsKey("X-Desknets-Auth");
            var hasParamKey = request.Query.ContainsKey("access_key") || bodyText.Contains("access_key=", StringComparison.Ordinal) || bodyText.Contains("name=\"access_key\"", StringComparison.Ordinal);
            var file = Path.GetFileName(request.Path.Value ?? string.Empty);

            void Add(bool forwarded, int status)
            {
                lock (_entries) _entries.Add(new Entry(request.Method, file, action, hasBasic, basicOk, hasHeaderKey, hasParamKey, forwarded, status));
            }

            if (Mode == Modes.Basic && !basicOk)
            {
                context.Response.StatusCode = 401;
                context.Response.Headers.WWWAuthenticate = "Basic realm=\"clb-relay\"";
                Add(false, 401);
                return;
            }
            var targetUri = new UriBuilder(_target) { Path = request.Path.Value ?? string.Empty, Query = request.QueryString.Value?.TrimStart('?') ?? string.Empty }.Uri;
            if (Mode == Modes.Redirect)
            {
                context.Response.StatusCode = 302;
                context.Response.Headers.Location = targetUri.AbsoluteUri;
                Add(false, 302);
                return;
            }

            using var forward = new HttpRequestMessage(new HttpMethod(request.Method), targetUri);
            if (body.Length != 0 || request.Method == "POST")
            {
                forward.Content = new ByteArrayContent(body);
                if (request.ContentType != null) forward.Content.Headers.TryAddWithoutValidation("Content-Type", request.ContentType);
            }
            if (hasHeaderKey && Mode != Modes.StripHeader) forward.Headers.TryAddWithoutValidation("X-Desknets-Auth", request.Headers["X-Desknets-Auth"].ToString());
            using var response = await _client.SendAsync(forward);
            context.Response.StatusCode = (int)response.StatusCode;
            foreach (var header in response.Content.Headers)
            {
                if (header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase)) continue;
                context.Response.Headers[header.Key] = header.Value.ToArray();
            }
            var content = await response.Content.ReadAsByteArrayAsync();
            Add(true, (int)response.StatusCode);
            await context.Response.Body.WriteAsync(content);
        }

        public async ValueTask DisposeAsync()
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
            _client.Dispose();
        }
    }
}
