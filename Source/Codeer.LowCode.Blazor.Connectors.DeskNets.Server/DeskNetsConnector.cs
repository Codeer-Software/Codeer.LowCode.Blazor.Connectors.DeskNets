using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DataIO.Db.Definition;
using System.Globalization;
using System.Runtime.ExceptionServices;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>
    /// desknet's NEO (AppSuite) のデータソース 1 つを受け持つコネクター。本体が渡す問い合わせを AppSuite API (一覧・件数・1 件・作成・更新・削除) にする。
    /// ホストは DbAccessor の Connectors に渡す: <c>new DbAccessor(dataSources) { Connectors = connections.Select(e => new DeskNetsConnector(e, metadataFile)).ToArray() }</c>。
    /// desknet's NEO への書き込みはトランザクションに入らない (1 件ごとに確定し、ロールバックで戻らない)。
    /// </summary>
    public class DeskNetsConnector : IDataSourceConnector
    {
        readonly DeskNetsConnection _connection;
        readonly DeskNetsMetadataFile? _metadataFile;

        /// <param name="connection">desknet's NEO への接続 (<see cref="DeskNetsConnection.FromDataSources"/>)。</param>
        /// <param name="metadataFile">
        /// 表の定義 (列の契約) の出所。指定すると定義をこのファイルから読む (ファイルに無い表は無い。部品 ID だけ実行時に get_app から引く)。
        /// デザイナは <see cref="DeskNetsMetadataFile.FromProject"/>、Web アプリは <see cref="DeskNetsMetadataFile.FromDeployedDesign"/>。
        /// null なら表ごとに最初の 1 回 get_app から作る。
        /// </param>
        public DeskNetsConnector(DeskNetsConnection connection, DeskNetsMetadataFile? metadataFile = null)
        {
            _connection = connection;
            _metadataFile = metadataFile;
        }

        internal DeskNetsConnection Connection => _connection;

        public string DataSourceName => _connection.Settings.Name;

        // ---------------------------------------------------------------- 定義

        //表の定義。ファイルから読むときは、接続文字列の Apps にある表だけ (アプリの指定は Apps のものを使う。ファイルには無い)
        internal Task<DeskNetsTableDefinition> GetDefinitionAsync(string table)
        {
            if (_metadataFile == null) return _connection.GetTableDefinitionAsync(table);
            var app = _connection.GetApp(table);
            var definition = _metadataFile.Load(DataSourceName).FirstOrDefault(e => e.Name == table) ?? throw _metadataFile.TableNotFound(DataSourceName, table);
            //列名の決まり (部品名 / 部品識別子) がファイルと違えば、別の部品に当てないように止める
            if (definition.FieldKey != app.FieldKey) throw _metadataFile.FieldKeyMismatch(DataSourceName, table, definition.FieldKey, app.FieldKey);
            return Task.FromResult(definition);
        }

        public async Task<List<DbTableDefinition>> GetTableDefinitionsAsync()
        {
            //ファイルから読むときは「ファイルにあって Apps にもある表」
            if (_metadataFile != null)
                return _metadataFile.Load(DataSourceName).Where(e => _connection.Settings.Apps.Any(a => a.Name == e.Name)).Select(e => e.ToTableDefinition()).ToList();
            return (await _connection.GetTableDefinitionsAsync()).Select(e => e.ToTableDefinition()).ToList();
        }

        //無い表は null にせず、理由 (Apps に無い・メタ情報のファイルに無い) を書いた例外にする
        public async Task<DbTableDefinition?> GetTableDefinitionAsync(string tableName)
            => (await GetDefinitionAsync(tableName)).ToTableDefinition();

        // ---------------------------------------------------------------- 読み出し

        public async Task<ConnectorSelectResult> SelectAsync(ConnectorSelectQuery query)
            => await QueryExecutor.ReadAsync(_connection, await QueryPlanBuilder.SelectAsync(query, GetDefinitionAsync));

        public async Task<ConnectorAggregateResult> AggregateAsync(ConnectorAggregateQuery query)
            => await QueryExecutor.AggregateAsync(_connection, await QueryPlanBuilder.AggregateAsync(query, GetDefinitionAsync));

        // ---------------------------------------------------------------- 書き込み

        static DeskNetsColumnDefinition GetColumn(DeskNetsTableDefinition definition, string name)
            => definition.FindColumn(name) ?? throw new DeskNetsException($"desknet's NEO table '{definition.Name}' has no column '{name}'.", DeskNetsErrorKind.NotFound);

        static DeskNetsException ReadOnlyColumn(DeskNetsTableDefinition definition, string name)
            => new($"Column '{name}' of desknet's NEO table '{definition.Name}' is read-only and cannot be written.", DeskNetsErrorKind.InvalidRequest);

        static DeskNetsException NotRecordKey(DeskNetsTableDefinition definition, string column)
            => new($"A record of desknet's NEO table '{definition.Name}' cannot be identified by column '{column}'. Bind the Id field to '{DeskNetsTableDefinition.IdColumn}' (the data ID).");

        //データ ID・版の文字 (0 以上の整数)。表せなければ null
        internal static string? IntegerText(object? value)
        {
            if (value == null || value is string { Length: 0 }) return null;
            if (!DeskNetsValues.TryConvert(DeskNetsColumnKind.Number, value, out var converted)) return null;
            var number = (decimal)converted;
            if (number < 0 || number != decimal.Truncate(number)) return null;
            return DeskNetsValues.FormatNumber(number);
        }

        /// <summary>
        /// 作成 (insert_data)。値が null の列は送らない (アプリの初期値を潰さない)。版 ($revision) は AppSuite が付けるので送らない。
        /// 読み取り専用の列 ($id を含む) に値があればエラー。添付は足すファイルだけ (消す指定は見ない)。戻り値は作成されたレコードのデータ ID。
        /// </summary>
        public async Task<ConnectorInsertResult> InsertAsync(ConnectorInsertCommand command)
        {
            var definition = await GetDefinitionAsync(command.TableName);
            if (command.KeyColumnNames.Count != 1 || command.KeyColumnNames[0] != DeskNetsTableDefinition.IdColumn)
                throw NotRecordKey(definition, command.KeyColumnNames.FirstOrDefault(e => e != DeskNetsTableDefinition.IdColumn) ?? string.Empty);

            var values = new List<KeyValuePair<string, string>>();
            var files = new List<DeskNetsConnection.FormFile>();
            foreach (var item in command.Values)
            {
                var name = item.ColumnName;
                var column = GetColumn(definition, name);
                if (name == DeskNetsTableDefinition.RevisionColumn) continue;
                if (column.Kind == DeskNetsColumnKind.Files && !column.IsReadOnly)
                {
                    var change = DeskNetsAttachments.ParseChange(definition.Name, name, item.Value);
                    files.AddRange(change.Additions.Select((e, i) => new DeskNetsConnection.FormFile(DeskNetsAttachments.ParameterName(name, i), e.Name, e.ContentType, e.Content)));
                    continue;
                }
                if (item.Value == null) continue;
                if (column.IsReadOnly) throw ReadOnlyColumn(definition, name);
                values.Add(new(DeskNetsAttachments.ParameterName(name, 0), DeskNetsValues.ToFormValue(definition.Name, column, item.Value)));
            }
            var id = await _connection.InsertAsync(command.TableName, values, files);
            //読み出しで返すのと同じ値 ($id は数値の列)
            return new ConnectorInsertResult { KeyValues = new object[] { DeskNetsValues.TryParseNumber(id, out var number) ? number : id } };
        }

        //書き込みの対象のデータ ID (キーの列は $id だけ)。表せない値なら null (合う行は無い)
        static string? GetTargetId(DeskNetsTableDefinition definition, List<ConnectorColumnValue> key)
        {
            if (key.Count != 1 || key[0].ColumnName != DeskNetsTableDefinition.IdColumn)
                throw NotRecordKey(definition, key.FirstOrDefault(e => e.ColumnName != DeskNetsTableDefinition.IdColumn)?.ColumnName ?? string.Empty);
            var id = IntegerText(key[0].Value);
            return id is null or "0" ? null : id;
        }

        /// <summary>
        /// データ ID が id で、条件 (キー・版のほかの条件) にも合う行 (確かめの読み出し。get_data で 1 件読み、条件はメモリで評価する)。
        /// </summary>
        async Task<List<Dictionary<string, object?>>> ReadTargetAsync(DeskNetsTableDefinition definition, string id, List<FilterNode> conditions, IEnumerable<string> columns)
        {
            var nodes = new List<FilterNode> { new PredicateNode(DeskNetsTableDefinition.IdColumn, PredicateOperator.Equal, decimal.Parse(id, CultureInfo.InvariantCulture)) };
            nodes.AddRange(conditions);
            var filter = await QueryExecutor.ResolveAsync(_connection, new AndNode(nodes), definition);
            return await QueryExecutor.ReadFilteredAsync(_connection, definition, filter, columns, _connection.Settings.MaxRows);
        }

        //今のレコードの版 (get_data)。無い (list_data で確かめた) なら Exists = false。読めなければ DeskNetsException
        async Task<(bool Exists, string? Revision)> ReadRevisionAsync(DeskNetsTableDefinition definition, string id)
        {
            var record = await _connection.GetDataAsync(definition, id);
            if (record == null) return (false, null);
            var values = DeskNetsValues.ToValues(definition, record.Value);
            return (true, values[DeskNetsTableDefinition.RevisionColumn] is { } revision ? DeskNetsValues.KeyText(revision) : null);
        }

        //書き込みが status = ng のあとの読み直し。読み直しも失敗したら (無いと確かめられない) 書き込みのエラーをそのまま投げる
        async Task<(bool Exists, string? Revision)> ReadRevisionAfterFailureAsync(DeskNetsTableDefinition definition, string id, DeskNetsException failure)
        {
            try
            {
                return await ReadRevisionAsync(definition, id);
            }
            catch (DeskNetsException)
            {
                ExceptionDispatchInfo.Throw(failure);
                throw;
            }
        }

        /// <summary>
        /// 更新 (update_data)。版の条件 (楽観ロック = ExpectedVersion の $revision) は {{revision}} に渡す (無ければ 0 = AppSuite が版を確かめない)。書く値の版 ($revision) は送らない (AppSuite が進める)。
        /// キーと版のほかに条件があれば先に読んで確かめる。添付を消すときは今のレコードにある添付の ID だけ送る。
        /// status = ng なら読み直し、無い (get_data が ng で list_data でも 0 件) → false・版が送ったものと違う → false・どちらでもない (読み直しの失敗を含む) → 応答のエラーをそのまま投げる (エラー番号を決め打ちしない)。
        /// </summary>
        public async Task<ConnectorUpdateResult> UpdateAsync(ConnectorUpdateCommand command)
        {
            var definition = await GetDefinitionAsync(command.TableName);
            var id = GetTargetId(definition, command.Key);

            var values = new List<KeyValuePair<string, string>>();
            var attachments = new Dictionary<string, DeskNetsAttachments.Change>(StringComparer.Ordinal);
            foreach (var item in command.Values)
            {
                var name = item.ColumnName;
                var column = GetColumn(definition, name);
                if (name == DeskNetsTableDefinition.RevisionColumn) continue;
                if (name == DeskNetsTableDefinition.IdColumn)
                {
                    //Id の列を同じ値で書くのは何もしない (データ ID は変えられない)
                    if (id != null && IntegerText(item.Value) == id) continue;
                    throw ReadOnlyColumn(definition, name);
                }
                if (column.Kind == DeskNetsColumnKind.Files && !column.IsReadOnly)
                {
                    var change = DeskNetsAttachments.ParseChange(definition.Name, name, item.Value);
                    if (!change.IsEmpty) attachments[name] = change;
                    continue;
                }
                if (column.IsReadOnly) throw ReadOnlyColumn(definition, name);
                values.Add(new(DeskNetsAttachments.ParameterName(name, 0), DeskNetsValues.ToFormValue(definition.Name, column, item.Value)));
            }
            if (id == null) return new ConnectorUpdateResult { IsUpdated = false };

            //版の条件。$revision の版は AppSuite に確かめさせる。版が空であること・表せない版との一致が条件なら、合う行は無い (AppSuite のレコードは必ず版を持つ)
            string? revision = null;
            var conditions = new List<FilterNode>();
            if (command.ExpectedVersion is { } version)
            {
                GetColumn(definition, version.ColumnName);
                if (version.ColumnName == DeskNetsTableDefinition.RevisionColumn)
                {
                    revision = IntegerText(version.Value);
                    if (revision == null) return new ConnectorUpdateResult { IsUpdated = false };
                }
                else
                {
                    //$revision 以外の列の版は、ほかの条件と同じく先に読んで確かめる
                    conditions.Add(version.Value == null
                        ? new PredicateNode(version.ColumnName, PredicateOperator.IsNull, null)
                        : new PredicateNode(version.ColumnName, PredicateOperator.Equal, version.Value));
                }
            }
            if (command.Where != null) conditions.Add(await QueryPlanBuilder.ConditionAsync(definition, command.Where, GetDefinitionAsync));
            if (conditions.Count != 0 && (await ReadTargetAsync(definition, id, conditions, Array.Empty<string>())).Count == 0) return new ConnectorUpdateResult { IsUpdated = false };
            //版 0 を送ると AppSuite は版を確かめないので、条件の版が 0 なら今の版が 0 であることを読んで確かめる (原子的でない)
            if (revision == "0")
            {
                var (exists, current) = await ReadRevisionAsync(definition, id);
                if (!exists || current != "0") return new ConnectorUpdateResult { IsUpdated = false };
            }

            //添付: 消す ID は今のレコードのその部品にあるものだけ (無いものは黙って外す)
            var files = new List<DeskNetsConnection.FormFile>();
            if (attachments.Values.Any(e => e.Deletions.Count != 0))
            {
                var names = attachments.Where(e => e.Value.Deletions.Count != 0).Select(e => e.Key).ToList();
                var rows = await ReadTargetAsync(definition, id, conditions, names);
                if (rows.Count != 1) return new ConnectorUpdateResult { IsUpdated = false };
                foreach (var name in names)
                {
                    var stored = DeskNetsAttachments.ReadFiles(rows[0].TryGetValue(name, out var v) ? v as string : null).Select(e => e.Id).ToHashSet(StringComparer.Ordinal);
                    var deletions = attachments[name].Deletions.Where(stored.Contains).ToList();
                    for (var i = 0; i < deletions.Count; i++) values.Add(new(DeskNetsAttachments.ParameterName(name, i, ".del_attachment_id"), deletions[i]));
                }
            }
            foreach (var (name, change) in attachments)
                files.AddRange(change.Additions.Select((e, i) => new DeskNetsConnection.FormFile(DeskNetsAttachments.ParameterName(name, i), e.Name, e.ContentType, e.Content)));

            //送る値が無くても送る (本体は版を進めるために保存する。AppSuite も版を進める)
            try
            {
                await _connection.UpdateAsync(command.TableName, id, revision ?? "0", values, files);
                return new ConnectorUpdateResult { IsUpdated = true };
            }
            catch (DeskNetsException e) when (e.IsStatusNg)
            {
                var (exists, current) = await ReadRevisionAfterFailureAsync(definition, id, e);
                if (!exists) return new ConnectorUpdateResult { IsUpdated = false };
                if (revision != null && revision != "0" && current != revision) return new ConnectorUpdateResult { IsUpdated = false };
                throw;
            }
        }

        /// <summary>
        /// 削除 (delete_data)。AppSuite の削除に版の引数は無く、本体も削除にはキーだけを渡す (版・ほかの条件は確かめない)。
        /// status = ng なら読み直し、無い (get_data が ng で list_data でも 0 件) なら何もしない・それ以外 (読み直しの失敗を含む) は応答のエラーをそのまま投げる。
        /// </summary>
        public async Task<ConnectorDeleteResult> DeleteAsync(ConnectorDeleteCommand command)
        {
            var definition = await GetDefinitionAsync(command.TableName);
            var id = GetTargetId(definition, command.Key);
            if (id == null) return new ConnectorDeleteResult();
            try
            {
                await _connection.DeleteAsync(command.TableName, id);
            }
            catch (DeskNetsException e) when (e.IsStatusNg)
            {
                var (exists, _) = await ReadRevisionAfterFailureAsync(definition, id, e);
                if (!exists) return new ConnectorDeleteResult();
                throw;
            }
            return new ConnectorDeleteResult();
        }
    }
}
