using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DataIO.Connectors;
using Codeer.LowCode.Blazor.Designer.Extensibility;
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
        }

        /// <summary>
        /// デザイナ用のコネクター (desknet's NEO のデータソースごとに 1 つ)。IDbAccessorFactory の実装で DbAccessor の Connectors に渡す。
        /// アプリの定義はプロジェクトのメタ情報のファイル (サーバー専用ファイル) から読む。プロジェクトを開いていなければ desknet's NEO のアプリの定義 (get_app) を読む。
        /// </summary>
        public static IDataSourceConnector[] CreateConnectors(IEnumerable<DataSource> dataSources)
        {
            var directory = GetProjectDirectory();
            var metadataFile = string.IsNullOrEmpty(directory) ? null : DeskNetsMetadataFile.FromProject(directory);
            return DeskNetsConnection.FromDataSources(dataSources).Select(e => (IDataSourceConnector)new DeskNetsConnector(e, metadataFile)).ToArray();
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
