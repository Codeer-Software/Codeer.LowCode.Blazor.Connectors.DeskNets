using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest.Harness
{
    /// <summary>
    /// テスト 1 つ分の一時フォルダ: Example/Design の写し (Example/Design そのものは変えない) と、その設定ファイル (designer.settings.Development.json)。
    /// 設定ファイルには接続文字列 (実機のときはアクセスキー) が入るので、<see cref="Dispose"/> でフォルダごと消す。
    /// </summary>
    public sealed class DesignProject : IDisposable
    {
        public const string DataSourceName = "DeskNets";

        /// <summary>モックの連携用の利用者のアクセスキー (モックの架空のもの。Docs/Example.md と同じ)。</summary>
        public const string MockAccessKey = "mock-key-clb-api-00000000000000000000";

        /// <summary>Example の接続文字列の Apps (Docs/Example.md と同じ)。</summary>
        public const string ExampleApps = "Customers:@customers:Name,Products:@products:Alias,Orders:@orders:Name";

        public string Root { get; }
        public string Directory { get; }
        public string ProjectFile => Path.Combine(Directory, "app.clprj");
        public string SettingsFile => Path.Combine(Directory, "designer.settings.Development.json");

        /// <summary>Source フォルダ (Source/&lt;テスト&gt;/bin/&lt;構成&gt;/&lt;TFM&gt;/ から 4 つ上)。</summary>
        public static string SourceDirectory => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

        public static string ExampleDesignDirectory => Path.Combine(SourceDirectory, "Example", "Design");

        /// <summary>Example/Design のメタ情報のファイル (モックの定義から作ったもの)。</summary>
        public static string ExampleMetadataFile => Path.Combine(ExampleDesignDirectory, "ServerFiles", $"desknets.{DataSourceName}.metadata.json");

        //メタ情報のファイルはプロジェクトのサーバー専用ファイル
        public string MetadataFile => Path.Combine(Directory, "ServerFiles", $"desknets.{DataSourceName}.metadata.json");

        public DesignProject()
        {
            Root = Path.Combine(Path.GetTempPath(), "DeskNetsDesignerTest", Guid.NewGuid().ToString("N"));
            Directory = Path.Combine(Root, "Design");
            CopyDirectory(ExampleDesignDirectory, Directory);
        }

        static void CopyDirectory(string source, string destination)
        {
            System.IO.Directory.CreateDirectory(destination);
            foreach (var file in System.IO.Directory.GetFiles(source))
            {
                //手元の設定 (接続文字列) とエディタの状態は写さない
                if (Path.GetFileName(file).Equals("designer.settings.Development.json", StringComparison.OrdinalIgnoreCase)) continue;
                File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
            }
            foreach (var directory in System.IO.Directory.GetDirectories(source))
            {
                if (Path.GetFileName(directory).Equals(".ide", StringComparison.OrdinalIgnoreCase)) continue;
                CopyDirectory(directory, Path.Combine(destination, Path.GetFileName(directory)));
            }
        }

        /// <summary>モックへの接続文字列。</summary>
        public static string MockConnectionString(string url, string apps = ExampleApps, string accessKey = MockAccessKey)
            => $"Provider=DeskNets;Url={url};AccessKey={accessKey};Apps={apps}";

        /// <summary>
        /// designer.settings.Development.json を書く (DeskNets の接続文字列と、Main = 一時フォルダの SQLite)。デザイナを開く前に呼ぶ
        /// (開いている間に変えたときの再読み込みは確かめない。変えるときはデザイナを閉じてから)。
        /// </summary>
        public void WriteConnectionString(string connectionString)
            => File.WriteAllText(SettingsFile, new JsonObject
            {
                ["ConnectionStrings"] = new JsonObject
                {
                    ["Main"] = $"Data Source={Path.Combine(Root, "main.db").Replace('\\', '/')};",
                    [DataSourceName] = connectionString,
                },
            }.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));

        public void DeleteMetadataFile()
        {
            if (File.Exists(MetadataFile)) File.Delete(MetadataFile);
        }

        /// <summary>前回開いていたタブの復元を止める。</summary>
        public void CleanIdeState()
        {
            var ide = Path.Combine(Directory, ".ide");
            if (System.IO.Directory.Exists(ide)) System.IO.Directory.Delete(ide, true);
        }

        public void Dispose()
        {
            //設定ファイル (アクセスキー入り) を先に確実に消してから、フォルダごと消す
            for (var i = 0; i < 10; i++)
            {
                try
                {
                    if (File.Exists(SettingsFile)) File.Delete(SettingsFile);
                    if (System.IO.Directory.Exists(Root)) System.IO.Directory.Delete(Root, true);
                    return;
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                Thread.Sleep(500);
            }
        }
    }
}
