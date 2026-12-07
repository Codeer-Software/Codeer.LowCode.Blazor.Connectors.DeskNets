using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.DataIO.Db.Definition;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.DesignLogic.Check;
using Codeer.LowCode.Blazor.Designer.Extensibility;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Designer.Views.Windows;
using Codeer.LowCode.Blazor.SystemSettings;
using System.Globalization;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Designer
{
    public static class DeskNetsDesignerInitializer
    {
        const string Prefix = "Codeer.LowCode.Blazor.Connectors.DeskNets.Designer.SpecDocs.";

        static DesignerEnvironment? _environment;

        static bool IsJapanese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";

        /// <summary>
        /// desknet's NEO (AppSuite) のモジュールを設計するための AI 用の仕様ドキュメントを登録する (ai-refresh が _specs/DeskNets.md に書き出す)。
        /// デザイナのアプリの OnStartup で、base.OnStartup(e) より前に呼ぶ。
        /// これを呼ぶと、<see cref="CreateConnectors"/> のコネクターはアプリの定義を、プロジェクトに保存したメタ情報のファイル (サーバー専用ファイル) から読む
        /// (desknet's NEO に定義を取りに行くのは Tools のメニューで更新したときだけ。headless の CLI でも同じ)。
        /// </summary>
        public static void Initialize(DesignerEnvironment designerEnvironment)
        {
            _environment = designerEnvironment;
            //添付のフィールドをツールボックスに出す (本体は読み込み済みのアセンブリからフィールドの型を探す)
            DeskNetsFieldsInitializer.Initialize();
            var assembly = typeof(DeskNetsDesignerInitializer).Assembly;
            foreach (var name in assembly.GetManifestResourceNames()
                         .Where(e => e.StartsWith(Prefix, StringComparison.Ordinal) && e.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
                         .OrderBy(e => e, StringComparer.Ordinal))
            {
                SpecDocCatalog.RegisterEmbedded(assembly, name);
            }
        }

        /// <summary>
        /// メニュー Tools &gt; desknet's NEO のメタ情報を更新 を足す。デザイナのアプリの OnStartup で、base.OnStartup(e) の後に呼ぶ。
        /// </summary>
        public static void Setup(DesignerEnvironment designerEnvironment)
        {
            _environment = designerEnvironment;
            designerEnvironment.AddMainMenu(() => UpdateMetadata(designerEnvironment), "Tools",
                IsJapanese ? "desknet's NEO のメタ情報を更新" : "Update desknet's NEO Metadata");
            designerEnvironment.AddCustomDesignCheckHandler(() => CheckSettings(designerEnvironment));
            designerEnvironment.AddDbColumnTransformHandler(TransformColumn);
        }

        /// <summary>
        /// 列からフィールドを作るとき (表からモジュールを作る・列をドロップする) の desknet's NEO の列の変換。
        /// $id → システムの Id、$revision → システムの楽観ロック (版を進める)、添付ファイルの部品 → 添付のフィールド。それ以外は本体の既定 (null)。
        /// </summary>
        static FieldDesignBase? TransformColumn(DataSource dataSource, DbTableDefinition table, string columnName)
        {
            if (ReadSettings(dataSource, out _) == null) return null;
            if (columnName == "$id") return new IdFieldDesign { Name = SystemFieldNames.Id, DbColumn = columnName };
            if (columnName == "$revision") return new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = columnName, IncrementVersion = true };
            if (table.Columns.FirstOrDefault(e => e.Name == columnName)?.RawDbTypeName == FilesRawTypeName) return new DeskNetsAttachmentsFieldDesign { DbColumn = columnName };
            return null;
        }

        //添付ファイルの部品の列の型名 (Server の DeskNetsTableDefinition.FilesRawTypeName と同じ値)
        const string FilesRawTypeName = "desknets_files";

        //誤った接続文字列の desknet's NEO のデータソースを使うモジュールがあれば知らせる (接続は作らずに飛ばすので、ここで伝える)
        static List<DesignCheckInfo> CheckSettings(DesignerEnvironment environment)
        {
            var result = new List<DesignCheckInfo>();
            var used = environment.GetDesignData().Modules.ToList().Select(e => e.DataSourceName).ToHashSet();
            foreach (var dataSource in environment.GetDesignerSettings().DataSources)
            {
                if (!used.Contains(dataSource.Name)) continue;
                ReadSettings(dataSource, out var error);
                if (error == null) continue;
                result.Add(new AppSettingsDesignCheckInfo
                {
                    Message = IsJapanese ? $"接続文字列に誤りがあります。{error}" : $"The connection string is invalid. {error}",
                });
            }
            return result;
        }

        //データソースの設定を読む。desknet's NEO のデータソースでなければ null。接続文字列が誤っていれば null を返し、error に理由 (検証の文言。アクセスキー・パスワードは入らない)
        static DeskNetsConnectionSettings? ReadSettings(DataSource dataSource, out string? error)
        {
            error = null;
            try
            {
                var settings = DeskNetsConnectionSettings.FromDataSource(dataSource);
                return settings;
            }
            catch (DeskNetsException e)
            {
                error = e.Message;
                return null;
            }
        }

        //接続文字列が誤っているデータソースは飛ばす (例外にするとプロジェクトを開いた時点でデザイナが止まる。誤りはデザインチェックとメタ情報の更新で伝える)
        static List<DeskNetsConnection> GetValidConnections(IEnumerable<DataSource> dataSources)
            => DeskNetsConnection.FromDataSources(dataSources.Where(e => ReadSettings(e, out _) != null));

        /// <summary>
        /// デザイナ用のコネクター (desknet's NEO のデータソースごとに 1 つ)。IDbAccessorFactory の実装で DbAccessor の Connectors に渡す。
        /// アプリの定義はプロジェクトのメタ情報のファイル (サーバー専用ファイル) から読む。プロジェクトを開いていなければ desknet's NEO のアプリの定義 (get_app) を読む。
        /// </summary>
        public static IDataSourceConnector[] CreateConnectors(IEnumerable<DataSource> dataSources)
        {
            var directory = GetProjectDirectory();
            var metadataFile = string.IsNullOrEmpty(directory) ? null : DeskNetsMetadataFile.FromProject(directory);
            return GetValidConnections(dataSources).Select(e => (IDataSourceConnector)new DeskNetsConnector(e, metadataFile)).ToArray();
        }

        static string? GetProjectDirectory()
        {
            if (_environment == null) return null;
            try
            {
                return _environment.CurrentFileDirectory;
            }
            catch (NullReferenceException)
            {
                //プロジェクトを開いていない
                return null;
            }
        }

        static async void UpdateMetadata(DesignerEnvironment environment)
        {
            try
            {
                var directory = GetProjectDirectory();
                if (string.IsNullOrEmpty(directory)) return;

                var connections = DeskNetsConnection.FromDataSources(environment.GetDesignerSettings().DataSources);
                if (connections.Count == 0)
                {
                    environment.ShowToast(IsJapanese ? "desknet's NEO のデータソースがありません。" : "There is no desknet's NEO data source.", false);
                    return;
                }
                var warnings = new List<string>();
                foreach (var connection in connections)
                {
                    foreach (var warning in await DeskNetsMetadataFile.UpdateAsync(connection, directory))
                    {
                        warnings.Add(connections.Count == 1 ? warning : $"[{connection.Settings.Name}] {warning}");
                    }
                }

                environment.RefreshDatabase();
                environment.ShowToast(IsJapanese ? "desknet's NEO のメタ情報を更新しました。" : "desknet's NEO metadata has been updated.", true);
                //列にしなかった部品などは更新のあとで見せる (更新は済んでいる)
                if (warnings.Count != 0)
                {
                    var header = IsJapanese
                        ? "メタ情報を更新しました。次の部品は列にしていないか、扱いを変えています。"
                        : "The metadata has been updated. The following parts are not columns, or are handled differently.";
                    MessageWindow.Show(header + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, warnings), "Warning");
                }
            }
            catch (Exception e)
            {
                MessageWindow.Show(e.Message, "Error");
            }
        }
    }
}
