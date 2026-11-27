using System.Globalization;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>条件を絞り込み条件 (filter.item) に写した結果。</summary>
    sealed class MappedFilter
    {
        /// <summary>filter.item (AND)。空なら絞らない。</summary>
        public List<FilterItem> Items { get; } = new();
        /// <summary>
        /// Items が SQL の条件と同じ行を返すか。false なら Items は「広めの条件」(SQL の条件に合う行を全部含む) で、
        /// 読んだ行を <see cref="DeskNetsFilter.Evaluate"/> で絞る。
        /// </summary>
        public bool IsExact { get; set; } = true;
    }

    /// <summary>
    /// 条件の構文木 → AppSuite の絞り込み条件 (filter.item = 部品 1 つ・演算子 1 つの AND) と、読んだ行のメモリでの評価。
    /// not は比較まで押し下げ (ド・モルガン)、and は子ごとに写し、or は同じ選択の部品の = だけをまとめ、ほかは丸ごと「真」に緩める。
    /// 緩めたら <see cref="MappedFilter.IsExact"/> が false になり、SQL の条件の全体をメモリで評価する (SQL の 3 値の論理)。
    /// </summary>
    static class DeskNetsFilter
    {
        //写す途中の葉 (列名・演算子・値)。部品 ID は最後に引く
        sealed record Leaf(string Column, string Operator, string? Value);

        /// <summary>
        /// 条件を filter に写す。filter が null なら条件なし (正確)。fieldIds は「部品のキー → 部品 ID」。
        /// 写す葉の部品のキーが fieldIds に無ければ NotFound (別の部品に当てない)。
        /// </summary>
        internal static MappedFilter Build(DeskNetsTableDefinition definition, FilterNode? filter, IReadOnlyDictionary<string, string> fieldIds)
        {
            var result = new MappedFilter();
            if (filter == null) return result;
            var (leaves, exact) = Map(definition, PushNot(filter, false));
            result.IsExact = exact;
            foreach (var leaf in leaves.Distinct())
                result.Items.Add(new FilterItem(FieldId(definition, leaf.Column, fieldIds), leaf.Operator, leaf.Value));
            return result;
        }

        /// <summary>列の部品 ID ($id はデータ ID の部品)。無ければ NotFound。</summary>
        internal static string FieldId(DeskNetsTableDefinition definition, string column, IReadOnlyDictionary<string, string> fieldIds)
        {
            var key = column == DeskNetsTableDefinition.IdColumn ? definition.IdKey : column;
            if (fieldIds.TryGetValue(key, out var id)) return id;
            throw new DeskNetsException($"The part '{key}' of desknet's NEO table '{definition.Name}' (column '{column}') was not found in the app of the connection. " +
                "The app may have been changed. Update the metadata and deploy the design again.", DeskNetsErrorKind.NotFound);
        }

        // ---------------------------------------------------------------- not の押し下げ

        //not を比較まで押し下げる (SQL の 3 値の論理でも成り立つ形だけ)。押し下げられない not (集めた値との一致の not) は残す
        static FilterNode PushNot(FilterNode node, bool negate)
        {
            switch (node)
            {
                case NotNode not:
                    return PushNot(not.Child, !negate);
                case AndNode and:
                    {
                        var children = and.Children.Select(e => PushNot(e, negate)).ToList();
                        return negate ? new OrNode(children) : new AndNode(children);
                    }
                case OrNode or:
                    {
                        var children = or.Children.Select(e => PushNot(e, negate)).ToList();
                        return negate ? new AndNode(children) : new OrNode(children);
                    }
                case ConstNode constant:
                    return negate ? new ConstNode(!constant.Value) : constant;
                case PredicateNode predicate when negate:
                    {
                        //not (x op v) は x の逆の演算子 v (どちらも x が null なら unknown)
                        PredicateOperator? inverse = predicate.Operator switch
                        {
                            PredicateOperator.Equal => PredicateOperator.NotEqual,
                            PredicateOperator.NotEqual => PredicateOperator.Equal,
                            PredicateOperator.LessThan => PredicateOperator.GreaterThanOrEqual,
                            PredicateOperator.LessThanOrEqual => PredicateOperator.GreaterThan,
                            PredicateOperator.GreaterThan => PredicateOperator.LessThanOrEqual,
                            PredicateOperator.GreaterThanOrEqual => PredicateOperator.LessThan,
                            PredicateOperator.IsNull => PredicateOperator.IsNotNull,
                            PredicateOperator.IsNotNull => PredicateOperator.IsNull,
                            _ => null,
                        };
                        //not like は印を付けた葉にする (NotLike)
                        if (inverse == null) return predicate.Operator == PredicateOperator.Like ? new NotLikeNode(predicate.Column, (string)predicate.Value!) : new NotNode(predicate);
                        return predicate with { Operator = inverse.Value };
                    }
                default:
                    return negate ? new NotNode(node) : node;
            }
        }

        //not like (押し下げの途中だけで使う)
        sealed record NotLikeNode(string Column, string Text) : FilterNode;

        // ---------------------------------------------------------------- 写し

        static (List<Leaf> Leaves, bool Exact) Map(DeskNetsTableDefinition definition, FilterNode node)
        {
            switch (node)
            {
                case ConstNode constant:
                    //偽は filter に書けない (一番外の偽は要求を送らない。中の偽は畳んで消えている)
                    return (new(), constant.Value);
                case PredicateNode predicate:
                    return MapPredicate(definition, predicate);
                case NotLikeNode notLike:
                    return MapLike(definition, notLike.Column, notLike.Text, true);
                case ValuesNode values:
                    return MapValues(definition, values.Column, values.Values);
                case AndNode and:
                    {
                        var leaves = new List<Leaf>();
                        var exact = true;
                        foreach (var child in and.Children)
                        {
                            var (childLeaves, childExact) = Map(definition, child);
                            exact &= childExact;
                            leaves.AddRange(childLeaves);
                        }
                        return (MergeNotEqual(definition, leaves), exact);
                    }
                case OrNode or:
                    {
                        //同じ選択の部品 (ラジオ・プルダウン) の = の or はタブ区切りの = にまとめる
                        if (or.Children.All(e => e is PredicateNode { Operator: PredicateOperator.Equal }))
                        {
                            var predicates = or.Children.Cast<PredicateNode>().ToList();
                            if (predicates.Select(e => e.Column).Distinct().Count() == 1) return MapValues(definition, predicates[0].Column, predicates.Select(e => e.Value!).ToList());
                        }
                        //ほかの or は丸ごと緩める
                        return (new(), false);
                    }
                default:
                    return (new(), false);
            }
        }

        //and の中の同じ選択の部品の != はタブ区切りの 1 つの != にまとめる (Not In)
        static List<Leaf> MergeNotEqual(DeskNetsTableDefinition definition, List<Leaf> leaves)
        {
            var result = new List<Leaf>();
            foreach (var group in leaves.GroupBy(e => (e.Column, e.Operator)))
            {
                var column = definition.FindColumn(group.Key.Column);
                if (group.Key.Operator == "!=" && column?.PartType is "radio" or "select" && 1 < group.Count())
                {
                    result.Add(new Leaf(group.Key.Column, "!=", string.Join("\t", group.Select(e => e.Value).Distinct())));
                    continue;
                }
                result.AddRange(group);
            }
            return result;
        }

        static (List<Leaf>, bool) Loose() => (new(), false);

        static string Op(PredicateOperator op) => op switch
        {
            PredicateOperator.Equal => "=",
            PredicateOperator.NotEqual => "!=",
            PredicateOperator.LessThan => "<",
            PredicateOperator.LessThanOrEqual => "<=",
            PredicateOperator.GreaterThan => ">",
            PredicateOperator.GreaterThanOrEqual => ">=",
            _ => throw new InvalidOperationException(),
        };

        static Leaf NotNull(string column) => new(column, "is_not_null", null);

        static (List<Leaf>, bool) MapPredicate(DeskNetsTableDefinition definition, PredicateNode predicate)
        {
            var column = definition.FindColumn(predicate.Column);
            if (column == null) return Loose();
            var op = predicate.Operator;

            if (op is PredicateOperator.IsNull or PredicateOperator.IsNotNull)
            {
                //$id は必ずある
                if (column.Name == DeskNetsTableDefinition.IdColumn) return op == PredicateOperator.IsNotNull ? (new(), true) : Loose();
                //表部品・参照データ一覧は一覧の応答に値が入らないことがあるので、読んだ行でも判定できない
                if (column.Kind == DeskNetsColumnKind.Rows)
                    throw new DeskNetsException($"The column '{column.Name}' (a table part) cannot be used in a condition.");
                if (!column.CanFilterNull) return Loose();
                return (new() { new Leaf(column.Name, op == PredicateOperator.IsNull ? "is_null" : "is_not_null", null) }, true);
            }
            if (op is PredicateOperator.Like or PredicateOperator.StartsWith or PredicateOperator.EndsWith)
            {
                var text = (string)predicate.Value!;
                if (op == PredicateOperator.Like) return MapLike(definition, column.Name, text, false);
                if (column.PartType != "textbox" || text.Length == 0 || text.Contains('\t')) return Loose();
                return (new() { new Leaf(column.Name, op == PredicateOperator.StartsWith ? "starts_with" : "ends_with", text) }, true);
            }
            if (predicate.Value == null || !DeskNetsValues.TryConvert(column.Kind, predicate.Value, out var converted)) return Loose();

            if (column.Name == DeskNetsTableDefinition.IdColumn)
                return op == PredicateOperator.Equal ? (new() { new Leaf(column.Name, "=", DeskNetsValues.FormatNumber((decimal)converted)) }, true) : Loose();
            if (column.Name == DeskNetsTableDefinition.RevisionColumn || column.IsExpression) return Loose();

            switch (column.PartType)
            {
                case "textbox":
                case "radio":
                case "select":
                    {
                        if (op is not (PredicateOperator.Equal or PredicateOperator.NotEqual)) return Loose();
                        var text = (string)converted;
                        if (text.Length == 0 || text.Contains('\t')) return Loose();
                        return op == PredicateOperator.Equal
                            ? (new() { new Leaf(column.Name, "=", text) }, true)
                            : (new() { new Leaf(column.Name, "!=", text), NotNull(column.Name) }, true);
                    }
                case "number":
                    {
                        var text = DeskNetsValues.FormatNumber((decimal)converted);
                        return Compare(column.Name, op, text, true);
                    }
                case "date":
                    {
                        var value = (DateTime)converted;
                        //時刻のある値と日付の比較は日付の列の値を 0:00 として比べる (メモリで評価する)
                        if (value != value.Date) return Loose();
                        return Compare(column.Name, op, value.ToString(DeskNetsValues.DateFormat, CultureInfo.InvariantCulture), true);
                    }
                case "datetime":
                    {
                        var value = (DateTime)converted;
                        return MapMinutes(column.Name, op, value, value.Ticks % TimeSpan.TicksPerMinute == 0,
                            d => d.ToString(DeskNetsValues.DateTimeMinuteFormat, CultureInfo.InvariantCulture), (d, minutes) => d < DateTime.MaxValue.AddMinutes(-minutes - 1) ? d.AddMinutes(minutes) : null);
                    }
                case "time":
                    {
                        var value = (TimeOnly)converted;
                        var ticks = value.ToTimeSpan().Ticks;
                        var floor = new TimeSpan(ticks - ticks % TimeSpan.TicksPerMinute);
                        return MapMinutes(column.Name, op, floor, ticks % TimeSpan.TicksPerMinute == 0,
                            t => ((int)t.TotalHours).ToString("00", CultureInfo.InvariantCulture) + ":" + t.Minutes.ToString("00", CultureInfo.InvariantCulture),
                            (t, minutes) => t.Add(TimeSpan.FromMinutes(minutes)) is var r && r < TimeSpan.FromDays(1) ? r : null);
                    }
            }
            return Loose();
        }

        //大小の比較 (= 以外には is_not_null を並べる)
        static (List<Leaf>, bool) Compare(string column, PredicateOperator op, string value, bool exact)
        {
            var leaves = new List<Leaf> { new(column, Op(op), value) };
            if (op != PredicateOperator.Equal) leaves.Add(NotNull(column));
            return (leaves, exact);
        }

        /// <summary>
        /// 分までしか書けない比較 (日時・時刻)。値の秒が 0 の &gt;= と &lt; は正確。それ以外は分に丸めた広めの範囲で写す (正確でない):
        /// = は [分, 分 + 1 分)、&lt;= と秒のある &lt; は &lt; 分 + 1 分、&gt; と秒のある &gt;= は &gt;= 分、&lt;&gt; は写さない。
        /// </summary>
        static (List<Leaf>, bool) MapMinutes<T>(string column, PredicateOperator op, T value, bool whole, Func<T, string> format, Func<T, int, T?> addMinutes)
            where T : struct
        {
            var floor = value;
            if (typeof(T) == typeof(DateTime))
            {
                var d = (DateTime)(object)value;
                floor = (T)(object)new DateTime(d.Ticks - d.Ticks % TimeSpan.TicksPerMinute);
            }
            var floorText = format(floor);
            var next = addMinutes(floor, 1);
            var leaves = new List<Leaf>();
            switch (op)
            {
                case PredicateOperator.GreaterThanOrEqual when whole:
                    return Compare(column, op, floorText, true);
                case PredicateOperator.LessThan when whole:
                    return Compare(column, op, floorText, true);
                case PredicateOperator.Equal:
                    leaves.Add(new(column, ">=", floorText));
                    if (next != null) leaves.Add(new(column, "<", format(next.Value)));
                    break;
                case PredicateOperator.LessThanOrEqual:
                case PredicateOperator.LessThan:
                    if (next == null) return Loose();
                    leaves.Add(new(column, "<", format(next.Value)));
                    break;
                case PredicateOperator.GreaterThan:
                case PredicateOperator.GreaterThanOrEqual:
                    leaves.Add(new(column, ">=", floorText));
                    break;
                default:
                    return Loose();
            }
            leaves.Add(NotNull(column));
            return (leaves, false);
        }

        //部分一致 (includes / not_includes)。文字一行・複数行・リッチテキストだけ。空の文字の部分一致は「空でない」
        static (List<Leaf>, bool) MapLike(DeskNetsTableDefinition definition, string name, string text, bool not)
        {
            var column = definition.FindColumn(name);
            if (column == null || column.PartType is not ("textbox" or "textarea" or "richeditor") || text.Contains('\t')) return Loose();
            if (text.Length == 0)
                //like '%%' は空でない行すべて。not like '%%' は無い (どの行も真にならない) が filter に書けないので緩める
                return not ? Loose() : (new() { NotNull(name) }, true);
            return (new() { new Leaf(name, not ? "not_includes" : "includes", text), NotNull(name) }, true);
        }

        //値のどれかに一致。選択の部品 (ラジオ・プルダウン) だけタブ区切りの = に写す
        static (List<Leaf>, bool) MapValues(DeskNetsTableDefinition definition, string name, List<object> values)
        {
            var column = definition.FindColumn(name);
            if (column == null || column.PartType is not ("radio" or "select")) return Loose();
            var items = new List<string>();
            foreach (var value in values)
            {
                //列の種類で表せない値はどの行とも一致しない
                if (!DeskNetsValues.TryConvert(column.Kind, value, out var converted)) continue;
                var text = (string)converted;
                if (text.Length == 0 || text.Contains('\t')) return Loose();
                items.Add(text);
            }
            //一致する値が無い (偽) は filter に書けない
            if (items.Count == 0) return Loose();
            return (new() { new Leaf(name, "=", string.Join("\t", items.Distinct())) }, true);
        }

        // ---------------------------------------------------------------- メモリでの評価

        /// <summary>
        /// 読んだ行 (<see cref="DeskNetsValues.ToValues"/> の結果) で条件を評価する。SQL の 3 値の論理 (null = unknown)。
        /// 文字の "" は null (読んだ時点で null)。文字の一致・部分一致は大文字と小文字を区別する (本体は PostgreSQL の = と like を書く)。
        /// </summary>
        internal static bool? Evaluate(FilterNode node, DeskNetsTableDefinition definition, Dictionary<string, object?> row)
        {
            switch (node)
            {
                case ConstNode constant:
                    return constant.Value;
                case NotNode not:
                    return !Evaluate(not.Child, definition, row);
                case AndNode and:
                    {
                        bool? result = true;
                        foreach (var child in and.Children)
                        {
                            var value = Evaluate(child, definition, row);
                            if (value == false) return false;
                            if (value == null) result = null;
                        }
                        return result;
                    }
                case OrNode or:
                    {
                        bool? result = false;
                        foreach (var child in or.Children)
                        {
                            var value = Evaluate(child, definition, row);
                            if (value == true) return true;
                            if (value == null) result = null;
                        }
                        return result;
                    }
                case ValuesNode values:
                    return values.Contains(DeskNetsValues.ToComparable(row.GetValueOrDefault(values.Column)));
                case PredicateNode predicate:
                    return EvaluatePredicate(predicate, definition, row);
                default:
                    throw new InvalidOperationException("Unexpected condition node: " + node.GetType().Name);
            }
        }

        static bool? EvaluatePredicate(PredicateNode predicate, DeskNetsTableDefinition definition, Dictionary<string, object?> row)
        {
            var column = definition.FindColumn(predicate.Column)!;
            var value = row.GetValueOrDefault(predicate.Column);
            switch (predicate.Operator)
            {
                case PredicateOperator.IsNull:
                    return value == null;
                case PredicateOperator.IsNotNull:
                    return value != null;
            }
            if (value == null || predicate.Value == null) return null;
            if (predicate.Operator is PredicateOperator.Like or PredicateOperator.StartsWith or PredicateOperator.EndsWith)
            {
                var text = value as string ?? DeskNetsValues.KeyText(value);
                var pattern = predicate.Value as string ?? DeskNetsValues.KeyText(predicate.Value);
                return predicate.Operator switch
                {
                    PredicateOperator.StartsWith => text.StartsWith(pattern, StringComparison.Ordinal),
                    PredicateOperator.EndsWith => text.EndsWith(pattern, StringComparison.Ordinal),
                    _ => text.Contains(pattern, StringComparison.Ordinal),
                };
            }
            //列の種類で表せない値との比較は unknown にする (どの行とも一致しない。DB なら型のエラー)
            if (!DeskNetsValues.TryConvert(column.Kind, predicate.Value, out var right)) return null;
            var compare = DeskNetsValues.Compare(value, right);
            return predicate.Operator switch
            {
                PredicateOperator.Equal => compare == 0,
                PredicateOperator.NotEqual => compare != 0,
                PredicateOperator.LessThan => compare < 0,
                PredicateOperator.LessThanOrEqual => compare <= 0,
                PredicateOperator.GreaterThan => compare > 0,
                PredicateOperator.GreaterThanOrEqual => compare >= 0,
                _ => null,
            };
        }
    }
}
