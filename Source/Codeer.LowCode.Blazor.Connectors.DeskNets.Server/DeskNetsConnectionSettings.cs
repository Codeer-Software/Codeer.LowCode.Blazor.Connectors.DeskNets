using Codeer.LowCode.Blazor.SystemSettings;
using System.Data.Common;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>部品の指定のしかた (AppSuite の [アプリケーション設定 > API 設定] の「部品識別子でデータの取得、設定を行う」)。</summary>
    public enum DeskNetsFieldKey
    {
        /// <summary>部品名 (既定)。</summary>
        Name,
        /// <summary>部品識別子 (「部品識別子でデータの取得、設定を行う」がオンのアプリ)。</summary>
        Alias,
    }

    /// <summary>アクセスキーの渡し方。</summary>
    public enum DeskNetsAccessKeyIn
    {
        /// <summary>リクエストヘッダー X-Desknets-Auth (既定)。</summary>
        Header,
        /// <summary>フォームのパラメーター access_key (ヘッダーでキーを受け取れない Web サーバー用)。</summary>
        Parameter,
    }

    /// <summary>データソースで扱う AppSuite のアプリ 1 つ。</summary>
    public class DeskNetsAppSettings
    {
        /// <summary>表名 (モジュールの DbTable)。設定で付ける名前 (英数字と _)。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>アプリ (数値のアプリケーション ID か、@ を付けたアプリケーション識別子)。API の app_id にそのまま送る。</summary>
        public string App { get; set; } = string.Empty;

        /// <summary>このアプリの部品の指定のしかた。</summary>
        public DeskNetsFieldKey FieldKey { get; set; }
    }

    /// <summary>
    /// desknet's NEO への接続 1 つ分の設定。データソース (DataSources) の ConnectionString に "Provider=DeskNets;..." の形で書く。
    /// </summary>
    public class DeskNetsConnectionSettings
    {
        /// <summary>ConnectionString の Provider の値。これがあるデータソースを desknet's NEO として扱う。</summary>
        public const string ProviderName = "DeskNets";

        static readonly Regex TableNamePattern = new("^[A-Za-z0-9_]+$", RegexOptions.CultureInvariant);

        /// <summary>データソース名 (モジュールの DataSourceName)。</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>desknet's NEO のログインの URL (例: https://example.com/cgi-bin/dneo/dneo.cgi)。</summary>
        public string Url { get; set; } = string.Empty;

        /// <summary>連携用の利用者のアクセスキー。</summary>
        public string AccessKey { get; set; } = string.Empty;

        /// <summary>扱うアプリ (Apps=表名:アプリ[:Name|Alias],...)。</summary>
        public List<DeskNetsAppSettings> Apps { get; set; } = new();

        /// <summary>Apps で 3 つ目を省いたアプリの部品の指定のしかた。</summary>
        public DeskNetsFieldKey FieldKey { get; set; } = DeskNetsFieldKey.Name;

        /// <summary>アクセスキーの渡し方。</summary>
        public DeskNetsAccessKeyIn AccessKeyIn { get; set; } = DeskNetsAccessKeyIn.Header;

        /// <summary>Web サーバーの Basic 認証のユーザー (無ければ空)。</summary>
        public string BasicUser { get; set; } = string.Empty;

        public string BasicPassword { get; set; } = string.Empty;

        /// <summary>ページングなしの読み出し・メモリで評価する読み出し・集計で読む行数の上限。超えたらエラーにする (黙って切り捨てない)。</summary>
        public int MaxRows { get; set; } = 10000;

        /// <summary>一覧 (list_data) の 1 回の要求で指定する部品の数の上限 (0 で上限なし)。</summary>
        public int MaxListFields { get; set; } = 50;

        /// <summary>1 回の要求のタイムアウト (秒)。</summary>
        public int TimeoutSeconds { get; set; } = 100;

        /// <summary>
        /// データソースが desknet's NEO 用 (ConnectionString が Provider=DeskNets) なら設定を読む。違えば null。
        /// 書き方の誤り (数値でない・知らない値) は既定値にせず <see cref="DeskNetsException"/> にする。
        /// </summary>
        public static DeskNetsConnectionSettings? FromDataSource(DataSource dataSource)
        {
            DbConnectionStringBuilder builder;
            try
            {
                builder = new DbConnectionStringBuilder { ConnectionString = dataSource.ConnectionString };
            }
            catch (ArgumentException)
            {
                return null;
            }
            if (!builder.TryGetValue("Provider", out var provider) ||
                !string.Equals(provider?.ToString(), ProviderName, StringComparison.OrdinalIgnoreCase)) return null;

            DeskNetsException Invalid(string message) => new($"desknet's NEO data source '{dataSource.Name}': {message}");
            string? Get(string key) => builder.TryGetValue(key, out var v) ? v?.ToString() ?? string.Empty : null;
            int GetInt(string key, int defaultValue, int min)
            {
                var text = Get(key);
                if (text == null) return defaultValue;
                if (!int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v) || v < min)
                    throw Invalid($"{key} must be a number of {min} or more.");
                return v;
            }
            T GetEnum<T>(string key, T defaultValue) where T : struct, Enum
            {
                var text = Get(key);
                if (text == null) return defaultValue;
                return ParseEnum<T>(text.Trim()) ?? throw Invalid($"{key} must be one of {string.Join(" / ", Enum.GetNames<T>())}.");
            }

            var defaults = new DeskNetsConnectionSettings();
            var settings = new DeskNetsConnectionSettings
            {
                Name = dataSource.Name,
                Url = (Get(nameof(Url)) ?? string.Empty).Trim(),
                AccessKey = Get(nameof(AccessKey)) ?? string.Empty,
                FieldKey = GetEnum(nameof(FieldKey), defaults.FieldKey),
                AccessKeyIn = GetEnum(nameof(AccessKeyIn), defaults.AccessKeyIn),
                BasicUser = Get(nameof(BasicUser)) ?? string.Empty,
                BasicPassword = Get(nameof(BasicPassword)) ?? string.Empty,
                MaxRows = GetInt(nameof(MaxRows), defaults.MaxRows, 1),
                MaxListFields = GetInt(nameof(MaxListFields), defaults.MaxListFields, 0),
                TimeoutSeconds = GetInt(nameof(TimeoutSeconds), defaults.TimeoutSeconds, 1),
            };
            foreach (var item in (Get(nameof(Apps)) ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                //表名:アプリ[:Name|Alias]
                var parts = item.Split(':').Select(e => e.Trim()).ToArray();
                if (parts.Length is < 2 or > 3) throw Invalid($"{nameof(Apps)} must be a list of 'TableName:App[:Name|Alias]' (App is an application id or @identifier).");
                var fieldKey = settings.FieldKey;
                if (parts.Length == 3)
                    fieldKey = ParseEnum<DeskNetsFieldKey>(parts[2]) ?? throw Invalid($"The third part of an item of {nameof(Apps)} must be Name or Alias.");
                settings.Apps.Add(new DeskNetsAppSettings { Name = parts[0], App = parts[1], FieldKey = fieldKey });
            }
            settings.Validate();
            return settings;
        }

        static T? ParseEnum<T>(string text) where T : struct, Enum
            => Enum.GetNames<T>().FirstOrDefault(e => string.Equals(e, text, StringComparison.OrdinalIgnoreCase)) is { } name ? Enum.Parse<T>(name) : null;

        internal void Validate()
        {
            DeskNetsException Invalid(string message) => new($"desknet's NEO data source '{Name}': {message}");

            if (string.IsNullOrWhiteSpace(Url)) throw Invalid($"{nameof(Url)} is required (the login URL of desknet's NEO such as .../dneo.cgi).");
            //https だけ。このマシン自身 (localhost / 127.0.0.1) で動かすモックに限り http を許す (アクセスキーを平文で流さない)
            if (!Uri.TryCreate(Url, UriKind.Absolute, out var uri) ||
                !(uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && (uri.Host == "localhost" || uri.Host == "127.0.0.1"))))
                throw Invalid($"{nameof(Url)} must be an https URL.");
            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || !string.IsNullOrEmpty(uri.UserInfo))
                throw Invalid($"{nameof(Url)} must not have a query, a fragment or a user name.");
            if (string.IsNullOrEmpty(FileName(uri)))
                throw Invalid($"{nameof(Url)} must end with the file name of desknet's NEO (such as dneo.cgi or dneo.exe).");
            if (string.IsNullOrEmpty(AccessKey)) throw Invalid($"{nameof(AccessKey)} is required.");
            if (string.IsNullOrEmpty(BasicUser) != string.IsNullOrEmpty(BasicPassword))
                throw Invalid($"Write both {nameof(BasicUser)} and {nameof(BasicPassword)}, or neither.");
            if (BasicUser.Contains(':')) throw Invalid($"{nameof(BasicUser)} cannot contain ':'.");
            if (MaxRows <= 0) throw Invalid($"{nameof(MaxRows)} must be 1 or more.");
            if (MaxListFields < 0) throw Invalid($"{nameof(MaxListFields)} must be 0 or more.");
            if (TimeoutSeconds <= 0) throw Invalid($"{nameof(TimeoutSeconds)} must be 1 or more.");

            if (Apps.Count == 0) throw Invalid($"{nameof(Apps)} is required (Apps=TableName:App,TableName:App).");
            foreach (var app in Apps)
            {
                if (!TableNamePattern.IsMatch(app.Name))
                    throw Invalid($"The table name '{app.Name}' in {nameof(Apps)} can contain only letters, digits and '_'.");
                if (!IsAppText(app.App))
                    throw Invalid($"The app of table '{app.Name}' in {nameof(Apps)} must be an application id (a positive number) or @identifier.");
            }
            if (Apps.Select(e => e.Name).Distinct(StringComparer.Ordinal).Count() != Apps.Count) throw Invalid($"{nameof(Apps)} has the same table name twice.");
            if (Apps.Select(e => e.App).Distinct(StringComparer.Ordinal).Count() != Apps.Count) throw Invalid($"{nameof(Apps)} has the same app twice.");
        }

        static bool IsAppText(string text)
        {
            if (text.StartsWith('@')) return 1 < text.Length && !text.Any(char.IsWhiteSpace) && !text.Any(char.IsControl);
            return long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && 0 < id;
        }

        //URL の最後の部分 (ファイル名)
        static string FileName(Uri uri)
        {
            var path = uri.AbsolutePath;
            var slash = path.LastIndexOf('/');
            return slash < 0 ? path : path[(slash + 1)..];
        }

        /// <summary>
        /// モジュール (appsr / dneor / zrconst) の API の URL。ログインの URL のファイル名の拡張子より前をモジュール名に置き換える (ディレクトリと拡張子は URL のまま)。
        /// </summary>
        internal string GetApiUrl(string module)
        {
            var uri = new Uri(Url);
            var name = FileName(uri);
            var dot = name.LastIndexOf('.');
            var replaced = module + (dot < 0 ? string.Empty : name[dot..]);
            return new Uri(uri, replaced).AbsoluteUri;
        }

        /// <summary>ログインの URL のディレクトリ (末尾は /)。添付のダウンロードの URL はここに付け替える。</summary>
        internal Uri BaseDirectory => new(new Uri(Url), ".");

        internal DeskNetsAppSettings? FindApp(string table) => Apps.FirstOrDefault(e => e.Name == table);

        //同じ接続先・同じ認証なら同じ接続 (定義・部品 ID のキャッシュ) を使う。キー・パスワードは変えたら別の接続になるように含める
        internal string GetIdentityKey()
            => string.Join("\n", Name, Url, AccessKey, string.Join(",", Apps.Select(e => e.Name + ":" + e.App + ":" + e.FieldKey)),
                FieldKey, AccessKeyIn, BasicUser, BasicPassword, MaxRows, MaxListFields, TimeoutSeconds);
    }
}
