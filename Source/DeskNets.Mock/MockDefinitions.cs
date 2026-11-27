namespace DeskNets.Mock
{
    /// <summary>部品の種類 (get_app の type の値)。</summary>
    public static class MockFieldTypes
    {
        public const string Textbox = "textbox";
        public const string Textarea = "textarea";
        public const string RichEditor = "richeditor";
        public const string Checkbox = "checkbox";
        public const string Radio = "radio";
        public const string Select = "select";
        public const string Listbox = "listbox";
        public const string Number = "number";
        public const string Date = "date";
        public const string Time = "time";
        public const string DateTime = "datetime";
        public const string Files = "files";
        public const string Expression = "expression";
        public const string Users = "users";
        public const string Groups = "groups";
        public const string InputList = "input_list";
        public const string RelList = "rel_list";
        public const string Id = "id";
        public const string User = "user";
        /// <summary>参照エラーの参照部品の type。</summary>
        public const string RelField = "rel_field";

        /// <summary>mock-data.json の fields に書ける種類 (id・user はシステムの部品だけ・参照部品は "ref" で書く)。</summary>
        public static readonly IReadOnlySet<string> DefinableTypes = new HashSet<string>
        {
            Textbox, Textarea, RichEditor, Checkbox, Radio, Select, Listbox, Number, Date, Time, DateTime, Files, Expression, Users, Groups, InputList, RelList,
        };

        /// <summary>表部品の中に置ける種類。</summary>
        public static readonly IReadOnlySet<string> ChildTypes = new HashSet<string>
        {
            Textbox, Textarea, RichEditor, Checkbox, Radio, Select, Listbox, Number, Date, Time, DateTime, Files, Expression, Users, Groups,
        };

        public static bool HasOptions(string type) => type is Checkbox or Radio or Select or Listbox;

        public static bool HasAllowOther(string type) => type is Checkbox or Radio;

        public static bool HasTimeUnit(string type) => type is Time or DateTime;
    }

    /// <summary>システムの部品の役目。</summary>
    public enum MockSystemRole
    {
        None,
        /// <summary>データ ID (種類 id)。</summary>
        DataId,
        /// <summary>登録日時 (datetime)。</summary>
        CreatedAt,
        /// <summary>更新日時 (datetime)。</summary>
        UpdatedAt,
        /// <summary>登録者 (user)。</summary>
        CreatedBy,
        /// <summary>更新者 (user)。</summary>
        UpdatedBy,
        /// <summary>表部品の行のデータ ID (種類 id)。</summary>
        RowId,
    }

    /// <summary>参照部品の参照のしかた (このアプリの key 部品の値と、参照先のアプリの match 部品の値が等しいデータの field 部品を見せる)。</summary>
    public sealed class MockReference
    {
        /// <summary>このアプリのキーの部品 (部品名か部品識別子)。</summary>
        public string Key { get; set; } = string.Empty;
        /// <summary>参照先のアプリ (数値の ID か "@識別子")。</summary>
        public string App { get; set; } = string.Empty;
        /// <summary>参照先で突き合わせる部品 (部品名か部品識別子。省略するとデータ ID)。</summary>
        public string? Match { get; set; }
        /// <summary>参照先で見せる部品 (部品名か部品識別子)。参照データ一覧では使わない。</summary>
        public string? Field { get; set; }
        /// <summary>参照データ一覧で見せる参照先の部品 (部品名か部品識別子)。</summary>
        public List<string> Fields { get; } = new();

        internal MockApp? TargetApp { get; set; }
        internal MockField? KeyField { get; set; }
        internal MockField? MatchField { get; set; }
        internal MockField? TargetField { get; set; }
        internal List<MockField> TargetFields { get; } = new();
    }

    /// <summary>部品 1 つ。</summary>
    public sealed class MockField
    {
        /// <summary>部品 ID (アプリの中で一意。表部品の中の部品も含む)。</summary>
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>部品識別子 (無ければ空)。</summary>
        public string Alias { get; set; } = string.Empty;
        /// <summary>定義した種類 (参照部品は参照先の種類を <see cref="EffectiveType"/> で見る)。</summary>
        public string Type { get; set; } = string.Empty;
        public bool ReadOnly { get; set; }
        public bool System => Role != MockSystemRole.None;
        public MockSystemRole Role { get; set; }
        public bool Required { get; set; }
        public List<string> Options { get; } = new();
        public bool AllowOther { get; set; }
        /// <summary>入力時間単位 (分)。時刻・日時だけ。</summary>
        public int TimeUnit { get; set; } = 1;
        /// <summary>自動計算の式 ([部品] の四則演算・&amp; の連結・SUM([表部品].[部品]))。</summary>
        public string? Expression { get; set; }
        /// <summary>自動計算の結果の種類 (number / textbox / date / datetime / interval)。get_data の type に出す。</summary>
        public string ResultType { get; set; } = "number";
        /// <summary>参照部品 (is_ref = on) なら参照のしかた。</summary>
        public MockReference? Reference { get; set; }
        /// <summary>参照データ一覧 (rel_list) の参照のしかた。</summary>
        public MockReference? RelList { get; set; }
        /// <summary>参照エラーを真似る (参照部品の type が rel_field・値が error: reference_error)。</summary>
        public bool Broken { get; set; }
        /// <summary>表部品の中の部品 (行のデータ ID を含む)。</summary>
        public List<MockField> Children { get; } = new();

        public bool IsRef => Reference != null;

        /// <summary>get_app の type (参照部品は参照先の種類・参照エラーは rel_field)。</summary>
        public string EffectiveType => Reference == null ? Type : Broken || Reference.TargetField == null ? MockFieldTypes.RelField : Reference.TargetField.EffectiveType;

        /// <summary>値の種類を決める部品 (参照部品は参照先の部品)。</summary>
        internal MockField ValueField => Reference?.TargetField?.ValueField ?? this;

        /// <summary>API で値を書けない部品か (読み込み専用・システム・参照・自動計算・参照データ一覧)。</summary>
        public bool IsWritable => !ReadOnly && !System && !IsRef && Type is not (MockFieldTypes.Expression or MockFieldTypes.RelList);

        internal MockField? Parent { get; set; }

        public override string ToString() => $"{Id} {Name} ({Type})";
    }

    /// <summary>アプリケーション 1 つ。</summary>
    public sealed class MockApp
    {
        public long Id { get; set; }
        /// <summary>アプリケーション識別子 (無ければ空)。app_id の "@識別子" で指す。</summary>
        public string Alias { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary>[API 設定] の「部品識別子でデータの取得、設定を行う」。</summary>
        public bool UseFieldAlias { get; set; }
        /// <summary>running / maintenance / stopped。</summary>
        public string AppStatus { get; set; } = "running";
        /// <summary>説明 (HTML)。</summary>
        public string Overview { get; set; } = string.Empty;
        public List<long> Labels { get; } = new();
        /// <summary>作成した利用者のユーザーシステム ID (list_apps の self)。</summary>
        public long? OwnerId { get; set; }
        /// <summary>[キーワード検索の対象] の部品 (部品名か部品識別子。空ならアプリの設定なし)。</summary>
        public List<string> KeywordFields { get; } = new();
        /// <summary>部品 (定義の順。システムの部品を含む。表部品の中は Children)。</summary>
        public List<MockField> Fields { get; } = new();

        internal List<StoredRecord> Records { get; } = new();
        internal long NextDataId { get; set; } = 1;

        /// <summary>この設定での部品のキー (部品識別子のアプリで識別子が無ければ null = API に出さない)。</summary>
        public string? KeyOf(MockField field) => UseFieldAlias ? (field.Alias.Length == 0 ? null : field.Alias) : field.Name;

        /// <summary>データ ID の部品。</summary>
        public MockField IdField => Fields.First(e => e.Role == MockSystemRole.DataId);

        public MockField? FindField(long id) => AllFields().FirstOrDefault(e => e.Id == id);

        /// <summary>この設定のキーで表の外の部品を探す。</summary>
        public MockField? FindByKey(string key) => Fields.FirstOrDefault(e => KeyOf(e) == key);

        /// <summary>部品名か部品識別子で探す (データのファイル・テストの口用)。</summary>
        public MockField? FindByNameOrAlias(IEnumerable<MockField> fields, string key)
            => fields.FirstOrDefault(e => e.Name == key) ?? fields.FirstOrDefault(e => e.Alias.Length > 0 && e.Alias == key);

        public IEnumerable<MockField> AllFields() => Fields.SelectMany(e => new[] { e }.Concat(e.Type == MockFieldTypes.InputList ? e.Children : Enumerable.Empty<MockField>()));

        public override string ToString() => $"{Id} {Name}";
    }

    [Flags]
    public enum MockPermission
    {
        None = 0,
        Read = 1,
        Write = 2,
        Delete = 4,
        All = Read | Write | Delete,
    }

    /// <summary>部品ごとの権限 (mock-data.json の fieldPermissions)。</summary>
    public enum MockFieldPermission
    {
        /// <summary>読めるが書けない (deny_write)。</summary>
        Read,
        /// <summary>読めない (error: unauthorized)。</summary>
        None,
    }

    /// <summary>利用者 1 人。</summary>
    public sealed class MockUser
    {
        /// <summary>ユーザーシステム ID。</summary>
        public long Id { get; set; }
        public string LoginId { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        /// <summary>ふりがな (list_users の name の検索に使う)。</summary>
        public string Kana { get; set; } = string.Empty;
        /// <summary>所属組織のシステム ID。</summary>
        public List<long> Groups { get; } = new();
        /// <summary>代表組織のシステム ID (無ければ 0)。</summary>
        public long DefaultGroupId { get; set; }
        /// <summary>アクセスキー設定で発行したアクセスキー。</summary>
        public List<string> AccessKeys { get; } = new();
        /// <summary>アプリ ID → 権限。null なら全部のアプリを読める・書ける・消せる。</summary>
        public Dictionary<long, MockPermission>? Permissions { get; set; }
        /// <summary>アプリ ID → 部品 ID → 部品の権限 (無い部品は読める・書ける)。</summary>
        public Dictionary<long, Dictionary<long, MockFieldPermission>> FieldPermissions { get; } = new();
        /// <summary>お気に入りのアプリ ID (list_apps の favorite)。</summary>
        public List<long> Favorites { get; } = new();
        /// <summary>個人グループ。</summary>
        public List<MockPersonalGroup> PersonalGroups { get; } = new();

        public MockPermission GetPermission(long appId) => Permissions == null ? MockPermission.All : Permissions.TryGetValue(appId, out var p) ? p : MockPermission.None;

        public MockFieldPermission? GetFieldPermission(long appId, long fieldId)
            => FieldPermissions.TryGetValue(appId, out var map) && map.TryGetValue(fieldId, out var p) ? p : null;
    }

    /// <summary>個人グループ (list_users の group_id が負・list_groups の area = private)。</summary>
    public sealed class MockPersonalGroup
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public List<long> Members { get; } = new();
    }

    /// <summary>組織。</summary>
    public sealed class MockGroup
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>親組織のシステム ID (ルート直下は 0)。</summary>
        public long ParentId { get; set; }
    }

    /// <summary>アプリケーションラベル。</summary>
    public sealed class MockLabel
    {
        public long Id { get; set; }
        public string Name { get; set; } = string.Empty;
        /// <summary>blue / green / yellow / pink / red / gray。</summary>
        public string Color { get; set; } = "blue";
        /// <summary>親ラベルの ID (無ければ null)。</summary>
        public long? ParentId { get; set; }
    }

    /// <summary>添付ファイル 1 つ。</summary>
    public sealed class MockAttachment
    {
        /// <summary>添付ファイルシステム ID (モック全体で一意)。</summary>
        public long Id { get; init; }
        public string Name { get; init; } = string.Empty;
        public string MimeType { get; init; } = "application/octet-stream";
        public byte[] Content { get; init; } = Array.Empty<byte>();
    }

    // ---------------------------------------------------------------- 保存の形 (モックの中だけ)

    /// <summary>データ 1 件。値は部品 ID → 値 (下の形)。</summary>
    sealed class StoredRecord
    {
        public long Id { get; set; }
        public long Revision { get; set; } = 1;
        public DateTime CreatedAt { get; set; }
        public DateTime UpdatedAt { get; set; }
        public long CreatedBy { get; set; }
        public long UpdatedBy { get; set; }
        /// <summary>
        /// 文字の部品 = string ("" は空)・数値 = decimal?・日付 = DateOnly?・時刻 = int? (秒)・日時 = DateTime?・
        /// チェックボックス / リストボックス = List&lt;string&gt;・ユーザー選択 / 組織選択 = List&lt;long&gt;・添付 = List&lt;MockAttachment&gt;・表部品 = List&lt;StoredRow&gt;。
        /// </summary>
        public Dictionary<long, object?> Values { get; } = new();

        public StoredRecord Clone()
        {
            var copy = new StoredRecord { Id = Id, Revision = Revision, CreatedAt = CreatedAt, UpdatedAt = UpdatedAt, CreatedBy = CreatedBy, UpdatedBy = UpdatedBy };
            foreach (var (key, value) in Values) copy.Values[key] = StoredRow.CloneValue(value);
            return copy;
        }
    }

    /// <summary>表部品の行 1 つ。</summary>
    sealed class StoredRow
    {
        public long Id { get; set; }
        public Dictionary<long, object?> Values { get; } = new();

        public StoredRow Clone()
        {
            var copy = new StoredRow { Id = Id };
            foreach (var (key, value) in Values) copy.Values[key] = CloneValue(value);
            return copy;
        }

        public static object? CloneValue(object? value) => value switch
        {
            List<string> l => l.ToList(),
            List<long> l => l.ToList(),
            List<MockAttachment> l => l.ToList(),
            List<StoredRow> l => l.Select(e => e.Clone()).ToList(),
            _ => value,
        };
    }
}
