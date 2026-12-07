using Microsoft.AspNetCore.Http.Features;
using System.Text;
using System.Text.Json.Nodes;

namespace DeskNets.Mock
{
    /// <summary>モックの API の入口 (/cgi-bin/dneo/{モジュール名}.cgi) と、状態を見る・戻す口 (/mock/...) を結び付ける。</summary>
    public static class MockDeskNetsEndpoints
    {
        /// <summary>状態を見る・戻す口のパスの先頭。</summary>
        public const string ControlPath = "/mock";

        public static IEndpointRouteBuilder MapMockDeskNets(this IEndpointRouteBuilder app, MockDeskNets mock)
        {
            async Task Handle(HttpContext context)
            {
                var request = await ToMockRequestAsync(context);
                MockResponse response;
                try
                {
                    response = await mock.HandleAsync(request, context.RequestAborted);
                }
                catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
                {
                    return;
                }
                await WriteAsync(context, response);
            }

            app.Map(MockDeskNets.BasePath + "/{file}", Handle);

            app.MapPost(ControlPath + "/reset", () =>
            {
                mock.Reset();
                return Results.Text("{\"status\":\"ok\"}", "application/json");
            });
            app.MapGet(ControlPath + "/requests", () => Results.Text(mock.GetRequestsJson(), "application/json", Encoding.UTF8));
            app.MapDelete(ControlPath + "/requests", () =>
            {
                mock.ClearRequests();
                return Results.Text("{\"status\":\"ok\"}", "application/json");
            });
            app.MapGet(ControlPath + "/settings", () => Results.Text(mock.GetSettingsJson(), "application/json", Encoding.UTF8));
            app.MapPost(ControlPath + "/settings", async (HttpContext context) =>
            {
                try
                {
                    mock.UpdateSettings(await ReadBodyAsync(context));
                }
                catch (InvalidDataException e)
                {
                    return Results.Text(new JsonObject { ["status"] = "ng", ["message"] = e.Message }.ToJsonString(MockDeskNets.WriteOptions), "application/json", Encoding.UTF8, 400);
                }
                return Results.Text(mock.GetSettingsJson(), "application/json", Encoding.UTF8);
            });
            //障害を仕込む。本文 {"kind": "status" | "ng" | "disconnect" | "delay" | "afterWrite", "status": 429, "count": 1, "module": "appsr", "action": "list_data", "delayMs": 5000, "errorno": 9099}
            app.MapPost(ControlPath + "/faults", async (HttpContext context) =>
            {
                try
                {
                    AddFault(mock, await ReadBodyAsync(context));
                }
                catch (Exception e) when (e is InvalidDataException or System.Text.Json.JsonException or FormatException or InvalidOperationException or ArgumentException)
                {
                    return Results.Text(new JsonObject { ["status"] = "ng", ["message"] = e.Message }.ToJsonString(MockDeskNets.WriteOptions), "application/json", Encoding.UTF8, 400);
                }
                return Results.Text("{\"status\":\"ok\"}", "application/json");
            });
            app.MapDelete(ControlPath + "/faults", () =>
            {
                mock.ClearFaults();
                return Results.Text("{\"status\":\"ok\"}", "application/json");
            });
            return app;
        }

        static async Task<string> ReadBodyAsync(HttpContext context)
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            return await reader.ReadToEndAsync();
        }

