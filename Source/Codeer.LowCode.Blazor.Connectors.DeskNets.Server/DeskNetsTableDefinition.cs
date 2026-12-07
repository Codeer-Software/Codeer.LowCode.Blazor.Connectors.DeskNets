using Codeer.LowCode.Blazor.DataIO.Db.Definition;
using System.Globalization;
using System.Text.Json;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>列の値の種類 (.NET の値)。</summary>
    enum DeskNetsColumnKind
    {
        /// <summary>文字 (文字一行・複数行・リッチテキスト・ラジオ・プルダウン・自動計算・参照エラー・知らない種類)。</summary>
        String,
        /// <summary>数値 (decimal)。数値・ID。</summary>
        Number,
        /// <summary>日付 (DateOnly)。</summary>
        Date,
        /// <summary>時刻 (TimeOnly)。API の値は 0:00:00 からの秒数。</summary>
        Time,
        /// <summary>日時 (種類なしの DateTime)。</summary>
        DateTime,
        /// <summary>複数選択 (チェックボックス・リストボックス)。列の値は文字の JSON 配列。</summary>
        Choices,
        /// <summary>ユーザー・組織 (ユーザー選択・組織選択・登録者・更新者)。列の値は [{"id","name"}] の JSON 配列。</summary>
        Entities,
        /// <summary>添付ファイル。列の値は [{"id","name","contentType","size"}] の JSON 配列。</summary>
        Files,
        /// <summary>表部品・参照データ一覧。列の値は行の JSON 配列。</summary>
        Rows,
    }

    class DeskNetsColumnDefinition
    {
        /// <summary>列名 (部品のキー = 部品名か部品識別子。$id / $revision はこのコネクターが付ける名前)。</summary>
        public string Name { get; init; } = string.Empty;
        /// <summary>部品名。</summary>
        public string PartName { get; init; } = string.Empty;
        /// <summary>部品識別子 (無ければ空)。</summary>
        public string Alias { get; init; } = string.Empty;
        /// <summary>get_app の部品タイプ (参照部品は参照先の種類・参照エラーは rel_field)。$id は id、$revision は revision。</summary>
        public string PartType { get; init; } = string.Empty;
        public DeskNetsColumnKind Kind { get; init; }
        public bool IsReadOnly { get; init; }
        /// <summary>システム部品 (system = on)。</summary>
        public bool IsSystem { get; init; }
        /// <summary>参照部品 (is_ref = on)。</summary>
        public bool IsRef { get; init; }
        /// <summary>選択肢 (画面の順)。無ければ null。</summary>
        public List<string>? Options { get; init; }
        /// <summary>選択肢にない値の入力を許可するか (チェックボックス・ラジオのとき)。</summary>
        public bool? AllowOther { get; init; }
        /// <summary>入力時間単位 (分。時刻・日時のとき)。</summary>
        public int? TimeUnit { get; init; }
        /// <summary>表部品・参照データ一覧の中の部品 (行の ID の部品を除く)。それ以外は null。</summary>
        public List<DeskNetsColumnDefinition>? Children { get; init; }
        /// <summary>表部品・参照データ一覧の行のデータ ID の部品のキー (行の JSON の $id に読み替える)。無ければ空。</summary>
        public string RowIdKey { get; init; } = string.Empty;

        public bool IsJson => Kind is DeskNetsColumnKind.Choices or DeskNetsColumnKind.Entities or DeskNetsColumnKind.Files or DeskNetsColumnKind.Rows;

        public bool IsExpression => PartType == "expression";

        /// <summary>
        /// null の判定を絞り込み条件に写せるか。公式の絞り込み条件の組み合わせの表に is_null / is_not_null がある種類だけ
        /// (表に無い種類 = ID の部品・参照エラー・知らない種類・自動計算・$revision はメモリで評価する)。
        /// </summary>
        public bool CanFilterNull => Name != DeskNetsTableDefinition.RevisionColumn && PartType is "textbox" or "textarea" or "richeditor" or "checkbox" or "radio" or "select" or "listbox"
            or "number" or "date" or "time" or "datetime" or "files" or "users" or "groups" or "user";

        /// <summary>sort_field_id で並べられる列。</summary>
        public bool IsServerSortable => Name == DeskNetsTableDefinition.IdColumn ||
            (Name != DeskNetsTableDefinition.RevisionColumn && PartType is "textbox" or "radio" or "select" or "number" or "date" or "time" or "datetime");

        public DeskNetsColumnDefinition? FindChild(string key) => Children?.FirstOrDefault(e => e.Name == key);
    }

    /// <summary>
    /// 表 (AppSuite のアプリ) 1 つの定義 (列の契約)。get_app の部品の定義から作る。部品 ID は持たない (接続先ごとに実行時に引く)。
    /// </summary>
    class DeskNetsTableDefinition
    {
        /// <summary>レコードのデータ ID の列。</summary>
        internal const string IdColumn = "$id";
        /// <summary>レコードの版 (リビジョン) の列。</summary>
        internal const string RevisionColumn = "$revision";
        /// <summary>添付ファイルの列の列型の名前 (本体へは文字の列。デザイナ・AI が添付の列を見分ける)。</summary>
        internal const string FilesRawTypeName = "desknets_files";

        public string Name { get; init; } = string.Empty;
        /// <summary>列名が部品名か部品識別子か (定義を作ったときの設定)。</summary>
        public DeskNetsFieldKey FieldKey { get; init; }
        /// <summary>データ ID の部品のキー (応答のレコードからデータ ID を読むキー・fields に書くキー)。</summary>
        public string IdKey { get; init; } = string.Empty;
        public List<DeskNetsColumnDefinition> Columns { get; } = new();

        public DeskNetsColumnDefinition? FindColumn(string name) => Columns.FirstOrDefault(e => e.Name == name);

        public DbTableDefinition ToTableDefinition()
        {
            var table = new DbTableDefinition { Name = Name };
            foreach (var column in Columns)
            {
                var (netType, rawType) = column.Kind switch
                {
                    DeskNetsColumnKind.Number => (typeof(decimal), "numeric"),
                    DeskNetsColumnKind.Date => (typeof(DateOnly), "date"),
                    DeskNetsColumnKind.Time => (typeof(TimeOnly), "time"),
                    //タイムゾーンなし (desknet's NEO の値のまま。IsUtcInstant は立てない = DateTimeField の SaveAsUtc はオフのまま使う)
                    DeskNetsColumnKind.DateTime => (typeof(DateTime), "datetime"),
                    DeskNetsColumnKind.Files => (typeof(string), FilesRawTypeName),
                    DeskNetsColumnKind.Choices or DeskNetsColumnKind.Entities or DeskNetsColumnKind.Rows => (typeof(string), "text"),
                    _ => (typeof(string), "varchar"),
                };
                table.Columns.Add(new DbColumnDefinition
                {
                    Name = column.Name,
                    NetTypeFullName = netType.FullName!,
                    RawDbTypeName = rawType,
                    //必須かどうかは AppSuite のアプリの設定が決める (定義からは取り込まない) ので、全部 null を許す
                    IsNullable = true,
                });
            }
            return table;
        }

        /// <summary>本体が SQL に書けない名前 (. は 表.列 と読まれる・" は識別子を閉じる) と、このコネクターが付ける名前。</summary>
        internal static bool IsUsableColumnName(string name)
            => !string.IsNullOrEmpty(name) && !name.Contains('.') && !name.Contains('"') && name != IdColumn && name != RevisionColumn;

        /// <summary>
        /// 値を送るパラメーターの名前 ({{キー}}・{{キー#番号}}) に書くと別の意味になるキー。
        /// # より後ろは desknet's NEO が「同じ名前を避けるための文字」として外すので、別の部品に書いてしまう。こういうキーの部品は読むだけにする。
        /// </summary>
        internal static bool IsWritableKey(string key) => !key.Contains('#') && !key.Contains("{{") && !key.Contains("}}");

        // ---------------------------------------------------------------- get_app

        static string? GetText(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null,
            };
        }

        static bool IsOn(JsonElement element, string name) => string.Equals(GetText(element, name), "on", StringComparison.OrdinalIgnoreCase);

        /// <summary>{ "item": [...] } (と、表部品の child の { "list": { "item": [...] } }・配列そのもの) の要素。</summary>
        internal static List<JsonElement> Items(JsonElement container)
        {
            if (container.ValueKind == JsonValueKind.Array) return container.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToList();
            if (container.ValueKind != JsonValueKind.Object) return new();
            if (container.TryGetProperty("item", out var item))
            {
                if (item.ValueKind == JsonValueKind.Array) return item.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object).ToList();
                if (item.ValueKind == JsonValueKind.Object) return new() { item };
            }
            if (container.TryGetProperty("list", out var list)) return Items(list);
            return new();
        }

        /// <summary>get_app の応答の部品 (fields.item)。</summary>
        static List<JsonElement> Fields(JsonElement response)
            => response.ValueKind == JsonValueKind.Object && response.TryGetProperty("fields", out var fields) ? Items(fields) : new();

        /// <summary>部品のキー (部品名か部品識別子)。識別子のアプリで識別子が無ければ空。</summary>
        //識別子のアプリで識別子の無い部品の警告 (部品名で示す)
        static string NoIdentifierWarning(JsonElement field, string where)
            => $"The part '{GetText(field, "name") ?? string.Empty}' of {where} is skipped: it has no identifier (an app read by identifier returns only parts that have one).";

        static string KeyOf(JsonElement field, DeskNetsFieldKey fieldKey)
            => (fieldKey == DeskNetsFieldKey.Alias ? GetText(field, "field_alias") : GetText(field, "name")) ?? string.Empty;

        //データ ID の部品 (種類 id・system = on・参照部品でない)
        static bool IsDataIdPart(JsonElement field) => GetText(field, "type") == "id" && IsOn(field, "system") && !IsOn(field, "is_ref");

        /// <summary>
        /// get_app の応答を表の定義にする。先頭に $id と $revision を足す。列にしなかった部品 (キーの重なり・使えない名前・知らない種類など) は warnings に足す。
        /// データ ID の部品が無ければ <see cref="DeskNetsException"/>。
        /// </summary>
        internal static DeskNetsTableDefinition ParseApp(string tableName, DeskNetsFieldKey fieldKey, JsonElement response, List<string> warnings)
        {
            var fields = Fields(response);
            if (response.ValueKind != JsonValueKind.Object || !response.TryGetProperty("fields", out _))
                throw new DeskNetsException($"desknet's NEO: the definition of the app of table '{tableName}' could not be read (no 'fields').", DeskNetsErrorKind.Unknown);

            var idIndex = fields.FindIndex(IsDataIdPart);
            if (idIndex < 0)
                throw new DeskNetsException($"The app of table '{tableName}' has no data ID part (a system part of type 'id'). The record id cannot be read.");
            var idPart = fields[idIndex];
            var idKey = KeyOf(idPart, fieldKey);
            if (string.IsNullOrEmpty(idKey))
                throw new DeskNetsException($"The data ID part of the app of table '{tableName}' has no identifier (field alias), but the app is read by identifiers (FieldKey=Alias). Give the data ID part an identifier, or use FieldKey=Name.");

            var keys = fields.Select(e => KeyOf(e, fieldKey)).Where(e => e.Length != 0).GroupBy(e => e, StringComparer.Ordinal).ToDictionary(e => e.Key, e => e.Count(), StringComparer.Ordinal);
            if (keys[idKey] != 1)
                throw new DeskNetsException($"The key '{idKey}' of the data ID part of the app of table '{tableName}' is used by another part. Rename one of them.");

            var table = new DeskNetsTableDefinition { Name = tableName, FieldKey = fieldKey, IdKey = idKey };
            table.Columns.Add(new DeskNetsColumnDefinition { Name = IdColumn, PartName = GetText(idPart, "name") ?? string.Empty, Alias = GetText(idPart, "field_alias") ?? string.Empty, PartType = "id", Kind = DeskNetsColumnKind.Number, IsReadOnly = true, IsSystem = true });
            table.Columns.Add(new DeskNetsColumnDefinition { Name = RevisionColumn, PartType = "revision", Kind = DeskNetsColumnKind.Number, IsReadOnly = true, IsSystem = true });

            for (var i = 0; i < fields.Count; i++)
            {
                if (i == idIndex) continue;
                var field = fields[i];
                var key = KeyOf(field, fieldKey);
                //識別子のアプリで識別子の無い部品は API が返さないので列にしない (システムの部品でなければ、外したことをメタ情報の更新で知らせる)
                if (key.Length == 0)
                {
                    if (!IsOn(field, "system")) warnings.Add(NoIdentifierWarning(field, $"table '{tableName}'"));
                    continue;
                }
                var label = $"part '{key}' of table '{tableName}'";
                if (keys[key] != 1)
                {
                    warnings.Add($"The {label} is skipped: another part has the same key.");
                    continue;
                }
                if (!IsUsableColumnName(key))
                {
                    warnings.Add($"The {label} is skipped: a key that is '$id' / '$revision' or contains '.' or '\"' cannot be a column.");
                    continue;
                }
                var column = CreateColumn(field, fieldKey, key, label, true, warnings);
                if (column != null) table.Columns.Add(column);
            }
            return table;
        }

        static DeskNetsColumnDefinition? CreateColumn(JsonElement field, DeskNetsFieldKey fieldKey, string key, string label, bool allowRows, List<string> warnings)
        {
            var type = GetText(field, "type") ?? string.Empty;
            var isRef = IsOn(field, "is_ref");
            var readOnly = IsOn(field, "readonly") || IsOn(field, "system") || isRef;
            DeskNetsColumnKind kind;
            switch (type)
            {
                case "textbox":
                case "textarea":
                case "richeditor":
                case "radio":
                case "select":
                    kind = DeskNetsColumnKind.String;
                    break;
                case "checkbox":
                case "listbox":
                    kind = DeskNetsColumnKind.Choices;
                    break;
                case "number":
                    kind = DeskNetsColumnKind.Number;
                    break;
                case "id":
                    kind = DeskNetsColumnKind.Number;
                    readOnly = true;
                    break;
                case "date":
                    kind = DeskNetsColumnKind.Date;
                    break;
                case "time":
                    kind = DeskNetsColumnKind.Time;
                    break;
                case "datetime":
                    kind = DeskNetsColumnKind.DateTime;
                    break;
                case "users":
                case "groups":
                    kind = DeskNetsColumnKind.Entities;
                    break;
                case "user":
                    kind = DeskNetsColumnKind.Entities;
                    readOnly = true;
                    break;
                case "files":
                    kind = DeskNetsColumnKind.Files;
                    //表の中の添付ファイルは読むだけ
                    if (!allowRows) readOnly = true;
                    break;
                case "expression":
                case "rel_field":
                    kind = DeskNetsColumnKind.String;
                    readOnly = true;
                    break;
                case "input_list":
                case "rel_list":
                    if (!allowRows)
                    {
                        warnings.Add($"The {label} is skipped: a table part inside a table part is not supported.");
                        return null;
                    }
                    kind = DeskNetsColumnKind.Rows;
                    if (type == "rel_list") readOnly = true;
                    break;
                default:
                    kind = DeskNetsColumnKind.String;
                    readOnly = true;
                    warnings.Add($"The {label} has an unknown type '{type}'. It is read as read-only text.");
                    break;
            }

            if (!readOnly && !IsWritableKey(key))
            {
                readOnly = true;
                warnings.Add($"The {label} is read-only: a key that contains '#', '{{{{' or '}}}}' cannot be written through the API.");
            }

            List<DeskNetsColumnDefinition>? children = null;
            var rowIdKey = string.Empty;
            if (kind == DeskNetsColumnKind.Rows)
            {
                children = new();
                var childFields = field.TryGetProperty("child", out var child) ? Items(child) : new();
                var rowIdIndex = childFields.FindIndex(IsDataIdPart);
                if (0 <= rowIdIndex) rowIdKey = KeyOf(childFields[rowIdIndex], fieldKey);
                var childKeys = childFields.Select(e => KeyOf(e, fieldKey)).Where(e => e.Length != 0).GroupBy(e => e, StringComparer.Ordinal).ToDictionary(e => e.Key, e => e.Count(), StringComparer.Ordinal);
                for (var i = 0; i < childFields.Count; i++)
                {
                    if (i == rowIdIndex) continue;
                    var childField = childFields[i];
                    var childKey = KeyOf(childField, fieldKey);
                    if (childKey.Length == 0)
                    {
                        if (!IsOn(childField, "system")) warnings.Add(NoIdentifierWarning(childField, label));
                        continue;
                    }
                    var childLabel = $"part '{childKey}' in {label}";
                    if (childKeys[childKey] != 1 || childKey == rowIdKey)
                    {
                        warnings.Add($"The {childLabel} is skipped: another part has the same key.");
                        continue;
                    }
                    if (!IsUsableColumnName(childKey))
                    {
                        warnings.Add($"The {childLabel} is skipped: a key that is '$id' / '$revision' or contains '.' or '\"' cannot be an item of a row.");
                        continue;
                    }
                    var childColumn = CreateColumn(childField, fieldKey, childKey, childLabel, false, warnings);
                    if (childColumn != null) children.Add(childColumn);
                }
                if (rowIdKey.Length == 0 && !readOnly)
                {
                    readOnly = true;
                    warnings.Add($"The {label} has no data ID part in its rows (or it has no key). It is read-only.");
                }
            }

            return new DeskNetsColumnDefinition
            {
                Name = key,
                PartName = GetText(field, "name") ?? string.Empty,
                Alias = GetText(field, "field_alias") ?? string.Empty,
                PartType = type,
                Kind = kind,
                IsReadOnly = readOnly,
                IsSystem = IsOn(field, "system"),
                IsRef = isRef,
                Options = GetText(field, "options") is { } options ? options.Split('\t').ToList() : null,
                AllowOther = GetText(field, "allow_other") is { } allowOther ? string.Equals(allowOther, "on", StringComparison.OrdinalIgnoreCase) : null,
                TimeUnit = int.TryParse(GetText(field, "time_unit"), NumberStyles.None, CultureInfo.InvariantCulture, out var unit) ? unit : null,
                Children = children,
                RowIdKey = rowIdKey,
            };
        }

        /// <summary>
        /// get_app の応答から「部品のキー → 部品 ID」(表の外の部品だけ。キーが重なる部品は入れない = 別の部品に当てない)。
        /// </summary>
        internal static Dictionary<string, string> ParseFieldIds(DeskNetsFieldKey fieldKey, JsonElement response)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            var duplicated = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in Fields(response))
            {
                var key = KeyOf(field, fieldKey);
                var id = GetText(field, "id");
                if (key.Length == 0 || string.IsNullOrEmpty(id)) continue;
                if (!map.TryAdd(key, id)) duplicated.Add(key);
            }
            foreach (var key in duplicated) map.Remove(key);
            return map;
        }
    }
}
