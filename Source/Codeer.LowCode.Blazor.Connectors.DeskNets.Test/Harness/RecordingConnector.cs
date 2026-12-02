using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DataIO.Db.Definition;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness
{
    /// <summary>本体が渡した問い合わせ・書き込みの部品を記録して、そのまま中のコネクター (DeskNetsConnector) に渡す。</summary>
    public class RecordingConnector : IDataSourceConnector
    {
        readonly IDataSourceConnector _inner;

        public RecordingConnector(IDataSourceConnector inner) => _inner = inner;

        public string DataSourceName => _inner.DataSourceName;

        public List<ConnectorSelectQuery> Selects { get; } = new();
        public List<ConnectorAggregateQuery> Aggregates { get; } = new();
        public List<ConnectorInsertCommand> Inserts { get; } = new();
        public List<ConnectorUpdateCommand> Updates { get; } = new();
        public List<ConnectorDeleteCommand> Deletes { get; } = new();

        public void Clear()
        {
            Selects.Clear();
            Aggregates.Clear();
            Inserts.Clear();
            Updates.Clear();
            Deletes.Clear();
        }

        public Task<List<DbTableDefinition>> GetTableDefinitionsAsync() => _inner.GetTableDefinitionsAsync();

        public Task<DbTableDefinition?> GetTableDefinitionAsync(string tableName) => _inner.GetTableDefinitionAsync(tableName);

        public Task<ConnectorSelectResult> SelectAsync(ConnectorSelectQuery query)
        {
            Selects.Add(query);
            return _inner.SelectAsync(query);
        }

        public Task<ConnectorAggregateResult> AggregateAsync(ConnectorAggregateQuery query)
        {
            Aggregates.Add(query);
            return _inner.AggregateAsync(query);
        }

        public Task<ConnectorInsertResult> InsertAsync(ConnectorInsertCommand command)
        {
            Inserts.Add(command);
            return _inner.InsertAsync(command);
        }

        public Task<ConnectorUpdateResult> UpdateAsync(ConnectorUpdateCommand command)
        {
            Updates.Add(command);
            return _inner.UpdateAsync(command);
        }

        public Task<ConnectorDeleteResult> DeleteAsync(ConnectorDeleteCommand command)
        {
            Deletes.Add(command);
            return _inner.DeleteAsync(command);
        }
    }
}