        static void AddFault(MockDeskNets mock, string body)
        {
            var o = JsonNode.Parse(body) as JsonObject ?? throw new InvalidDataException("本文は JSON のオブジェクトにしてください。");
            var kind = o["kind"]?.GetValue<string>() ?? throw new InvalidDataException("kind が要ります。");
            var count = o["count"]?.GetValue<int>() ?? 1;
            var module = o["module"]?.GetValue<string>();
            var action = o["action"]?.GetValue<string>();
            Func<MockRecordedRequest, bool>? when = module == null && action == null ? null : r => (module == null || r.Module == module) && (action == null || r.Action == action);
            switch (kind)
            {
                case "status":
                    mock.FailNext(o["status"]?.GetValue<int>() ?? 500, o["body"]?.GetValue<string>(), when, count);
                    break;
                case "ng":
                    mock.NgNext(o["errorno"]?.GetValue<int>() ?? MockErrorNo.InjectedFault, o["message"]?.GetValue<string>() ?? "モックが注入した失敗です。", o["errmsgadd"]?.GetValue<string>() ?? string.Empty, when, count);
                    break;
                case "disconnect":
                    mock.DisconnectNext(when, count);
                    break;
                case "delay":
                    mock.DelayNext(TimeSpan.FromMilliseconds(o["delayMs"]?.GetValue<int>() ?? 5000), when, count);
                    break;
                case "afterWrite":
                    if (o["status"] == null) mock.DisconnectAfterWrite(when, count);
                    else mock.FailAfterWrite(o["status"]!.GetValue<int>(), o["body"]?.GetValue<string>(), when, count);
                    break;
                default:
                    throw new InvalidDataException($"知らない kind '{kind}' です (status / ng / disconnect / delay / afterWrite)。");
            }
        }

        static async Task WriteAsync(HttpContext context, MockResponse response)
        {
            if (response.Abort)
            {
                context.Abort();
                return;
            }
            context.Response.StatusCode = response.Status;
            foreach (var header in response.Headers) context.Response.Headers[header.Key] = header.Value;
            if (response.BinaryBody != null)
            {
                context.Response.ContentType = response.ContentType;
                context.Response.ContentLength = response.BinaryBody.Length;
                await context.Response.Body.WriteAsync(response.BinaryBody);
            }
            else if (response.Body != null)
            {
                context.Response.ContentType = response.ContentType + "; charset=utf-8";
                await context.Response.WriteAsync(response.Body, Encoding.UTF8);
            }
        }

        static async Task<MockRequest> ToMockRequestAsync(HttpContext context)
        {
            var http = context.Request;
            var parameters = new List<KeyValuePair<string, string>>();
            //実物は POST では URL のクエリを読まない (GET だけクエリを読む)
            if (!HttpMethods.IsPost(http.Method))
            {
                foreach (var (key, values) in http.Query)
                {
                    foreach (var v in values) parameters.Add(new(key, v ?? string.Empty));
                }
            }
            var files = new List<MockRequestFile>();
            if (http.HasFormContentType)
            {
                var form = await http.ReadFormAsync(context.RequestAborted);
                foreach (var (key, values) in form)
                {
                    foreach (var v in values) parameters.Add(new(key, v ?? string.Empty));
                }
                foreach (var file in form.Files)
                {
                    using var memory = new MemoryStream();
                    await file.CopyToAsync(memory, context.RequestAborted);
                    files.Add(new MockRequestFile { Name = file.Name, FileName = file.FileName, ContentType = string.IsNullOrEmpty(file.ContentType) ? null : file.ContentType, Content = memory.ToArray() });
                }
            }
            var rawTarget = context.Features.Get<IHttpRequestFeature>()?.RawTarget;
            if (string.IsNullOrEmpty(rawTarget) || !rawTarget.StartsWith('/')) rawTarget = http.PathBase + http.Path.ToUriComponent() + http.QueryString;

            static string? Header(HttpRequest r, string name) => r.Headers[name].Count == 0 ? null : r.Headers[name].ToString();

            return new MockRequest
            {
                Method = http.Method,
                Path = http.PathBase + (http.Path.Value ?? string.Empty),
                PathAndQuery = rawTarget,
                Origin = http.Scheme + "://" + http.Host.ToUriComponent(),
                Parameters = parameters,
                Files = files,
                ContentType = http.ContentType,
                AuthHeader = Header(http, "X-Desknets-Auth"),
                Authorization = Header(http, "Authorization"),
            };
        }
    }
}
