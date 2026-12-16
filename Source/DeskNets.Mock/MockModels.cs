namespace DeskNets.Mock
{
    /// <summary>モックが受ける要求 1 つ (HTTP から切り離した形)。</summary>
    public sealed class MockRequest
    {
        public string Method { get; init; } = "GET";

        /// <summary>デコードしたパス (例: "/cgi-bin/dneo/appsr.cgi")。</summary>
        public string Path { get; init; } = string.Empty;

        /// <summary>受けたままのパスとクエリ (記録用)。</summary>
        public string PathAndQuery { get; init; } = string.Empty;

        /// <summary>要求のスキームとホスト (例: "http://localhost:5086")。添付ファイルの URL を作るのに使う。</summary>
        public string Origin { get; init; } = "http://localhost";

        /// <summary>
        /// パラメーター (クエリ文字列・フォーム・multipart のファイルでない部分。この順。同じ名前が複数あれば全部)。
        /// </summary>
        public IReadOnlyList<KeyValuePair<string, string>> Parameters { get; init; } = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>multipart で送られたファイル。</summary>
        public IReadOnlyList<MockRequestFile> Files { get; init; } = Array.Empty<MockRequestFile>();

        /// <summary>Content-Type ヘッダー (無ければ null)。</summary>
        public string? ContentType { get; init; }

        /// <summary>X-Desknets-Auth ヘッダー (無ければ null)。</summary>
        public string? AuthHeader { get; init; }

        /// <summary>Authorization ヘッダー (Basic 認証。無ければ null)。</summary>
        public string? Authorization { get; init; }
    }

    /// <summary>multipart で送られたファイル 1 つ。</summary>
    public sealed class MockRequestFile
    {
        /// <summary>パラメーター名 (例: "{{資料}}"・"{{明細}}0.{{添付}}")。</summary>
        public string Name { get; init; } = string.Empty;

        public string FileName { get; init; } = string.Empty;

        public string? ContentType { get; init; }

        public byte[] Content { get; init; } = Array.Empty<byte>();
    }

    /// <summary>応答 1 つ。Abort なら本文を返さずに接続を切る。</summary>
    public sealed class MockResponse
    {
        public int Status { get; init; } = 200;
        public string? Body { get; init; }
        /// <summary>バイト列の本文 (添付ファイルのダウンロード)。あれば Body の代わりに返す (ContentType に charset を付けない)。</summary>
        public byte[]? BinaryBody { get; init; }
        public string ContentType { get; init; } = "application/json";
        public Dictionary<string, string> Headers { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool Abort { get; init; }
    }

    /// <summary>受けた要求の記録。</summary>
    public sealed class MockRecordedRequest
    {
        public string Method { get; init; } = string.Empty;

        /// <summary>デコードしたパス。</summary>
        public string Path { get; init; } = string.Empty;

        /// <summary>受けたままのパスとクエリ (URL エンコードされたまま)。</summary>
        public string PathAndQuery { get; init; } = string.Empty;

        /// <summary>モジュール名 (パスのファイル名の拡張子より前。例: "appsr")。</summary>
        public string Module { get; init; } = string.Empty;

        /// <summary>action パラメーター (無ければ null)。</summary>
        public string? Action { get; init; }

        /// <summary>パラメーター (デコード済み・受けた順)。password の値は "***" にしてある。</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Parameters { get; init; } = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>multipart のファイル (パラメーター名 → ファイル名)。</summary>
        public IReadOnlyList<KeyValuePair<string, string>> Files { get; init; } = Array.Empty<KeyValuePair<string, string>>();

        /// <summary>送られたアクセスキー (ヘッダーを優先。無ければ null)。</summary>
        public string? AccessKey { get; init; }

        /// <summary>アクセスキーの渡し方 ("Header" / "Parameter"。無ければ null)。</summary>
        public string? AccessKeyIn { get; init; }

        /// <summary>Basic 認証のユーザー名 (無い・読めなければ null。パスワードは記録しない)。</summary>
        public string? BasicUser { get; init; }

        /// <summary>Content-Type ヘッダー。</summary>
        public string? ContentType { get; init; }

        /// <summary>この要求に返した HTTP の状態 (障害で切ったときは 0)。</summary>
        public int ResponseStatus { get; set; }

        /// <summary>status = ng を返したときの errorno (それ以外は null)。</summary>
        public int? ErrorNo { get; set; }

        /// <summary>name の最初の値 (無ければ null)。</summary>
        public string? Get(string name) => Parameters.FirstOrDefault(e => e.Key == name).Value;

        public override string ToString() => $"{Method} {Module} {Action}";
    }

    /// <summary>
    /// status = ng の応答にする例外 (モックの中だけで使う)。HTTP は 200 で返す。
    /// errorno は公式の仕様に無いので <see cref="MockErrorNo"/> のモックが決めた値を使う。
    /// </summary>
    /// <summary>アクセスキーが無い・正しくない・期限切れ・ログアウト済み。実物 (V9.7) と同じく本文なしの HTTP 403 で返す。</summary>
    sealed class MockForbiddenException : Exception
    {
    }

    sealed class MockDeskNetsException : Exception
    {
        public MockDeskNetsException(int errorNo, string message, string? errMsgAdd = null) : base(message)
        {
            ErrorNo = errorNo;
            ErrMsgAdd = errMsgAdd ?? string.Empty;
        }

        public int ErrorNo { get; }
        public string ErrMsgAdd { get; }
    }

    /// <summary>
    /// status = ng の errorno。<b>公式の仕様にエラー番号の一覧は無い。ここの値は全部モックが決めた値</b> (実物の番号とは関係ない。
    /// 見て分かるように 9000 番台にしている)。コネクターは errorno に依存しない作り。
    /// </summary>
    public static class MockErrorNo
    {
        /// <summary>ログイン ID かパスワードが違う。</summary>
        public const int LoginFailed = 9002;
        /// <summary>必須のパラメーターが無い (errmsgadd = パラメーター名)。</summary>
        public const int MissingParameter = 9010;
        /// <summary>パラメーターの値が正しくない (errmsgadd = パラメーター名)。</summary>
        public const int InvalidParameter = 9011;
        /// <summary>知らない action (errmsgadd = "action")。</summary>
        public const int UnknownAction = 9012;
        /// <summary>アプリケーションが無い (errmsgadd = "app_id")。</summary>
        public const int AppNotFound = 9020;
        /// <summary>データが無い (errmsgadd = "data_id")。</summary>
        public const int DataNotFound = 9021;
        /// <summary>部品が無い (errmsgadd = パラメーター名)。</summary>
        public const int FieldNotFound = 9022;
        /// <summary>添付ファイルが無い (ダウンロード)。</summary>
        public const int AttachmentNotFound = 9023;
        /// <summary>アプリケーションの権限 (読む・書く・消す) が無い。これだけは実物 (V9.7) で確かめた番号 (W10008)。</summary>
        public const int NoPermission = -10008;
        /// <summary>部品の参照権が無い部品を名指しした。</summary>
        public const int NoFieldPermission = 9030;
        /// <summary>書けない部品 (読み込み専用・システム・参照・自動計算・部品の権限) に値を送った (errmsgadd = パラメーター名)。</summary>
        public const int FieldNotWritable = 9031;
        /// <summary>{{revision}} の版がデータの版と違う (errmsgadd = "{{revision}}")。</summary>
        public const int RevisionMismatch = 9040;
        /// <summary>部品の値が正しくない (書式・選択肢・存在しない ID。errmsgadd = パラメーター名)。</summary>
        public const int InvalidValue = 9050;
        /// <summary>必須の部品が空 (errmsgadd = パラメーター名)。</summary>
        public const int RequiredValue = 9051;
        /// <summary>絞り込み条件 (filter) の誤り (errmsgadd = "filter")。</summary>
        public const int InvalidFilter = 9060;
        /// <summary>fields の部品の数がクラウド版の上限 (50) を超えた (errmsgadd = "fields")。</summary>
        public const int TooManyFields = 9061;
        /// <summary>アプリケーションが公開中でない (メンテナンス中・停止中)。</summary>
        public const int AppNotRunning = 9080;
        /// <summary>テストの仕掛け (<see cref="MockDeskNets.NgNext"/>) の既定の番号。</summary>
        public const int InjectedFault = 9099;
    }
}
