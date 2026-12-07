using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeskNets.Mock
{
    /// <summary>
    /// 絞り込み条件 (filter)。公式の仕様 (絞り込み条件の「検索条件の組み合わせ一覧」) の部品の種類・operator・value・type の組み合わせだけ受け付け、
    /// それ以外はエラー (errorno <see cref="MockErrorNo.InvalidFilter"/>)。複数の条件は AND。
    /// 値の \t \\ \" は JSON の文字列のエスケープとして読み、読んだあとのタブで複数の値に分ける。
    /// </summary>
    public sealed partial class MockDeskNets
    {
        enum FilterKind { DataId, Textbox, TextMulti, Checkbox, Radio, Select, Listbox, Number, Date, Time, DateTime, Files, Expression, Users, Groups, None }

        enum ValueKind
        {
            /// <summary>(入力なし)</summary>
            Empty,
            /// <summary>任意の文字 (1 つ)</summary>
            Text,
            /// <summary>任意の文字 (タブ区切りで複数)</summary>
            Texts,
            /// <summary>選択肢の値 (タブ区切りで複数)</summary>
            Choices,
            Number,
            /// <summary>日付の書式 (yyyy / yyyy-MM / yyyy-MM-dd / 相対)</summary>
            Date,
            /// <summary>日時の書式 (日付の書式 + yyyy-MM-ddThh / yyyy-MM-ddThh:mm)</summary>
            DateTime,
            /// <summary>hh:mm</summary>
            Time,
            /// <summary>比較対象の部品の ID</summary>
            FieldId,
            /// <summary>任意の整数 (秒)</summary>
            Seconds,
            /// <summary>ID (タブ区切りで複数)</summary>
            Ids,
            /// <summary>1 以上の整数</summary>
            PositiveInteger,
        }

        sealed record FilterRule(string[] Operators, string? Type, ValueKind Value);

        static readonly string[] Equality = { "=", "!=" };
        static readonly string[] Compare = { "=", "!=", "<", "<=", ">", ">=" };
        static readonly string[] Includes = { "includes", "not_includes" };
        static readonly string[] Affix = { "starts_with", "ends_with" };
        static readonly string[] Contains = { "contains", "not_contains" };
        static readonly string[] Nulls = { "is_not_null", "is_null" };

        static readonly IReadOnlyDictionary<FilterKind, FilterRule[]> FilterRules = new Dictionary<FilterKind, FilterRule[]>
        {
            [FilterKind.DataId] = new FilterRule[] { new(new[] { "=" }, null, ValueKind.PositiveInteger) },
            [FilterKind.Textbox] = new FilterRule[] { new(Equality, null, ValueKind.Text), new(Includes, null, ValueKind.Texts), new(Affix, null, ValueKind.Text), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.TextMulti] = new FilterRule[] { new(Includes, null, ValueKind.Texts), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Checkbox] = new FilterRule[] { new(Contains, null, ValueKind.Choices), new(Includes, null, ValueKind.Text), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Radio] = new FilterRule[] { new(Equality, null, ValueKind.Choices), new(Includes, null, ValueKind.Text), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Select] = new FilterRule[] { new(Equality, null, ValueKind.Choices), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Listbox] = new FilterRule[] { new(Contains, null, ValueKind.Choices), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Number] = new FilterRule[] { new(Compare, null, ValueKind.Number), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Date] = new FilterRule[] { new(Compare, null, ValueKind.Date), new(Compare, "field_id", ValueKind.FieldId), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Time] = new FilterRule[] { new(Compare, null, ValueKind.Time), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.DateTime] = new FilterRule[] { new(Compare, null, ValueKind.DateTime), new(Compare, "field_id", ValueKind.FieldId), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Files] = new FilterRule[] { new(new[] { "includes", "matches" }, null, ValueKind.Text), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Expression] = new FilterRule[]
            {
                new(Equality, "textbox", ValueKind.Text), new(Includes, "textbox", ValueKind.Texts), new(Affix, "textbox", ValueKind.Text),
                new(Compare, "number", ValueKind.Number), new(new[] { "includes" }, "number", ValueKind.Text),
                new(Compare, "date", ValueKind.Date), new(new[] { "includes" }, "date", ValueKind.Text),
                new(Compare, "datetime", ValueKind.DateTime), new(new[] { "includes" }, "datetime", ValueKind.Text),
                new(Compare, "interval", ValueKind.Seconds), new(new[] { "includes" }, "interval", ValueKind.Text),
                new(Nulls, null, ValueKind.Empty),
            },
            [FilterKind.Users] = new FilterRule[] { new(Contains, "id", ValueKind.Ids), new(Nulls, null, ValueKind.Empty) },
            [FilterKind.Groups] = new FilterRule[] { new(Contains, "id", ValueKind.Ids), new(Nulls, null, ValueKind.Empty) },
        };

        static FilterKind KindOf(MockField field)
        {
            if (field.Broken) return FilterKind.None;
            if (field.Role == MockSystemRole.DataId) return FilterKind.DataId;
            return field.Type switch
            {
                MockFieldTypes.Textbox => FilterKind.Textbox,
                MockFieldTypes.Textarea or MockFieldTypes.RichEditor => FilterKind.TextMulti,
                MockFieldTypes.Checkbox => FilterKind.Checkbox,
                MockFieldTypes.Radio => FilterKind.Radio,
                MockFieldTypes.Select => FilterKind.Select,
                MockFieldTypes.Listbox => FilterKind.Listbox,
                MockFieldTypes.Number => FilterKind.Number,
                MockFieldTypes.Date => FilterKind.Date,
                MockFieldTypes.Time => FilterKind.Time,
                MockFieldTypes.DateTime => FilterKind.DateTime,
                MockFieldTypes.Files => FilterKind.Files,
                MockFieldTypes.Expression => FilterKind.Expression,
                MockFieldTypes.Users or MockFieldTypes.User => FilterKind.Users,
                MockFieldTypes.Groups => FilterKind.Groups,
                //参照部品で参照先がデータ ID のもの
                MockFieldTypes.Id => FilterKind.DataId,
                _ => FilterKind.None,
            };
        }

        static MockDeskNetsException FilterError(string message) => new(MockErrorNo.InvalidFilter, message, "filter");

        List<Func<StoredRecord, bool>> ParseFilter(MockApp app, string? text)
        {
            var result = new List<Func<StoredRecord, bool>>();
            if (string.IsNullOrEmpty(text)) return result;
            JsonObject root;
            try
            {
                root = JsonNode.Parse(text) as JsonObject ?? throw FilterError("filter は JSON のオブジェクト ({\"item\":[...]}) にしてください。");
            }
            catch (JsonException)
            {
                throw FilterError("filter が JSON として読めません。");
            }
            if (root["item"] is not JsonArray items) throw FilterError("filter には item (配列) が要ります。");
            foreach (var node in items)
            {
                if (node is not JsonObject item) throw FilterError("filter.item の要素はオブジェクトにしてください。");
                result.Add(ParseCondition(app, item));
            }
            return result;
        }

        static string? TextOf(JsonNode? node) => node switch
        {
            null => null,
            JsonValue v when v.TryGetValue<string>(out var s) => s,
            JsonValue v when v.GetValueKind() == JsonValueKind.Number => v.ToJsonString(),
            _ => throw FilterError("filter.item の field_id・operator・value・type は文字にしてください。"),
        };

        Func<StoredRecord, bool> ParseCondition(MockApp app, JsonObject item)
        {
            foreach (var (key, _) in item)
            {
                if (key is not ("field_id" or "operator" or "value" or "type")) throw FilterError($"filter.item に知らない項目 '{key}' があります。");
            }
            var idText = TextOf(item["field_id"]);
            if (string.IsNullOrEmpty(idText)) throw FilterError("filter.item には field_id が要ります。");
            if (!long.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var fieldId)) throw FilterError($"field_id は部品の ID にしてください ({idText})。");
            var field = app.Fields.FirstOrDefault(e => e.Id == fieldId) ?? throw FilterError($"field_id の部品が見つかりません ({fieldId})。");
            var op = TextOf(item["operator"]);
            if (string.IsNullOrEmpty(op)) throw FilterError("filter.item には operator が要ります。");
            var value = TextOf(item["value"]);
            var type = TextOf(item["type"]);
            if (string.IsNullOrEmpty(type)) type = null;

            var kind = KindOf(field);
            if (!FilterRules.TryGetValue(kind, out var rules)) throw FilterError($"この種類の部品は絞り込みに使えません ({field.Name}: {field.EffectiveType})。");
            var rule = rules.FirstOrDefault(e => e.Operators.Contains(op) && e.Type == type);
            if (rule == null)
            {
                if (!rules.Any(e => e.Operators.Contains(op))) throw FilterError($"この種類の部品に operator '{op}' は使えません ({field.Name}: {field.EffectiveType})。");
                throw FilterError($"この組み合わせの type が違います ({field.Name}: {field.EffectiveType} / {op} / type {type ?? "(入力なし)"})。");
            }
            if (rule.Value == ValueKind.Empty)
            {
                if (!string.IsNullOrEmpty(value)) throw FilterError($"operator '{op}' に value は書けません。");
                return op == "is_null" ? r => IsEmpty(ValueOf(app, r, null, field)) : r => !IsEmpty(ValueOf(app, r, null, field));
            }
            if (string.IsNullOrEmpty(value)) throw FilterError($"operator '{op}' には value が要ります ({field.Name})。");
            object? V(StoredRecord r) => ValueOf(app, r, null, field);
            var negative = op is "!=" or "not_includes" or "not_contains";

            switch (rule.Value)
            {
                case ValueKind.PositiveInteger:
                    if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var dataId) || dataId < 1) throw FilterError($"データ ID は 1 以上の整数にしてください ({value})。");
                    return r => V(r) is long id && id == dataId;
                case ValueKind.Text:
                case ValueKind.Texts:
                case ValueKind.Choices:
                    var values = rule.Value == ValueKind.Text ? new[] { value } : value.Split('\t').Where(e => e.Length > 0).ToArray();
                    if (values.Length == 0) throw FilterError($"value が空です ({field.Name})。");
                    return r => MatchText(kind, op, values, V(r), negative);
                case ValueKind.Number:
                    if (!decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)) throw FilterError($"value が数値ではありません ({value})。");
                    return r => MatchRange(op, NumberOf(V(r)), number, number);
                case ValueKind.Seconds:
                    if (!long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var seconds)) throw FilterError($"value は整数 (秒) にしてください ({value})。");
                    return r => MatchRange(op, NumberOf(V(r)), seconds, seconds);
                case ValueKind.Time:
                    var tm = Regex.Match(value, @"^(\d{1,2}):(\d{2})$");
                    if (!tm.Success || int.Parse(tm.Groups[1].Value, CultureInfo.InvariantCulture) > 23 || int.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture) > 59) throw FilterError($"時刻は hh:mm にしてください ({value})。");
                    var start = int.Parse(tm.Groups[1].Value, CultureInfo.InvariantCulture) * 3600 + int.Parse(tm.Groups[2].Value, CultureInfo.InvariantCulture) * 60;
                    //hh:mm はその 1 分の範囲
                    return r => MatchRange(op, V(r) is int s ? s : null, start, start + 60, true);
                case ValueKind.Date:
                case ValueKind.DateTime:
                    var (from, to) = ParseDateSpec(value, rule.Value == ValueKind.DateTime) ?? throw FilterError($"日付の書式が違います ({value})。");
                    return r => MatchRange(op, DateTimeOf(V(r), field.Type == MockFieldTypes.Expression ? type : null), from.Ticks, to.Ticks, true);
                case ValueKind.FieldId:
                    if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var otherId)) throw FilterError($"value は比較対象の部品の ID にしてください ({value})。");
                    var other = app.Fields.FirstOrDefault(e => e.Id == otherId) ?? throw FilterError($"比較対象の部品が見つかりません ({otherId})。");
                    if (KindOf(other) != kind) throw FilterError($"比較対象の部品の種類が違います ({other.Name}: {other.EffectiveType})。");
                    return r =>
                    {
                        var b = DateTimeOf(ValueOf(app, r, null, other), null);
                        if (b == null) return op == "!=" ? Settings.EmptyMatchesNegation : op != "=" && Settings.EmptyMatchesComparison;
                        return MatchRange(op, DateTimeOf(V(r), null), b.Value, b.Value);
                    };
                case ValueKind.Ids:
                    var ids = new List<long>();
                    foreach (var part in value.Split('\t').Where(e => e.Length > 0))
                    {
                        if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) throw FilterError($"ID は整数にしてください ({part})。");
                        ids.Add(id);
                    }
                    return r =>
                    {
                        var list = V(r) as List<long> ?? new();
                        if (list.Count == 0) return negative && Settings.EmptyMatchesNegation;
                        var any = list.Any(ids.Contains);
                        return negative ? !any : any;
                    };
                default:
                    throw new InvalidOperationException();
            }
        }

        bool MatchText(FilterKind kind, string op, string[] values, object? value, bool negative)
        {
            var comparison = Settings.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            //比べる文字 (チェックボックス・リストボックスは選択値ごと、添付ファイルはファイル名、matches は中身のテキストも)
            List<string> texts = value switch
            {
                List<string> l => l,
                List<MockAttachment> files => op == "matches" ? files.SelectMany(f => new[] { f.Name, Encoding.UTF8.GetString(f.Content) }).ToList() : files.Select(f => f.Name).ToList(),
                _ => ValText(value) is { Length: > 0 } s ? new List<string> { s } : new List<string>(),
            };
            if (texts.Count == 0) return negative && Settings.EmptyMatchesNegation;
            bool any = op switch
            {
                "=" or "!=" => texts.Any(t => values.Any(v => string.Equals(t, v, comparison))),
                "contains" or "not_contains" => texts.Any(t => values.Any(v => string.Equals(t, v, comparison))),
                //includes は設定によらず大文字と小文字を区別しない (実物 V9.7。= は区別する)
                "includes" or "not_includes" => texts.Any(t => values.Any(v => t.Contains(v, StringComparison.OrdinalIgnoreCase))),
                "matches" => texts.Any(t => values.Any(v => t.Contains(v, comparison))),
                "starts_with" => texts.Any(t => t.StartsWith(values[0], comparison)),
                "ends_with" => texts.Any(t => t.EndsWith(values[0], comparison)),
                _ => false,
            };
            return negative ? !any : any;
        }

        static decimal? NumberOf(object? value) => value switch
        {
            decimal d => d,
            int seconds => seconds,
            long l => l,
            CalcResult c => c.Error == null ? c.Number : null,
            _ => null,
        };

        static long? DateTimeOf(object? value, string? expressionType) => value switch
        {
            DateOnly d => d.ToDateTime(TimeOnly.MinValue).Ticks,
            DateTime dt => dt.Ticks,
            CalcResult c when c.Error == null && c.Text.Length > 0 => System.DateTime.TryParseExact(c.Text, new[] { "yyyy-MM-dd", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm" },
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed) ? parsed.Ticks : null,
            _ => null,
        };

        /// <summary>
        /// 値 x を [from, to) の範囲 (粗い日付・hh:mm は範囲になる) と比べる。= は範囲の中・!= は外・&lt; は from より前・&lt;= は to より前・&gt; は to 以降・&gt;= は from 以降。
        /// exclusiveEnd が false なら from = to の 1 点 (数値)。
        /// </summary>
        bool MatchRange(string op, decimal? x, decimal from, decimal to, bool exclusiveEnd = false)
        {
            if (x == null) return op == "!=" ? Settings.EmptyMatchesNegation : op != "=" && Settings.EmptyMatchesComparison;
            var v = x.Value;
            var inside = exclusiveEnd ? from <= v && v < to : v == from;
            return op switch
            {
                "=" => inside,
                "!=" => !inside,
                "<" => v < from,
                "<=" => exclusiveEnd ? v < to : v <= to,
                ">" => exclusiveEnd ? v >= to : v > to,
                ">=" => v >= from,
                _ => false,
            };
        }

        bool MatchRange(string op, long? x, long from, long to, bool exclusiveEnd = false) => MatchRange(op, (decimal?)x, from, to, exclusiveEnd);

        /// <summary>日付の書式を [開始, 終了) の範囲に。読めなければ null。</summary>
        (System.DateTime From, System.DateTime To)? ParseDateSpec(string value, bool allowTime)
        {
            var today = Now.Date;
            static bool Valid(int y, int m, int d) => y is >= 1 and <= 9999 && m is >= 1 and <= 12 && d >= 1 && d <= System.DateTime.DaysInMonth(y, m);
            var m = Regex.Match(value, @"^(\d{4})(?:-(\d{2})(?:-(\d{2})(?:T(\d{2})(?::(\d{2}))?)?)?)?$");
            if (m.Success)
            {
                int G(int i) => int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture);
                var year = G(1);
                if (!m.Groups[2].Success) return year is >= 1 and <= 9998 ? (new(year, 1, 1), new(year + 1, 1, 1)) : null;
                var month = G(2);
                if (!Valid(year, month, 1)) return null;
                var first = new System.DateTime(year, month, 1);
                if (!m.Groups[3].Success) return (first, first.AddMonths(1));
                if (!Valid(year, month, G(3))) return null;
                var day = new System.DateTime(year, month, G(3));
                if (!m.Groups[4].Success) return (day, day.AddDays(1));
                if (!allowTime || G(4) > 23) return null;
                var hour = day.AddHours(G(4));
                if (!m.Groups[5].Success) return (hour, hour.AddHours(1));
                if (G(5) > 59) return null;
                var minute = hour.AddMinutes(G(5));
                return (minute, minute.AddMinutes(1));
            }
            var days = Regex.Match(value, @"^([+-]?\d+) days$");
            if (days.Success)
            {
                var d = today.AddDays(int.Parse(days.Groups[1].Value, CultureInfo.InvariantCulture));
                return (d, d.AddDays(1));
            }
            var months = Regex.Match(value, @"^([+-]?\d+) months:(\*|\d{1,2}|e)$");
            if (months.Success)
            {
                var first = new System.DateTime(today.Year, today.Month, 1).AddMonths(int.Parse(months.Groups[1].Value, CultureInfo.InvariantCulture));
                return DayOf(first, months.Groups[2].Value);
            }
            var years = Regex.Match(value, @"^([+-]?\d+) years:(\d{1,2}):(\*|\d{1,2}|e)$");
            if (years.Success)
            {
                var month = int.Parse(years.Groups[2].Value, CultureInfo.InvariantCulture);
                if (month is < 1 or > 12) return null;
                var first = new System.DateTime(today.Year + int.Parse(years.Groups[1].Value, CultureInfo.InvariantCulture), month, 1);
                return DayOf(first, years.Groups[3].Value);
            }
            return null;

            //* = その月の任意の日 (月全体)・e = 末日・数字 = その日 (月の日数を超えたら末日。モックが決めた動き)
            static (System.DateTime, System.DateTime)? DayOf(System.DateTime first, string spec)
            {
                if (spec == "*") return (first, first.AddMonths(1));
                var last = first.AddMonths(1).AddDays(-1);
                if (spec == "e") return (last, last.AddDays(1));
                var n = int.Parse(spec, CultureInfo.InvariantCulture);
                if (n is < 1 or > 31) return null;
                var d = first.AddDays(Math.Min(n, last.Day) - 1);
                return (d, d.AddDays(1));
            }
        }
    }
}
