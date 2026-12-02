using Codeer.LowCode.Blazor.DataIO.Connectors;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness
{
    /// <summary>コネクターに直接渡す問い合わせ・書き込みの部品を作る (本体が作らない形・本体を通すと届かない所を確かめるテスト用)。</summary>
    public static class Parts
    {
        public static ConnectorColumnRef Col(string name, int? joinId = null) => new() { Name = name, JoinId = joinId };

        public static ConnectorCompareCondition Compare(string column, ConnectorComparison comparison, object value, int? joinId = null)
            => new() { Column = Col(column, joinId), Comparison = comparison, Value = value };

        public static ConnectorCompareCondition Eq(string column, object value, int? joinId = null) => Compare(column, ConnectorComparison.Equal, value, joinId);

        public static ConnectorContainsCondition Contains(string column, string text, bool isNot = false) => new() { Column = Col(column), Text = text, IsNot = isNot };

        public static ConnectorIsNullCondition IsNull(string column, bool isNot = false, int? joinId = null) => new() { Column = Col(column, joinId), IsNot = isNot };

        public static ConnectorInCondition In(string column, bool isNot, params object[] values) => new() { Column = Col(column), Values = values.ToList(), IsNot = isNot };

        public static ConnectorAndCondition And(params ConnectorCondition[] conditions) => new() { Conditions = conditions.ToList() };

        public static ConnectorOrCondition Or(params ConnectorCondition[] conditions) => new() { Conditions = conditions.ToList() };

        /// <summary>子の列 = 親の列 (exists の中の結び付き)。</summary>
        public static ConnectorOuterColumnCondition Outer(string column, string outerColumn, ConnectorComparison comparison = ConnectorComparison.Equal)
            => new() { Column = Col(column), Comparison = comparison, OuterColumn = Col(outerColumn) };

        public static ConnectorExistsCondition Exists(string table, ConnectorCondition? where, bool isNot = false)
            => new() { Source = new ConnectorRowSource { TableName = table, Where = where }, IsNot = isNot };

        /// <summary>主表の列を読む問い合わせ。</summary>
        public static ConnectorSelectQuery Select(string table, ConnectorCondition? where, params string[] columns)
            => new() { Source = new ConnectorRowSource { TableName = table, Where = where }, Columns = columns.Select(e => Col(e)).ToList() };

        public static ConnectorColumnValue Value(string column, object? value) => new() { ColumnName = column, Value = value };

        public static ConnectorUpdateCommand Update(string table, string keyColumn, object key, params (string Column, object? Value)[] values)
            => new() { TableName = table, Key = { Value(keyColumn, key) }, Values = values.Select(e => Value(e.Column, e.Value)).ToList() };

        public static ConnectorDeleteCommand Delete(string table, object id)
            => new() { TableName = table, Key = { Value("$id", id) } };

        /// <summary>1 列だけ読んだ結果の値 (文字にして並べる)。</summary>
        public static List<string?> Values(this ConnectorSelectResult result)
            => result.Rows.Select(e => MockTestUtil.KeyText(e[0])).ToList();
    }
}
