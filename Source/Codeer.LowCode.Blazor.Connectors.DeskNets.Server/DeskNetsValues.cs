using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>
    /// 値の変換 (レコードの JSON ⇔ .NET の値・フォームに書く値・比較・突き合わせの文字)。
    /// レコードの部品の値は {"val": 値} (値に参照権が無いなどは {"error": ...})。
    /// </summary>
    static class DeskNetsValues
    {
        internal const string DateFormat = "yyyy-MM-dd";
        /// <summary>読む日時の書式 (API の応答)。</summary>
        internal const string DateTimeFormat = "yyyy-MM-dd'T'HH:mm:ss";
        /// <summary>書く日時の書式 (API の書き込み・絞り込み条件は分まで)。</summary>
        internal const string DateTimeMinuteFormat = "yyyy-MM-dd'T'HH:mm";
        /// <summary>表部品の行の JSON の時刻の書式。</summary>
        internal const string TimeFormat = "HH:mm:ss";
        /// <summary>表部品の行の JSON で行のデータ ID を入れるキー。</summary>
        internal const string RowIdKey = "$id";

        static readonly Regex NumberText = new(@"^[+-]?([0-9]+(\.[0-9]*)?|\.[0-9]+)([eE][+-]?[0-9]+)?$", RegexOptions.CultureInvariant);
        static readonly string[] DateTimeFormats = { "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF" };
        static readonly string[] TimeFormats = { "HH:mm", "HH:mm:ss", "HH:mm:ss.FFFFFFF" };

        internal static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        // ---------------------------------------------------------------- 数値・比較

        static bool IsNumber(object value) => value is sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal;

        /// <summary>数値を decimal にする。decimal に入らない値は InvalidRequest。</summary>
        internal static decimal ToDecimal(object value)
        {
            try
            {
                return Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            }
            catch (Exception e) when (e is OverflowException or FormatException or InvalidCastException)
            {
                throw new DeskNetsException($"The value '{Convert.ToString(value, CultureInfo.InvariantCulture)}' is not a number that desknet's NEO can store.", DeskNetsErrorKind.InvalidRequest, e);
            }
        }

        /// <summary>数値の文字 (末尾の 0 を落とす。指数表記にならない)。</summary>
        internal static string FormatNumber(decimal value) => (value / 1.000000000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);

        internal static bool TryParseNumber(string text, out decimal value)
        {
            value = 0;
            text = text.Trim();
            return NumberText.IsMatch(text) && decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }

        /// <summary>突き合わせ・Id に使う値の文字 (数値は末尾の 0 を落とす)。</summary>
        internal static string KeyText(object value)
        {
            switch (value)
            {
                case decimal d:
                    return FormatNumber(d);
                case sbyte or byte or short or ushort or int or uint or long or ulong or float or double:
                    return KeyText(ToDecimal(value));
                case DateOnly date:
                    return date.ToString(DateFormat, CultureInfo.InvariantCulture);
                case DateTime dateTime:
                    return dateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
                case DateTimeOffset offset:
                    return KeyText(offset.DateTime);
                case TimeOnly time:
                    return time.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture);
                case TimeSpan span:
                    return KeyText(TimeOnly.FromTimeSpan(span));
                case bool b:
                    return b ? "1" : "0";
                default:
                    return Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            }
        }

        /// <summary>
        /// 本体のパラメータの値を列の種類の比較用の値にする (文字 = string・数値 = decimal・日付と日時 = DateTime・時刻 = TimeOnly)。
        /// 列の種類で表せない値 (数値の列に数値でない文字など) は false (どの行とも一致しない)。JSON の列 (複数選択など) は文字。
        /// </summary>
        internal static bool TryConvert(DeskNetsColumnKind kind, object value, out object converted)
        {
            converted = value;
            switch (kind)
            {
                case DeskNetsColumnKind.Number:
                    if (value is bool flag) { converted = flag ? 1m : 0m; return true; }
                    if (IsNumber(value))
                    {
                        try { converted = ToDecimal(value); return true; }
                        catch (DeskNetsException) { return false; }
                    }
                    if (value is string text && TryParseNumber(text, out var number)) { converted = number; return true; }
                    return false;
                case DeskNetsColumnKind.Date:
                case DeskNetsColumnKind.DateTime:
                    switch (value)
                    {
                        case DateTime dateTime: converted = dateTime; return true;
                        case DateOnly date: converted = date.ToDateTime(TimeOnly.MinValue); return true;
                        case DateTimeOffset offset: converted = offset.DateTime; return true;
                        case string s when DateTime.TryParseExact(s, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed): converted = parsed; return true;
                        case string s when DateOnly.TryParseExact(s, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d): converted = d.ToDateTime(TimeOnly.MinValue); return true;
                    }
                    return false;
                case DeskNetsColumnKind.Time:
                    switch (value)
                    {
                        case TimeOnly time: converted = time; return true;
                        case TimeSpan span when TimeSpan.Zero <= span && span < TimeSpan.FromDays(1): converted = TimeOnly.FromTimeSpan(span); return true;
                        case DateTime dateTime: converted = TimeOnly.FromDateTime(dateTime); return true;
                        case string s when TimeOnly.TryParseExact(s, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t): converted = t; return true;
                    }
                    return false;
                default:
                    converted = value switch
                    {
                        bool b => b ? "1" : "0",
                        _ when IsNumber(value) => FormatNumber(ToDecimal(value)),
                        DateOnly or DateTime or DateTimeOffset or TimeOnly or TimeSpan => KeyText(value),
                        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty,
                    };
                    return true;
            }
        }

        /// <summary>読んだ値を比較用の値にする (日付は 0:00 の DateTime)。</summary>
        internal static object? ToComparable(object? value) => value is DateOnly date ? date.ToDateTime(TimeOnly.MinValue) : value;

        /// <summary>比較用の値どうしの比較 (数値は数値・日時は日時・文字は序数)。</summary>
        internal static int Compare(object a, object b)
        {
            a = ToComparable(a)!;
            b = ToComparable(b)!;
            if (a is decimal da && b is decimal db) return da.CompareTo(db);
            if (a is string sa && b is string sb) return string.CompareOrdinal(sa, sb);
            if (a.GetType() == b.GetType() && a is IComparable comparable) return comparable.CompareTo(b);
            return string.CompareOrdinal(KeyText(a), KeyText(b));
        }

        // ---------------------------------------------------------------- 読み出し

        /// <summary>
        /// レコード (record / list.item の要素) → 列名と .NET の値 (定義にある列だけ。応答に無い部品は null)。
        /// $id はデータ ID の部品の値、$revision は revision.val。
        /// </summary>
        internal static Dictionary<string, object?> ToValues(DeskNetsTableDefinition definition, JsonElement record)
        {
            var values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var column in definition.Columns)
            {
                var key = column.Name switch
                {
                    DeskNetsTableDefinition.IdColumn => definition.IdKey,
                    DeskNetsTableDefinition.RevisionColumn => "revision",
                    _ => column.Name,
                };
                values[column.Name] = record.ValueKind == JsonValueKind.Object && record.TryGetProperty(key, out var part)
                    ? FromPart(definition.Name, column, part)
                    : null;
            }
            return values;
        }

        /// <summary>レコードのデータ ID (読めなければ null)。</summary>
        internal static string? ReadRecordId(DeskNetsTableDefinition definition, JsonElement record)
        {
            if (record.ValueKind != JsonValueKind.Object || !record.TryGetProperty(definition.IdKey, out var part)) return null;
            var value = FromPart(definition.Name, definition.FindColumn(DeskNetsTableDefinition.IdColumn)!, part);
            return value == null ? null : KeyText(value);
        }

        /// <summary>部品 1 つ ({"val": ...}) → 値。error の付いた部品・val の無い部品は null。</summary>
        internal static object? FromPart(string table, DeskNetsColumnDefinition column, JsonElement part)
        {
            if (part.ValueKind != JsonValueKind.Object) return null;
            if (part.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null) return null;
            //自動計算のエラー (hint つき) は null
            if (column.IsExpression && part.TryGetProperty("hint", out var hint) && hint.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) return null;
            if (!part.TryGetProperty("val", out var value)) return null;
            return FromValue(table, column, value);
        }

        /// <summary>
        /// 部品の値 (val) → 列の種類の .NET の値。決まった書式だけを受け付け、読めない値は DeskNetsException (Unknown)。空 ("")・空の並びは null。
        /// </summary>
        internal static object? FromValue(string table, DeskNetsColumnDefinition column, JsonElement value)
        {
            if (value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) return null;
            var text = value.ValueKind == JsonValueKind.String ? value.GetString()! : null;
            if (text != null && text.Length == 0) return null;
            switch (column.Kind)
            {
                case DeskNetsColumnKind.String:
                    if (text != null) return text;
                    if (value.ValueKind == JsonValueKind.Number) return value.GetRawText();
                    if (column.IsExpression) return value.GetRawText();
                    break;
                case DeskNetsColumnKind.Number:
                    if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var d)) return d;
                    if (text != null && TryParseNumber(text, out var parsed)) return parsed;
                    break;
                case DeskNetsColumnKind.Date:
                    if (text != null && DateOnly.TryParseExact(text, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)) return date;
                    break;
                case DeskNetsColumnKind.Time:
                    {
                        //0:00:00 からの秒数
                        long seconds = -1;
                        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var n)) seconds = n;
                        else if (text != null && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var s)) seconds = s;
                        if (0 <= seconds && seconds < 24 * 60 * 60) return TimeOnly.FromTimeSpan(TimeSpan.FromSeconds(seconds));
                        if (text != null && TimeOnly.TryParseExact(text, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)) return time;
                        break;
                    }
                case DeskNetsColumnKind.DateTime:
                    if (text != null && DateTime.TryParseExact(text, DateTimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dateTime)) return dateTime;
                    break;
                case DeskNetsColumnKind.Choices:
                    if (text != null)
                    {
                        var items = text.Split('\t').Where(e => e.Length != 0).ToList();
                        return items.Count == 0 ? null : JsonSerializer.Serialize(items, JsonOptions);
                    }
                    break;
                case DeskNetsColumnKind.Entities:
                    if (value.ValueKind == JsonValueKind.Object)
                    {
                        var array = ToEntitiesJson(value);
                        return array.Count == 0 ? null : array.ToJsonString(JsonOptions);
                    }
                    break;
                case DeskNetsColumnKind.Files:
                    if (value.ValueKind == JsonValueKind.Object)
                    {
                        var array = ToFilesJson(value);
                        return array.Count == 0 ? null : array.ToJsonString(JsonOptions);
                    }
                    break;
                case DeskNetsColumnKind.Rows:
                    if (value.ValueKind == JsonValueKind.Object)
                    {
                        var array = ToRowsJson(table, column, value);
                        return array.Count == 0 ? null : array.ToJsonString(JsonOptions);
                    }
                    break;
            }
            throw Unreadable(table, column, value);
        }

        static DeskNetsException Unreadable(string table, DeskNetsColumnDefinition column, JsonElement value)
        {
            var raw = value.ValueKind == JsonValueKind.String ? value.GetString()! : value.GetRawText();
            if (100 < raw.Length) raw = raw[..100] + "...";
            var expected = column.Kind switch
            {
                DeskNetsColumnKind.Number => "a number",
                DeskNetsColumnKind.Date => "a date (yyyy-MM-dd)",
                DeskNetsColumnKind.Time => "a time (seconds from 00:00:00)",
                DeskNetsColumnKind.DateTime => "a date and time (yyyy-MM-ddTHH:mm:ss)",
                DeskNetsColumnKind.Entities => "users or groups",
                DeskNetsColumnKind.Files => "attachments",
                DeskNetsColumnKind.Rows => "rows of a table part",
                _ => "text",
            };
            return new DeskNetsException($"desknet's NEO returned a value that cannot be read as {expected} (table '{table}', column '{column.Name}'): '{raw}'.", DeskNetsErrorKind.Unknown);
        }

        static string? Text(JsonElement element, string name)
        {
            if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value)) return null;
            return value.ValueKind switch
            {
                JsonValueKind.String => value.GetString(),
                JsonValueKind.Number => value.GetRawText(),
                _ => null,
            };
        }

        //{"users": {"item": [{"id", "Name"}]}} / {"groups": ...} → [{"id", "name"}]
        static JsonArray ToEntitiesJson(JsonElement value)
        {
            var array = new JsonArray();
            foreach (var container in new[] { "users", "groups" })
            {
                if (!value.TryGetProperty(container, out var list)) continue;
                foreach (var item in DeskNetsTableDefinition.Items(list))
                {
                    var id = Text(item, "id");
                    if (string.IsNullOrEmpty(id)) continue;
                    array.Add(new JsonObject { ["id"] = id, ["name"] = Text(item, "Name") ?? Text(item, "name") });
                }
            }
            return array;
        }

        //{"attach": {"item": [{"id", "attachdisp", "mimetype", "url", "size"}]}} → [{"id" (文字), "name", "contentType", "size" (数値)}]。url は画面へ出さない
        static JsonArray ToFilesJson(JsonElement value)
        {
            var array = new JsonArray();
            if (!value.TryGetProperty("attach", out var attach)) return array;
            foreach (var item in DeskNetsTableDefinition.Items(attach))
            {
                var id = Text(item, "id");
                if (string.IsNullOrEmpty(id)) continue;
                var file = new JsonObject { ["id"] = id, ["name"] = Text(item, "attachdisp"), ["contentType"] = Text(item, "mimetype") };
                file["size"] = Text(item, "size") is { } size && TryParseNumber(size, out var n) ? JsonValue.Create(n) : null;
                array.Add(file);
            }
            return array;
        }

        /// <summary>添付の部品 (レコードの {"val": {"attach": ...}}) の、添付ファイルシステム ID → ダウンロードの URL (応答のまま)。</summary>
        internal static Dictionary<string, string> ReadAttachmentUrls(JsonElement part)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            if (part.ValueKind != JsonValueKind.Object || !part.TryGetProperty("val", out var value) || value.ValueKind != JsonValueKind.Object ||
                !value.TryGetProperty("attach", out var attach)) return map;
            foreach (var item in DeskNetsTableDefinition.Items(attach))
            {
                if (Text(item, "id") is { Length: > 0 } id && Text(item, "url") is { Length: > 0 } url) map.TryAdd(id, url);
            }
            return map;
        }

        //{"child_records": {"item": [{部品のキー: {"val": ...}}]}} → [{"$id": "行のデータ ID", 部品のキー: 値}]
        static JsonArray ToRowsJson(string table, DeskNetsColumnDefinition column, JsonElement value)
        {
            var array = new JsonArray();
            if (!value.TryGetProperty("child_records", out var records)) return array;
            foreach (var row in DeskNetsTableDefinition.Items(records))
            {
                var result = new JsonObject();
                if (column.RowIdKey.Length != 0 && row.TryGetProperty(column.RowIdKey, out var idPart) &&
                    idPart.ValueKind == JsonValueKind.Object && idPart.TryGetProperty("val", out var id) && id.ValueKind is JsonValueKind.String or JsonValueKind.Number)
                {
                    var idText = id.ValueKind == JsonValueKind.String ? id.GetString() : id.GetRawText();
                    if (!string.IsNullOrEmpty(idText)) result[RowIdKey] = idText;
                }
                foreach (var child in column.Children ?? new())
                {
                    var v = row.TryGetProperty(child.Name, out var part) ? FromPart(table, child, part) : null;
                    result[child.Name] = ToRowNode(child, v);
                }
                array.Add(result);
            }
            return array;
        }

        //行の JSON の値: 数値は JSON の数値・日付と日時は文字・時刻は HH:mm:ss・複数選択などは配列のまま
        static JsonNode? ToRowNode(DeskNetsColumnDefinition child, object? value) => value switch
        {
            null => null,
            decimal d => JsonValue.Create(d),
            DateOnly date => JsonValue.Create(date.ToString(DateFormat, CultureInfo.InvariantCulture)),
            TimeOnly time => JsonValue.Create(time.ToString(TimeFormat, CultureInfo.InvariantCulture)),
            DateTime dateTime => JsonValue.Create(dateTime.ToString(DateTimeFormat, CultureInfo.InvariantCulture)),
            string text when child.IsJson => JsonNode.Parse(text),
            _ => JsonValue.Create(Convert.ToString(value, CultureInfo.InvariantCulture)),
        };

        // ---------------------------------------------------------------- 書き込み

        static DeskNetsException InvalidValue(string table, DeskNetsColumnDefinition column, object? value, string? reason = null)
        {
            var text = value is JsonNode node ? node.ToJsonString(JsonOptions) : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            if (100 < text.Length) text = text[..100] + "...";
            return new DeskNetsException($"The value '{text}' cannot be written to column '{column.Name}' ({column.PartType}) of desknet's NEO table '{table}'" +
                (reason == null ? "." : $": {reason}."), DeskNetsErrorKind.InvalidRequest);
        }

        /// <summary>
        /// 列の値 → フォームに書く値 ({{部品のキー}} の値)。null は空の文字 (空にする)。
        /// 数値はカルチャに依らない書き方・日付は yyyy-MM-dd・時刻は 0:00:00 からの秒数・日時は yyyy-MM-ddTHH:mm (秒は切り捨て)・
        /// 複数選択は文字の JSON 配列 → タブ区切り・ユーザー / 組織は [{"id"}] か ID の文字の配列 → ID のタブ区切り・表部品は行の JSON 配列 → 表部品の値の JSON。
        /// </summary>
        internal static string ToFormValue(string table, DeskNetsColumnDefinition column, object? value)
        {
            if (value is DBNull) value = null;
            if (value == null) return string.Empty;
            switch (column.Kind)
            {
                case DeskNetsColumnKind.Number:
                    {
                        if (value is string { Length: 0 }) return string.Empty;
                        if (!TryConvert(DeskNetsColumnKind.Number, value, out var number)) throw InvalidValue(table, column, value);
                        return FormatNumber((decimal)number);
                    }
                case DeskNetsColumnKind.Date:
                    {
                        if (value is string { Length: 0 }) return string.Empty;
                        if (!TryConvert(DeskNetsColumnKind.Date, value, out var date)) throw InvalidValue(table, column, value);
                        return ((DateTime)date).ToString(DateFormat, CultureInfo.InvariantCulture);
                    }
                case DeskNetsColumnKind.Time:
                    {
                        if (value is string { Length: 0 }) return string.Empty;
                        if (!TryConvert(DeskNetsColumnKind.Time, value, out var time)) throw InvalidValue(table, column, value);
                        return ((long)((TimeOnly)time).ToTimeSpan().TotalSeconds).ToString(CultureInfo.InvariantCulture);
                    }
                case DeskNetsColumnKind.DateTime:
                    {
                        if (value is string { Length: 0 }) return string.Empty;
                        if (!TryConvert(DeskNetsColumnKind.DateTime, value, out var dateTime)) throw InvalidValue(table, column, value);
                        return ((DateTime)dateTime).ToString(DateTimeMinuteFormat, CultureInfo.InvariantCulture);
                    }
                case DeskNetsColumnKind.Choices:
                    return string.Join("\t", ReadTextArray(table, column, value, false));
                case DeskNetsColumnKind.Entities:
                    return string.Join("\t", ReadTextArray(table, column, value, true));
                case DeskNetsColumnKind.Rows:
                    return ToRowsFormValue(table, column, value);
                case DeskNetsColumnKind.Files:
                    throw new DeskNetsException($"Column '{column.Name}' of desknet's NEO table '{table}' is an attachments column. Write it with the attachments field.", DeskNetsErrorKind.InvalidRequest);
                default:
                    {
                        TryConvert(DeskNetsColumnKind.String, value, out var text);
                        return (string)text;
                    }
            }
        }

        //JSON 配列の文字 → 文字の並び (ユーザー / 組織は {"id"} も受け付ける)。値にタブがあれば InvalidRequest (タブ区切りで送るため)
        static List<string> ReadTextArray(string table, DeskNetsColumnDefinition column, object value, bool entities)
        {
            JsonNode? node = value as JsonNode;
            if (node == null)
            {
                var text = Convert.ToString(value, CultureInfo.InvariantCulture);
                if (string.IsNullOrWhiteSpace(text)) return new();
                try
                {
                    node = JsonNode.Parse(text);
                }
                catch (JsonException)
                {
                    throw InvalidValue(table, column, value, "the value is not a JSON array");
                }
            }
            if (node == null) return new();
            if (node is not JsonArray array) throw InvalidValue(table, column, value, "the value is not a JSON array");
            var list = new List<string>();
            foreach (var element in array)
            {
                string? text = null;
                if (element is JsonValue scalar && scalar.GetValueKind() is JsonValueKind.String or JsonValueKind.Number)
                    text = scalar.GetValueKind() == JsonValueKind.String ? scalar.GetValue<string>() : scalar.ToJsonString();
                else if (entities && element is JsonObject entity && entity["id"] is JsonValue id && id.GetValueKind() is JsonValueKind.String or JsonValueKind.Number)
                    text = id.GetValueKind() == JsonValueKind.String ? id.GetValue<string>() : id.ToJsonString();
                if (string.IsNullOrEmpty(text)) throw InvalidValue(table, column, value, entities ? "an element is not an id" : "an element is not text");
                if (text.Contains('\t')) throw InvalidValue(table, column, value, "a value contains a tab");
                list.Add(text);
            }
            return list;
        }

        /// <summary>
        /// 行の JSON 配列 → 表部品の値 (変更後の全部の行)。$id のある行はその行 (行のデータ ID の部品のキーで送る)、無ければ新しい行。
        /// 読み取り専用の項目・定義に無いキー・行に無いキーは送らない。値は親の列と同じ書き方の文字。
        /// </summary>
        static string ToRowsFormValue(string table, DeskNetsColumnDefinition column, object value)
        {
            var text = Convert.ToString(value, CultureInfo.InvariantCulture);
            if (string.IsNullOrWhiteSpace(text)) return "[]";
            JsonNode? node;
            try
            {
                node = JsonNode.Parse(text);
            }
            catch (JsonException)
            {
                throw InvalidValue(table, column, value, "the value is not a JSON array of rows");
            }
            if (node == null) return "[]";
            if (node is not JsonArray rows) throw InvalidValue(table, column, value, "the value is not a JSON array of rows");
            var result = new JsonArray();
            foreach (var element in rows)
            {
                if (element is not JsonObject row) throw InvalidValue(table, column, value, "a row is not a JSON object");
                var item = new JsonObject();
                if (row[RowIdKey] is JsonValue id && column.RowIdKey.Length != 0)
                {
                    var idText = id.GetValueKind() == JsonValueKind.String ? id.GetValue<string>() : id.ToJsonString();
                    if (!string.IsNullOrEmpty(idText)) item[column.RowIdKey] = idText;
                }
                foreach (var child in column.Children ?? new())
                {
                    if (child.IsReadOnly || child.Kind == DeskNetsColumnKind.Files || !row.ContainsKey(child.Name)) continue;
                    item[child.Name] = ToFormValue(table, child, FromRowNode(row[child.Name]));
                }
                result.Add(item);
            }
            return result.ToJsonString(JsonOptions);
        }

        //JsonNode は文字・数値からの暗黙の変換を持つので、switch の型が JsonNode にならないよう object で返す
        static object? FromRowNode(JsonNode? node)
        {
            if (node is null) return null;
            if (node is JsonArray or JsonObject) return node;
            if (node is not JsonValue scalar) return null;
            switch (scalar.GetValueKind())
            {
                case JsonValueKind.String: return scalar.GetValue<string>();
                case JsonValueKind.Number: return TryParseNumber(scalar.ToJsonString(), out var d) ? d : scalar.ToJsonString();
                case JsonValueKind.True: return true;
                case JsonValueKind.False: return false;
                default: return null;
            }
        }
    }
}
