namespace DeskNets.Mock
{
    /// <summary>
    /// モックの設定 (mock-data.json の "settings"・<c>/mock/settings</c>・テストからは <see cref="MockDeskNets.Settings"/>)。
    /// 「モックが決めた動き」の切り替えは、実物で確かめていない点をどちらの動きでも試せるようにするためのもの。
    /// </summary>
    public sealed class MockSettings
    {
        // ---------------------------------------------------------------- 認証・Web サーバー

        /// <summary>X-Desknets-Auth ヘッダーのアクセスキーを受け付けるか。false = ヘッダーを受け付けない Web サーバーを真似る (ヘッダーは無いものとして扱う)。</summary>
        public bool AcceptHeaderKey { get; set; } = true;

        /// <summary>Web サーバーの Basic 認証のユーザー名 (null なら Basic 認証なし)。違えば HTTP 401 (JSON でない本文)。</summary>
        public string? BasicAuthUser { get; set; }

        /// <summary>Basic 認証のパスワード。</summary>
        public string? BasicAuthPassword { get; set; }

        /// <summary>
        /// [管理者設定 &gt; URL 設定] のアクセス URL を真似る値 (例: "https://desknets.example.invalid/cgi-bin/dneo/dneo.cgi")。
        /// 添付ファイル・アイコンの URL はこの URL のディレクトリで作る。null なら要求のスキーム + ホストと要求のパスのディレクトリ。
        /// </summary>
        public string? AccessUrl { get; set; }

        // ---------------------------------------------------------------- クラウド版・順の処理

        /// <summary>クラウド版を真似る (list_data / count_data の fields の部品が <see cref="CloudMaxFields"/> を超えたらエラー)。</summary>
        public bool CloudEdition { get; set; }

        public int CloudMaxFields { get; set; } = 50;

        /// <summary>
        /// 「待ちが 10 件を超えると約 10 秒 429」を真似る。オフでも要求は 1 つずつ処理する (同時には処理しない)。
        /// </summary>
        public bool EmulateQueue { get; set; }

        /// <summary>待ちがこの件数を超えたら 429。</summary>
        public int QueueLimit { get; set; } = 10;

        /// <summary>429 を返し続ける時間 (秒)。テストでは短くしてよい。</summary>
        public double TooManyRequestsSeconds { get; set; } = 10;

        /// <summary>1 要求の処理にかける時間 (ミリ秒。<see cref="EmulateQueue"/> がオンのときだけ。待ちを作るため)。</summary>
        public int ProcessingMilliseconds { get; set; }

        // ---------------------------------------------------------------- モックが決めた動き (実物は未確認)

        /// <summary>否定の比較 (!=・not_includes・not_contains) が空の行を含むか (既定 true = 含む)。</summary>
        public bool EmptyMatchesNegation { get; set; } = true;

        /// <summary>大小の比較 (&lt; &lt;= &gt; &gt;=) が空の行を含むか (既定 false = 含まない)。</summary>
        public bool EmptyMatchesComparison { get; set; }

        /// <summary>文字の比較 (=・!=・includes・starts_with・ends_with・キーワード) で大文字と小文字を区別しないか (既定 false = 区別する)。</summary>
        public bool IgnoreCase { get; set; }

        /// <summary>並びの昇順で空を先にするか (既定 true = 昇順で先・降順で後)。</summary>
        public bool EmptyFirstInAscending { get; set; } = true;

        /// <summary>
        /// list_data で fields を指定したとき、fields に {"field_name":"revision"} が無くても revision を返すか
        /// (既定 false = 返さない。実機 V9.7 と同じ。fields に revision があれば設定によらず返す)。
        /// </summary>
        public bool ListRevisionWithFields { get; set; }

        /// <summary>list_data が値を返さない部品の種類 (既定 rel_list。fields で指定しても返さない)。</summary>
        public List<string> ListOmittedTypes { get; set; } = new() { MockFieldTypes.RelList };

        /// <summary>fields を省略したときに返す部品の数 (revision を含む。\permissions は含まない)。</summary>
        public int DefaultListFieldCount { get; set; } = 50;

        public MockSettings Clone()
        {
            var copy = (MockSettings)MemberwiseClone();
            copy.ListOmittedTypes = ListOmittedTypes.ToList();
            return copy;
        }
    }
}
