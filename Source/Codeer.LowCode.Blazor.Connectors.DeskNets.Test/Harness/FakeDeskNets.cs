using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness
{
    /// <summary>フォームで送ったファイル 1 つ。HeaderNames は部分のヘッダーの名前 (送る順)。</summary>
    public record RecordedFile(string Name, string FileName, string ContentType, byte[] Content, IReadOnlyList<string> HeaderNames);

    /// <summary>記録した 1 つの要求。</summary>
    public class RecordedRequest
    {
        public HttpMethod Method { get; init; } = HttpMethod.Post;
        public string Url { get; init; } = string.Empty;
        /// <summary>デコードしたパス。</summary>
        public string Path { get; init; } = string.Empty;
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
        /// <summary>フォームのパラメーター (送った順。multipart のファイルは入れない)。</summary>
        public List<KeyValuePair<string, string>> Form { get; } = new();
        /// <summary>multipart のファイル。</summary>
        public List<RecordedFile> Files { get; } = new();
        public bool IsMultipart { get; init; }

        public string? Header(string name) => Headers.TryGetValue(name, out var v) ? v : null;

        /// <summary>パスの最後のファイル名の拡張子より前 (appsr / dneor)。</summary>
        public string Module
        {
            get
            {
                var name = Path[(Path.LastIndexOf('/') + 1)..];
                var dot = name.LastIndexOf('.');
                return dot < 0 ? name : name[..dot];
            }
        }

        /// <summary>フォームの値 (同じ名前が複数なら最初)。無ければ null。</summary>
        public string? Param(string name) => Form.FirstOrDefault(e => e.Key == name).Value;

        public string? Action => Param("action");
        public string? App => Param("app_id");
        public bool Is(string action) => Action == action;
        public bool IsWrite => Action is "insert_data" or "update_data" or "delete_data";

        public JsonNode? FilterJson => Param("filter") is { } f ? JsonNode.Parse(f) : null;
        public List<string>? Fields
            => Param("fields") is { } f ? JsonNode.Parse(f)!.AsArray().Select(e => e!.AsObject().First().Value!.GetValue<string>()).ToList() : null;

        /// <summary>filter.item を "field_id operator value" の文字にしたもの (value の無い演算子は "field_id operator")。</summary>
        public List<string> FilterItems
            => FilterJson is JsonObject f && f["item"] is JsonArray items
                ? items.Select(e => $"{e!["field_id"]!.GetValue<string>()} {e["operator"]!.GetValue<string>()}" + (e["value"] is { } v ? " " + v.GetValue<string>() : string.Empty)).ToList()
                : new();

        /// <summary>URL のクエリの値 (デコード済み)。無ければ null。</summary>
        public string? QueryParam(string name)
        {
            var query = new Uri(Url).Query.TrimStart('?');
            foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var kv = pair.Split('=', 2);
                if (Uri.UnescapeDataString(kv[0]) == name) return Uri.UnescapeDataString(kv.Length == 2 ? kv[1] : string.Empty);
            }
            return null;
        }
    }

    /// <summary>
    /// desknet's NEO (AppSuite API) の偽物 (HttpMessageHandler)。要求を記録し、決めた応答を返す。形は公式の仕様の説明から書いたもので、実物の応答の採取ではない。
    /// 一覧 (list_data) で効かせるのは、データ ID の部品の = の条件・データ ID の並び・offset / limit・fields だけ (ほかの条件は記録するだけ)。
    /// </summary>
    public class FakeDeskNets : HttpMessageHandler
    {
        public const string Url = "https://example.com/cgi-bin/dneo/dneo.cgi";
        public const string Directory = "https://example.com/cgi-bin/dneo/";

        readonly object _lock = new();
        readonly List<(Func<RecordedRequest, bool> Match, Func<RecordedRequest, HttpResponseMessage> Respond, int Remaining)> _overrides = new();
        long _created = 100;

        public List<RecordedRequest> Requests { get; } = new();

        List<RecordedRequest> Snapshot()
        {
            lock (_lock) return Requests.ToList();
        }

        /// <summary>定義 (get_app) を除いた要求。</summary>
        public List<RecordedRequest> DataRequests => Snapshot().Where(e => !e.Is("get_app")).ToList();
        public List<RecordedRequest> WriteRequests => Snapshot().Where(e => e.IsWrite).ToList();
        public List<RecordedRequest> Lists(string app) => Snapshot().Where(e => e.Is("list_data") && e.App == app).ToList();
        public List<RecordedRequest> Of(string action) => Snapshot().Where(e => e.Is(action)).ToList();

        public void ClearRequests()
        {
            lock (_lock) Requests.Clear();
        }

        /// <summary>アプリ → get_app の応答 (status を除く)。</summary>
        public Dictionary<string, JsonObject> Apps { get; } = new();
        /// <summary>アプリ → データ ID の部品のキー (レコードからデータ ID を読む)。</summary>
        public Dictionary<string, string> IdKeys { get; } = new();
        /// <summary>アプリ → データ ID の部品の部品 ID (この部品の = だけ効かせる)。</summary>
        public Dictionary<string, string> IdFieldIds { get; } = new();
        /// <summary>アプリ → レコード (部品のキー → {"val": ...})。</summary>
        public Dictionary<string, List<JsonObject>> Records { get; } = new();
        /// <summary>添付の中身 (URL のパスとクエリ → 中身)。</summary>
        public Dictionary<string, byte[]> Downloads { get; } = new();

        /// <summary>条件に合う要求に、times 回だけ別の応答を返す。</summary>
        public void Override(Func<RecordedRequest, bool> match, Func<RecordedRequest, HttpResponseMessage> respond, int times = 1)
        {
            lock (_lock) _overrides.Add((match, respond, times));
        }

        /// <summary>条件に合う要求で、times 回だけ例外を投げる (通信の失敗)。</summary>
        public void Throw(Func<RecordedRequest, bool> match, Func<Exception> exception, int times = 1)
            => Override(match, _ => throw exception(), times);

        public static HttpResponseMessage Status(HttpStatusCode code, string? body = null)
        {
            var response = new HttpResponseMessage(code);
            if (body != null) response.Content = new StringContent(body, Encoding.UTF8, "application/json");
            return response;
        }

        public static HttpResponseMessage Ok(JsonObject body)
        {
            body["status"] = "ok";
            return Status(HttpStatusCode.OK, body.ToJsonString());
        }

        /// <summary>status = ng の応答。</summary>
        public static HttpResponseMessage Ng(string errorNo, string message, string? add = null)
        {
            var body = new JsonObject { ["status"] = "ng", ["errorno"] = errorNo, ["errormessage"] = message };
            if (add != null) body["errmsgadd"] = add;
            return Status(HttpStatusCode.OK, body.ToJsonString());
        }

        /// <summary>部品の値 {"val": 値}。</summary>
        public static JsonObject Val(JsonNode? value) => new() { ["val"] = value };

        /// <summary>レコード (データ ID の部品のキー・版・部品のキー → 値)。</summary>
        public static JsonObject Record(string idKey, long id, long revision, params (string Key, JsonNode? Value)[] parts)
        {
            var record = new JsonObject
            {
                [idKey] = Val(id.ToString(CultureInfo.InvariantCulture)),
                ["revision"] = Val(revision.ToString(CultureInfo.InvariantCulture)),
            };
            foreach (var (key, value) in parts) record[key] = value is JsonObject obj && (obj.ContainsKey("val") || obj.ContainsKey("error")) ? obj : Val(value);
            return record;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var recorded = new RecordedRequest
            {
                Method = request.Method,
                Url = request.RequestUri!.AbsoluteUri,
                Path = Uri.UnescapeDataString(request.RequestUri!.AbsolutePath),
                IsMultipart = request.Content is MultipartContent,
            };
            foreach (var h in request.Headers) recorded.Headers[h.Key] = string.Join(",", h.Value);
            if (request.Content != null) foreach (var h in request.Content.Headers) recorded.Headers[h.Key] = string.Join(",", h.Value);
            if (request.Content is MultipartContent multipart)
            {
                foreach (var part in multipart)
                {
                    var disposition = string.Join(",", part.Headers.GetValues("Content-Disposition"));
                    var name = Quoted(disposition, "name") ?? string.Empty;
                    var fileName = Quoted(disposition, "filename");
                    var bytes = await part.ReadAsByteArrayAsync(cancellationToken);
                    if (fileName == null) recorded.Form.Add(new(name, Encoding.UTF8.GetString(bytes)));
                    else recorded.Files.Add(new RecordedFile(name, fileName, part.Headers.ContentType?.ToString() ?? string.Empty, bytes, part.Headers.Select(e => e.Key).ToList()));
                }
            }
            else if (request.Content != null)
            {
                var body = await request.Content.ReadAsStringAsync(cancellationToken);
                foreach (var pair in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    var kv = pair.Split('=', 2);
                    recorded.Form.Add(new(Decode(kv[0]), Decode(kv.Length == 2 ? kv[1] : string.Empty)));
                }
            }

            Func<RecordedRequest, HttpResponseMessage>? respond = null;
            lock (_lock)
            {
                Requests.Add(recorded);
                for (var i = 0; i < _overrides.Count; i++)
                {
                    var o = _overrides[i];
                    if (!o.Match(recorded)) continue;
                    respond = o.Respond;
                    if (o.Remaining <= 1) _overrides.RemoveAt(i);
                    else _overrides[i] = (o.Match, o.Respond, o.Remaining - 1);
                    break;
                }
            }
            if (respond != null) return respond(recorded);
            return Default(recorded);
        }

        static string Decode(string text) => Uri.UnescapeDataString(text.Replace('+', ' '));

        //name="..." の値 (\" と \\ を戻す)
        static string? Quoted(string header, string name)
        {
            var key = name + "=\"";
            var start = header.IndexOf("; " + key, StringComparison.Ordinal);
            if (start < 0) start = header.StartsWith(key, StringComparison.Ordinal) ? -2 : -1;
            if (start == -1) return null;
            var i = start + 2 + key.Length;
            var sb = new StringBuilder();
            for (; i < header.Length && header[i] != '"'; i++)
            {
                if (header[i] == '\\' && i + 1 < header.Length) i++;
                sb.Append(header[i]);
            }
            return sb.ToString();
        }

        long IdOf(string app, JsonObject record) => long.Parse(record[IdKeys[app]]!["val"]!.GetValue<string>(), CultureInfo.InvariantCulture);

        HttpResponseMessage Default(RecordedRequest request)
        {
            //添付のダウンロード (GET。AccessKeyIn=Parameter のときはクエリの項目とアクセスキーをフォームに入れた POST。実物と同じく POST では URL のクエリを読まない)
            var uri = new Uri(request.Url);
            var postKey = request.Method == HttpMethod.Post && uri.Query.Length == 0
                ? uri.AbsolutePath + "?" + string.Join("&", request.Form.Where(e => e.Key != "access_key").Select(e => Uri.EscapeDataString(e.Key) + "=" + Uri.EscapeDataString(e.Value)))
                : null;
            if (request.Method == HttpMethod.Get || (postKey != null && Downloads.ContainsKey(postKey)))
            {
                var key = postKey ?? uri.PathAndQuery;
                return Downloads.TryGetValue(key, out var content)
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) }
                    : Status(HttpStatusCode.NotFound);
            }
            if (request.Module == "dneor")
            {
                if (request.Is("login")) return Ok(new JsonObject { ["access_key"] = "fake-session-key", ["user_id"] = "7", ["name"] = "テスト利用者" });
                if (request.Is("logout")) return Ok(new JsonObject());
                return Ng("1", "unknown action");
            }
            var app = request.App ?? string.Empty;
            switch (request.Action)
            {
                case "get_app":
                    return Apps.TryGetValue(app, out var definition) ? Ok((JsonObject)definition.DeepClone()) : Ng("2001", "アプリケーションが見つかりません。");
                case "list_data":
                case "count_data":
                    {
                        var rows = Filter(app, request);
                        if (request.Is("count_data")) return Ok(new JsonObject { ["allcnt"] = rows.Count.ToString(CultureInfo.InvariantCulture) });
                        if (request.Param("sort_field_id") == IdFieldIds.GetValueOrDefault(app) && request.Param("sort_order") == "desc") rows.Reverse();
                        var offset = int.Parse(request.Param("offset") ?? "0", CultureInfo.InvariantCulture);
                        var limit = int.Parse(request.Param("limit") ?? "100", CultureInfo.InvariantCulture);
                        var fields = request.Fields;
                        var items = new JsonArray();
                        foreach (var row in rows.Skip(offset).Take(limit))
                        {
                            if (fields == null) { items.Add(row.DeepClone()); continue; }
                            var projected = new JsonObject();
                            foreach (var field in fields.Append("revision")) if (row.ContainsKey(field)) projected[field] = row[field]!.DeepClone();
                            items.Add(projected);
                        }
                        return Ok(new JsonObject { ["list"] = new JsonObject { ["item"] = items } });
                    }
                case "get_data":
                    {
                        var id = request.Param("data_id");
                        var record = Records.GetValueOrDefault(app)?.FirstOrDefault(e => IdOf(app, e).ToString(CultureInfo.InvariantCulture) == id);
                        return record == null ? Ng("3001", "データが見つかりません。") : Ok(new JsonObject { ["record"] = record.DeepClone() });
                    }
                case "insert_data":
                    return Ok(new JsonObject { ["ID"] = Interlocked.Increment(ref _created).ToString(CultureInfo.InvariantCulture) });
                case "update_data":
                    return Ok(new JsonObject { ["ID"] = request.Param("data_id") });
                case "delete_data":
                    return Ok(new JsonObject { ["delete_count"] = "1" });
            }
            return Ng("1", "unknown action");
        }

        //データ ID の部品の = だけ効かせる (データ ID の昇順)
        List<JsonObject> Filter(string app, RecordedRequest request)
        {
            var rows = (Records.GetValueOrDefault(app) ?? new()).OrderBy(e => IdOf(app, e)).ToList();
            if (request.FilterJson is JsonObject filter && filter["item"] is JsonArray items && IdFieldIds.TryGetValue(app, out var idField))
            {
                foreach (var item in items)
                {
                    if (item!["field_id"]!.GetValue<string>() != idField || item["operator"]!.GetValue<string>() != "=") continue;
                    var value = item["value"]!.GetValue<string>();
                    rows = rows.Where(e => IdOf(app, e).ToString(CultureInfo.InvariantCulture) == value).ToList();
                }
            }
            return rows;
        }
    }
}
