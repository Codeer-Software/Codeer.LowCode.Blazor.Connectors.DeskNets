using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace DeskNets.Mock
{
    /// <summary>
    /// desknet's NEO / AppSuite の API のモック (状態を持つ本体)。アプリ・部品・データ・利用者・組織・アクセスキーをメモリに持つ。
    /// HTTP に結び付けるのは <see cref="MockDeskNetsEndpoints.MapMockDeskNets"/>。テストごとに作り直せる。
    /// </summary>
    public sealed partial class MockDeskNets
    {
        /// <summary>API のパスのディレクトリ (この下の {モジュール名}.cgi に応える)。</summary>
        public const string BasePath = "/cgi-bin/dneo";

        readonly object _lock = new();
        readonly SemaphoreSlim _queue = new(1, 1);
        readonly string _sourceJson;
        readonly List<MockApp> _apps = new();
        readonly List<MockRecordedRequest> _requests = new();
        readonly List<Fault> _faults = new();
        readonly Dictionary<string, IssuedKey> _issuedKeys = new(StringComparer.Ordinal);
        long _nextAttachmentId = 1;
        long _nextRowId = 1;
        int _waiting;
        long _blockedUntil;

        sealed record IssuedKey(long UserId, DateTime ExpiresAt);

        MockDeskNets(string sourceJson) => _sourceJson = sourceJson;

        /// <summary>設定。書き換えてよい (<see cref="Reset"/> でデータのファイルの値に戻る)。</summary>
        public MockSettings Settings { get; set; } = new();

        /// <summary>アプリ (ID の順)。</summary>
        public IReadOnlyList<MockApp> Apps
        {
            get
            {
                lock (_lock) return _apps.ToList();
            }
        }

        /// <summary>利用者。足す・書き換えてよい。</summary>
        public List<MockUser> Users { get; } = new();

        /// <summary>組織。</summary>
        public List<MockGroup> Groups { get; } = new();

        /// <summary>アプリケーションラベル。</summary>
        public List<MockLabel> Labels { get; } = new();

        /// <summary>モックの時計 (登録日時・更新日時・相対の日付の条件・ログインのキーの期限)。既定は今の時刻 (このマシンの現地時刻)。</summary>
        public Func<DateTime> Clock { get; set; } = () => DateTime.Now;

        /// <summary>時計を止めて、いつも time を返すようにする。</summary>
        public void SetTime(DateTime time) => Clock = () => time;

        /// <summary>時計を span だけ進める。</summary>
        public void AdvanceTime(TimeSpan span)
        {
            var clock = Clock;
            Clock = () => clock() + span;
        }

        DateTime Now
        {
            get
            {
                var now = Clock();
                return new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second, DateTimeKind.Unspecified);
            }
        }

        // ---------------------------------------------------------------- 作る

        static readonly JsonDocumentOptions DocumentOptions = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

        internal static readonly JsonSerializerOptions WriteOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        static readonly JsonSerializerOptions SettingsOptions = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = true,
        };

        /// <summary>mock-data.json の形の文字から作る。誤りがあれば InvalidDataException (どこが違うかを含む)。</summary>
        public static MockDeskNets FromJson(string json)
        {
            var mock = new MockDeskNets(json);
            mock.Load();
            return mock;
        }

        /// <summary>mock-data.json の形のファイルから作る。</summary>
        public static MockDeskNets FromFile(string path) => FromJson(File.ReadAllText(path));

        /// <summary>mock-data.json の形のオブジェクト (匿名型・JsonObject など) から作る。</summary>
        public static MockDeskNets FromObject(object data) => FromJson(data is JsonNode n ? n.ToJsonString(WriteOptions) : JsonSerializer.Serialize(data, WriteOptions));

        /// <summary>
        /// 全部を作ったときの状態に戻す (データのファイルの内容に戻し、ログインで発行したキー・要求の記録・仕込んだ障害・設定の変更・時計を捨てる)。
        /// テストの口で足したアプリ・データも消える。
        /// </summary>
        public void Reset()
        {
            lock (_lock)
            {
                _apps.Clear();
                Users.Clear();
                Groups.Clear();
                Labels.Clear();
                _requests.Clear();
                _faults.Clear();
                _issuedKeys.Clear();
                _expressions.Clear();
                _nextAttachmentId = 1;
                _nextRowId = 1;
                Interlocked.Exchange(ref _blockedUntil, 0);
                Clock = () => DateTime.Now;
                Load();
            }
        }

        void Load()
        {
            JsonNode? root;
            try
            {
                root = JsonNode.Parse(_sourceJson, documentOptions: DocumentOptions);
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"モックのデータが JSON として読めません: {e.Message}", e);
            }
            if (root is not JsonObject data) throw new InvalidDataException("モックのデータは JSON のオブジェクトにしてください。");
            foreach (var (key, _) in data)
            {
                if (key is not ("settings" or "systemFields" or "groups" or "users" or "labels" or "apps")) throw new InvalidDataException($"モックのデータに知らない項目 '{key}' があります。");
            }
            Settings = ParseSettings(data["settings"]);
            var systemDefaults = ParseSystemFields(data["systemFields"], DefaultSystemFields, "systemFields");

            foreach (var (node, i) in Items(data["groups"], "groups"))
            {
                var o = Obj(node, $"groups[{i}]");
                Known(o, $"groups[{i}]", "id", "name", "parentId");
                Groups.Add(new MockGroup { Id = Long(o, "id", $"groups[{i}]"), Name = Str(o, "name", $"groups[{i}]"), ParentId = OptLong(o, "parentId", $"groups[{i}]") ?? 0 });
            }
            Unique(Groups.Select(e => e.Id), "groups の id");
            foreach (var (node, i) in Items(data["labels"], "labels"))
            {
                var o = Obj(node, $"labels[{i}]");
                Known(o, $"labels[{i}]", "id", "name", "color", "parentId");
                var color = OptStr(o, "color") ?? "blue";
                if (color is not ("blue" or "green" or "yellow" or "pink" or "red" or "gray")) throw new InvalidDataException($"labels[{i}].color は blue / green / yellow / pink / red / gray のどれかにしてください。");
                Labels.Add(new MockLabel { Id = Long(o, "id", $"labels[{i}]"), Name = Str(o, "name", $"labels[{i}]"), Color = color, ParentId = OptLong(o, "parentId", $"labels[{i}]") });
            }
            Unique(Labels.Select(e => e.Id), "labels の id");

            var appJsons = new List<(MockApp App, JsonObject Json, string Path)>();
            foreach (var (node, i) in Items(data["apps"], "apps"))
            {
                var path = $"apps[{i}]";
                var o = Obj(node, path);
                var app = ParseApp(o, path, systemDefaults);
                if (_apps.Any(e => e.Id == app.Id)) throw new InvalidDataException($"{path}: アプリ ID {app.Id} が重なっています。");
                if (app.Alias.Length > 0 && _apps.Any(e => e.Alias == app.Alias)) throw new InvalidDataException($"{path}: アプリケーション識別子 '{app.Alias}' が重なっています。");
                _apps.Add(app);
                appJsons.Add((app, o, path));
            }
            _apps.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var (app, _, path) in appJsons) BindApp(app, path);

            //利用者はアプリの後 (権限をアプリ・部品のキーで書くため)
            foreach (var (node, i) in Items(data["users"], "users")) Users.Add(ParseUser(node, $"users[{i}]"));
            Unique(Users.Select(e => e.Id), "users の id");
            if (Users.Select(e => e.LoginId).Distinct(StringComparer.Ordinal).Count() != Users.Count) throw new InvalidDataException("users の loginId が重なっています。");
            var keys = Users.SelectMany(e => e.AccessKeys).ToList();
            if (keys.Distinct(StringComparer.Ordinal).Count() != keys.Count) throw new InvalidDataException("users の accessKeys が重なっています。");

            foreach (var (app, o, path) in appJsons)
            {
                foreach (var (node, i) in Items(o["records"], path + ".records"))
                {
                    try
                    {
                        AddRecordCore(app, Obj(node, $"{path}.records[{i}]"), null);
                    }
                    catch (Exception e) when (e is MockDeskNetsException or FormatException or InvalidOperationException)
                    {
                        throw new InvalidDataException($"{path}.records[{i}]: {e.Message}", e);
                    }
                }
            }
        }

        static MockSettings ParseSettings(JsonNode? node)
        {
            if (node == null) return new MockSettings();
            try
            {
                return node.Deserialize<MockSettings>(SettingsOptions) ?? new MockSettings();
            }
            catch (JsonException e)
            {
                throw new InvalidDataException($"settings が読めません: {e.Message}", e);
            }
        }

        /// <summary>設定を JSON で (<c>/mock/settings</c> 用)。</summary>
        public string GetSettingsJson()
        {
            lock (_lock) return JsonSerializer.Serialize(Settings, SettingsOptions);
        }

        /// <summary>設定の一部を JSON で書き換える (書いた項目だけ)。知らない項目・型の違いは InvalidDataException。</summary>
        public void UpdateSettings(string json)
        {
            lock (_lock)
            {
                var current = JsonSerializer.SerializeToNode(Settings, SettingsOptions)!.AsObject();
                JsonObject patch;
                try
                {
                    patch = JsonNode.Parse(json, documentOptions: DocumentOptions) as JsonObject ?? throw new InvalidDataException("設定は JSON のオブジェクトにしてください。");
                }
                catch (JsonException e)
                {
                    throw new InvalidDataException($"設定が JSON として読めません: {e.Message}", e);
                }
                foreach (var (key, value) in patch)
                {
                    var name = current.Select(e => e.Key).FirstOrDefault(e => string.Equals(e, key, StringComparison.OrdinalIgnoreCase)) ?? throw new InvalidDataException($"知らない設定 '{key}' です。");
                    current[name] = value?.DeepClone();
                }
                Settings = ParseSettings(current);
            }
        }

        // ---------------------------------------------------------------- システムの部品

        sealed record SystemFieldSpec(long Id, string Name, string Alias);

        static readonly IReadOnlyDictionary<MockSystemRole, SystemFieldSpec> DefaultSystemFields = new Dictionary<MockSystemRole, SystemFieldSpec>
        {
            [MockSystemRole.DataId] = new(1, "ID", "id"),
            [MockSystemRole.CreatedAt] = new(2, "登録日時", "created_at"),
            [MockSystemRole.UpdatedAt] = new(3, "更新日時", "updated_at"),
            [MockSystemRole.CreatedBy] = new(4, "登録者", "created_by"),
            [MockSystemRole.UpdatedBy] = new(5, "更新者", "updated_by"),
            //表部品の行のデータ ID の名前と識別子は公式の仕様 (データ変更 API) にある。ID は表ごとに振る (0 = 自動)
            [MockSystemRole.RowId] = new(0, "表部品のデータID", "data_id"),
        };

        static readonly (string Key, MockSystemRole Role)[] SystemFieldKeys =
        {
            ("dataId", MockSystemRole.DataId), ("createdAt", MockSystemRole.CreatedAt), ("updatedAt", MockSystemRole.UpdatedAt),
            ("createdBy", MockSystemRole.CreatedBy), ("updatedBy", MockSystemRole.UpdatedBy), ("rowId", MockSystemRole.RowId),
        };

        static IReadOnlyDictionary<MockSystemRole, SystemFieldSpec> ParseSystemFields(JsonNode? node, IReadOnlyDictionary<MockSystemRole, SystemFieldSpec> defaults, string path)
        {
            var result = defaults.ToDictionary(e => e.Key, e => e.Value);
            if (node == null) return result;
            var o = Obj(node, path);
            foreach (var (key, value) in o)
            {
                var role = SystemFieldKeys.FirstOrDefault(e => e.Key == key).Role;
                if (role == MockSystemRole.None) throw new InvalidDataException($"{path}: 知らない項目 '{key}' があります (dataId / createdAt / updatedAt / createdBy / updatedBy / rowId)。");
                var f = Obj(value, $"{path}.{key}");
                Known(f, $"{path}.{key}", "id", "name", "alias");
                var d = result[role];
                result[role] = new SystemFieldSpec(OptLong(f, "id", $"{path}.{key}") ?? d.Id, OptStr(f, "name") ?? d.Name, OptStr(f, "alias") ?? d.Alias);
            }
            return result;
        }

        static string SystemType(MockSystemRole role) => role switch
        {
            MockSystemRole.DataId or MockSystemRole.RowId => MockFieldTypes.Id,
            MockSystemRole.CreatedAt or MockSystemRole.UpdatedAt => MockFieldTypes.DateTime,
            _ => MockFieldTypes.User,
        };

        // ---------------------------------------------------------------- アプリ・部品の定義

        MockApp ParseApp(JsonObject o, string path, IReadOnlyDictionary<MockSystemRole, SystemFieldSpec> systemDefaults)
        {
            Known(o, path, "id", "alias", "name", "useFieldAlias", "appStatus", "overview", "labels", "owner", "keywordFields", "systemFields", "fields", "records");
            var app = new MockApp
            {
                Id = Long(o, "id", path),
                Alias = OptStr(o, "alias") ?? string.Empty,
                Name = Str(o, "name", path),
                UseFieldAlias = OptBool(o, "useFieldAlias", path) ?? false,
                AppStatus = OptStr(o, "appStatus") ?? "running",
                Overview = OptStr(o, "overview") ?? string.Empty,
                OwnerId = OptLong(o, "owner", path),
            };
            if (app.AppStatus is not ("running" or "maintenance" or "stopped")) throw new InvalidDataException($"{path}.appStatus は running / maintenance / stopped のどれかにしてください。");
            foreach (var (n, i) in Items(o["labels"], path + ".labels"))
            {
                var id = AsLong(n) ?? throw new InvalidDataException($"{path}.labels[{i}] はラベルの ID (数値) にしてください。");
                if (!Labels.Any(e => e.Id == id)) throw new InvalidDataException($"{path}.labels[{i}]: ラベル {id} がありません。");
                app.Labels.Add(id);
            }
            foreach (var (n, i) in Items(o["keywordFields"], path + ".keywordFields")) app.KeywordFields.Add(AsString(n) ?? throw new InvalidDataException($"{path}.keywordFields[{i}] は文字にしてください。"));

            var system = ParseSystemFields(o["systemFields"], systemDefaults, path + ".systemFields");
            foreach (var role in new[] { MockSystemRole.DataId, MockSystemRole.CreatedAt, MockSystemRole.UpdatedAt, MockSystemRole.CreatedBy, MockSystemRole.UpdatedBy })
            {
                var spec = system[role];
                app.Fields.Add(new MockField { Id = spec.Id, Name = spec.Name, Alias = spec.Alias, Type = SystemType(role), Role = role, ReadOnly = true });
            }
            if (o["fields"] is not JsonArray fields) throw new InvalidDataException($"{path}.fields (配列) が要ります。");
            for (var i = 0; i < fields.Count; i++) app.Fields.Add(ParseField(fields[i], false, $"{path}.fields[{i}]", system[MockSystemRole.RowId]));
            AssignFieldIds(app);
            return app;
        }

        static MockField ParseField(JsonNode? node, bool inTable, string path, SystemFieldSpec rowId)
        {
            var o = Obj(node, path);
            Known(o, path, "id", "name", "alias", "type", "required", "readonly", "options", "allowOther", "timeUnit", "expression", "resultType", "ref", "relList", "broken", "fields");
            var field = new MockField
            {
                Id = OptLong(o, "id", path) ?? 0,
                Name = Str(o, "name", path),
                Alias = OptStr(o, "alias") ?? string.Empty,
                Required = OptBool(o, "required", path) ?? false,
                ReadOnly = OptBool(o, "readonly", path) ?? false,
                AllowOther = OptBool(o, "allowOther", path) ?? false,
                Expression = OptStr(o, "expression"),
                ResultType = OptStr(o, "resultType") ?? "number",
                Broken = OptBool(o, "broken", path) ?? false,
            };
            foreach (var (n, i) in Items(o["options"], path + ".options")) field.Options.Add(AsString(n) ?? throw new InvalidDataException($"{path}.options[{i}] は文字にしてください。"));
            if (o["ref"] != null)
            {
                if (inTable) throw new InvalidDataException($"{path}: モックは表部品の中の参照部品を扱いません。");
                if (o["type"] != null) throw new InvalidDataException($"{path}: 参照部品 (ref) の種類は参照先の部品で決まるので type を書かないでください。");
                field.Reference = ParseReference(o["ref"], path + ".ref", false);
                field.Type = MockFieldTypes.RelField;
                field.ReadOnly = true;
                return field;
            }
            if (field.Broken) throw new InvalidDataException($"{path}: broken は参照部品 (ref) にだけ書けます。");
            field.Type = Str(o, "type", path);
            if (!MockFieldTypes.DefinableTypes.Contains(field.Type)) throw new InvalidDataException($"{path}: 知らない種類 '{field.Type}' です。");
            if (inTable && !MockFieldTypes.ChildTypes.Contains(field.Type)) throw new InvalidDataException($"{path}: {field.Type} は表部品の中に置けません。");
            if (MockFieldTypes.HasOptions(field.Type) != field.Options.Count > 0)
                throw new InvalidDataException(MockFieldTypes.HasOptions(field.Type) ? $"{path}: {field.Type} には options が要ります。" : $"{path}: {field.Type} に options は書けません。");
            if (field.AllowOther && !MockFieldTypes.HasAllowOther(field.Type)) throw new InvalidDataException($"{path}: allowOther はチェックボックス・ラジオボタンだけです。");
            if (o["timeUnit"] != null)
            {
                if (!MockFieldTypes.HasTimeUnit(field.Type)) throw new InvalidDataException($"{path}: timeUnit は時刻・日時だけです。");
                field.TimeUnit = (int)Long(o, "timeUnit", path);
            }
            if ((field.Type == MockFieldTypes.Expression) != (field.Expression != null))
                throw new InvalidDataException(field.Type == MockFieldTypes.Expression ? $"{path}: 自動計算には expression が要ります。" : $"{path}: expression は自動計算だけです。");
            if (field.ResultType is not ("number" or "textbox" or "date" or "datetime" or "interval")) throw new InvalidDataException($"{path}.resultType は number / textbox / date / datetime / interval のどれかにしてください。");
            if (field.Type == MockFieldTypes.RelList) field.RelList = ParseReference(o["relList"], path + ".relList", true);
            else if (o["relList"] != null) throw new InvalidDataException($"{path}: relList は参照データ一覧 (rel_list) だけです。");
            if (field.Type == MockFieldTypes.InputList)
            {
                if (o["fields"] is not JsonArray children || children.Count == 0) throw new InvalidDataException($"{path}: 表部品には fields (配列) が要ります。");
                field.Children.Add(new MockField { Id = rowId.Id, Name = rowId.Name, Alias = rowId.Alias, Type = MockFieldTypes.Id, Role = MockSystemRole.RowId, ReadOnly = true, Parent = field });
                for (var i = 0; i < children.Count; i++)
                {
                    var child = ParseField(children[i], true, $"{path}.fields[{i}]", rowId);
                    child.Parent = field;
                    field.Children.Add(child);
                }
            }
            else if (o["fields"] != null) throw new InvalidDataException($"{path}: fields は表部品だけです。");
            return field;
        }

        static MockReference ParseReference(JsonNode? node, string path, bool list)
        {
            var o = Obj(node, path);
            Known(o, path, list ? new[] { "key", "app", "match", "fields" } : new[] { "key", "app", "match", "field" });
            var r = new MockReference { Key = Str(o, "key", path), App = AsString(o["app"]) ?? AsLong(o["app"])?.ToString(CultureInfo.InvariantCulture) ?? throw new InvalidDataException($"{path}.app (アプリ ID か @識別子) が要ります。"), Match = OptStr(o, "match") };
            if (list)
            {
                foreach (var (n, i) in Items(o["fields"], path + ".fields")) r.Fields.Add(AsString(n) ?? throw new InvalidDataException($"{path}.fields[{i}] は文字にしてください。"));
                if (r.Fields.Count == 0) throw new InvalidDataException($"{path}.fields (参照先の部品の配列) が要ります。");
            }
            else r.Field = Str(o, "field", path);
            return r;
        }

        void AssignFieldIds(MockApp app)
        {
            var all = app.AllFields().ToList();
            var next = Math.Max(100, all.Count == 0 ? 0 : all.Max(e => e.Id)) + 1;
            foreach (var f in all.Where(e => e.Id == 0)) f.Id = next++;
            var duplicate = all.GroupBy(e => e.Id).FirstOrDefault(e => e.Count() > 1);
            if (duplicate != null) throw new InvalidDataException($"アプリ {app.Id}: 部品 ID {duplicate.Key} が重なっています。");
        }

        //参照・自動計算を結び付け、名前・識別子の重なりを確かめる
        void BindApp(MockApp app, string path)
        {
            CheckKeys(app, app.Fields, path);
            foreach (var table in app.Fields.Where(e => e.Type == MockFieldTypes.InputList)) CheckKeys(app, table.Children, $"{path} の表部品 {table.Name}");
            foreach (var field in app.Fields)
            {
                if (field.Reference is { } r)
                {
                    r.TargetApp = ResolveAppForData(r.App) ?? throw new InvalidDataException($"{path} の {field.Name}: 参照先のアプリ {r.App} がありません。");
                    r.KeyField = app.FindByNameOrAlias(app.Fields, r.Key) ?? throw new InvalidDataException($"{path} の {field.Name}: キーの部品 '{r.Key}' がありません。");
                    r.MatchField = r.Match == null ? r.TargetApp.IdField : r.TargetApp.FindByNameOrAlias(r.TargetApp.Fields, r.Match) ?? throw new InvalidDataException($"{path} の {field.Name}: 参照先の部品 '{r.Match}' がありません。");
                    if (!field.Broken)
                    {
                        r.TargetField = r.TargetApp.FindByNameOrAlias(r.TargetApp.Fields, r.Field!) ?? throw new InvalidDataException($"{path} の {field.Name}: 参照先の部品 '{r.Field}' がありません。");
                        if (r.TargetField.Type is MockFieldTypes.InputList or MockFieldTypes.RelList || r.TargetField.IsRef) throw new InvalidDataException($"{path} の {field.Name}: 表部品・参照データ一覧・参照部品は参照できません。");
                        field.Type = r.TargetField.Type;
                        //AddField のたびにここを通るので、足すのでなく入れ直す
                        field.Options.Clear();
                        field.Options.AddRange(r.TargetField.Options);
                        field.AllowOther = r.TargetField.AllowOther;
                        field.TimeUnit = r.TargetField.TimeUnit;
                    }
                }
                if (field.RelList is { } l)
                {
                    l.TargetApp = ResolveAppForData(l.App) ?? throw new InvalidDataException($"{path} の {field.Name}: 参照先のアプリ {l.App} がありません。");
                    l.KeyField = app.FindByNameOrAlias(app.Fields, l.Key) ?? throw new InvalidDataException($"{path} の {field.Name}: キーの部品 '{l.Key}' がありません。");
                    l.MatchField = l.Match == null ? l.TargetApp.IdField : l.TargetApp.FindByNameOrAlias(l.TargetApp.Fields, l.Match) ?? throw new InvalidDataException($"{path} の {field.Name}: 参照先の部品 '{l.Match}' がありません。");
                    //結び直すたびに入れ直す (AddField などでアプリを結び直すと重なる)
                    l.TargetFields.Clear();
                    foreach (var key in l.Fields)
                    {
                        var target = l.TargetApp.FindByNameOrAlias(l.TargetApp.Fields, key) ?? throw new InvalidDataException($"{path} の {field.Name}: 参照先の部品 '{key}' がありません。");
                        if (target.Type is MockFieldTypes.InputList or MockFieldTypes.RelList) throw new InvalidDataException($"{path} の {field.Name}: 表部品・参照データ一覧は一覧に出せません。");
                        l.TargetFields.Add(target);
                    }
                }
            }
            foreach (var field in app.AllFields().Where(e => e.Expression != null))
            {
                var scope = field.Parent == null ? app.Fields : field.Parent.Children;
                try
                {
                    var expression = MockExpression.Parse(field.Expression!);
                    expression.Bind(app, scope, field);
                    _expressions[field] = expression;
                }
                catch (FormatException e)
                {
                    throw new InvalidDataException($"{path} の {field.Name}: {e.Message}", e);
                }
            }
        }

        readonly Dictionary<MockField, MockExpression> _expressions = new(ReferenceEqualityComparer.Instance);

        static void CheckKeys(MockApp app, IReadOnlyList<MockField> fields, string path)
        {
            var name = fields.GroupBy(e => e.Name).FirstOrDefault(e => e.Count() > 1);
            if (name != null) throw new InvalidDataException($"{path}: 部品名 '{name.Key}' が重なっています。");
            var alias = fields.Where(e => e.Alias.Length > 0).GroupBy(e => e.Alias).FirstOrDefault(e => e.Count() > 1);
            if (alias != null) throw new InvalidDataException($"{path}: 部品識別子 '{alias.Key}' が重なっています。");
            foreach (var f in fields.Where(e => e.Name.Contains("}}") || e.Alias.Contains("}}") || e.Name.Contains('#') || e.Alias.Contains('#')))
                throw new InvalidDataException($"{path}: 部品 '{f.Name}' の名前か識別子に '}}}}' か '#' があります (モックはパラメーター名を読めなくなるので扱いません)。");
            if (fields.Any(e => app.KeyOf(e) == "revision")) throw new InvalidDataException($"{path}: キーが 'revision' の部品は置けません。");
        }

        MockApp? ResolveAppForData(string text)
        {
            if (text.StartsWith('@')) return _apps.FirstOrDefault(e => e.Alias.Length > 0 && e.Alias == text[1..]);
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? _apps.FirstOrDefault(e => e.Id == id) : null;
        }

        // ---------------------------------------------------------------- 利用者

        MockUser ParseUser(JsonNode? node, string path)
        {
            var o = Obj(node, path);
            Known(o, path, "id", "loginId", "password", "name", "kana", "groups", "defaultGroupId", "accessKeys", "permissions", "fieldPermissions", "favorites", "personalGroups");
            var user = new MockUser
            {
                Id = Long(o, "id", path),
                LoginId = Str(o, "loginId", path),
                Password = Str(o, "password", path),
                Name = Str(o, "name", path),
                Kana = OptStr(o, "kana") ?? string.Empty,
            };
            foreach (var (n, i) in Items(o["groups"], path + ".groups"))
            {
                var id = AsLong(n) ?? throw new InvalidDataException($"{path}.groups[{i}] は組織の ID (数値) にしてください。");
                if (!Groups.Any(e => e.Id == id)) throw new InvalidDataException($"{path}.groups[{i}]: 組織 {id} がありません。");
                user.Groups.Add(id);
            }
            user.DefaultGroupId = OptLong(o, "defaultGroupId", path) ?? user.Groups.FirstOrDefault();
            if (user.DefaultGroupId != 0 && !user.Groups.Contains(user.DefaultGroupId)) throw new InvalidDataException($"{path}.defaultGroupId は groups のどれかにしてください。");
            foreach (var (n, i) in Items(o["accessKeys"], path + ".accessKeys")) user.AccessKeys.Add(AsString(n) is { Length: > 0 } s ? s : throw new InvalidDataException($"{path}.accessKeys[{i}] は空でない文字にしてください。"));
            if (o["permissions"] != null)
            {
                user.Permissions = new Dictionary<long, MockPermission>();
                foreach (var (key, value) in Obj(o["permissions"], path + ".permissions"))
                {
                    var app = ResolveAppForData(key) ?? throw new InvalidDataException($"{path}.permissions: アプリ '{key}' がありません。");
                    var permission = MockPermission.None;
                    foreach (var (n, i) in Items(value, $"{path}.permissions.{key}"))
                    {
                        permission |= AsString(n) switch
                        {
                            "read" => MockPermission.Read,
                            "write" => MockPermission.Write,
                            "delete" => MockPermission.Delete,
                            var other => throw new InvalidDataException($"{path}.permissions.{key}[{i}]: 知らない権限 '{other}' (read / write / delete)。"),
                        };
                    }
                    user.Permissions[app.Id] = permission;
                }
            }
            if (o["fieldPermissions"] != null)
            {
                foreach (var (key, value) in Obj(o["fieldPermissions"], path + ".fieldPermissions"))
                {
                    var app = ResolveAppForData(key) ?? throw new InvalidDataException($"{path}.fieldPermissions: アプリ '{key}' がありません。");
                    var map = new Dictionary<long, MockFieldPermission>();
                    foreach (var (fieldKey, p) in Obj(value, $"{path}.fieldPermissions.{key}"))
                    {
                        var field = app.FindByNameOrAlias(app.AllFields().ToList(), fieldKey) ?? throw new InvalidDataException($"{path}.fieldPermissions.{key}: 部品 '{fieldKey}' がありません。");
                        map[field.Id] = AsString(p) switch
                        {
                            "read" => MockFieldPermission.Read,
                            "none" => MockFieldPermission.None,
                            _ => throw new InvalidDataException($"{path}.fieldPermissions.{key}.{fieldKey} は read か none にしてください。"),
                        };
                    }
                    user.FieldPermissions[app.Id] = map;
                }
            }
            foreach (var (n, i) in Items(o["favorites"], path + ".favorites"))
                user.Favorites.Add((ResolveAppForData(AsString(n) ?? AsLong(n)?.ToString(CultureInfo.InvariantCulture) ?? "") ?? throw new InvalidDataException($"{path}.favorites[{i}]: アプリがありません。")).Id);
            foreach (var (n, i) in Items(o["personalGroups"], path + ".personalGroups"))
            {
                var g = Obj(n, $"{path}.personalGroups[{i}]");
                Known(g, $"{path}.personalGroups[{i}]", "id", "name", "members");
                var group = new MockPersonalGroup { Id = Long(g, "id", $"{path}.personalGroups[{i}]"), Name = Str(g, "name", $"{path}.personalGroups[{i}]") };
                foreach (var (m, j) in Items(g["members"], $"{path}.personalGroups[{i}].members")) group.Members.Add(AsLong(m) ?? throw new InvalidDataException($"{path}.personalGroups[{i}].members[{j}] はユーザーの ID にしてください。"));
                user.PersonalGroups.Add(group);
            }
            return user;
        }

        // ---------------------------------------------------------------- テスト用の口: アプリ・部品・利用者

        /// <summary>アプリを ID か "@識別子" で。無ければ ArgumentException。</summary>
        public MockApp GetApp(string app)
        {
            lock (_lock) return ResolveAppForData(app) ?? throw new ArgumentException($"アプリ {app} がありません。", nameof(app));
        }

        public MockApp GetApp(long appId) => GetApp(appId.ToString(CultureInfo.InvariantCulture));

        /// <summary>アプリを足す。definition は mock-data.json の apps の 1 つと同じ形 (records も可)。足せなければ InvalidDataException。</summary>
        public MockApp AddApp(object definition)
        {
            var o = ToObject(definition);
            lock (_lock)
            {
                var app = ParseApp(o, "app", DefaultSystemFields);
                if (_apps.Any(e => e.Id == app.Id)) throw new InvalidDataException($"アプリ ID {app.Id} は既にあります。");
                if (app.Alias.Length > 0 && _apps.Any(e => e.Alias == app.Alias)) throw new InvalidDataException($"アプリケーション識別子 '{app.Alias}' は既にあります。");
                _apps.Add(app);
                try
                {
                    BindApp(app, "app");
                    foreach (var (node, i) in Items(o["records"], "app.records")) AddRecordCore(app, Obj(node, $"app.records[{i}]"), null);
                }
                catch (Exception e) when (e is MockDeskNetsException or FormatException or InvalidOperationException)
                {
                    _apps.Remove(app);
                    throw new InvalidDataException(e.Message, e);
                }
                catch
                {
                    _apps.Remove(app);
                    throw;
                }
                _apps.Sort((a, b) => a.Id.CompareTo(b.Id));
                return app;
            }
        }

        /// <summary>
        /// 部品を足す (表の外・最後)。definition は mock-data.json の fields の 1 つと同じ形 (id を省略すると振る)。
        /// 既にあるデータではその部品は空になる。足せなければ InvalidDataException。
        /// </summary>
        public MockField AddField(string app, object definition)
        {
            lock (_lock)
            {
                var target = GetApp(app);
                var field = ParseField(ToObject(definition), false, "field", DefaultSystemFields[MockSystemRole.RowId]);
                target.Fields.Add(field);
                try
                {
                    AssignFieldIds(target);
                    BindApp(target, "field");
                }
                catch
                {
                    target.Fields.Remove(field);
                    throw;
                }
                foreach (var record in target.Records)
                {
                    record.Values[field.Id] = EmptyValue(field);
                }
                return field;
            }
        }

        /// <summary>利用者を足す。definition は mock-data.json の users の 1 つと同じ形。</summary>
        public MockUser AddUser(object definition)
        {
            lock (_lock)
            {
                var user = ParseUser(ToObject(definition), "user");
                if (Users.Any(e => e.Id == user.Id || e.LoginId == user.LoginId)) throw new InvalidDataException($"利用者 {user.Id} / {user.LoginId} は既にあります。");
                Users.Add(user);
                return user;
            }
        }

        /// <summary>login と同じアクセスキーを発行する (期限はログインと同じ)。</summary>
        public string IssueAccessKey(long userId)
        {
            lock (_lock)
            {
                if (!Users.Any(e => e.Id == userId)) throw new ArgumentException($"利用者 {userId} がいません。", nameof(userId));
                return IssueKey(userId);
            }
        }

        string IssueKey(long userId)
        {
            var key = "mock-login-" + Guid.NewGuid().ToString("N");
            //発行されたアクセスキーは 3 日経過後の午前 0 時まで有効 (公式の仕様)
            _issuedKeys[key] = new IssuedKey(userId, Now.Date.AddDays(4));
            return key;
        }

        /// <summary>ログインで発行して、まだ有効なアクセスキー。</summary>
        public IReadOnlyList<string> IssuedAccessKeys
        {
            get
            {
                lock (_lock) return _issuedKeys.Where(e => e.Value.ExpiresAt > Now).Select(e => e.Key).ToList();
            }
        }

        static JsonObject ToObject(object value) => value switch
        {
            JsonObject o => (JsonObject)o.DeepClone(),
            string s => JsonNode.Parse(s, documentOptions: DocumentOptions) as JsonObject ?? throw new ArgumentException("JSON のオブジェクトにしてください。"),
            _ => JsonSerializer.SerializeToNode(value, WriteOptions) as JsonObject ?? throw new ArgumentException("オブジェクトにしてください。"),
        };

        // ---------------------------------------------------------------- テスト用の口: 要求の記録

        /// <summary>受けた要求 (古い順。認証に失敗した要求・障害を仕込んだ要求も含む)。</summary>
        public IReadOnlyList<MockRecordedRequest> Requests
        {
            get
            {
                lock (_lock) return _requests.ToList();
            }
        }

        public void ClearRequests()
        {
            lock (_lock) _requests.Clear();
        }

        /// <summary>要求の記録を JSON で (<c>/mock/requests</c> 用)。</summary>
        public string GetRequestsJson()
        {
            var array = new JsonArray();
            foreach (var r in Requests)
            {
                var parameters = new JsonArray();
                foreach (var (key, value) in r.Parameters) parameters.Add(new JsonObject { ["name"] = key, ["value"] = value });
                var files = new JsonArray();
                foreach (var (key, value) in r.Files) files.Add(new JsonObject { ["name"] = key, ["fileName"] = value });
                array.Add(new JsonObject
                {
                    ["method"] = r.Method,
                    ["pathAndQuery"] = r.PathAndQuery,
                    ["module"] = r.Module,
                    ["action"] = r.Action,
                    ["accessKeyIn"] = r.AccessKeyIn,
                    ["basicUser"] = r.BasicUser,
                    ["contentType"] = r.ContentType,
                    ["parameters"] = parameters,
                    ["files"] = files,
                    ["responseStatus"] = r.ResponseStatus,
                    ["errorno"] = r.ErrorNo,
                });
            }
            return array.ToJsonString(new JsonSerializerOptions(WriteOptions) { WriteIndented = true });
        }

        MockRecordedRequest Record(MockRequest request)
        {
            var module = ModuleOf(request.Path) ?? string.Empty;
            var header = Settings.AcceptHeaderKey && !string.IsNullOrEmpty(request.AuthHeader) ? request.AuthHeader : null;
            var parameter = request.Parameters.FirstOrDefault(e => e.Key == "access_key").Value;
            var recorded = new MockRecordedRequest
            {
                Method = request.Method.ToUpperInvariant(),
                Path = request.Path,
                PathAndQuery = request.PathAndQuery,
                Module = module,
                Action = request.Parameters.FirstOrDefault(e => e.Key == "action").Value,
                Parameters = request.Parameters.Select(e => e.Key == "password" ? new KeyValuePair<string, string>(e.Key, "***") : e).ToList(),
                Files = request.Files.Select(e => new KeyValuePair<string, string>(e.Name, e.FileName)).ToList(),
                AccessKey = header ?? (string.IsNullOrEmpty(parameter) ? null : parameter),
                AccessKeyIn = header != null ? "Header" : string.IsNullOrEmpty(parameter) ? null : "Parameter",
                BasicUser = DecodeBasic(request.Authorization)?.User,
                ContentType = request.ContentType,
            };
            lock (_lock) _requests.Add(recorded);
            return recorded;
        }

        /// <summary>パスのファイル名の拡張子より前 (/cgi-bin/dneo/appsr.cgi → appsr)。.cgi / .exe でなければ null。</summary>
        static string? ModuleOf(string path)
        {
            var slash = path.LastIndexOf('/');
            var file = path[(slash + 1)..];
            var dot = file.LastIndexOf('.');
            if (dot <= 0) return null;
            var ext = file[dot..];
            if (!ext.Equals(".cgi", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".exe", StringComparison.OrdinalIgnoreCase)) return null;
            return file[..dot];
        }

        static (string User, string Password)? DecodeBasic(string? header)
        {
            if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                var text = Encoding.UTF8.GetString(Convert.FromBase64String(header[6..].Trim()));
                var colon = text.IndexOf(':');
                return colon < 0 ? null : (text[..colon], text[(colon + 1)..]);
            }
            catch (FormatException)
            {
                return null;
            }
        }

        // ---------------------------------------------------------------- テスト用の口: 障害

        enum FaultTiming { Delay, Before, AfterWrite }

        sealed class Fault
        {
            public FaultTiming Timing { get; init; }
            public Func<MockRecordedRequest, bool>? When { get; init; }
            public int Remaining { get; set; }
            public int Status { get; init; }
            public string? Body { get; init; }
            public bool Disconnect { get; init; }
            public TimeSpan Delay { get; init; }
            public int? ErrorNo { get; init; }
            public string? Message { get; init; }
            public string? ErrMsgAdd { get; init; }
        }

        void AddFault(Fault fault)
        {
            if (fault.Remaining < 1) throw new ArgumentOutOfRangeException("count", "count は 1 以上にしてください。");
            lock (_lock) _faults.Add(fault);
        }

        Fault? TakeFault(FaultTiming timing, MockRecordedRequest request)
        {
            lock (_lock)
            {
                var fault = _faults.FirstOrDefault(e => e.Timing == timing && e.Remaining > 0 && (e.When == null || e.When(request)));
                if (fault == null) return null;
                if (--fault.Remaining == 0) _faults.Remove(fault);
                return fault;
            }
        }

        /// <summary>
        /// 次の count 回の要求 (when を指定すれば、それに合う要求だけ) に、何も実行せずに HTTP status を返す (429・5xx など)。
        /// body を省略すると JSON でない本文 (text/html。Web サーバー・途中の機器が返す形)。
        /// </summary>
        public void FailNext(int status, string? body = null, Func<MockRecordedRequest, bool>? when = null, int count = 1)
            => AddFault(new Fault { Timing = FaultTiming.Before, Status = status, Body = body, When = when, Remaining = count });

        /// <summary>次の count 回の要求に、何も実行せずに status = ng (HTTP 200) を返す。</summary>
        public void NgNext(int errorNo = MockErrorNo.InjectedFault, string message = "モックが注入した失敗です。", string errMsgAdd = "", Func<MockRecordedRequest, bool>? when = null, int count = 1)
            => AddFault(new Fault { Timing = FaultTiming.Before, ErrorNo = errorNo, Message = message, ErrMsgAdd = errMsgAdd, When = when, Remaining = count });

        /// <summary>次の count 回の要求で、何も実行せずに接続を切る (応答なし)。</summary>
        public void DisconnectNext(Func<MockRecordedRequest, bool>? when = null, int count = 1)
            => AddFault(new Fault { Timing = FaultTiming.Before, Disconnect = true, When = when, Remaining = count });

        /// <summary>次の count 回の要求を delay だけ待ってから処理する (タイムアウトの確かめ用。長くすれば「応答が返らない」)。</summary>
        public void DelayNext(TimeSpan delay, Func<MockRecordedRequest, bool>? when = null, int count = 1)
            => AddFault(new Fault { Timing = FaultTiming.Delay, Delay = delay, When = when, Remaining = count });

        /// <summary>次の count 回の書き込み (insert_data / update_data / delete_data のうち成功したもの) を、実行したうえで HTTP status を返す (JSON でない本文)。</summary>
        public void FailAfterWrite(int status = 500, string? body = null, Func<MockRecordedRequest, bool>? when = null, int count = 1)
            => AddFault(new Fault { Timing = FaultTiming.AfterWrite, Status = status, Body = body, When = when, Remaining = count });

        /// <summary>次の count 回の書き込み (成功したもの) を、実行したうえで接続を切る (応答だけ失わせる)。</summary>
        public void DisconnectAfterWrite(Func<MockRecordedRequest, bool>? when = null, int count = 1)
            => AddFault(new Fault { Timing = FaultTiming.AfterWrite, Disconnect = true, When = when, Remaining = count });

        public void ClearFaults()
        {
            lock (_lock) _faults.Clear();
        }

        static MockResponse FaultResponse(Fault fault)
        {
            if (fault.Disconnect) return new MockResponse { Abort = true };
            if (fault.ErrorNo != null) return Ng(fault.ErrorNo.Value, fault.Message ?? string.Empty, fault.ErrMsgAdd ?? string.Empty);
            return new MockResponse
            {
                Status = fault.Status,
                Body = fault.Body ?? $"<html><body>Mock fault (HTTP {fault.Status.ToString(CultureInfo.InvariantCulture)})</body></html>",
                ContentType = fault.Body != null && fault.Body.TrimStart().StartsWith('{') ? "application/json" : "text/html",
            };
        }

        // ---------------------------------------------------------------- 応答

        static MockResponse Json(JsonObject body) => new() { Status = 200, Body = body.ToJsonString(WriteOptions) };

        /// <summary>status = ok の応答 (status を先頭に置く)。</summary>
        static MockResponse Ok(JsonObject? body = null)
        {
            var o = new JsonObject { ["status"] = "ok" };
            if (body != null)
            {
                foreach (var (key, value) in body.ToList())
                {
                    body.Remove(key);
                    o[key] = value;
                }
            }
            return Json(o);
        }

        static MockResponse Ng(int errorNo, string message, string errMsgAdd) => Json(new JsonObject
        {
            ["status"] = "ng",
            ["errorno"] = errorNo,
            ["errormessage"] = message,
            ["errmsgadd"] = errMsgAdd,
        });

        // ---------------------------------------------------------------- 要求の処理

        /// <summary>要求を 1 つ処理する (記録 → 遅延 → 実行しない障害 → Basic 認証 → 順の処理 (429) → 認証 → 処理 → 書いたあとの障害)。</summary>
        public async Task<MockResponse> HandleAsync(MockRequest request, CancellationToken cancellationToken = default)
        {
            var recorded = Record(request);
            var response = await HandleCoreAsync(request, recorded, cancellationToken);
            recorded.ResponseStatus = response.Abort ? 0 : response.Status;
            if (response.Body != null && response.Body.Contains("\"status\":\"ng\"", StringComparison.Ordinal))
            {
                try
                {
                    recorded.ErrorNo = JsonNode.Parse(response.Body)?["errorno"]?.GetValue<int>();
                }
                catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException)
                {
                }
            }
            return response;
        }

        async Task<MockResponse> HandleCoreAsync(MockRequest request, MockRecordedRequest recorded, CancellationToken cancellationToken)
        {
            var delay = TakeFault(FaultTiming.Delay, recorded);
            if (delay != null) await Task.Delay(delay.Delay, cancellationToken);
            var before = TakeFault(FaultTiming.Before, recorded);
            if (before != null) return FaultResponse(before);

            var settings = Settings;
            if (settings.BasicAuthUser != null)
            {
                var basic = DecodeBasic(request.Authorization);
                if (basic == null || basic.Value.User != settings.BasicAuthUser || basic.Value.Password != (settings.BasicAuthPassword ?? string.Empty))
                {
                    var unauthorized = new MockResponse { Status = 401, Body = "<html><body>401 Authorization Required</body></html>", ContentType = "text/html" };
                    unauthorized.Headers["WWW-Authenticate"] = "Basic realm=\"desknet's NEO mock\"";
                    return unauthorized;
                }
            }
            if (ModuleOf(request.Path) == null) return new MockResponse { Status = 404, Body = "<html><body>404 Not Found</body></html>", ContentType = "text/html" };

            MockResponse response;
            bool wrote;
            if (settings.EmulateQueue)
            {
                if (Interlocked.Read(ref _blockedUntil) > Environment.TickCount64) return TooManyRequests();
                if (Interlocked.Increment(ref _waiting) > settings.QueueLimit + 1)
                {
                    Interlocked.Decrement(ref _waiting);
                    Interlocked.Exchange(ref _blockedUntil, Environment.TickCount64 + (long)(settings.TooManyRequestsSeconds * 1000));
                    return TooManyRequests();
                }
                try
                {
                    await _queue.WaitAsync(cancellationToken);
                }
                catch
                {
                    Interlocked.Decrement(ref _waiting);
                    throw;
                }
                try
                {
                    if (settings.ProcessingMilliseconds > 0) await Task.Delay(settings.ProcessingMilliseconds, cancellationToken);
                    (response, wrote) = ProcessLocked(request, recorded);
                }
                finally
                {
                    Interlocked.Decrement(ref _waiting);
                    _queue.Release();
                }
            }
            else
            {
                await _queue.WaitAsync(cancellationToken);
                try
                {
                    (response, wrote) = ProcessLocked(request, recorded);
                }
                finally
                {
                    _queue.Release();
                }
            }
            if (wrote)
            {
                var after = TakeFault(FaultTiming.AfterWrite, recorded);
                if (after != null) return FaultResponse(after);
            }
            return response;
        }

        static MockResponse TooManyRequests() => new() { Status = 429, Body = "<html><body>429 Too Many Requests</body></html>", ContentType = "text/html" };

        (MockResponse Response, bool Wrote) ProcessLocked(MockRequest request, MockRecordedRequest recorded)
        {
            lock (_lock)
            {
                try
                {
                    return Process(request, recorded);
                }
                catch (MockDeskNetsException e)
                {
                    return (Ng(e.ErrorNo, e.Message, e.ErrMsgAdd), false);
                }
                catch (MockForbiddenException)
                {
                    return (new MockResponse { Status = 403, Body = string.Empty, ContentType = "text/html" }, false);
                }
            }
        }

        (MockResponse Response, bool Wrote) Process(MockRequest request, MockRecordedRequest recorded)
        {
            var p = new Params(request);
            var action = p.Get("action");
            if (recorded.Module == "dneor" && action == "login") return (Login(p), false);
            var caller = Authenticate(recorded);
            if (string.IsNullOrEmpty(action)) throw new MockDeskNetsException(MockErrorNo.MissingParameter, "action を指定してください。", "action");
            switch (recorded.Module, action)
            {
                case ("dneor", "logout"):
                    return (Logout(recorded), false);
                case ("zrconst", "list_users"):
                    return (ListUsers(p, caller), false);
                case ("zrconst", "list_groups"):
                    return (ListGroups(p, caller), false);
                case ("appsr", "list_data"):
                    return (ListData(p, caller, request), false);
                case ("appsr", "count_data"):
                    return (CountData(p, caller), false);
                case ("appsr", "get_data"):
                    return (GetData(p, caller, request), false);
                case ("appsr", "insert_data"):
                    return (InsertData(p, request, caller), true);
                case ("appsr", "update_data"):
                    return (UpdateData(p, request, caller), true);
                case ("appsr", "delete_data"):
                    return (DeleteData(p, caller), true);
                case ("appsr", "list_applabels"):
                    return (ListAppLabels(), false);
                case ("appsr", "list_apps"):
                    return (ListApps(p, caller, request), false);
                case ("appsr", "get_app"):
                    return (GetAppApi(p, caller, request), false);
                case ("appsuite", "download_data_file"):
                    return (DownloadDataFile(p, caller), false);
                default:
                    throw new MockDeskNetsException(MockErrorNo.UnknownAction, $"モックはこの操作に応えません: {recorded.Module} / {action}", "action");
            }
        }

        /// <summary>パラメーター (同じ名前の繰り返しを含む)。</summary>
        sealed class Params
        {
            public Params(MockRequest request) => All = request.Parameters;

            public IReadOnlyList<KeyValuePair<string, string>> All { get; }

            public string? Get(string name) => All.FirstOrDefault(e => e.Key == name).Value;

            public IEnumerable<string> GetAll(string name) => All.Where(e => e.Key == name).Select(e => e.Value);

            public string Required(string name) => Get(name) is { Length: > 0 } v ? v : throw new MockDeskNetsException(MockErrorNo.MissingParameter, $"{name} を指定してください。", name);

            /// <summary>0 以上の整数 (無ければ null)。</summary>
            public long? NonNegative(string name)
            {
                var text = Get(name);
                if (string.IsNullOrEmpty(text)) return null;
                if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"{name} は 0 以上の整数にしてください。", name);
                return value;
            }
        }

        // ---------------------------------------------------------------- 認証 (dneor)

        MockUser Authenticate(MockRecordedRequest recorded)
        {
            var key = recorded.AccessKey;
            if (key == null) throw new MockForbiddenException();
            var user = Users.FirstOrDefault(e => e.AccessKeys.Contains(key));
            if (user != null) return user;
            if (_issuedKeys.TryGetValue(key, out var issued))
            {
                if (issued.ExpiresAt > Now && Users.FirstOrDefault(e => e.Id == issued.UserId) is { } u) return u;
                _issuedKeys.Remove(key);
            }
            throw new MockForbiddenException();
        }

        MockResponse Login(Params p)
        {
            var loginId = p.Required("login_id");
            var password = p.Get("password") ?? throw new MockDeskNetsException(MockErrorNo.MissingParameter, "password を指定してください。", "password");
            var user = Users.FirstOrDefault(e => e.LoginId == loginId && e.Password == password)
                ?? throw new MockDeskNetsException(MockErrorNo.LoginFailed, "ログインIDまたはパスワードが正しくありません。");
            return Ok(new JsonObject
            {
                ["access_key"] = IssueKey(user.Id),
                ["user_id"] = Id(user.Id),
                ["name"] = user.Name,
                ["default_group_id"] = Id(user.DefaultGroupId),
            });
        }

        MockResponse Logout(MockRecordedRequest recorded)
        {
            //ログインで発行したキーだけ消す (アクセスキー設定で発行したキーは消さずに ok。モックが決めた動き)
            _issuedKeys.Remove(recorded.AccessKey!);
            return Ok();
        }

        static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

        // ---------------------------------------------------------------- ユーザー・組織 (zrconst)

        MockResponse ListUsers(Params p, MockUser caller)
        {
            IEnumerable<MockUser> users = Users.OrderBy(e => e.Id);
            var groupText = p.Get("group_id");
            if (!string.IsNullOrEmpty(groupText))
            {
                if (!long.TryParse(groupText, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var groupId)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "group_id は整数にしてください。", "group_id");
                if (groupId > 0) users = users.Where(e => e.Groups.Contains(groupId));
                else if (groupId == 0) users = users.Where(e => e.Groups.Count == 0);
                else
                {
                    //負の値は個人グループ (ログインしている利用者のもの)
                    var group = caller.PersonalGroups.FirstOrDefault(e => e.Id == -groupId);
                    users = group == null ? Enumerable.Empty<MockUser>() : users.Where(e => group.Members.Contains(e.Id));
                }
            }
            else if (p.Get("name") is { Length: > 0 } name)
            {
                users = users.Where(e => e.Name.Contains(name, StringComparison.Ordinal) || e.Kana.Contains(name, StringComparison.Ordinal));
            }
            var list = users.ToList();
            var items = new JsonArray();
            foreach (var u in Page(list, p, 5000))
            {
                var groups = new JsonArray();
                foreach (var g in u.Groups)
                {
                    groups.Add(new JsonObject { ["id"] = Id(g), ["name"] = Groups.FirstOrDefault(e => e.Id == g)?.Name ?? string.Empty, ["is_default"] = g == u.DefaultGroupId ? "on" : "off" });
                }
                items.Add(new JsonObject { ["id"] = Id(u.Id), ["name"] = u.Name, ["assigned_groups"] = new JsonObject { ["item"] = groups } });
            }
            return Ok(new JsonObject { ["allcnt"] = Id(list.Count), ["list"] = new JsonObject { ["item"] = items } });
        }

        MockResponse ListGroups(Params p, MockUser caller)
        {
            var area = p.Get("area");
            if (!string.IsNullOrEmpty(area) && area is not ("public" or "private")) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "area は public か private にしてください。", "area");
            var items = new JsonArray();
            int count;
            if (area == "private")
            {
                var list = caller.PersonalGroups.OrderBy(e => e.Id).ToList();
                count = list.Count;
                foreach (var g in Page(list, p, 1000)) items.Add(new JsonObject { ["id"] = Id(g.Id), ["name"] = g.Name, ["children"] = "0" });
            }
            else
            {
                long parent = 0;
                var parentText = p.Get("group_id");
                if (!string.IsNullOrEmpty(parentText) && !long.TryParse(parentText, NumberStyles.None, CultureInfo.InvariantCulture, out parent)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "group_id は 0 以上の整数にしてください。", "group_id");
                var list = Groups.Where(e => e.ParentId == parent).OrderBy(e => e.Id).ToList();
                count = list.Count;
                foreach (var g in Page(list, p, 1000)) items.Add(new JsonObject { ["id"] = Id(g.Id), ["name"] = g.Name, ["children"] = Id(Groups.Count(e => e.ParentId == g.Id)) });
            }
            return Ok(new JsonObject { ["allcnt"] = Id(count), ["list"] = new JsonObject { ["item"] = items } });
        }

        /// <summary>offset / limit (limit は max まで。省略は max)。</summary>
        static IEnumerable<T> Page<T>(IReadOnlyList<T> list, Params p, int max)
        {
            var offset = p.NonNegative("offset") ?? 0;
            var limit = Math.Min(p.NonNegative("limit") ?? max, max);
            return list.Skip((int)Math.Min(offset, int.MaxValue)).Take((int)limit);
        }

        // ---------------------------------------------------------------- JSON の読み取りの助け

        static IEnumerable<(JsonNode? Node, int Index)> Items(JsonNode? node, string path)
        {
            if (node == null) return Enumerable.Empty<(JsonNode?, int)>();
            if (node is not JsonArray array) throw new InvalidDataException($"{path} は配列にしてください。");
            return array.Select((e, i) => (e, i)).ToList();
        }

        static JsonObject Obj(JsonNode? node, string path) => node as JsonObject ?? throw new InvalidDataException($"{path} はオブジェクトにしてください。");

        static void Known(JsonObject o, string path, params string[] names)
        {
            foreach (var (key, _) in o)
            {
                if (!names.Contains(key)) throw new InvalidDataException($"{path}: 知らない項目 '{key}' があります。");
            }
        }

        static void Unique(IEnumerable<long> ids, string what)
        {
            var list = ids.ToList();
            if (list.Distinct().Count() != list.Count) throw new InvalidDataException($"{what}が重なっています。");
        }

        static string? AsString(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

        static long? AsLong(JsonNode? node)
        {
            if (node is not JsonValue v) return null;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<double>(out var d) && d == Math.Floor(d)) return (long)d;
            if (v.TryGetValue<string>(out var s) && long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out l)) return l;
            return null;
        }

        static string Str(JsonObject o, string name, string path) => AsString(o[name]) is { Length: > 0 } s ? s : throw new InvalidDataException($"{path}.{name} (文字) が要ります。");

        static string? OptStr(JsonObject o, string name) => AsString(o[name]);

        static long Long(JsonObject o, string name, string path) => AsLong(o[name]) ?? throw new InvalidDataException($"{path}.{name} (整数) が要ります。");

        static long? OptLong(JsonObject o, string name, string path) => o[name] == null ? null : AsLong(o[name]) ?? throw new InvalidDataException($"{path}.{name} は整数にしてください。");

        static bool? OptBool(JsonObject o, string name, string path)
        {
            if (o[name] == null) return null;
            if (o[name] is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
            throw new InvalidDataException($"{path}.{name} は true か false にしてください。");
        }
    }
}
