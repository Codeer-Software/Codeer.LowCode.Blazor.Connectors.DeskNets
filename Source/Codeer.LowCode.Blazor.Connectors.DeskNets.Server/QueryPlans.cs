using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.Repository.Match;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>問い合わせの中の列 (表の別名と列名)。別名は主表が <see cref="QueryScope.MainAlias"/>、結合は <see cref="QueryScope.JoinAlias"/>。</summary>
    record ColumnPlan(string Alias, string Column);

    /// <summary>結合 1 つ (左外部結合)。desknet's NEO では結合せず、主表を読んだあと値を集めて読み、メモリで突き合わせる。</summary>
    class JoinPlan
    {
        public string Table { get; init; } = string.Empty;
        public string Alias { get; init; } = string.Empty;
        public string SourceAlias { get; init; } = string.Empty;
        public string SourceColumn { get; init; } = string.Empty;
        public string DestinationColumn { get; init; } = string.Empty;
        /// <summary>両辺を文字にして比べる (片方が数の列・もう片方が文字の列)。</summary>
        public bool CompareAsText { get; init; }
        public DeskNetsTableDefinition Definition { get; init; } = new();
    }

    /// <summary>並びの 1 項目。</summary>
    record OrderItem(string Alias, string Column, bool Descending);

    /// <summary>どの行か (主表・結合・条件)。読み出しと集計で共通。</summary>
    class RowSourcePlan
    {
        public DeskNetsTableDefinition Definition { get; init; } = new();
        public List<JoinPlan> Joins { get; } = new();
        /// <summary>条件 (畳んだ構文木)。条件なしは null。結合先の列・一覧をまたぐ条件は、別の表を読んで集めた値との一致 (<see cref="InSetNode"/>) になっている。</summary>
        public FilterNode? Where { get; set; }
        /// <summary>条件が必ず偽。要求を送らずに 0 行を返す。</summary>
        public bool IsEmpty { get; set; }
    }

    /// <summary>読み出しの計画。</summary>
    class ReadPlan
    {
        public RowSourcePlan Source { get; init; } = new();
        /// <summary>読む列 (結果の 1 行はこの順の値の配列)。</summary>
        public List<ColumnPlan> Columns { get; } = new();
        /// <summary>並び (結合先の列を含む)。</summary>
        public List<OrderItem> Order { get; } = new();
        /// <summary>読む行数 (本体がページングを付けたとき)。null なら全部。</summary>
        public int? Limit { get; set; }
        public int Offset { get; set; }
        /// <summary>条件に合う行の数も返す。</summary>
        public bool IncludeTotalCount { get; set; }
    }

    // ---------------------------------------------------------------- 条件の構文木

    /// <summary>条件の構文木。</summary>
    abstract record FilterNode;
    record ConstNode(bool Value) : FilterNode;
    record AndNode(List<FilterNode> Children) : FilterNode;
    record OrNode(List<FilterNode> Children) : FilterNode;
    record NotNode(FilterNode Child) : FilterNode;

    enum PredicateOperator
    {
        Equal,
        NotEqual,
        LessThan,
        LessThanOrEqual,
        GreaterThan,
        GreaterThanOrEqual,
        /// <summary>部分一致。値は含む文字 (% や _ は普通の文字)。</summary>
        Like,
        IsNull,
        IsNotNull,
    }

    /// <summary>主表 (この条件で絞る表) の列の比較 1 つ。値は本体が渡した値 (null でない)。列の値が空の行は、空の判定のほかは真にも偽にもならない。</summary>
    record PredicateNode(string Column, PredicateOperator Operator, object? Value) : FilterNode;

    /// <summary>
    /// 列の値が、別の表を読んで集める値 (<see cref="KeySource"/>) のどれかに一致する。真か偽 (不明にならない): 列が空の行は偽、
    /// その not は列が空の行も真 (結合先・子の行が無い行を拾うのに使う)。
    /// </summary>
    record InSetNode(string Column, KeySource Source) : FilterNode;
    /// <summary>列の値が Values のどれかに一致する (<see cref="InSetNode"/> の値を集めたあと。値は列の種類の .NET の値)。列が空の行は偽、not は列が空の行も真。</summary>
    sealed record ValuesNode(string Column, List<object> Values) : FilterNode
    {
        readonly HashSet<string> _keys = Values.Select(DeskNetsValues.KeyText).ToHashSet(StringComparer.Ordinal);

        /// <summary>行の値が一致するか (値の文字 = <see cref="DeskNetsValues.KeyText"/> で比べる)。</summary>
        public bool Contains(object? value) => value != null && _keys.Contains(DeskNetsValues.KeyText(value));
    }

    /// <summary>別の表を条件で読んで、1 つの列の値を集める (結合先の列の条件・一覧をまたぐ条件)。</summary>
    sealed class KeySource
    {
        public string Table { get; init; } = string.Empty;
        public DeskNetsTableDefinition Definition { get; init; } = new();
        /// <summary>その表の条件 (畳む前)。</summary>
        public FilterNode Filter { get; init; } = new ConstNode(true);
        /// <summary>集める列。</summary>
        public string Column { get; init; } = string.Empty;
    }

    // ---------------------------------------------------------------- 集計

    /// <summary>集計の軸・値の列。Bucket があれば、日付・日時の列を期間の開始に丸めた値 (日付の軸)。</summary>
    record AggregateColumn(string Alias, string Column, DateBucketSpec? Bucket = null);

    /// <summary>
    /// 日付の丸め。ShiftMinutes は丸める前に足す分 (時差)、FiscalMonths は四半期・年を切る前に引いて丸めた後に足す月数 (年度の始まりの月 - 1)。
    /// </summary>
    record DateBucketSpec(DateBucket Unit, int ShiftMinutes, int FiscalMonths);

    /// <summary>集計の計画 (本体の ConnectorAggregateQuery の列を表の別名に直したもの)。AppSuite の API に集計は無いので、行を読んでメモリで集計する。</summary>
    class AggregatePlan
    {
        public RowSourcePlan Source { get; init; } = new();
        /// <summary>軸。</summary>
        public List<AggregateColumn> Groups { get; } = new();
        /// <summary>軸の表示名の列 (Groups と同じ数。無い軸は null)。</summary>
        public List<AggregateColumn?> Displays { get; } = new();
        /// <summary>集計する値の列 (本体の Measures と同じ数。行の数は null)。</summary>
        public List<AggregateColumn?> Measures { get; } = new();
        /// <summary>行を選ぶ集計 (WithinGroupsOf)。無ければ null。</summary>
        public AggregatePlan? Within { get; set; }
        /// <summary>行を選ぶ集計の軸の値を、この集計の行から求める列 (Within.Groups と同じ数。この集計の結合で読む)。</summary>
        public List<AggregateColumn> WithinColumns { get; } = new();
        /// <summary>元の問い合わせ (関数・絞り込み・並び・上限)。</summary>
        public ConnectorAggregateQuery Query { get; init; } = new();
    }
}
