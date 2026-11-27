using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DataIO.Db.Definition;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using Codeer.LowCode.Blazor.SystemSettings;
using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text.Json;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>
    /// desknet's NEO (AppSuite) をデータソースとして見せる IDbAccessor。desknet's NEO 用のデータソースへの読み書きは AppSuite API へ、
    /// それ以外のデータソースは包んだ IDbAccessor へそのまま渡す。
    /// desknet's NEO への書き込みはトランザクションに入らない (1 件ごとに確定し、ロールバックで戻らない)。
    /// </summary>
    public class DeskNetsDbAccessor : IDbAccessor
    {
        readonly IDbAccessor _inner;
        readonly Dictionary<string, DeskNetsConnection> _connections;
        readonly DeskNetsMetadataFile? _metadataFile;

        /// <param name="inner">desknet's NEO 以外のデータソースを受け持つ IDbAccessor。</param>
        /// <param name="connections">desknet's NEO への接続 (<see cref="DeskNetsConnection.FromDataSources"/>)。</param>
        /// <param name="metadataFile">
        /// 表の定義 (列の契約) の出所。指定すると定義をこのファイルから読む (ファイルに無い表は無い。部品 ID だけ実行時に get_app から引く)。
        /// デザイナは <see cref="DeskNetsMetadataFile.FromProject"/>、Web アプリは <see cref="DeskNetsMetadataFile.FromDeployedDesign"/>。
        /// null なら表ごとに最初の 1 回 get_app から作る。
        /// </param>
        public DeskNetsDbAccessor(IDbAccessor inner, IEnumerable<DeskNetsConnection> connections, DeskNetsMetadataFile? metadataFile = null)
        {
            _inner = inner;
            _connections = connections.ToDictionary(e => e.Settings.Name);
            _metadataFile = metadataFile;
        }

        DeskNetsConnection? Find(string dataSourceName)
            => _connections.TryGetValue(dataSourceName, out var connection) ? connection : null;

        //表の定義。ファイルから読むときは、接続文字列の Apps にある表だけ (アプリの指定は Apps のものを使う。ファイルには無い)
        Task<DeskNetsTableDefinition> GetDefinitionAsync(DeskNetsConnection connection, string table)
        {
            if (_metadataFile == null) return connection.GetTableDefinitionAsync(table);
            var app = connection.GetApp(table);
            var definition = _metadataFile.Load(connection.Settings.Name).FirstOrDefault(e => e.Name == table) ?? throw _metadataFile.TableNotFound(connection.Settings.Name, table);
            //列名の決まり (部品名 / 部品識別子) がファイルと違えば、別の部品に当てないように止める
            if (definition.FieldKey != app.FieldKey) throw _metadataFile.FieldKeyMismatch(connection.Settings.Name, table, definition.FieldKey, app.FieldKey);
            return Task.FromResult(definition);
        }

        Func<string, Task<DeskNetsTableDefinition>> DefinitionResolver(DeskNetsConnection connection) => table => GetDefinitionAsync(connection, table);

        public DataSource? GetDataSource(string dataSource)
        {
            if (Find(dataSource) == null) return _inner.GetDataSource(dataSource);
            //本体には PostgreSQL として見せる (識別子を "..." で囲み、limit / offset でページングする方言)。接続の設定は返さない
            return new DataSource { Name = dataSource, DataSourceType = DataSourceType.PostgreSQL };
        }

        public void StartTransaction() => _inner.StartTransaction();
        public Task CommitAsync() => _inner.CommitAsync();
        public Task RollbackAsync() => _inner.RollbackAsync();
        public ValueTask DisposeAsync() => _inner.DisposeAsync();
        public DbTableDefinitionCache? DbTableDefinitionCache => _inner.DbTableDefinitionCache;

        public int CommandTimeoutSeconds
        {
            get => _inner.CommandTimeoutSeconds;
            set => _inner.CommandTimeoutSeconds = value;
        }

        public DbConnection GetConnection(string dataSourceName)
        {
            if (Find(dataSourceName) == null) return _inner.GetConnection(dataSourceName);
            throw new DeskNetsException("A desknet's NEO data source has no database connection (SQL cannot be executed on it directly).");
        }

        public IDbTransaction? GetTransaction(string dataSourceName)
            => Find(dataSourceName) == null ? _inner.GetTransaction(dataSourceName) : null;

        public object? ConvertFieldValueToDbValue(string dataSourceName, string rawDbTypeName, object? value)
            => Find(dataSourceName) == null ? _inner.ConvertFieldValueToDbValue(dataSourceName, rawDbTypeName, value) : value;

        public object? ConvertDbValueToFieldValue(string dataSourceName, object dbValue, Type fieldType)
            => Find(dataSourceName) == null ? _inner.ConvertDbValueToFieldValue(dataSourceName, dbValue, fieldType) : null;

        /// <summary>desknet's NEO のデータソースでは、SQL・ストアドプロシージャは実行できない。</summary>
        public async Task<DbSqlCommandResult> ExecuteSqlCommandAsync(string dataSourceName, DbSqlCommand command)
        {
            if (Find(dataSourceName) == null) return await _inner.ExecuteSqlCommandAsync(dataSourceName, command);
            throw new DeskNetsException("SQL and stored procedures cannot be executed on a desknet's NEO data source.");
        }

        // ---------------------------------------------------------------- 定義

        public async Task<List<DbTableDefinition>?> GetCustomTableDefinitionsAsync(string dataSourceName)
        {
            var connection = Find(dataSourceName);
            if (connection == null) return await _inner.GetCustomTableDefinitionsAsync(dataSourceName);
            //ファイルから読むときは「ファイルにあって Apps にもある表」
            if (_metadataFile != null)
                return _metadataFile.Load(connection.Settings.Name).Where(e => connection.Settings.Apps.Any(a => a.Name == e.Name)).Select(e => e.ToTableDefinition()).ToList();
            return (await connection.GetTableDefinitionsAsync()).Select(e => e.ToTableDefinition()).ToList();
        }

        public async Task<DbTableDefinition?> GetCustomTableDefinitionsAsync(string dataSourceName, string tableNames)
        {
            var connection = Find(dataSourceName);
            if (connection == null) return await _inner.GetCustomTableDefinitionsAsync(dataSourceName, tableNames);
            return (await GetDefinitionAsync(connection, tableNames)).ToTableDefinition();
        }

        // ---------------------------------------------------------------- 読み出し

        public async Task<List<IDictionary<string, object>>> QueryAsync(string dataSourceName, string query, Dictionary<string, ParamAndRawDbTypeName> args)
        {
            var connection = Find(dataSourceName);
            if (connection == null) return await _inner.QueryAsync(dataSourceName, query, args);
            return await QueryCoreAsync(connection, query, args.ToDictionary(e => e.Key, e => e.Value.Value));
        }

        async Task<List<IDictionary<string, object>>> QueryCoreAsync(DeskNetsConnection connection, string query, Dictionary<string, object?> args)
        {
            if (SqlTranslator.IsAggregate(query))
                return await QueryExecutor.AggregateAsync(connection, await SqlTranslator.TranslateAggregateAsync(query, args, DefinitionResolver(connection)));
            return await QueryExecutor.ReadAsync(connection, await SqlTranslator.TranslateSelectAsync(query, args, DefinitionResolver(connection)));
        }

        // ---------------------------------------------------------------- 書き込み

        public async Task<string> InsertAsync(string dataSourceName, string query, Dictionary<string, object?> args)
        {
            var connection = Find(dataSourceName);
            if (connection == null) return await _inner.InsertAsync(dataSourceName, query, args);

            var insert = SqlTranslator.ParseInsert(query);
            if (insert.Rows.Count != 1) throw SqlTranslator.NotSupported(query);
            return await InsertRowAsync(connection, insert, insert.Rows[0], args);
        }

        public async Task<int> ExecuteAsync(string dataSourceName, string query, Dictionary<string, object?> args)
        {
            var connection = Find(dataSourceName);
            if (connection == null) return await _inner.ExecuteAsync(dataSourceName, query, args);

            if (SqlTranslator.IsUpdate(query)) return await UpdateAsync(connection, SqlTranslator.ParseUpdate(query), args);
            if (SqlTranslator.IsDelete(query)) return await DeleteAsync(connection, SqlTranslator.ParseDelete(query), args);
            if (SqlTranslator.IsInsert(query))
            {
                //一括の追加 (1 件ずつ作る。途中で失敗しても、そこまでに作った行は残る)
                var insert = SqlTranslator.ParseInsert(query);
                var created = new List<string>();
                foreach (var row in insert.Rows)
                {
                    try
                    {
                        created.Add(await InsertRowAsync(connection, insert, row, args));
                    }
                    catch (DeskNetsException e) when (1 < insert.Rows.Count)
                    {
                        throw new DeskNetsException($"Inserting records into '{insert.Table}' failed: {created.Count} of {insert.Rows.Count} records had been created" +
                            (created.Count == 0 ? "." : $" (ids: {string.Join(", ", created)}).") + " " + e.Message,
                            e.Kind, e.StatusCode, e.ErrorNo, e.ErrorMessage, e.ErrorMessageAdd, e) { IsStatusNg = e.IsStatusNg };
                    }
                }
                return insert.Rows.Count;
            }
            throw SqlTranslator.NotSupported(query);
        }

        static DeskNetsColumnDefinition GetColumn(DeskNetsTableDefinition definition, string name)
            => definition.FindColumn(name) ?? throw new DeskNetsException($"desknet's NEO table '{definition.Name}' has no column '{name}'.", DeskNetsErrorKind.NotFound);

        static object? GetArgument(Dictionary<string, object?> args, string parameter)
        {
            if (!args.TryGetValue(parameter, out var value)) throw new DeskNetsException($"The value of parameter '{parameter}' is missing.");
            return value is DBNull ? null : value;
        }

        static DeskNetsException ReadOnlyColumn(DeskNetsTableDefinition definition, string name)
            => new($"Column '{name}' of desknet's NEO table '{definition.Name}' is read-only and cannot be written.", DeskNetsErrorKind.InvalidRequest);

        static DeskNetsException NotRecordKey(DeskNetsTableDefinition definition, string column)
            => new($"A record of desknet's NEO table '{definition.Name}' cannot be identified by column '{column}'. Bind the Id field to '{DeskNetsTableDefinition.IdColumn}' (the data ID).");

        //データ ID・版の文字 (0 以上の整数)。表せなければ null
        static string? IntegerText(object? value)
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
        async Task<string> InsertRowAsync(DeskNetsConnection connection, InsertPlan insert, List<string> parameters, Dictionary<string, object?> args)
        {
            var definition = await GetDefinitionAsync(connection, insert.Table);
            if (!string.IsNullOrEmpty(insert.ReturningColumn) && insert.ReturningColumn != DeskNetsTableDefinition.IdColumn) throw NotRecordKey(definition, insert.ReturningColumn);

            var values = new List<KeyValuePair<string, string>>();
            var files = new List<DeskNetsConnection.FormFile>();
            foreach (var (name, parameter) in insert.Columns.Zip(parameters))
            {
                var column = GetColumn(definition, name);
                var value = GetArgument(args, parameter);
                if (name == DeskNetsTableDefinition.RevisionColumn) continue;
                if (column.Kind == DeskNetsColumnKind.Files && !column.IsReadOnly)
                {
                    var change = DeskNetsAttachments.ParseChange(definition.Name, name, value);
                    files.AddRange(change.Additions.Select((e, i) => new DeskNetsConnection.FormFile(DeskNetsAttachments.ParameterName(name, i), e.Name, e.ContentType, e.Content)));
                    continue;
                }
                if (value == null) continue;
                if (column.IsReadOnly) throw ReadOnlyColumn(definition, name);
                values.Add(new(DeskNetsAttachments.ParameterName(name, 0), DeskNetsValues.ToFormValue(definition.Name, column, value)));
            }
            return await connection.InsertAsync(insert.Table, values, files);
        }

        //書き込みの対象のデータ ID (キーの列は $id だけ)。表せない値なら null (合う行は無い)
        static string? GetTargetId(DeskNetsTableDefinition definition, WritePlan write, Dictionary<string, object?> args)
        {
            if (write.KeyColumn != DeskNetsTableDefinition.IdColumn) throw NotRecordKey(definition, write.KeyColumn);
            var id = IntegerText(GetArgument(args, write.KeyParameter));
            return id is null or "0" ? null : id;
        }

        //版の条件。条件なしは (true, null)。版が空であること・空の版や表せない版との一致が条件なら、合う行は無い (false)
        static (bool CanMatch, string? Revision) GetRevision(WritePlan write, Dictionary<string, object?> args)
        {
            if (write.RevisionIsNull) return (false, null);
            if (write.RevisionParameter == null) return (true, null);
            var revision = IntegerText(GetArgument(args, write.RevisionParameter));
            return revision == null ? (false, null) : (true, revision);
        }

        //where の条件に合う行の数 (確かめの読み出し)
        async Task<long> CountAsync(DeskNetsConnection connection, string table, string whereSql, Dictionary<string, object?> args)
        {
            var rows = await QueryCoreAsync(connection, $"select count(*) from \"{table}\" where {whereSql}", args);
            var count = rows.FirstOrDefault()?.Values.FirstOrDefault();
            return count == null ? 0 : Convert.ToInt64(count, CultureInfo.InvariantCulture);
        }

        //今のレコードの版 (get_data)。無い (list_data で確かめた) なら Exists = false。読めなければ DeskNetsException
        static async Task<(bool Exists, string? Revision)> ReadRevisionAsync(DeskNetsConnection connection, DeskNetsTableDefinition definition, string id)
        {
            var record = await connection.GetDataAsync(definition, id);
            if (record == null) return (false, null);
            var values = DeskNetsValues.ToValues(definition, record.Value);
            return (true, values[DeskNetsTableDefinition.RevisionColumn] is { } revision ? DeskNetsValues.KeyText(revision) : null);
        }

        //書き込みが status = ng のあとの読み直し。読み直しも失敗したら (無いと確かめられない) 書き込みのエラーをそのまま投げる
        static async Task<(bool Exists, string? Revision)> ReadRevisionAfterFailureAsync(DeskNetsConnection connection, DeskNetsTableDefinition definition, string id, DeskNetsException failure)
        {
            try
            {
                return await ReadRevisionAsync(connection, definition, id);
            }
            catch (DeskNetsException)
            {
                ExceptionDispatchInfo.Throw(failure);
                throw;
            }
        }

        /// <summary>
        /// 更新 (update_data)。版の条件 (楽観ロック) は {{revision}} に渡す (無ければ 0 = AppSuite が版を確かめない)。SET の版 ($revision) は送らない (AppSuite が進める)。
        /// キーと版のほかに条件があれば先に数えて確かめる。添付を消すときは今のレコードにある添付の ID だけ送る。
        /// status = ng なら読み直し、無い (get_data が ng で list_data でも 0 件) → 0 行・版が送ったものと違う → 0 行・どちらでもない (読み直しの失敗を含む) → 応答のエラーをそのまま投げる (エラー番号を決め打ちしない)。
        /// </summary>
        async Task<int> UpdateAsync(DeskNetsConnection connection, WritePlan update, Dictionary<string, object?> args)
        {
            var definition = await GetDefinitionAsync(connection, update.Table);
            var id = GetTargetId(definition, update, args);

            var values = new List<KeyValuePair<string, string>>();
            var attachments = new Dictionary<string, DeskNetsAttachments.Change>(StringComparer.Ordinal);
            foreach (var (name, parameter) in update.Values)
            {
                var column = GetColumn(definition, name);
                var value = GetArgument(args, parameter);
                if (name == DeskNetsTableDefinition.RevisionColumn) continue;
                if (name == DeskNetsTableDefinition.IdColumn)
                {
                    //Id の列を同じ値で書くのは何もしない (データ ID は変えられない)
                    if (id != null && IntegerText(value) == id) continue;
                    throw ReadOnlyColumn(definition, name);
                }
                if (column.Kind == DeskNetsColumnKind.Files && !column.IsReadOnly)
                {
                    var change = DeskNetsAttachments.ParseChange(definition.Name, name, value);
                    if (!change.IsEmpty) attachments[name] = change;
                    continue;
                }
                if (column.IsReadOnly) throw ReadOnlyColumn(definition, name);
                values.Add(new(DeskNetsAttachments.ParameterName(name, 0), DeskNetsValues.ToFormValue(definition.Name, column, value)));
            }
            if (id == null) return 0;

            var (canMatch, revision) = GetRevision(update, args);
            if (!canMatch) return 0;
            if (update.HasOtherConditions && await CountAsync(connection, update.Table, update.WhereSql, args) == 0) return 0;
            //版 0 を送ると AppSuite は版を確かめないので、条件の版が 0 なら今の版が 0 であることを読んで確かめる (原子的でない)
            if (revision == "0")
            {
                var (exists, current) = await ReadRevisionAsync(connection, definition, id);
                if (!exists || current != "0") return 0;
            }

            //添付: 消す ID は今のレコードのその部品にあるものだけ (無いものは黙って外す)
            var files = new List<DeskNetsConnection.FormFile>();
            if (attachments.Values.Any(e => e.Deletions.Count != 0))
            {
                var names = attachments.Where(e => e.Value.Deletions.Count != 0).Select(e => e.Key).ToList();
                var select = string.Join(", ", names.Select(e => $"\"{e}\""));
                var rows = await QueryCoreAsync(connection, $"select {select} from \"{update.Table}\" where {update.WhereSql}", args);
                if (rows.Count != 1) return 0;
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
                await connection.UpdateAsync(update.Table, id, revision ?? "0", values, files);
                return 1;
            }
            catch (DeskNetsException e) when (e.IsStatusNg)
            {
                var (exists, current) = await ReadRevisionAfterFailureAsync(connection, definition, id, e);
                if (!exists) return 0;
                if (revision != null && revision != "0" && current != revision) return 0;
                throw;
            }
        }

        /// <summary>
        /// 削除 (delete_data)。AppSuite の削除に版の引数は無いので、版・ほかの条件があるときは版を含めた条件で先に数えて確かめてから消す (その間は防げない)。
        /// status = ng なら読み直し、無い (get_data が ng で list_data でも 0 件) なら 0 行・それ以外 (読み直しの失敗を含む) は応答のエラーをそのまま投げる。
        /// </summary>
        async Task<int> DeleteAsync(DeskNetsConnection connection, WritePlan delete, Dictionary<string, object?> args)
        {
            var definition = await GetDefinitionAsync(connection, delete.Table);
            var id = GetTargetId(definition, delete, args);
            if (id == null) return 0;
            var (canMatch, revision) = GetRevision(delete, args);
            if (!canMatch) return 0;
            if ((revision != null || delete.HasOtherConditions) && await CountAsync(connection, delete.Table, delete.FullWhereSql, args) == 0) return 0;
            try
            {
                return await connection.DeleteAsync(delete.Table, id);
            }
            catch (DeskNetsException e) when (e.IsStatusNg)
            {
                var (exists, _) = await ReadRevisionAfterFailureAsync(connection, definition, id, e);
                if (!exists) return 0;
                throw;
            }
        }

        // ---------------------------------------------------------------- 添付ファイルのダウンロード

        /// <summary>添付のフィールド (画面のフィールドのパッケージの DeskNetsAttachmentsFieldDesign) の型の名前。このパッケージは画面のパッケージを参照しないので名前で見る。</summary>
        internal const string AttachmentsFieldDesignTypeFullName = "Codeer.LowCode.Blazor.Connectors.DeskNets.DeskNetsAttachmentsFieldDesign";

        /// <summary>
        /// 添付のフィールドのファイル 1 つの中身を、現在の利用者の権限で読む (ホストのダウンロードの Controller から呼ぶ)。
        /// 手順: モジュールがこのアクセサの desknet's NEO のデータソースで、フィールドが添付のフィールド (表の添付ファイルの列) で、Id が $id であることを確かめる →
        /// io の通常の読み出し (モジュール・行・フィールドの権限・論理削除が効く) で Id が一致するレコードのそのフィールドだけを読む →
        /// その値に attachmentId があることを確かめる → get_data の添付の URL のファイル名とクエリを接続文字列の Url のディレクトリに付け替えて読む。
        /// どれかが満たせなければ null (理由は区別しない。失敗でも例外を投げない)。
        /// 連携用のアクセスキーはアプリのどの添付も読めるので、添付の ID だけで中身を返す口をホストに作らない。
        /// </summary>
        /// <param name="io">現在の利用者の ModuleDataIO。</param>
        /// <param name="designData">io と同じデザイン。</param>
        /// <param name="moduleName">モジュール名。</param>
        /// <param name="id">レコードの Id (モジュールの Id のフィールドの値 = データ ID)。</param>
        /// <param name="fieldName">添付のフィールドの名前。</param>
        /// <param name="attachmentId">添付ファイルのシステム ID (レコードを読んだときの値の id)。</param>
        public async Task<DeskNetsAttachmentFile?> GetAttachmentAsync(ModuleDataIO io, DesignData designData, string? moduleName, string? id, string? fieldName, string? attachmentId)
        {
            try
            {
                if (string.IsNullOrEmpty(moduleName) || string.IsNullOrEmpty(fieldName) || string.IsNullOrEmpty(id) || !DeskNetsAttachments.IsAttachmentId(attachmentId)) return null;

                var module = designData.Modules.Find(moduleName);
                if (module == null || string.IsNullOrEmpty(module.DataSourceName)) return null;
                var connection = Find(module.DataSourceName);
                if (connection == null) return null;
                var field = module.Fields.FirstOrDefault(e => e.Name == fieldName);
                if (field?.TypeFullName != AttachmentsFieldDesignTypeFullName) return null;
                //型は名前で見たので、列の名前は公開のプロパティから読む
                if (field.GetType().GetProperty("DbColumn")?.GetValue(field) is not string dbColumn) return null;
                var definition = await GetDefinitionAsync(connection, module.DbTable);
                if (definition.FindColumn(dbColumn) is not { Kind: DeskNetsColumnKind.Files } column) return null;
                var idField = module.Fields.OfType<IdFieldDesign>().FirstOrDefault();
                if (idField == null || idField.DbColumn != DeskNetsTableDefinition.IdColumn) return null;

                var condition = new SearchCondition(moduleName)
                {
                    Condition = MultiMatchCondition.And(new FieldValueMatchCondition
                    {
                        SearchTargetVariable = idField.Name + ".Value",
                        Comparison = MatchComparison.Equal,
                        Value = MultiTypeValue.Create(id),
                    }),
                };
                condition.SelectFields.Add(fieldName);
                var rows = (await io.GetListAsync(condition, 0)).Items;
                if (rows.Count != 1 || !rows[0].Fields.TryGetValue(fieldName, out var data) || data is not ValueFieldDataBase<string> value) return null;
                //クライアントの文字は突き合わせだけに使い、desknet's NEO へはレコードの値にあった ID で URL を引く
                var file = DeskNetsAttachments.ReadFiles(value.Value).FirstOrDefault(e => string.Equals(e.Id, attachmentId, StringComparison.Ordinal));
                if (file.Id == null) return null;

                var recordId = IntegerText(id);
                if (recordId == null) return null;
                var record = await connection.GetDataAsync(definition, recordId);
                if (record == null || !record.Value.TryGetProperty(column.Name, out var part)) return null;
                if (!DeskNetsValues.ReadAttachmentUrls(part).TryGetValue(file.Id, out var url)) return null;
                var target = connection.ToDownloadUrl(url);
                if (target == null) return null;
                var content = await connection.DownloadAsync(target);
                return new DeskNetsAttachmentFile(string.IsNullOrEmpty(file.Name) ? "download" : file.Name, content);
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
