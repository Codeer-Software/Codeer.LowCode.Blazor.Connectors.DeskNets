using Codeer.LowCode.Blazor.SystemSettings;
using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>
    /// desknet's NEO への接続 (AppSuite API)。HttpClient と、アプリごとの定義・部品 ID の対応を持つので、アプリの中で使い回す
    /// (<see cref="FromDataSources"/> は同じ設定に同じ接続を返す)。
    /// </summary>
    public sealed class DeskNetsConnection
    {
        static readonly ConcurrentDictionary<string, DeskNetsConnection> _shared = new();

        /// <summary>list_data の 1 回で返る行数の上限 (AppSuite の上限)。</summary>
        internal const int MaxLimit = 5000;
        /// <summary>条件に合う行を全部読むときの 1 回の行数。</summary>
        internal const int ReadAllPageSize = 500;
        /// <summary>接続ごとに同時に送る要求の数 (desknet's NEO は API を 1 つずつ順に処理し、待ちが 10 件を超えると 429 を返す)。</summary>
        internal const int MaxConcurrentRequests = 4;
        /// <summary>429 のあとに待つ時間 (desknet's NEO は約 10 秒 429 を返す)。</summary>
        internal static readonly TimeSpan TooManyRequestsWait = TimeSpan.FromSeconds(10);

        const string AppModule = "appsr";
        const string LoginModule = "dneor";
        const string AccessKeyHeader = "X-Desknets-Auth";
        const string AccessKeyParameter = "access_key";

        readonly HttpClient _http;
        readonly SemaphoreSlim _gate = new(MaxConcurrentRequests, MaxConcurrentRequests);
        readonly SemaphoreSlim _definitionLock = new(1, 1);
        readonly Dictionary<string, DeskNetsTableDefinition> _tables = new(StringComparer.Ordinal);
        readonly Dictionary<string, Dictionary<string, string>> _fieldIds = new(StringComparer.Ordinal);
        //ログインした人のアクセスキー (ForUser の写しだけ)。null を返したら連携用のアクセスキーで送る
        readonly Func<Task<string?>>? _userAccessKey;

        public DeskNetsConnectionSettings Settings { get; }

        //テストで待ち時間を無くすための差し替え口
        internal Func<TimeSpan, Task> Delay { get; set; } = Task.Delay;

        public DeskNetsConnection(DeskNetsConnectionSettings settings)
            : this(settings, null)
        {
        }

        /// <param name="handler">HTTP の送信を差し替えるとき (テスト)。null なら既定。</param>
        internal DeskNetsConnection(DeskNetsConnectionSettings settings, HttpMessageHandler? handler)
        {
            settings.Validate();
            Settings = settings;
            //リダイレクトには従わない (書き込みが GET に化ける・アクセスキーが別のホストへ送られるため)。Cookie は持たない。接続は数分で張り直す
            _http = handler == null
                ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
                : new HttpClient(handler, false);
            _http.Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds);
        }

        //ForUser の写し。HTTP の接続・同時に送る数の枠・アプリの定義と部品 ID の控えは元と共有する
        DeskNetsConnection(DeskNetsConnection source, Func<Task<string?>> userAccessKey)
        {
            Settings = source.Settings;
            _http = source._http;
            _gate = source._gate;
            _definitionLock = source._definitionLock;
            _tables = source._tables;
            _fieldIds = source._fieldIds;
            Delay = source.Delay;
            _userAccessKey = userAccessKey;
        }

        /// <summary>
        /// ログインした人のアクセスキー (<see cref="LoginAsync"/> で desknet's NEO が発行したもの) でデータを読み書きする接続にする
        /// (desknet's NEO のその人の権限になり、登録者・更新者もその人になる)。
        /// <paramref name="userAccessKey"/> は送るたびに呼ぶ。null を返したら (ログインしていない要求・ジョブなど) 連携用のアクセスキー (接続文字列の AccessKey) で送る。
        /// アプリの定義の取得 (get_app) は、利用者に依らず連携用のアクセスキーで送る (定義と部品 ID の控えを利用者の間で共有するため)。
        /// ログインした人のアクセスキーが断られた (HTTP 401 / 403 = 期限切れ・ログアウト済み) ときは <see cref="DeskNetsErrorKind.Authentication"/> の例外 (ログインし直しを求める文言・<see cref="DeskNetsException.RequiresSignIn"/> = true)。
        /// 連携用のアクセスキーで送り直さない (その人の権限で読む設定なのに、連携用の利用者の権限で読んだ内容を返すことになる)。
        /// HTTP の接続・同時に送る数の枠・定義の控えは元の接続と共有する (要求ごとに作ってよい)。
        /// </summary>
        public DeskNetsConnection ForUser(Func<Task<string?>> userAccessKey)
            => new(this, userAccessKey ?? throw new ArgumentNullException(nameof(userAccessKey)));

        /// <summary>
        /// データソースの中から desknet's NEO 用 (ConnectionString が Provider=DeskNets) のものを接続にする。同じ設定には同じ接続を返す。
        /// 設定の書き方の誤りは <see cref="DeskNetsException"/>。
        /// </summary>
        public static List<DeskNetsConnection> FromDataSources(IEnumerable<DataSource> dataSources)
        {
            var list = new List<DeskNetsConnection>();
            foreach (var dataSource in dataSources)
            {
                var settings = DeskNetsConnectionSettings.FromDataSource(dataSource);
                if (settings == null) continue;
                list.Add(_shared.GetOrAdd(settings.GetIdentityKey(), _ => new DeskNetsConnection(settings)));
            }
            return list;
        }

        // ---------------------------------------------------------------- 表の定義・部品 ID

        internal DeskNetsAppSettings GetApp(string table)
            => Settings.FindApp(table)
               ?? throw new DeskNetsException($"desknet's NEO data source '{Settings.Name}': table '{table}' is not in Apps of the connection string.", DeskNetsErrorKind.NotFound);

        /// <summary>設定のアプリ全部の定義 (設定の順)。</summary>
        internal async Task<List<DeskNetsTableDefinition>> GetTableDefinitionsAsync()
        {
            var list = new List<DeskNetsTableDefinition>();
            foreach (var app in Settings.Apps) list.Add(await GetTableDefinitionAsync(app.Name));
            return list;
        }

        /// <summary>
        /// アプリの定義 (メタ情報のファイルを使わないとき)。アプリごとに最初の 1 回 get_app を読んで接続が生きている間持つ。
        /// </summary>
        internal async Task<DeskNetsTableDefinition> GetTableDefinitionAsync(string table)
        {
            var app = GetApp(table);
            lock (_tables)
            {
                if (_tables.TryGetValue(table, out var cached)) return cached;
            }
            await _definitionLock.WaitAsync();
            try
            {
                lock (_tables)
                {
                    if (_tables.TryGetValue(table, out var loaded)) return loaded;
                }
                var (definition, ids, _) = await ReadAppAsync(app);
                lock (_tables)
                {
                    _tables[table] = definition;
                    _fieldIds[table] = ids;
                }
                return definition;
            }
            finally
            {
                _definitionLock.Release();
            }
        }

        /// <summary>持っている定義・部品 ID を捨てて、Apps の全部の get_app を読み直す。どれかが失敗したら何も変えない。</summary>
        internal async Task<(List<DeskNetsTableDefinition> Tables, List<string> Warnings)> ReloadTableDefinitionsAsync()
        {
            await _definitionLock.WaitAsync();
            try
            {
                var list = new List<(DeskNetsTableDefinition Definition, Dictionary<string, string> Ids)>();
                var warnings = new List<string>();
                foreach (var app in Settings.Apps)
                {
                    var (definition, ids, appWarnings) = await ReadAppAsync(app);
                    list.Add((definition, ids));
                    warnings.AddRange(appWarnings);
                }
                lock (_tables)
                {
                    _tables.Clear();
                    _fieldIds.Clear();
                    foreach (var (definition, ids) in list)
                    {
                        _tables[definition.Name] = definition;
                        _fieldIds[definition.Name] = ids;
                    }
                }
                return (list.Select(e => e.Definition).ToList(), warnings);
            }
            finally
            {
                _definitionLock.Release();
            }
        }

        /// <summary>
        /// 接続先のアプリの「部品のキー → 部品 ID」(絞り込み・並びに使う)。アプリごとに最初の 1 回 get_app を読んで接続が生きている間持つ。
        /// 部品 ID は環境で違うことがあるので定義のファイルには持たない。
        /// </summary>
        internal async Task<Dictionary<string, string>> GetFieldIdsAsync(string table)
        {
            var app = GetApp(table);
            lock (_tables)
            {
                if (_fieldIds.TryGetValue(table, out var cached)) return cached;
            }
            await _definitionLock.WaitAsync();
            try
            {
                lock (_tables)
                {
                    if (_fieldIds.TryGetValue(table, out var loaded)) return loaded;
                }
                using var json = await GetAppAsync(app);
                var ids = DeskNetsTableDefinition.ParseFieldIds(app.FieldKey, json.RootElement);
                lock (_tables) _fieldIds[table] = ids;
                return ids;
            }
            finally
            {
                _definitionLock.Release();
            }
        }

        async Task<(DeskNetsTableDefinition Definition, Dictionary<string, string> Ids, List<string> Warnings)> ReadAppAsync(DeskNetsAppSettings app)
        {
            using var json = await GetAppAsync(app);
            var warnings = new List<string>();
            var definition = DeskNetsTableDefinition.ParseApp(app.Name, app.FieldKey, json.RootElement, warnings);
            return (definition, DeskNetsTableDefinition.ParseFieldIds(app.FieldKey, json.RootElement), warnings);
        }

        //get_app (V9.6 以降)。失敗の理由はそのまま残し、版の必要条件を足す (認証の失敗は版と関係ないので足さない)
        async Task<JsonDocument> GetAppAsync(DeskNetsAppSettings app)
        {
            try
            {
                return await PostAsync(AppModule, Form("get_app", app.App), null, true, Settings.AccessKey);
            }
            catch (DeskNetsException e)
            {
                var message = $"Reading the definition of the app of table '{app.Name}' failed: {e.Message}";
                throw e.WithMessage(e.Kind == DeskNetsErrorKind.Authentication ? message : message + " (Reading the definition of an app requires desknet's NEO V9.6 or later.)");
            }
        }

        // ---------------------------------------------------------------- 読み出し

        static List<KeyValuePair<string, string>> Form(string action, string app) => new() { new("action", action), new("app_id", app) };

        /// <summary>fields に書く部品の並び ([{"field_name": キー}] か [{"field_alias": キー}])。</summary>
        internal static string FieldsJson(DeskNetsFieldKey fieldKey, IEnumerable<string> keys)
        {
            var name = fieldKey == DeskNetsFieldKey.Alias ? "field_alias" : "field_name";
            //$revision は {"field_name":"revision"} (fields を書くと、これが無ければ list_data は revision を返さない。実機 V9.7 で確かめた)
            return new JsonArray(keys.Select(e => (JsonNode?)(e == DeskNetsTableDefinition.RevisionColumn
                ? new JsonObject { ["field_name"] = "revision" }
                : new JsonObject { [name] = e })).ToArray()).ToJsonString(DeskNetsValues.JsonOptions);
        }

        /// <summary>絞り込み条件 ({"item": [...]})。</summary>
        internal static string FilterJson(IEnumerable<FilterItem> items)
        {
            var array = new JsonArray();
            foreach (var item in items)
            {
                var node = new JsonObject { ["field_id"] = item.FieldId, ["operator"] = item.Operator };
                if (item.Value != null) node["value"] = item.Value;
                array.Add(node);
            }
            return new JsonObject { ["item"] = array }.ToJsonString(DeskNetsValues.JsonOptions);
        }

        /// <summary>
        /// 一覧を 1 回読む (list_data)。fields は部品のキー (空なら書かない)。filter が空なら絞らない。sortFieldId が null なら並びを書かない。
        /// </summary>
        internal async Task<List<JsonElement>> ListAsync(string table, IReadOnlyCollection<string> fields, IReadOnlyCollection<FilterItem> filter,
            string? sortFieldId, bool descending, int offset, int limit)
        {
            var app = GetApp(table);
            var form = Form("list_data", app.App);
            if (fields.Count != 0) form.Add(new("fields", FieldsJson(app.FieldKey, fields)));
            if (filter.Count != 0) form.Add(new("filter", FilterJson(filter)));
            if (sortFieldId != null)
            {
                form.Add(new("sort_field_id", sortFieldId));
                form.Add(new("sort_order", descending ? "desc" : "asc"));
            }
            form.Add(new("offset", offset.ToString(CultureInfo.InvariantCulture)));
            form.Add(new("limit", limit.ToString(CultureInfo.InvariantCulture)));
            using var json = await PostAsync(AppModule, form, null, true);
            if (!json.RootElement.TryGetProperty("list", out var list))
                throw new DeskNetsException("desknet's NEO: the response of list_data has no 'list'.", DeskNetsErrorKind.Unknown);
            return DeskNetsTableDefinition.Items(list).Select(e => e.Clone()).ToList();
        }

        /// <summary>条件に合う件数 (count_data の allcnt)。</summary>
        internal async Task<long> CountAsync(string table, IReadOnlyCollection<FilterItem> filter)
        {
            var form = Form("count_data", GetApp(table).App);
            if (filter.Count != 0) form.Add(new("filter", FilterJson(filter)));
            using var json = await PostAsync(AppModule, form, null, true);
            //読めない・無い件数を 0 にしない
            if (!json.RootElement.TryGetProperty("allcnt", out var count) || !TryGetLong(count, out var n) || n < 0)
                throw new DeskNetsException("desknet's NEO: the count of records (allcnt) was not returned.", DeskNetsErrorKind.Unknown);
            return n;
        }

        /// <summary>
        /// 1 件読む (get_data)。無いデータ ID なら null。
        /// get_data が status = ng のときは、無いのか (権限・アクセスキーの誤りなど) ほかの理由なのかを応答から見分けられない (公開の仕様にエラー番号が無い) ので、
        /// 同じアプリに list_data (データ ID の部品 = その ID・limit 1) を送って確かめる: ok で 0 件 → 無い (null)・ng → その (list_data の) エラーを投げる・
        /// ok で 1 件 → get_data のエラーを投げる。
        /// </summary>
        internal async Task<JsonElement?> GetDataAsync(DeskNetsTableDefinition definition, string id)
        {
            var form = Form("get_data", GetApp(definition.Name).App);
            form.Add(new("data_id", id));
            try
            {
                using var json = await PostAsync(AppModule, form, null, true);
                if (!json.RootElement.TryGetProperty("record", out var record) || record.ValueKind != JsonValueKind.Object)
                    throw new DeskNetsException("desknet's NEO: the response of get_data has no 'record'.", DeskNetsErrorKind.Unknown);
                return record.Clone();
            }
            catch (DeskNetsException e) when (e.IsStatusNg)
            {
                if (await ExistsAsync(definition, id)) throw;
                return null;
            }
        }

        /// <summary>データ ID のレコードがあるか (list_data のデータ ID の部品 = その ID・limit 1)。list_data が status = ng なら DeskNetsException。</summary>
        async Task<bool> ExistsAsync(DeskNetsTableDefinition definition, string id)
        {
            var fieldId = DeskNetsFilter.FieldId(definition, DeskNetsTableDefinition.IdColumn, await GetFieldIdsAsync(definition.Name));
            var rows = await ListAsync(definition.Name, new[] { definition.IdKey }, new[] { new FilterItem(fieldId, "=", id) }, null, false, 0, 1);
            return rows.Count != 0;
        }

        static bool TryGetLong(JsonElement element, out long value)
        {
            if (element.ValueKind == JsonValueKind.Number) return element.TryGetInt64(out value);
            value = 0;
            return element.ValueKind == JsonValueKind.String && long.TryParse(element.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out value);
        }

        // ---------------------------------------------------------------- 書き込み (送り直さない)

        /// <summary>フォームで送るファイル 1 つ。</summary>
        internal sealed record FormFile(string Name, string FileName, string ContentType, byte[] Content);

        /// <summary>作る (insert_data)。戻り値は応答の ID。値が null の列は呼ぶ側で入れない。</summary>
        internal async Task<string> InsertAsync(string table, List<KeyValuePair<string, string>> values, List<FormFile> files)
        {
            var form = Form("insert_data", GetApp(table).App);
            form.AddRange(values);
            using var json = await PostAsync(AppModule, form, files, false);
            if (json.RootElement.TryGetProperty("ID", out var id) && TryGetLong(id, out var n) && 0 < n) return n.ToString(CultureInfo.InvariantCulture);
            throw new DeskNetsException($"desknet's NEO created a record in '{table}' but did not return its ID. Check the record in desknet's NEO before retrying.",
                DeskNetsErrorKind.WriteResultUnknown);
        }

        /// <summary>更新する (update_data)。revision は版 (0 で確かめない)。status = ng は DeskNetsException (<see cref="DeskNetsException.IsStatusNg"/>)。</summary>
        internal async Task UpdateAsync(string table, string id, string revision, List<KeyValuePair<string, string>> values, List<FormFile> files)
        {
            var form = Form("update_data", GetApp(table).App);
            form.Add(new("data_id", id));
            form.Add(new("{{revision}}", revision));
            form.AddRange(values);
            using var json = await PostAsync(AppModule, form, files, false);
        }

        /// <summary>1 件消す (delete_data)。戻り値は応答の delete_count。</summary>
        internal async Task<int> DeleteAsync(string table, string id)
        {
            var form = Form("delete_data", GetApp(table).App);
            form.Add(new("data_id", id));
            using var json = await PostAsync(AppModule, form, null, false);
            if (json.RootElement.TryGetProperty("delete_count", out var count) && TryGetLong(count, out var n) && 0 <= n) return (int)n;
            throw new DeskNetsException($"desknet's NEO did not return the number of deleted records of '{table}'. Check the record in desknet's NEO before retrying.",
                DeskNetsErrorKind.WriteResultUnknown);
        }

        // ---------------------------------------------------------------- 添付ファイル

        /// <summary>
        /// 応答の添付の URL から、ファイル名とクエリだけを取り、接続文字列の Url と同じホスト・同じディレクトリに付け替えた URL。
        /// 応答の URL のホストへアクセスキーを送らないため。ファイル名が取れなければ null。
        /// </summary>
        internal Uri? ToDownloadUrl(string responseUrl)
        {
            if (!Uri.TryCreate(responseUrl, UriKind.Absolute, out var uri)) return null;
            var path = uri.AbsolutePath;
            var name = path[(path.LastIndexOf('/') + 1)..];
            if (name.Length == 0 || name is "." or ".." || name.Contains('\\')) return null;
            var builder = new UriBuilder(new Uri(Settings.BaseDirectory, name)) { Query = uri.Query.TrimStart('?'), Fragment = string.Empty };
            var result = builder.Uri;
            //付け替えた URL が接続文字列のディレクトリの中であること
            if (!string.Equals(result.GetLeftPart(UriPartial.Authority), Settings.BaseDirectory.GetLeftPart(UriPartial.Authority), StringComparison.OrdinalIgnoreCase) ||
                !result.AbsolutePath.StartsWith(Settings.BaseDirectory.AbsolutePath, StringComparison.Ordinal)) return null;
            return result;
        }

        /// <summary>
        /// 添付ファイルの中身を読む。url は <see cref="ToDownloadUrl"/> で付け替えたもの。
        /// アクセスキーはヘッダー (GET)。AccessKeyIn=Parameter のときはヘッダーに付けず、POST のフォームで送る (URL に書くとアクセスログに残る)。
        /// POST ではサーバーが URL のクエリを読まない (クエリを残してフォームにアクセスキーだけ入れるとログイン画面へ転送される。実物で確認) ので、
        /// クエリの項目もフォームに移し、URL はクエリなしで送る。
        /// </summary>
        internal async Task<byte[]> DownloadAsync(Uri url)
        {
            var inParameter = Settings.AccessKeyIn == DeskNetsAccessKeyIn.Parameter;
            var (key, isUserKey) = await GetDataAccessKeyAsync();
            using var response = await SendWithKeyAsync(() => inParameter
                ? new HttpRequestMessage(HttpMethod.Post, new UriBuilder(url) { Query = string.Empty }.Uri)
                {
                    Content = new FormUrlEncodedContent(ParseQuery(url.Query).Append(new(AccessKeyParameter, key)))
                }
                : new HttpRequestMessage(HttpMethod.Get, url), true, inParameter ? null : key, isUserKey);
            var content = await response.Content.ReadAsByteArrayAsync();
            //失敗は JSON (status = ng) で返ることがある
            if (response.Content.Headers.ContentType?.MediaType is "application/json" or "text/json")
            {
                JsonDocument? json = null;
                try { json = JsonDocument.Parse(content); } catch (JsonException) { }
                using (json)
                {
                    if (json != null && json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("status", out _)) ThrowIfNg(json.RootElement, response.StatusCode, true);
                }
            }
            return content;
        }

        /// <summary>URL のクエリを名前と値の並びにする (順は保つ)。</summary>
        static List<KeyValuePair<string, string>> ParseQuery(string query)
        {
            static string Decode(string s) => Uri.UnescapeDataString(s.Replace('+', ' '));
            var result = new List<KeyValuePair<string, string>>();
            foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var index = part.IndexOf('=');
                result.Add(index < 0 ? new(Decode(part), string.Empty) : new(Decode(part[..index]), Decode(part[(index + 1)..])));
            }
            return result;
        }

        // ---------------------------------------------------------------- 利用者のアカウントの確認 (ログイン)

        /// <summary>
        /// 利用者のログイン ID とパスワードで desknet's NEO に入れるかを確かめる (アプリのログインに使う)。失敗しても例外を投げずに結果で返す。
        /// dneor の login を 1 回送る (送り直さない)。成功したら発行されたアクセスキーをすぐ logout で捨てる (失敗しても結果は変えない)。
        /// パスワード・発行されたアクセスキーはどこにも保存しない。データの読み書きは連携用のアクセスキーのまま。
        /// ログインした人の権限で読み書きするときは <see cref="LoginAsync"/> を使う。
        /// </summary>
        public async Task<DeskNetsAccountResult> VerifyAccountAsync(string loginId, string password, CancellationToken cancellationToken = default)
        {
            var result = await LoginCoreAsync(loginId, password, cancellationToken);
            if (result.AccessKey.Length != 0) await LogoutAsync(result.AccessKey, cancellationToken);
            return result.WithoutAccessKey();
        }

        /// <summary>
        /// 利用者のログイン ID とパスワードで desknet's NEO にログインし、発行されたアクセスキーを結果の <see cref="DeskNetsAccountResult.AccessKey"/> で返す
        /// (ログインした人の権限で読み書きするとき。キーは <see cref="ForUser"/> に渡す)。失敗しても例外を投げずに結果で返す。
        /// dneor の login を 1 回送る (送り直さない)。パスワードはどこにも保存しない。
        /// アクセスキーはその人として desknet's NEO を操作できる秘密。ブラウザへ渡さず (暗号化した Cookie の中などサーバーだけが読める所に置く)、ログに出さない。
        /// 使い終わったら (アプリのログアウト) <see cref="LogoutAsync"/> で捨てる。捨てなければ desknet's NEO の期限 (ログインの設定による) で切れる。
        /// </summary>
        public async Task<DeskNetsAccountResult> LoginAsync(string loginId, string password, CancellationToken cancellationToken = default)
        {
            var result = await LoginCoreAsync(loginId, password, cancellationToken);
            //キーが無ければその人のキーで読み書きできない (成功にすると、呼ぶ側が黙って連携用のキーで送ることになる)
            if (result.Succeeded && result.AccessKey.Length == 0)
                return DeskNetsAccountResult.Fail("Could not sign in to desknet's NEO: the response of login has no access_key.");
            return result;
        }

        /// <summary>
        /// <see cref="LoginAsync"/> で発行されたアクセスキーを desknet's NEO のログアウトで捨てる。捨てられたら true。失敗しても例外を投げない (キーは期限で切れる)。
        /// </summary>
        public async Task<bool> LogoutAsync(string accessKey, CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrEmpty(accessKey)) return false;
            try
            {
                using var _ = await PostAsync(LoginModule, new() { new("action", "logout") }, null, false, accessKey, true, cancellationToken);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        async Task<DeskNetsAccountResult> LoginCoreAsync(string loginId, string password, CancellationToken cancellationToken)
        {
            if (string.IsNullOrEmpty(loginId) || string.IsNullOrEmpty(password))
                return DeskNetsAccountResult.Invalid("The login ID or password is empty.");
            JsonDocument json;
            try
            {
                var form = new List<KeyValuePair<string, string>> { new("action", "login"), new("login_id", loginId), new("password", password) };
                json = await PostAsync(LoginModule, form, null, false, null, false, cancellationToken);
            }
            catch (DeskNetsException e) when (e.IsStatusNg)
            {
                return DeskNetsAccountResult.Invalid("desknet's NEO rejected the login ID or password." + (string.IsNullOrEmpty(e.ErrorNo) ? string.Empty : $" (errorno {e.ErrorNo})"));
            }
            catch (Exception e)
            {
                //例外のメッセージ (DeskNetsException 以外は型名だけ。ホスト名などを出さない)
                return DeskNetsAccountResult.Fail("Could not check the account with desknet's NEO: " + (e is DeskNetsException ? e.Message : e.GetType().Name));
            }
            using (json)
            {
                var root = json.RootElement;
                string? Text(string name) => root.TryGetProperty(name, out var v) ? v.ValueKind switch
                {
                    JsonValueKind.String => v.GetString(),
                    JsonValueKind.Number => v.GetRawText(),
                    _ => null,
                } : null;
                var accessKey = Text("access_key") ?? string.Empty;
                var userId = Text("user_id");
                if (string.IsNullOrEmpty(userId))
                {
                    //使えない結果なので、発行されたキーは捨てる
                    if (accessKey.Length != 0) await LogoutAsync(accessKey, cancellationToken);
                    return DeskNetsAccountResult.Fail("Could not check the account with desknet's NEO: the response of login has no user_id.");
                }
                return DeskNetsAccountResult.Success(userId, Text("name") ?? string.Empty, accessKey);
            }
        }

        // ---------------------------------------------------------------- 送信

        const int MaxAttempts = 4;

        /// <summary>
        /// フォームで POST して、status = ok の応答の JSON を返す。ファイルがあれば multipart。
        /// accessKey を指定すればそのキーで送る (get_app = 連携用・ログアウト = ログインで発行されたキー)。null ならデータの読み書きのキー (<see cref="GetDataAccessKeyAsync"/>)。
        /// withAccessKey が false ならアクセスキーを付けない (ログイン)。
        /// </summary>
        async Task<JsonDocument> PostAsync(string module, List<KeyValuePair<string, string>> form, List<FormFile>? files, bool isRead,
            string? accessKey = null, bool withAccessKey = true, CancellationToken cancellationToken = default)
        {
            string? key = null;
            var isUserKey = false;
            if (withAccessKey)
            {
                if (accessKey != null) key = accessKey;
                else (key, isUserKey) = await GetDataAccessKeyAsync();
            }
            var fields = form.ToList();
            if (key != null && Settings.AccessKeyIn == DeskNetsAccessKeyIn.Parameter) fields.Add(new(AccessKeyParameter, key));
            var url = Settings.GetApiUrl(module);
            using var response = await SendWithKeyAsync(() => new HttpRequestMessage(HttpMethod.Post, url) { Content = CreateContent(fields, files) }, isRead,
                Settings.AccessKeyIn == DeskNetsAccessKeyIn.Header ? key : null, isUserKey, cancellationToken);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            JsonDocument json;
            try
            {
                json = JsonDocument.Parse(body);
            }
            catch (JsonException e)
            {
                throw isRead
                    ? new DeskNetsException("desknet's NEO: the response is not valid JSON.", DeskNetsErrorKind.Unknown, response.StatusCode, string.Empty, string.Empty, string.Empty, e)
                    : new DeskNetsException("desknet's NEO: the response of the write is not valid JSON. Whether it was processed is unknown. Check the record in desknet's NEO before retrying.",
                        DeskNetsErrorKind.WriteResultUnknown, response.StatusCode, string.Empty, string.Empty, string.Empty, e);
            }
            try
            {
                if (json.RootElement.ValueKind != JsonValueKind.Object || !json.RootElement.TryGetProperty("status", out _))
                    throw isRead
                        ? new DeskNetsException("desknet's NEO: the response has no 'status'.", DeskNetsErrorKind.Unknown, response.StatusCode, string.Empty, string.Empty, string.Empty)
                        : new DeskNetsException("desknet's NEO: the response of the write has no 'status'. Whether it was processed is unknown. Check the record in desknet's NEO before retrying.",
                            DeskNetsErrorKind.WriteResultUnknown, response.StatusCode, string.Empty, string.Empty, string.Empty);
                ThrowIfNg(json.RootElement, response.StatusCode, isRead);
                return json;
            }
            catch
            {
                json.Dispose();
                throw;
            }
        }

        //status が ok でなければ例外 (ng は errorno / errormessage / errmsgadd を入れる)
        static void ThrowIfNg(JsonElement root, HttpStatusCode status, bool isRead)
        {
            var text = root.TryGetProperty("status", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
            if (text == "ok") return;
            string Get(string name) => root.TryGetProperty(name, out var v) ? v.ValueKind switch
            {
                JsonValueKind.String => v.GetString() ?? string.Empty,
                JsonValueKind.Number => v.GetRawText(),
                _ => string.Empty,
            } : string.Empty;
            if (text != "ng")
            {
                throw isRead
                    ? new DeskNetsException("desknet's NEO: the status of the response is not ok.", DeskNetsErrorKind.Unknown, status, string.Empty, string.Empty, string.Empty)
                    : new DeskNetsException("desknet's NEO: the status of the response of the write is not ok or ng. Whether it was processed is unknown.", DeskNetsErrorKind.WriteResultUnknown, status, string.Empty, string.Empty, string.Empty);
            }
            var no = Get("errorno");
            var message = Get("errormessage");
            var add = Get("errmsgadd");
            var detail = (message.Length == 0 ? "the request failed" : message) +
                         (no.Length == 0 ? string.Empty : $" (errorno {no})") + (add.Length == 0 ? string.Empty : $" [{add}]");
            throw new DeskNetsException("desknet's NEO: " + detail, no == NoAccessRightErrorNo ? DeskNetsErrorKind.Authentication : DeskNetsErrorKind.Unknown, status, no, message, add) { IsStatusNg = true };
        }

        //アクセス権が無い (W10008。実機 V9.7 で、閲覧だけのユーザーの書き込み・削除できないユーザーの削除が返した)。ほかの errorno は公開の仕様に無いので種類を当てない
        const string NoAccessRightErrorNo = "-10008";

        static HttpContent CreateContent(List<KeyValuePair<string, string>> fields, List<FormFile>? files)
        {
            if (files == null || files.Count == 0) return new FormUrlEncodedContent(fields);
            //名前 ({{部品のキー}}・日本語) とファイル名は UTF-8 のまま name="..." / filename="..." に書く
            var form = new MultipartContent("form-data") { HeaderEncodingSelector = (_, _) => Encoding.UTF8 };
            foreach (var (name, value) in fields)
            {
                var part = new ByteArrayContent(Encoding.UTF8.GetBytes(value));
                part.Headers.TryAddWithoutValidation("Content-Disposition", $"form-data; name=\"{EscapeQuoted(name)}\"");
                form.Add(part);
            }
            foreach (var file in files)
            {
                //Content-Disposition を Content-Type より先に書く (逆だと desknet's NEO が本文なしの HTTP 409 を返す。実機 V9.7 で確かめた)
                var part = new ByteArrayContent(file.Content);
                part.Headers.TryAddWithoutValidation("Content-Disposition", $"form-data; name=\"{EscapeQuoted(file.Name)}\"; filename=\"{EscapeQuoted(file.FileName)}\"");
                part.Headers.ContentType = MediaTypeHeaderValue.TryParse(file.ContentType, out var type) ? type : new MediaTypeHeaderValue(DeskNetsAttachments.DefaultContentType);
                form.Add(part);
            }
            return form;
        }

        //"..." の中に書く文字 (" と \ を \ で、改行などの制御文字は _ にする)
        static string EscapeQuoted(string text)
            => string.Concat(text.Select(c => c switch
            {
                '"' => "\\\"",
                '\\' => "\\\\",
                _ when char.IsControl(c) => "_",
                _ => c.ToString(),
            }));

        /// <summary>データの読み書きに使うアクセスキー。ログインした人のキーがあればそれ (isUserKey = true)、無ければ連携用のアクセスキー。</summary>
        async Task<(string Key, bool IsUserKey)> GetDataAccessKeyAsync()
        {
            if (_userAccessKey == null) return (Settings.AccessKey, false);
            var key = await _userAccessKey();
            return string.IsNullOrEmpty(key) ? (Settings.AccessKey, false) : (key, true);
        }

        //ログインした人のキーが HTTP 401 / 403 で断られたら、ログインし直しを求める文言にする (連携用のキーで送り直さない)
        async Task<HttpResponseMessage> SendWithKeyAsync(Func<HttpRequestMessage> createRequest, bool isRead, string? headerAccessKey, bool isUserKey, CancellationToken cancellationToken = default)
        {
            try
            {
                return await SendAsync(createRequest, isRead, headerAccessKey, cancellationToken);
            }
            catch (DeskNetsException e) when (isUserKey && e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                throw new DeskNetsException("desknet's NEO rejected the access key of the signed-in user (it has expired or was signed out). Sign out and sign in with the desknet's NEO account again.",
                    DeskNetsErrorKind.Authentication, e.StatusCode, e.ErrorNo, e.ErrorMessage, e.ErrorMessageAdd, e) { RequiresSignIn = true };
            }
        }

        /// <summary>
        /// 認証を付けて送る (同時に送るのは接続ごとに 4 つまで)。読み出し (isRead) は 429 (10 秒待つ)・502・503・504・通信の失敗を 3 回までやり直す。
        /// 書き込みはやり直さない: 429 は処理されていないので ServiceUnavailable、送ったあとの通信の失敗・タイムアウト・5xx は WriteResultUnknown。
        /// リダイレクト (3xx) には従わずエラーにする。
        /// </summary>
        async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> createRequest, bool isRead, string? headerAccessKey, CancellationToken cancellationToken = default)
        {
            for (var attempt = 1; ; attempt++)
            {
                HttpResponseMessage response;
                using (var request = createRequest())
                {
                    if (headerAccessKey != null) request.Headers.TryAddWithoutValidation(AccessKeyHeader, headerAccessKey);
                    if (!string.IsNullOrEmpty(Settings.BasicUser))
                        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes(Settings.BasicUser + ":" + Settings.BasicPassword)));
                    await _gate.WaitAsync(cancellationToken);
                    try
                    {
                        response = await _http.SendAsync(request, cancellationToken);
                    }
                    catch (Exception e) when (!cancellationToken.IsCancellationRequested && (e is HttpRequestException || e is TaskCanceledException || e is IOException))
                    {
                        if (!isRead)
                            throw new DeskNetsException("The request was sent to desknet's NEO but no response was received. Whether it was processed is unknown. Check the record in desknet's NEO before retrying.", DeskNetsErrorKind.WriteResultUnknown, e);
                        if (attempt < MaxAttempts)
                        {
                            await Delay(GetBackoff(attempt));
                            continue;
                        }
                        //例外のメッセージにはホスト名が入ることがあるので、詳細は InnerException だけに残す
                        throw new DeskNetsException("Could not reach desknet's NEO (network error or timeout).", DeskNetsErrorKind.ServiceUnavailable, e);
                    }
                    finally
                    {
                        _gate.Release();
                    }
                }

                var status = (int)response.StatusCode;
                if (response.IsSuccessStatusCode) return response;

                using (response)
                {
                    if (300 <= status && status < 400)
                        throw new DeskNetsException($"desknet's NEO: the server returned a redirect (HTTP {status}). Redirects are not followed and the request was not processed. Check that Url is the login URL of desknet's NEO.",
                            DeskNetsErrorKind.InvalidRequest, response.StatusCode, string.Empty, string.Empty, string.Empty);
                    var isTemporary = response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout;
                    if (isRead && isTemporary && attempt < MaxAttempts)
                    {
                        await Delay(response.StatusCode == HttpStatusCode.TooManyRequests ? TooManyRequestsWait : GetBackoff(attempt));
                        continue;
                    }
                    var kind = response.StatusCode switch
                    {
                        HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => DeskNetsErrorKind.Authentication,
                        HttpStatusCode.NotFound => DeskNetsErrorKind.NotFound,
                        HttpStatusCode.TooManyRequests => DeskNetsErrorKind.ServiceUnavailable,
                        _ when 500 <= status => isRead ? DeskNetsErrorKind.ServiceUnavailable : DeskNetsErrorKind.WriteResultUnknown,
                        _ when 400 <= status => DeskNetsErrorKind.InvalidRequest,
                        _ => DeskNetsErrorKind.Unknown,
                    };
                    var message = $"desknet's NEO returned HTTP {status}.";
                    if (kind == DeskNetsErrorKind.WriteResultUnknown) message += " Whether the write was processed is unknown. Check the record in desknet's NEO before retrying.";
                    else if (!isRead && response.StatusCode == HttpStatusCode.TooManyRequests) message += " The write was not processed (too many requests). Try again later.";
                    throw new DeskNetsException(message, kind, response.StatusCode, string.Empty, string.Empty, string.Empty);
                }
            }
        }

        static TimeSpan GetBackoff(int attempt) => TimeSpan.FromSeconds(Math.Pow(2, attempt - 1)) + TimeSpan.FromMilliseconds(Random.Shared.Next(0, 250));
    }

    /// <summary>絞り込み条件 (filter.item) の 1 つ。Value が null なら value を書かない (is_null / is_not_null)。</summary>
    internal sealed record FilterItem(string FieldId, string Operator, string? Value);
}
