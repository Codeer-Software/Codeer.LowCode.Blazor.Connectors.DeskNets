using System.Globalization;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>
    /// 読み出しの計画 (<see cref="ReadPlan"/> / <see cref="AggregatePlan"/>) を AppSuite の一覧 (list_data)・件数 (count_data)・1 件 (get_data) で実行する。
    /// 条件が filter に正確に写せて並びをサーバーに任せられればページ・件数・並びを AppSuite に任せる。写せなければ広めの条件で全部読み (MaxRows まで)、
    /// メモリで評価・並べ・ページを切る。別の表を読んで値を集める条件 (結合先の列の条件・一覧をまたぐ条件) は、値を集めてから主表の条件 (値のどれかに一致) に読み替える。
    /// どの読み方でも MaxRows を超えたらエラーにする (黙って切り捨てない)。
    /// </summary>
    static class QueryExecutor
    {
        /// <summary>値ごとに読む $id の In の値の数の上限 (超えたら全部読んでメモリで評価する)。</summary>
        internal const int MaxIdValues = SqlTranslator.JoinBatchSize;

        // ---------------------------------------------------------------- 一覧・件数

        internal static async Task<List<IDictionary<string, object>>> ReadAsync(DeskNetsConnection connection, ReadPlan read)
        {
            var maxRows = connection.Settings.MaxRows;
            var joins = NeededJoins(read.Joins, read.MainAlias, read.Columns.Select(e => e.Alias).Concat(read.Order.Select(e => e.Alias)));
            var filter = read.IsEmpty ? new ConstNode(false) : read.Where == null ? null : await ResolveAsync(connection, read.Where, read.Definition);
            if (filter is ConstNode constant)
            {
                if (!constant.Value) return read.IsCount ? CountResult(0) : new();
                filter = null;
            }
            //読む列: select・並び・結合元の主表の列 (条件の列は読むときに足す)
            var columns = read.Columns.Where(e => e.Alias == read.MainAlias).Select(e => e.Column)
                .Concat(read.Order.Where(e => e.Alias == read.MainAlias).Select(e => e.Column))
                .Concat(joins.Where(e => e.SourceAlias == read.MainAlias).Select(e => e.SourceColumn)).ToList();
            var (sortColumn, descending, serverSort) = CreateSorter(read.Definition, read.MainAlias, read.Order);

            //$id = 値 (詳細) と $id の In は、正確な filter の読み出しにしない (get_data / 値ごとの list_data)
            var special = filter != null && (FindIdEqual(filter) != null || FindIdValues(filter) != null);
            MappedFilter? mapped = null;
            if (!special)
            {
                var ids = await connection.GetFieldIdsAsync(read.Definition.Name);
                mapped = DeskNetsFilter.Build(read.Definition, filter, ids);
            }

            if (read.IsCount)
            {
                if (mapped is { IsExact: true }) return CountResult(await connection.CountAsync(read.Definition.Name, mapped.Items));
                return CountResult((await ReadFilteredAsync(connection, read.Definition, filter, columns, maxRows)).Count);
            }
            if (read.Limit == 0) return new();

            List<Dictionary<string, object?>> mainRows;
            Dictionary<string, List<Dictionary<string, object?>?>> rowsByAlias;
            if (mapped is { IsExact: true } && serverSort)
            {
                //ページ・並びとも AppSuite
                var ids = await connection.GetFieldIdsAsync(read.Definition.Name);
                mainRows = await ReadRangeAsync(connection, read.Definition, mapped.Items, Fields(connection, read.Definition, columns, filter),
                    DeskNetsFilter.FieldId(read.Definition, sortColumn, ids), descending, read.Offset, read.Limit, maxRows);
                rowsByAlias = await JoinAsync(connection, read, joins, mainRows);
            }
            else
            {
                //条件に合う行を全部読み (MaxRows まで)、メモリで絞り・並べ・ページを切る
                mainRows = await ReadFilteredAsync(connection, read.Definition, filter, columns, maxRows);
                rowsByAlias = await JoinAsync(connection, read, joins, mainRows);
                var order = Page(SortOrder(read, rowsByAlias, mainRows.Count), read.Offset, read.Limit);
                mainRows = order.Select(i => mainRows[i]).ToList();
                rowsByAlias = rowsByAlias.ToDictionary(e => e.Key, e => order.Select(i => e.Value[i]).ToList());
            }

            var result = new List<IDictionary<string, object>>();
            for (var i = 0; i < mainRows.Count; i++)
            {
                var row = new Dictionary<string, object>();
                foreach (var column in read.Columns)
                {
                    object? value = null;
                    rowsByAlias[column.Alias][i]?.TryGetValue(column.Column, out value);
                    row[column.Key] = value!;
                }
                result.Add(row);
            }
            return result;
        }

        static List<IDictionary<string, object>> CountResult(long count) => new() { new Dictionary<string, object> { ["count"] = count } };

        /// <summary>
        /// サーバーの並び: order by が 1 列 (または 1 列 + $id の昇順) で、並べられる種類の主表の列なら AppSuite に任せる。order by が無ければ $id の昇順。
        /// それ以外 (複数列・結合先の列・並べられない種類) は serverSort = false (読む順は $id の昇順・メモリで並べる)。
        /// </summary>
        internal static (string Column, bool Descending, bool ServerSort) CreateSorter(DeskNetsTableDefinition definition, string mainAlias, List<OrderItem> order)
        {
            const string id = DeskNetsTableDefinition.IdColumn;
            if (order.Count == 0) return (id, false, true);
            var first = order[0];
            var rest = order.Skip(1).ToList();
            var restIsId = rest.Count == 0 || (rest.Count == 1 && rest[0].Alias == mainAlias && rest[0].Column == id && !rest[0].Descending);
            if (first.Alias == mainAlias && restIsId && definition.FindColumn(first.Column) is { IsServerSortable: true }) return (first.Column, first.Descending, true);
            return (id, false, false);
        }

        //主表の行に結合先の行を付ける (別名 → 行ごとの値。結合先が無い行は null)
        static async Task<Dictionary<string, List<Dictionary<string, object?>?>>> JoinAsync(DeskNetsConnection connection, ReadPlan read, List<JoinPlan> joins,
            List<Dictionary<string, object?>> mainRows)
        {
            var rowsByAlias = new Dictionary<string, List<Dictionary<string, object?>?>> { [read.MainAlias] = mainRows.Cast<Dictionary<string, object?>?>().ToList() };
            foreach (var join in joins)
            {
                var columns = read.Columns.Where(e => e.Alias == join.Alias).Select(e => e.Column)
                    .Concat(read.Order.Where(e => e.Alias == join.Alias).Select(e => e.Column))
                    .Concat(joins.Where(e => e.SourceAlias == join.Alias).Select(e => e.SourceColumn));
                rowsByAlias[join.Alias] = await ReadJoinAsync(connection, join, rowsByAlias[join.SourceAlias], columns);
            }
            return rowsByAlias;
        }

        //使う別名とその結合元をたどった結合だけ (from の順のまま)。条件だけに使う結合は読まない (条件は値を集めて読み替え済み)
        static List<JoinPlan> NeededJoins(List<JoinPlan> joins, string mainAlias, IEnumerable<string> aliases)
        {
            var needed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var alias in aliases)
            {
                for (var a = alias; a != mainAlias && needed.Add(a);) a = joins.First(e => e.Alias == a).SourceAlias;
            }
            return joins.Where(e => needed.Contains(e.Alias)).ToList();
        }

        static List<int> Page(List<int> order, int offset, int? limit)
            => order.Skip(offset).Take(limit ?? int.MaxValue).ToList();

        //メモリでの並び。並びの項目のあとに $id の昇順。空の値は PostgreSQL と同じく昇順で後・降順で先
        static List<int> SortOrder(ReadPlan read, Dictionary<string, List<Dictionary<string, object?>?>> rowsByAlias, int count)
        {
            var keys = read.Order.Select(e => (e.Alias, e.Column, e.Descending)).ToList();
            if (!keys.Any(e => e.Alias == read.MainAlias && e.Column == DeskNetsTableDefinition.IdColumn)) keys.Add((read.MainAlias, DeskNetsTableDefinition.IdColumn, false));
            object? Value(int row, string alias, string column)
            {
                object? value = null;
                rowsByAlias[alias][row]?.TryGetValue(column, out value);
                return value;
            }
            var order = Enumerable.Range(0, count).ToList();
            order.Sort((a, b) =>
            {
                foreach (var (alias, column, descending) in keys)
                {
                    var x = Value(a, alias, column);
                    var y = Value(b, alias, column);
                    var compare = x == null ? (y == null ? 0 : 1) : y == null ? -1 : DeskNetsValues.Compare(x, y);
                    if (compare != 0) return descending ? -compare : compare;
                }
                return a.CompareTo(b);
            });
            return order;
        }

        // ---------------------------------------------------------------- 条件の読み替え

        /// <summary>
        /// 条件の中の「別の表を読んで集める値との一致」(<see cref="InSetNode"/>) を、値を集めて <see cref="ValuesNode"/> にし、畳み直す。
        /// 集めた値が無ければ偽。table はこの条件で絞る表 (集めた値をその列の種類の値にする)。
        /// </summary>
        internal static async Task<FilterNode> ResolveAsync(DeskNetsConnection connection, FilterNode node, DeskNetsTableDefinition table)
        {
            var cache = new Dictionary<KeySource, List<object>>(ReferenceEqualityComparer.Instance);
            return SqlTranslator.Fold(await ResolveCoreAsync(connection, SqlTranslator.Fold(node), table, cache));
        }

        static async Task<FilterNode> ResolveCoreAsync(DeskNetsConnection connection, FilterNode node, DeskNetsTableDefinition table, Dictionary<KeySource, List<object>> cache)
        {
            switch (node)
            {
                case InSetNode inSet:
                    {
                        if (!cache.TryGetValue(inSet.Source, out var values))
                        {
                            values = await ReadKeysAsync(connection, inSet.Source);
                            cache[inSet.Source] = values;
                        }
                        var kind = table.FindColumn(inSet.Column)!.Kind;
                        var converted = new List<object>();
                        foreach (var value in values)
                        {
                            //列の種類で表せない値 (数値の列に数字でない文字など) はその列のどの行とも一致しない
                            if (DeskNetsValues.TryConvert(kind, value, out var c)) converted.Add(c);
                        }
                        return converted.Count == 0 ? new ConstNode(false) : new ValuesNode(inSet.Column, converted);
                    }
                case NotNode not:
                    return new NotNode(await ResolveCoreAsync(connection, not.Child, table, cache));
                case AndNode and:
                    {
                        var children = new List<FilterNode>();
                        foreach (var child in and.Children) children.Add(await ResolveCoreAsync(connection, child, table, cache));
                        return new AndNode(children);
                    }
                case OrNode or:
                    {
                        var children = new List<FilterNode>();
                        foreach (var child in or.Children) children.Add(await ResolveCoreAsync(connection, child, table, cache));
                        return new OrNode(children);
                    }
                default:
                    return node;
            }
        }

        //別の表を条件で読んで、1 つの列の値を集める (重ならない・null は除く)。読む行は MaxRows まで
        static async Task<List<object>> ReadKeysAsync(DeskNetsConnection connection, KeySource source)
        {
            var filter = await ResolveAsync(connection, source.Filter, source.Definition);
            if (filter is ConstNode { Value: false }) return new();
            var rows = await ReadFilteredAsync(connection, source.Definition, filter is ConstNode ? null : filter, new[] { source.Column }, connection.Settings.MaxRows);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var values = new List<object>();
            foreach (var row in rows)
            {
                if (!row.TryGetValue(source.Column, out var value) || value == null) continue;
                if (seen.Add(DeskNetsValues.KeyText(DeskNetsValues.ToComparable(value)!))) values.Add(value);
            }
            return values;
        }

        // ---------------------------------------------------------------- 読む

        /// <summary>条件の中の列 (メモリで評価するために読む)。</summary>
        static IEnumerable<string> ColumnsOf(FilterNode? node) => node switch
        {
            PredicateNode p => new[] { p.Column },
            ValuesNode v => new[] { v.Column },
            InSetNode s => new[] { s.Column },
            NotNode not => ColumnsOf(not.Child),
            AndNode and => and.Children.SelectMany(ColumnsOf),
            OrNode or => or.Children.SelectMany(ColumnsOf),
            TriNode tri => ColumnsOf(tri.True).Concat(ColumnsOf(tri.False)),
            _ => Array.Empty<string>(),
        };

        /// <summary>
        /// fields に書く部品のキー (列 + 条件の列 + データ ID の部品。$revision は応答の revision なので書かない)。
        /// 数が MaxListFields を超えたら NotSupported (分けて読んで突き合わせない)。
        /// </summary>
        static List<string> Fields(DeskNetsConnection connection, DeskNetsTableDefinition definition, IEnumerable<string> columns, FilterNode? filter)
        {
            var keys = new List<string> { definition.IdKey };
            foreach (var column in columns.Concat(ColumnsOf(filter)))
            {
                if (column is DeskNetsTableDefinition.IdColumn or DeskNetsTableDefinition.RevisionColumn) continue;
                if (!keys.Contains(column, StringComparer.Ordinal)) keys.Add(column);
            }
            var max = connection.Settings.MaxListFields;
            if (0 < max && max < keys.Count)
                throw new DeskNetsException($"Reading {keys.Count} parts of desknet's NEO table '{definition.Name}' at once exceeds MaxListFields ({max}). " +
                    "Reduce the columns of the list (or the columns used in its condition and sorting), or raise MaxListFields if the desknet's NEO allows it.");
            return keys;
        }

        //where が and で含む「$id = 値」の値 (無ければ null)
        static object? FindIdEqual(FilterNode node) => node switch
        {
            PredicateNode { Column: DeskNetsTableDefinition.IdColumn, Operator: PredicateOperator.Equal } p => p.Value,
            AndNode and => and.Children.Select(FindIdEqual).FirstOrDefault(e => e != null),
            _ => null,
        };

        //where が and で含む「$id の In」(集めた値・= の or) の値 (無い・多すぎるなら null)
        static List<object>? FindIdValues(FilterNode node)
        {
            switch (node)
            {
                case ValuesNode { Column: DeskNetsTableDefinition.IdColumn } values when values.Values.Count <= MaxIdValues:
                    return values.Values;
                case OrNode anyOf when anyOf.Children.Count <= MaxIdValues && anyOf.Children.All(e => e is PredicateNode { Column: DeskNetsTableDefinition.IdColumn, Operator: PredicateOperator.Equal }):
                    return anyOf.Children.Cast<PredicateNode>().Select(e => e.Value!).ToList();
                case AndNode and:
                    return and.Children.Select(FindIdValues).FirstOrDefault(e => e != null);
                default:
                    return null;
            }
        }

        //データ ID の文字 (正の整数)。表せなければ null (どの行とも一致しない)
        static string? IdText(object value)
        {
            if (!DeskNetsValues.TryConvert(DeskNetsColumnKind.Number, value, out var converted)) return null;
            var number = (decimal)converted;
            if (number <= 0 || number != decimal.Truncate(number)) return null;
            return DeskNetsValues.FormatNumber(number);
        }

        /// <summary>
        /// 条件に合う行を全部読む (MaxRows まで。並びは $id の昇順)。
        /// where が「$id = 値」を含めば get_data で 1 件、「$id の In」(50 個まで) を含めば値ごとに $id = 値 で読む。
        /// それ以外は filter に写し、正確でなければ読んだ行をメモリで評価して絞る。
        /// </summary>
        internal static async Task<List<Dictionary<string, object?>>> ReadFilteredAsync(DeskNetsConnection connection, DeskNetsTableDefinition definition, FilterNode? filter,
            IEnumerable<string> columns, int maxRows)
        {
            if (filter is ConstNode constant)
            {
                if (!constant.Value) return new();
                filter = null;
            }
            List<Dictionary<string, object?>> rows;
            if (filter != null && FindIdEqual(filter) is { } idValue)
            {
                //詳細: get_data (部品の数の上限が無く、表部品・参照データ一覧の値も入る)。無いデータ ID は 0 行 (無いことを list_data で確かめたときだけ)
                var id = IdText(idValue);
                if (id == null) return new();
                var record = await connection.GetDataAsync(definition, id);
                if (record == null) return new();
                rows = new() { DeskNetsValues.ToValues(definition, record.Value) };
            }
            else if (filter != null && FindIdValues(filter) is { } idValues)
            {
                //$id の In: 値ごとに「$id = 値」とほかの条件で読んで合わせる
                var ids = await connection.GetFieldIdsAsync(definition.Name);
                var fields = Fields(connection, definition, columns, filter);
                rows = new();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var value in idValues)
                {
                    var id = IdText(value);
                    if (id == null || !seen.Add(id)) continue;
                    var mapped = DeskNetsFilter.Build(definition, ReplaceIdValues(filter, id), ids);
                    var read = await ReadRangeAsync(connection, definition, mapped.Items, fields, DeskNetsFilter.FieldId(definition, DeskNetsTableDefinition.IdColumn, ids), false, 0, null, maxRows);
                    rows.AddRange(read);
                    if (maxRows < rows.Count) throw TooManyRows(maxRows);
                }
                rows = rows.GroupBy(e => DeskNetsValues.KeyText(e[DeskNetsTableDefinition.IdColumn] ?? string.Empty)).Select(e => e.First())
                    .OrderBy(e => e[DeskNetsTableDefinition.IdColumn] is decimal d ? d : decimal.MaxValue).ToList();
            }
            else
            {
                var ids = await connection.GetFieldIdsAsync(definition.Name);
                var mapped = DeskNetsFilter.Build(definition, filter, ids);
                rows = await ReadRangeAsync(connection, definition, mapped.Items, Fields(connection, definition, columns, filter),
                    DeskNetsFilter.FieldId(definition, DeskNetsTableDefinition.IdColumn, ids), false, 0, null, maxRows);
                if (mapped.IsExact) return rows;
            }
            return filter == null ? rows : rows.Where(e => DeskNetsFilter.Evaluate(filter, definition, e) == true).ToList();
        }

        //and の中の「$id の In」を「$id = 値」に置き換える (値ごとに読む filter)
        static FilterNode ReplaceIdValues(FilterNode node, string id)
        {
            switch (node)
            {
                case ValuesNode { Column: DeskNetsTableDefinition.IdColumn }:
                case OrNode anyOf when anyOf.Children.All(e => e is PredicateNode { Column: DeskNetsTableDefinition.IdColumn, Operator: PredicateOperator.Equal }):
                    return new PredicateNode(DeskNetsTableDefinition.IdColumn, PredicateOperator.Equal, decimal.Parse(id, CultureInfo.InvariantCulture));
                case AndNode and:
                    {
                        var replaced = false;
                        var children = new List<FilterNode>();
                        foreach (var child in and.Children)
                        {
                            if (!replaced && FindIdValues(child) != null)
                            {
                                children.Add(ReplaceIdValues(child, id));
                                replaced = true;
                            }
                            else children.Add(child);
                        }
                        return new AndNode(children);
                    }
                default:
                    return node;
            }
        }

        /// <summary>
        /// offset から limit 行 (null なら最後まで) を読む。最後まで読むときは 500 行ずつ、limit があるときは 1 回 5000 行まで続きを読む。
        /// 返った行数が頼んだ数より少なければ終わり。最後まで読むときは maxRows を超えたらエラー。同じデータ ID の行は 1 度だけ (読む間に行が動いたとき)。
        /// </summary>
        static async Task<List<Dictionary<string, object?>>> ReadRangeAsync(DeskNetsConnection connection, DeskNetsTableDefinition definition, IReadOnlyCollection<FilterItem> items,
            IReadOnlyCollection<string> fields, string sortFieldId, bool descending, int offset, int? limit, int maxRows)
        {
            var rows = new List<Dictionary<string, object?>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var position = offset;
            while (limit == null || rows.Count < limit)
            {
                var size = limit == null ? DeskNetsConnection.ReadAllPageSize : Math.Min(DeskNetsConnection.MaxLimit, limit.Value - rows.Count);
                var page = await connection.ListAsync(definition.Name, fields, items, sortFieldId, descending, position, size);
                foreach (var element in page)
                {
                    var values = DeskNetsValues.ToValues(definition, element);
                    //データ ID が読めない行を同じ行として捨てない (ID の部品のキーが定義と違う)
                    if (values[DeskNetsTableDefinition.IdColumn] == null)
                        throw new DeskNetsException($"desknet's NEO: a record of table '{definition.Name}' has no data ID (key '{definition.IdKey}'). Update the desknet's NEO metadata in the designer and deploy again.", DeskNetsErrorKind.Unknown);
                    if (seen.Add(DeskNetsValues.KeyText(values[DeskNetsTableDefinition.IdColumn] ?? string.Empty))) rows.Add(values);
                }
                if (limit == null && maxRows < rows.Count) throw TooManyRows(maxRows);
                position += page.Count;
                if (page.Count < size) break;
            }
            return limit == null ? rows : rows.Take(limit.Value).ToList();
        }

        static DeskNetsException TooManyRows(int maxRows)
            => new($"The query returned more than {maxRows} rows (MaxRows of the desknet's NEO data source). Narrow the condition or use paging.", DeskNetsErrorKind.InvalidRequest);

        /// <summary>
        /// 結合先の行: 結合元の値を集めて読み、値で突き合わせる (同じ値の行が複数あれば最初の 1 行)。読む行は合わせて MaxRows まで。
        /// 結合先が $id なら 50 個ずつ (値ごとに $id = 値)、それ以外は値を 1 回でまとめて読む (50 個ずつにすると、メモリで評価するたびに表を全部読み直す)。
        /// </summary>
        static async Task<List<Dictionary<string, object?>?>> ReadJoinAsync(DeskNetsConnection connection, JoinPlan join, List<Dictionary<string, object?>?> sourceRows,
            IEnumerable<string> columns)
        {
            var maxRows = connection.Settings.MaxRows;
            var destination = join.Definition.FindColumn(join.DestinationColumn)!;
            var readColumns = columns.Append(join.DestinationColumn).ToList();
            var keys = new List<object>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in sourceRows)
            {
                if (row == null || !row.TryGetValue(join.SourceColumn, out var value) || value == null) continue;
                if (!DeskNetsValues.TryConvert(destination.Kind, value, out var converted)) continue;
                if (seen.Add(DeskNetsValues.KeyText(DeskNetsValues.ToComparable(converted)!))) keys.Add(converted);
            }

            var batch = destination.Name == DeskNetsTableDefinition.IdColumn ? SqlTranslator.JoinBatchSize : Math.Max(1, keys.Count);
            var read = 0;
            var found = new Dictionary<string, Dictionary<string, object?>>(StringComparer.Ordinal);
            for (var start = 0; start < keys.Count; start += batch)
            {
                var filter = new ValuesNode(join.DestinationColumn, keys.Skip(start).Take(batch).ToList());
                var rows = await ReadFilteredAsync(connection, join.Definition, filter, readColumns, maxRows - read);
                read += rows.Count;
                foreach (var values in rows)
                {
                    if (!values.TryGetValue(join.DestinationColumn, out var value) || value == null) continue;
                    found.TryAdd(DeskNetsValues.KeyText(DeskNetsValues.ToComparable(value)!), values);
                }
            }

            return sourceRows.Select(row =>
            {
                if (row == null || !row.TryGetValue(join.SourceColumn, out var value) || value == null) return null;
                if (!DeskNetsValues.TryConvert(destination.Kind, value, out var converted)) return null;
                return found.TryGetValue(DeskNetsValues.KeyText(DeskNetsValues.ToComparable(converted)!), out var joined) ? joined : null;
            }).ToList();
        }

        // ---------------------------------------------------------------- 集計

        //集計の 1 単位 (1 行)
        sealed class Member
        {
            public Dictionary<string, Dictionary<string, object?>?> Rows { get; } = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// 集計を実行する。AppSuite の API に集計は無いので、条件に合う行を全部読み (MaxRows まで)、結合先を読んで突き合わせ、メモリで集計する。
        /// 意味は SQL と同じ (件数は行数・それ以外は空の値を除いて集計し、値が 1 つも無ければ null・軸の空の値は 1 つのグループ)。
        /// </summary>
        internal static async Task<List<IDictionary<string, object>>> AggregateAsync(DeskNetsConnection connection, AggregatePlan plan)
        {
            var maxRows = connection.Settings.MaxRows;
            var filter = plan.IsEmpty ? new ConstNode(false) : plan.Where == null ? null : await ResolveAsync(connection, plan.Where, plan.Definition);
            var isEmpty = filter is ConstNode { Value: false };
            if (filter is ConstNode) filter = null;

            //行を選ぶ定義 (WithinGroupsOf): 先にその集計を実行して、選ばれた軸の値の組を集める。1 行も無ければどの行も選ばれない
            HashSet<string>? withinKeys = null;
            var withinColumns = plan.Within?.On.Select(e => e.Outer).ToList() ?? new();
            if (plan.Within != null && !isEmpty)
            {
                var selected = await AggregateAsync(connection, plan.Within.Plan);
                if (selected.Count == 0) isEmpty = true;
                withinKeys = selected.Select(row => TupleKey(plan.Within.On.Select(e => row.TryGetValue(e.InnerAlias, out var value) ? value : null))).ToHashSet(StringComparer.Ordinal);
            }

            var used = plan.Groups.Concat(plan.Measures.Where(e => e.Column != null).Select(e => e.Column!)).Concat(withinColumns).ToList();
            var joins = NeededJoins(plan.Joins, plan.MainAlias, used.Where(e => e.Alias != plan.MainAlias).Select(e => e.Alias));
            IEnumerable<string> ColumnsOfAlias(string alias)
                => used.Where(e => e.Alias == alias).Select(e => e.Column).Concat(joins.Where(e => e.SourceAlias == alias).Select(e => e.SourceColumn));
            var members = new List<Member>();
            if (!isEmpty)
            {
                foreach (var row in await ReadFilteredAsync(connection, plan.Definition, filter, ColumnsOfAlias(plan.MainAlias), maxRows))
                {
                    var member = new Member();
                    member.Rows[plan.MainAlias] = row;
                    members.Add(member);
                }
                //結合先 (結合元の値で読み、突き合わせる)
                foreach (var join in joins)
                {
                    var joined = await ReadJoinAsync(connection, join, members.Select(e => e.Rows.GetValueOrDefault(join.SourceAlias)).ToList(), ColumnsOfAlias(join.Alias));
                    for (var i = 0; i < members.Count; i++) members[i].Rows[join.Alias] = joined[i];
                }
                //行を選ぶ定義に合う行だけ残す
                if (withinKeys != null && plan.Within!.On.Count != 0)
                    members = members.Where(e => withinKeys.Contains(TupleKey(withinColumns.Select(c => ValueOf(e, c))))).ToList();
            }

            //軸でまとめる (軸なしは 1 グループ。行が無くても 1 行返す)
            var groups = new List<List<Member>>();
            if (plan.Groups.Count == 0)
            {
                groups.Add(members);
            }
            else
            {
                var index = new Dictionary<string, List<Member>>(StringComparer.Ordinal);
                foreach (var member in members)
                {
                    var key = TupleKey(plan.Groups.Select(e => ValueOf(member, e)));
                    if (!index.TryGetValue(key, out var list))
                    {
                        list = new();
                        index[key] = list;
                        groups.Add(list);
                    }
                    list.Add(member);
                }
            }

            var results = new List<Dictionary<string, object?>>();
            foreach (var group in groups)
            {
                var measures = plan.Measures.ToDictionary(e => e, e => Compute(e, group));
                if (!plan.Having.All(e => IsMatch(measures[e.Measure], e.Operator, e.Value))) continue;
                var row = new Dictionary<string, object?>(StringComparer.Ordinal);
                var first = group.FirstOrDefault();
                foreach (var item in plan.Items)
                {
                    row[item.Alias] = item.Expression switch
                    {
                        AggregateColumn column => first == null ? null : ValueOf(first, column),
                        AggregateNullFlag flag => (first == null ? null : ValueOf(first, flag.Column)) == null ? 1L : 0L,
                        AggregateRank rank => Rank(rank, first == null ? null : ValueOf(first, rank.Column)),
                        AggregateFunctionCall call => measures[call],
                        _ => 1L,
                    };
                }
                results.Add(row);
            }

            if (plan.IsGroupCount) return CountResult(results.Count);

            //並び (PostgreSQL と同じく空の値は昇順で後・降順で先)。同じ順位は元の順のまま
            var ordered = results.Select((row, i) => (row, i)).ToList();
            ordered.Sort((a, b) =>
            {
                foreach (var (alias, descending) in plan.OrderBy)
                {
                    var x = a.row.GetValueOrDefault(alias);
                    var y = b.row.GetValueOrDefault(alias);
                    var compare = x == null ? (y == null ? 0 : 1) : y == null ? -1 : DeskNetsValues.Compare(x, y);
                    if (compare != 0) return descending ? -compare : compare;
                }
                return a.i.CompareTo(b.i);
            });
            return ordered.Skip(plan.Offset).Take(plan.Limit ?? int.MaxValue)
                .Select(e => (IDictionary<string, object>)e.row.ToDictionary(x => x.Key, x => x.Value!)).ToList();
        }

        //値の組の突き合わせの文字 (空の値は空の値と一致する)
        static string TupleKey(IEnumerable<object?> values)
            => string.Join("\u0001", values.Select(e => e is { } value ? "v" + DeskNetsValues.KeyText(DeskNetsValues.ToComparable(value)!) : "\u0000"));

        static object? ValueOf(Member member, AggregateColumn column)
        {
            object? value = null;
            member.Rows.GetValueOrDefault(column.Alias)?.TryGetValue(column.Column, out value);
            return column.Bucket == null ? value : Truncate(value, column.Bucket);
        }

        /// <summary>
        /// PostgreSQL の date_trunc と同じ丸め (結果は日時。日付の列は 0:00 の日時として丸める)。週は月曜始まり。
        /// 時差と年度の月のずれは PostgreSQL の interval と同じく足し引きする (月の加減で日が無ければその月の末日)。
        /// </summary>
        internal static DateTime? Truncate(object? value, DateBucketSpec bucket)
        {
            DateTime c;
            switch (value)
            {
                case null: return null;
                case DateTime dateTime: c = dateTime; break;
                case DateOnly date: c = date.ToDateTime(TimeOnly.MinValue); break;
                default: throw new DeskNetsException($"A value of '{value.GetType().Name}' cannot be grouped by a period of a date.", DeskNetsErrorKind.NotSupported);
            }
            c = c.AddMinutes(bucket.ShiftMinutes);
            switch (bucket.Unit)
            {
                case "hour": return new DateTime(c.Year, c.Month, c.Day, c.Hour, 0, 0);
                case "day": return c.Date;
                case "week": return c.Date.AddDays(-(((int)c.DayOfWeek + 6) % 7));
                case "month": return new DateTime(c.Year, c.Month, 1);
            }
            var s = c.AddMonths(-bucket.FiscalMonths);
            var start = bucket.Unit == "quarter" ? new DateTime(s.Year, (s.Month - 1) / 3 * 3 + 1, 1) : new DateTime(s.Year, 1, 1);
            return start.AddMonths(bucket.FiscalMonths);
        }

        static long Rank(AggregateRank rank, object? value)
        {
            if (value == null) return rank.Else;
            var text = DeskNetsValues.KeyText(value);
            foreach (var (code, order) in rank.Codes)
            {
                if (code == text) return order;
            }
            return rank.Else;
        }

        //SQL と同じ意味: 件数は行数、それ以外は空の値を除いて集計し、値が 1 つも無ければ null
        static object? Compute(AggregateFunctionCall call, List<Member> members)
        {
            if (call.Column == null) return (long)members.Count;
            var values = members.Select(e => ValueOf(e, call.Column)).Where(e => e != null).Select(e => e!).ToList();
            switch (call.Function)
            {
                case "count":
                    return (long)values.Count;
                case "countdistinct":
                    return (long)values.Select(e => DeskNetsValues.KeyText(DeskNetsValues.ToComparable(e)!)).Distinct(StringComparer.Ordinal).Count();
                case "sum":
                    return values.Count == 0 ? null : values.Sum(DeskNetsValues.ToDecimal);
                case "avg":
                    return values.Count == 0 ? null : values.Sum(DeskNetsValues.ToDecimal) / values.Count;
                case "min":
                    return values.Count == 0 ? null : values.Aggregate((a, b) => DeskNetsValues.Compare(a, b) <= 0 ? a : b);
                case "max":
                    return values.Count == 0 ? null : values.Aggregate((a, b) => DeskNetsValues.Compare(a, b) >= 0 ? a : b);
                default:
                    throw new InvalidOperationException();
            }
        }

        static bool IsMatch(object? value, string op, decimal right)
        {
            if (value == null) return false;
            var left = DeskNetsValues.ToDecimal(value);
            return op switch
            {
                "=" => left == right,
                "<>" => left != right,
                "<" => left < right,
                "<=" => left <= right,
                ">" => left > right,
                ">=" => left >= right,
                _ => throw new InvalidOperationException(),
            };
        }
    }
}
