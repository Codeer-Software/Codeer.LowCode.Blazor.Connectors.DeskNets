using Codeer.LowCode.Blazor.DataIO.Connectors;
using System.Globalization;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>問い合わせ 1 つ分の表 (主表と結合)。exists の中の問い合わせでは Parent に 1 つ外側がある。</summary>
    sealed class QueryScope
    {
        /// <summary>主表の別名。</summary>
        internal const string MainAlias = "";

        /// <summary>結合の表の別名 (結合の番号から作る)。</summary>
        internal static string JoinAlias(int joinId) => "j" + joinId.ToString(CultureInfo.InvariantCulture);

        internal static string AliasOf(ConnectorColumnRef column) => column.JoinId is int joinId ? JoinAlias(joinId) : MainAlias;

        public QueryScope? Parent { get; init; }
        public DeskNetsTableDefinition Definition { get; init; } = new();
        public Dictionary<string, DeskNetsTableDefinition> Aliases { get; } = new(StringComparer.Ordinal);
        public List<JoinPlan> Joins { get; } = new();

        public JoinPlan Join(string alias) => Joins.First(e => e.Alias == alias);
    }

    /// <summary>
    /// 本体が渡す問い合わせの部品 (ConnectorSelectQuery / ConnectorAggregateQuery / 条件の木) を、読み出し・集計の計画にする。
    /// AppSuite は結合も exists も持たないので、結合先の列の条件と一覧をまたぐ条件 (exists) は「別の表を条件で読んで値を集め、主表の列がそのどれかに一致」に置き換える。
    /// 本体の条件は否定を葉まで押し下げてあり (葉の IsNot・逆の比較)、列の値が空の行は空の判定のほかどの葉にも合わない。
    /// </summary>
    static class QueryPlanBuilder
    {
        /// <summary>結合先を読むときに 1 回の要求に入れる値の数。</summary>
        internal const int JoinBatchSize = 50;

        internal static DeskNetsException NotSupported(string what)
            => new($"{what} is not supported by the desknet's NEO connector.");

        // ---------------------------------------------------------------- 表と列

        internal static async Task<QueryScope> CreateScopeAsync(ConnectorRowSource source, QueryScope? parent, Func<string, Task<DeskNetsTableDefinition>> getDefinition)
        {
            var scope = new QueryScope { Parent = parent, Definition = await getDefinition(source.TableName) };
            scope.Aliases[QueryScope.MainAlias] = scope.Definition;
            foreach (var join in source.Joins)
            {
                var alias = QueryScope.JoinAlias(join.JoinId);
                var sourceAlias = QueryScope.AliasOf(join.FromColumn);
                //結合の元は主表か、先に並んだ結合
                if (scope.Aliases.ContainsKey(alias) || !scope.Aliases.TryGetValue(sourceAlias, out var sourceDefinition)) throw NotSupported("This form of a join");
                var joinDefinition = await getDefinition(join.TableName);
                CheckColumn(sourceDefinition, join.FromColumn.Name);
                CheckColumn(joinDefinition, join.ToColumnName);
                scope.Aliases[alias] = joinDefinition;
                scope.Joins.Add(new JoinPlan
                {
                    Table = join.TableName,
                    Alias = alias,
                    SourceAlias = sourceAlias,
                    SourceColumn = join.FromColumn.Name,
                    DestinationColumn = join.ToColumnName,
                    CompareAsText = join.CompareAsText,
                    Definition = joinDefinition,
                });
            }
            return scope;
        }

        //列の参照 (この問い合わせの表だけ)
        static (string Alias, DeskNetsTableDefinition Definition) Resolve(QueryScope scope, ConnectorColumnRef column)
        {
            var alias = QueryScope.AliasOf(column);
            if (!scope.Aliases.TryGetValue(alias, out var definition)) throw NotSupported("A column of a table that is not joined");
            CheckColumn(definition, column.Name);
            return (alias, definition);
        }

        //値が JSON の列 (複数選択・ユーザー / 組織・添付・表部品) は読み書きと空の判定だけ (条件・並び・集計には使えない。JSON の文字をメモリで比べない)
        static void RejectJsonColumn(DeskNetsTableDefinition definition, string column, string usage)
        {
            if (definition.FindColumn(column) is { IsJson: true } found)
                throw new DeskNetsException($"Column '{column}' ({found.PartType}) of desknet's NEO table '{definition.Name}' can only be read, written and checked for empty. It cannot be used in {usage}.");
        }

        static void CheckColumn(DeskNetsTableDefinition definition, string column)
        {
            if (definition.FindColumn(column) == null)
                throw new DeskNetsException($"Table '{definition.Name}' has no column '{column}' (it is not a part of the desknet's NEO app, or the metadata is old).", DeskNetsErrorKind.NotFound);
        }

        // ---------------------------------------------------------------- 読み出し

        internal static async Task<ReadPlan> SelectAsync(ConnectorSelectQuery query, Func<string, Task<DeskNetsTableDefinition>> getDefinition)
        {
            var scope = await CreateScopeAsync(query.Source, null, getDefinition);
            var read = new ReadPlan
            {
                Source = await CreateSourceAsync(scope, query.Source, getDefinition),
                Limit = query.Limit,
                Offset = query.Offset,
                IncludeTotalCount = query.IncludeTotalCount,
            };
            foreach (var column in query.Columns) read.Columns.Add(new ColumnPlan(Resolve(scope, column).Alias, column.Name));
            foreach (var order in query.OrderBy)
            {
                var (alias, definition) = Resolve(scope, order.Column);
                RejectJsonColumn(definition, order.Column.Name, "sorting");
                read.Order.Add(new OrderItem(alias, order.Column.Name, order.IsDescending));
            }
            return read;
        }

        static async Task<RowSourcePlan> CreateSourceAsync(QueryScope scope, ConnectorRowSource source, Func<string, Task<DeskNetsTableDefinition>> getDefinition)
        {
            var plan = new RowSourcePlan { Definition = scope.Definition };
            plan.Joins.AddRange(scope.Joins);
            if (source.Where == null) return plan;
            var node = Fold(await ConditionAsync(scope, source.Where, getDefinition));
            if (node is ConstNode constant) plan.IsEmpty = !constant.Value;
            else plan.Where = node;
            return plan;
        }

        // ---------------------------------------------------------------- 条件

        /// <summary>主表だけの条件 (結合・exists の外側が無い。書き込みの前の確かめに使う)。</summary>
        internal static Task<FilterNode> ConditionAsync(DeskNetsTableDefinition definition, ConnectorCondition condition, Func<string, Task<DeskNetsTableDefinition>> getDefinition)
        {
            var scope = new QueryScope { Definition = definition };
            scope.Aliases[QueryScope.MainAlias] = definition;
            return ConditionAsync(scope, condition, getDefinition);
        }

        static async Task<FilterNode> ConditionAsync(QueryScope scope, ConnectorCondition condition, Func<string, Task<DeskNetsTableDefinition>> getDefinition)
        {
            switch (condition)
            {
                case ConnectorNoRowsCondition:
                    return new ConstNode(false);
                case ConnectorAndCondition and:
                    {
                        var children = new List<FilterNode>();
                        foreach (var child in and.Conditions) children.Add(await ConditionAsync(scope, child, getDefinition));
                        return new AndNode(children);
                    }
                case ConnectorOrCondition or:
                    {
                        var children = new List<FilterNode>();
                        foreach (var child in or.Conditions) children.Add(await ConditionAsync(scope, child, getDefinition));
                        return new OrNode(children);
                    }
                case ConnectorCompareCondition compare:
                    return Leaf(scope, compare.Column, new PredicateNode(compare.Column.Name, ToOperator(compare.Comparison), compare.Value));
                case ConnectorInCondition inCondition:
                    {
                        //In は = の or、Not In は <> の and (列の値が空の行はどちらにも合わない)
                        var op = inCondition.IsNot ? PredicateOperator.NotEqual : PredicateOperator.Equal;
                        var terms = inCondition.Values.Select(e => (FilterNode)new PredicateNode(inCondition.Column.Name, op, e)).ToList();
                        if (terms.Count == 0) throw NotSupported("A condition with an empty list of values");
                        return Leaf(scope, inCondition.Column, terms.Count == 1 ? terms[0] : inCondition.IsNot ? new AndNode(terms) : new OrNode(terms));
                    }
                case ConnectorContainsCondition contains:
                    {
                        var like = new PredicateNode(contains.Column.Name, PredicateOperator.Like, contains.Text);
                        return Leaf(scope, contains.Column, contains.IsNot ? new NotNode(like) : like);
                    }
                case ConnectorIsNullCondition isNull:
                    {
                        var (alias, _) = Resolve(scope, isNull.Column);
                        var empty = new PredicateNode(isNull.Column.Name, PredicateOperator.IsNull, null);
                        var notEmpty = new PredicateNode(isNull.Column.Name, PredicateOperator.IsNotNull, null);
                        if (alias == QueryScope.MainAlias) return isNull.IsNot ? notEmpty : empty;
                        //結合先の行が無ければ結合先の列は空
                        return isNull.IsNot ? LiftJoined(scope, alias, notEmpty, empty, false) : LiftJoined(scope, alias, empty, notEmpty, true);
                    }
                case ConnectorExistsCondition exists:
                    return await ExistsAsync(scope, exists, getDefinition);
                case ConnectorOuterColumnCondition:
                    throw NotSupported("A condition across a list whose link to the parent is inside 'or' (or outside a condition across a list)");
                default:
                    throw NotSupported($"The condition '{condition.GetType().Name}'");
            }
        }

        //空の判定のほかの葉: 値が JSON の列は拒否。結合先の列なら主表の条件に持ち上げる
        static FilterNode Leaf(QueryScope scope, ConnectorColumnRef column, FilterNode term)
        {
            var (alias, definition) = Resolve(scope, column);
            RejectJsonColumn(definition, column.Name, "conditions other than checking for empty");
            if (alias == QueryScope.MainAlias) return term;
            var notEmpty = new PredicateNode(column.Name, PredicateOperator.IsNotNull, null);
            return LiftJoined(scope, alias, And(notEmpty, term), And(notEmpty, new NotNode(term)), null);
        }

        static FilterNode And(FilterNode a, FilterNode b) => new AndNode(new List<FilterNode> { a, b });

        static PredicateOperator ToOperator(ConnectorComparison comparison) => comparison switch
        {
            ConnectorComparison.Equal => PredicateOperator.Equal,
            ConnectorComparison.NotEqual => PredicateOperator.NotEqual,
            ConnectorComparison.LessThan => PredicateOperator.LessThan,
            ConnectorComparison.LessThanOrEqual => PredicateOperator.LessThanOrEqual,
            ConnectorComparison.GreaterThan => PredicateOperator.GreaterThan,
            ConnectorComparison.GreaterThanOrEqual => PredicateOperator.GreaterThanOrEqual,
            _ => throw NotSupported($"The comparison '{comparison}'"),
        };

        /// <summary>
        /// 結合先の列の条件を、主表の条件 (真になる行) に持ち上げる。
        /// 結合ごとに「結合先の表を条件で読んで結合先の列の値を集め、結合元の列がそのどれかに一致」に置き換える (多段は主表までくり返す)。
        /// trueFilter は結合先の行が合う条件、falseFilter は合わない (偽になる) 条件。
        /// missing は結合先の行が無いとき (結合元が空・相手が無い) の条件の値: true (空である) / false (空でない) / null (不明 = 合わない)。
        /// </summary>
        static FilterNode LiftJoined(QueryScope scope, string alias, FilterNode trueFilter, FilterNode falseFilter, bool? missing)
        {
            while (alias != QueryScope.MainAlias)
            {
                var join = scope.Join(alias);
                var trueKeys = new InSetNode(join.SourceColumn, new KeySource { Table = join.Table, Definition = join.Definition, Filter = trueFilter, Column = join.DestinationColumn });
                var falseKeys = new InSetNode(join.SourceColumn, new KeySource { Table = join.Table, Definition = join.Definition, Filter = falseFilter, Column = join.DestinationColumn });
                //結合先の行が無い行は missing の値になる (not (一致) は結合元が空の行も真。InSetNode)
                trueFilter = missing == true ? new NotNode(falseKeys) : trueKeys;
                falseFilter = missing == false ? new NotNode(trueKeys) : falseKeys;
                alias = join.SourceAlias;
            }
            return trueFilter;
        }

        /// <summary>
        /// 一覧をまたぐ条件 (exists): 子の表を条件で読んで子の列の値を集め、親の列がそのどれかに一致。
        /// 親との結び付きは、条件の直下 (and の子かそれ単体) に 1 つだけある「子の主表の列 = 親の主表の列」だけを受け付ける。
        /// </summary>
        static async Task<FilterNode> ExistsAsync(QueryScope scope, ConnectorExistsCondition exists, Func<string, Task<DeskNetsTableDefinition>> getDefinition)
        {
            var child = await CreateScopeAsync(exists.Source, scope, getDefinition);
            var parts = exists.Source.Where switch
            {
                null => new List<ConnectorCondition>(),
                ConnectorAndCondition and => and.Conditions,
                var single => new List<ConnectorCondition> { single },
            };
            ConnectorOuterColumnCondition? link = null;
            var rest = new List<FilterNode>();
            foreach (var part in parts)
            {
                if (part is ConnectorOuterColumnCondition outer)
                {
                    if (link != null) throw NotSupported("A condition across a list with more than one link column");
                    link = outer;
                    continue;
                }
                rest.Add(await ConditionAsync(child, part, getDefinition));
            }
            if (link == null) throw NotSupported("A condition across a list without a link to the parent");
            if (link.Comparison != ConnectorComparison.Equal) throw NotSupported("A condition across a list other than 'child column = parent column'");
            if (link.Column.JoinId != null || link.OuterColumn.JoinId != null) throw NotSupported("A condition across a list that is linked through a joined table");
            CheckColumn(child.Definition, link.Column.Name);
            CheckColumn(scope.Definition, link.OuterColumn.Name);

            var keys = new InSetNode(link.OuterColumn.Name, new KeySource
            {
                Table = exists.Source.TableName,
                Definition = child.Definition,
                Filter = rest.Count == 0 ? new ConstNode(true) : rest.Count == 1 ? rest[0] : new AndNode(rest),
                Column = link.Column.Name,
            });
            //exists は真か偽 (不明にならない)。親の列が空なら偽 (not exists は真。InSetNode の not)
            return exists.IsNot ? new NotNode(keys) : keys;
        }

        /// <summary>定数を畳む (and / or / not の中の真・偽を消す)。</summary>
        internal static FilterNode Fold(FilterNode node)
        {
            switch (node)
            {
                case NotNode not:
                    {
                        var folded = Fold(not.Child);
                        return folded is ConstNode constant ? new ConstNode(!constant.Value) : new NotNode(folded);
                    }
                case AndNode and:
                    {
                        var children = new List<FilterNode>();
                        foreach (var child in and.Children.Select(Fold))
                        {
                            if (child is ConstNode constant)
                            {
                                if (!constant.Value) return new ConstNode(false);
                                continue;
                            }
                            children.Add(child);
                        }
                        return children.Count == 0 ? new ConstNode(true) : children.Count == 1 ? children[0] : new AndNode(children);
                    }
                case OrNode or:
                    {
                        var children = new List<FilterNode>();
                        foreach (var child in or.Children.Select(Fold))
                        {
                            if (child is ConstNode constant)
                            {
                                if (constant.Value) return new ConstNode(true);
                                continue;
                            }
                            children.Add(child);
                        }
                        return children.Count == 0 ? new ConstNode(false) : children.Count == 1 ? children[0] : new OrNode(children);
                    }
                default:
                    return node;
            }
        }

        // ---------------------------------------------------------------- 集計

        internal static async Task<AggregatePlan> AggregateAsync(ConnectorAggregateQuery query, Func<string, Task<DeskNetsTableDefinition>> getDefinition)
        {
            var scope = await CreateScopeAsync(query.Source, null, getDefinition);
            var plan = new AggregatePlan { Source = await CreateSourceAsync(scope, query.Source, getDefinition), Query = query };
            foreach (var group in query.Groups)
            {
                plan.Groups.Add(GroupColumn(scope, group));
                plan.Displays.Add(group.DisplayColumn == null ? null : AggregateColumnOf(scope, group.DisplayColumn));
            }
            foreach (var measure in query.Measures) plan.Measures.Add(measure.Column == null ? null : AggregateColumnOf(scope, measure.Column));

            if (query.WithinGroupsOf is { } within)
            {
                if (within.WithinGroupsOf != null || within.Source.TableName != query.Source.TableName) throw NotSupported("This form of selecting groups (WithinGroupsOf)");
                plan.Within = await AggregateAsync(within, getDefinition);
                //選ぶ側の軸の値は、この集計の行 (この集計の結合) から求める
                foreach (var group in within.Groups) plan.WithinColumns.Add(GroupColumn(scope, group));
            }
            return plan;
        }

        static AggregateColumn AggregateColumnOf(QueryScope scope, ConnectorColumnRef column)
        {
            var (alias, definition) = Resolve(scope, column);
            RejectJsonColumn(definition, column.Name, "aggregation");
            return new AggregateColumn(alias, column.Name);
        }

        static AggregateColumn GroupColumn(QueryScope scope, ConnectorAggregateGroup group)
        {
            var column = AggregateColumnOf(scope, group.Column);
            return group.Bucket is { } bucket ? column with { Bucket = new DateBucketSpec(bucket, group.UtcOffsetMinutes, group.FiscalYearStartMonth - 1) } : column;
        }
    }
}
