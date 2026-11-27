using Codeer.LowCode.Blazor.DesignLogic;
using System.Collections.Concurrent;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>
    /// アプリの定義 (メタ情報) を保存したファイル (desknets.&lt;データソース名&gt;.metadata.json)。デザインのプロジェクトのサーバー専用ファイルに置き、
    /// デザインと一緒に配られる (App.zip に入る)。デザイナも Web アプリも列の契約 (名前と種類) をこのファイルから読む。
    /// 接続の情報 (URL・アプリの指定・アクセスキー)・部品 ID・レコードは入らない (部品 ID は実行時に接続先の get_app から引く)。
    /// 部品名・選択肢・時刻の単位も入れる (画面を作るときの手がかり)。
    /// </summary>
    public sealed class DeskNetsMetadataFile
    {
        class TableData
        {
            /// <summary>表名 (Apps で付けた名前)。</summary>
            public string Name { get; set; } = string.Empty;
            /// <summary>列名が部品名 (Name) か部品識別子 (Alias) か。</summary>
            public DeskNetsFieldKey FieldKey { get; set; }
            /// <summary>データ ID の部品のキー。</summary>
            public string IdKey { get; set; } = string.Empty;
            public List<ColumnData> Columns { get; set; } = new();
        }

        class ColumnData
        {
            /// <summary>列名 (部品のキー。$id / $revision)。</summary>
            public string Name { get; set; } = string.Empty;
            public DeskNetsColumnKind Kind { get; set; }
            /// <summary>get_app の部品タイプ。</summary>
            public string PartType { get; set; } = string.Empty;
            /// <summary>部品名。</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string? PartName { get; set; }
            /// <summary>部品識別子。</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string? Alias { get; set; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
            public bool ReadOnly { get; set; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
            public bool System { get; set; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
            public bool Ref { get; set; }
            /// <summary>選択肢 (画面の順)。</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public List<string>? Options { get; set; }
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public bool? AllowOther { get; set; }
            /// <summary>入力時間単位 (分)。</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public int? TimeUnit { get; set; }
            /// <summary>表部品・参照データ一覧の行のデータ ID の部品のキー。</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public string? RowIdKey { get; set; }
            /// <summary>表部品・参照データ一覧の中の部品。</summary>
            [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
            public List<ColumnData>? Fields { get; set; }
        }

        class FileData
        {
            public List<TableData> Tables { get; set; } = new();
        }

        static readonly JsonSerializerOptions _jsonOptions = new()
        {
            WriteIndented = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            Converters = { new JsonStringEnumConverter() },
        };

        static readonly Regex TableNamePattern = new("^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant);

        static readonly ConcurrentDictionary<string, SemaphoreSlim> _updateLocks = new(StringComparer.OrdinalIgnoreCase);

        //読んだ定義 (場所とデータソースごと)。中身 (プロジェクト) か App.zip の更新日時と大きさ (配られたデザイン) が変わるまで使い回す。
        //値は差し替えるだけで中を変えないので、読む側はロックなしで使える。同じ場所を同時に読み直すのは 1 つだけ (Entry のロック)
        sealed class Entry
        {
            public object Sync { get; } = new();
            public (object Stamp, List<DeskNetsTableDefinition> Tables)? Loaded { get; set; }
        }

        static readonly ConcurrentDictionary<string, Entry> _cache = new(StringComparer.OrdinalIgnoreCase);

        readonly string _directory;
        readonly bool _isDeployedDesign;

        DeskNetsMetadataFile(string directory, bool isDeployedDesign)
        {
            //空は今のフォルダ (本体が App.zip を探す場所と同じ)
            _directory = string.IsNullOrEmpty(directory) ? Directory.GetCurrentDirectory() : Path.GetFullPath(directory);
            _isDeployedDesign = isDeployedDesign;
        }

        /// <summary>デザインのプロジェクトのファイル (デザイナ用)。</summary>
        /// <param name="projectDirectory">デザインのプロジェクトのフォルダ。</param>
        public static DeskNetsMetadataFile FromProject(string projectDirectory) => new(projectDirectory, false);

        /// <summary>配られたデザイン (App.zip) の中のファイル (Web アプリ用)。App.zip が差し替わると次の読み出しから新しい内容になる。</summary>
        /// <param name="designFileDirectory">App.zip のあるフォルダ。</param>
        public static DeskNetsMetadataFile FromDeployedDesign(string designFileDirectory) => new(designFileDirectory, true);

        /// <summary>
        /// ファイル名 (サーバー専用ファイルの置き場からの相対パス)。データソース名の文字 (日本語なども含む)・数字・_・-・. 以外は _ にする
        /// (OS に依らない決まり。Windows のデザイナと Linux の Web アプリで同じ名前になる)。
        /// </summary>
        internal static string GetFileName(string dataSourceName)
            => $"desknets.{string.Concat(dataSourceName.Select(c => char.IsLetterOrDigit(c) || c is '_' or '-' or '.' ? c : '_'))}.metadata.json";

        /// <summary>
        /// 接続の Apps の全部のアプリの定義 (get_app) を読み直して、プロジェクトのサーバー専用ファイルに保存する (次のデプロイでデザインと一緒に配られる)。
        /// どれかが読めなければファイルを変えない。書く内容を読み直して確かめてから、書き終えてから置き換える (途中で失敗しても前のファイルが残る)。同じファイルの更新は直列にする。
        /// </summary>
        /// <param name="connection">desknet's NEO への接続。</param>
        /// <param name="projectDirectory">デザインのプロジェクトのフォルダ。</param>
        /// <returns>列にしなかった部品などの警告 (無ければ空)。</returns>
        public static async Task<IReadOnlyList<string>> UpdateAsync(DeskNetsConnection connection, string projectDirectory)
        {
            var fileName = GetFileName(connection.Settings.Name);
            var updateLock = _updateLocks.GetOrAdd(Path.Combine(Path.GetFullPath(projectDirectory), fileName), _ => new SemaphoreSlim(1, 1));
            await updateLock.WaitAsync();
            try
            {
                var (tables, warnings) = await connection.ReloadTableDefinitionsAsync();
                var bytes = Serialize(tables);
                //書く内容を読み直して、同じ定義になることを確かめてから書く
                var written = Parse(bytes, fileName);
                if (written.Count != tables.Count || written.Sum(e => e.Columns.Count) != tables.Sum(e => e.Columns.Count))
                    throw new DeskNetsException($"The desknet's NEO metadata file '{fileName}' could not be written correctly.");
                DesignDataFileManager.WriteProjectServerFile(projectDirectory, fileName, bytes);
                return warnings;
            }
            finally
            {
                updateLock.Release();
            }
        }

        static ColumnData ToData(DeskNetsColumnDefinition column) => new()
        {
            Name = column.Name,
            Kind = column.Kind,
            PartType = column.PartType,
            PartName = string.IsNullOrEmpty(column.PartName) ? null : column.PartName,
            Alias = string.IsNullOrEmpty(column.Alias) ? null : column.Alias,
            ReadOnly = column.IsReadOnly,
            System = column.IsSystem,
            Ref = column.IsRef,
            Options = column.Options,
            AllowOther = column.AllowOther,
            TimeUnit = column.TimeUnit,
            RowIdKey = string.IsNullOrEmpty(column.RowIdKey) ? null : column.RowIdKey,
            Fields = column.Children?.Select(ToData).ToList(),
        };

        static DeskNetsColumnDefinition ToDefinition(ColumnData column) => new()
        {
            Name = column.Name,
            Kind = column.Kind,
            PartType = column.PartType ?? string.Empty,
            PartName = column.PartName ?? string.Empty,
            Alias = column.Alias ?? string.Empty,
            IsReadOnly = column.ReadOnly,
            IsSystem = column.System,
            IsRef = column.Ref,
            Options = column.Options,
            AllowOther = column.AllowOther,
            TimeUnit = column.TimeUnit,
            RowIdKey = column.RowIdKey ?? string.Empty,
            //表の中の部品は表の外と同じ決まりで読む (表の中の表は無い)
            Children = column.Kind == DeskNetsColumnKind.Rows
                ? (column.Fields ?? new()).Where(e => e != null && DeskNetsTableDefinition.IsUsableColumnName(e.Name) && e.Kind != DeskNetsColumnKind.Rows)
                    .GroupBy(e => e.Name, StringComparer.Ordinal).Select(e => ToDefinition(e.First())).ToList()
                : null,
        };

        static byte[] Serialize(List<DeskNetsTableDefinition> tables)
        {
            var data = new FileData
            {
                //表の順は設定 (Apps) の順のまま
                Tables = tables.Select(table => new TableData { Name = table.Name, FieldKey = table.FieldKey, IdKey = table.IdKey, Columns = table.Columns.Select(ToData).ToList() }).ToList(),
            };
            return Encoding.UTF8.GetBytes(JsonSerializer.Serialize(data, _jsonOptions));
        }

        /// <summary>このファイルの表の定義。ファイルが無ければ空。</summary>
        internal List<DeskNetsTableDefinition> Load(string dataSourceName)
        {
            var fileName = GetFileName(dataSourceName);
            var entry = _cache.GetOrAdd((_isDeployedDesign ? "zip|" : "project|") + _directory + "|" + fileName, _ => new Entry());
            lock (entry.Sync)
            {
                if (_isDeployedDesign)
                {
                    //App.zip の更新日時と大きさで差し替えを知る (読む前に取る。読む間に差し替わっても、次の読み出しで日時が違うので読み直す)
                    var stamp = ZipStamp();
                    if (entry.Loaded is { } loaded && loaded.Stamp.Equals(stamp)) return loaded.Tables;
                    using var stream = DesignDataFileManager.GetServerFile(_directory, fileName);
                    var tables = stream == null ? new List<DeskNetsTableDefinition>() : Parse(stream.ToArray(), fileName);
                    entry.Loaded = (stamp, tables);
                    return tables;
                }
                else
                {
                    //プロジェクトのファイルは中身で比べる (小さいファイルなので読むのは毎回。解釈は変わったときだけ)
                    var bytes = DesignDataFileManager.ReadProjectServerFile(_directory, fileName);
                    var content = bytes == null ? string.Empty : Convert.ToBase64String(bytes);
                    if (entry.Loaded is { } loaded && loaded.Stamp.Equals(content)) return loaded.Tables;
                    var tables = bytes == null ? new List<DeskNetsTableDefinition>() : Parse(bytes, fileName);
                    entry.Loaded = (content, tables);
                    return tables;
                }
            }
        }

        //App.zip の名前は本体の配置の決まり (DesignDataFileManager が読む <フォルダ>/App.zip)
        (bool Exists, DateTime LastWriteTimeUtc, long Length) ZipStamp()
        {
            var zip = new FileInfo(Path.Combine(_directory, "App.zip"));
            return zip.Exists ? (true, zip.LastWriteTimeUtc, zip.Length) : (false, default, 0);
        }

        /// <summary>表がファイルに無いときのエラー (どこを直せばよいかを入れる)。</summary>
        internal DeskNetsException TableNotFound(string dataSourceName, string table)
            => new(_isDeployedDesign
                ? $"Table '{table}' is not in the desknet's NEO metadata ({GetFileName(dataSourceName)}) of the deployed design. Update the desknet's NEO metadata in the designer and deploy the design again."
                : $"Table '{table}' is not in the desknet's NEO metadata ({GetFileName(dataSourceName)}) of the design project. Update the desknet's NEO metadata (Tools menu of the designer).",
                DeskNetsErrorKind.NotFound);

        /// <summary>ファイルの部品の指定のしかたが接続の設定と違うときのエラー。</summary>
        internal DeskNetsException FieldKeyMismatch(string dataSourceName, string table, DeskNetsFieldKey inFile, DeskNetsFieldKey inSettings)
            => new($"Table '{table}' in the desknet's NEO metadata ({GetFileName(dataSourceName)}) was made with FieldKey={inFile}, but the connection string says FieldKey={inSettings}. " +
                   "Update the desknet's NEO metadata (and deploy the design again), or fix the connection string.", DeskNetsErrorKind.NotSupported);

        static List<DeskNetsTableDefinition> Parse(byte[] bytes, string fileName)
        {
            FileData? data;
            try
            {
                data = JsonSerializer.Deserialize<FileData>(bytes, _jsonOptions);
            }
            catch (JsonException e)
            {
                throw new DeskNetsException($"The desknet's NEO metadata file '{fileName}' cannot be read. Update the desknet's NEO metadata again.", DeskNetsErrorKind.NotSupported, e);
            }
            var tables = new List<DeskNetsTableDefinition>();
            foreach (var table in data?.Tables ?? new())
            {
                //手で直したファイルの null (要素・Columns) は無いものとして読む。同じ名前の表が 2 つあれば先のもの
                if (table == null || string.IsNullOrEmpty(table.Name) || !TableNamePattern.IsMatch(table.Name)) continue;
                if (tables.Any(e => e.Name == table.Name)) continue;
                if (string.IsNullOrEmpty(table.IdKey))
                    throw new DeskNetsException($"Table '{table.Name}' in the desknet's NEO metadata file '{fileName}' has no IdKey. Update the desknet's NEO metadata again.", DeskNetsErrorKind.NotSupported);
                var definition = new DeskNetsTableDefinition { Name = table.Name, FieldKey = table.FieldKey, IdKey = table.IdKey };
                foreach (var column in (table.Columns ?? new()).Where(e => e != null))
                {
                    var isSystemName = column.Name is DeskNetsTableDefinition.IdColumn or DeskNetsTableDefinition.RevisionColumn;
                    if (!isSystemName && !DeskNetsTableDefinition.IsUsableColumnName(column.Name)) continue;
                    if (definition.FindColumn(column.Name) != null) continue;
                    var parsed = ToDefinition(column);
                    //$id / $revision は数値・読み取り専用のまま (手で直しても書けるようにしない)
                    if (isSystemName) parsed = new DeskNetsColumnDefinition { Name = column.Name, PartName = parsed.PartName, Alias = parsed.Alias, PartType = column.Name == DeskNetsTableDefinition.IdColumn ? "id" : "revision", Kind = DeskNetsColumnKind.Number, IsReadOnly = true, IsSystem = true };
                    definition.Columns.Add(parsed);
                }
                //$id と $revision は必ずある
                if (definition.FindColumn(DeskNetsTableDefinition.IdColumn) == null)
                    definition.Columns.Insert(0, new DeskNetsColumnDefinition { Name = DeskNetsTableDefinition.IdColumn, PartType = "id", Kind = DeskNetsColumnKind.Number, IsReadOnly = true, IsSystem = true });
                if (definition.FindColumn(DeskNetsTableDefinition.RevisionColumn) == null)
                    definition.Columns.Insert(1, new DeskNetsColumnDefinition { Name = DeskNetsTableDefinition.RevisionColumn, PartType = "revision", Kind = DeskNetsColumnKind.Number, IsReadOnly = true, IsSystem = true });
                tables.Add(definition);
            }
            return tables;
        }
    }
}
