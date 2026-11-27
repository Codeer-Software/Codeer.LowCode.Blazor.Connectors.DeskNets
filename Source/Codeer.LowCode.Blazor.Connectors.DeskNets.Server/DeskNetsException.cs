using System.Net;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>desknet's NEO との連携の失敗の種類。</summary>
    public enum DeskNetsErrorKind
    {
        /// <summary>設定の誤り・このコネクターが扱えない操作。</summary>
        NotSupported,
        /// <summary>認証に失敗した・アクセス権が無い (HTTP 401 / 403)。</summary>
        Authentication,
        /// <summary>対象が無い (HTTP 404・設定や定義に無い表 / 列)。</summary>
        NotFound,
        /// <summary>入力の誤り (書けない値・HTTP 4xx など)。</summary>
        InvalidRequest,
        /// <summary>desknet's NEO 側・通信の障害 (429・5xx・つながらない)。</summary>
        ServiceUnavailable,
        /// <summary>書き込みを送ったあと結果を受け取れなかった。desknet's NEO 側で処理されたかどうかは分からない。</summary>
        WriteResultUnknown,
        /// <summary>上のどれにも当たらない応答 (status = ng・読めない値など)。</summary>
        Unknown,
    }

    /// <summary>desknet's NEO との連携の失敗。メッセージにアクセスキー・パスワード・接続文字列・ホスト名は入れない。</summary>
    public class DeskNetsException : Exception
    {
        public DeskNetsErrorKind Kind { get; }

        /// <summary>HTTP ステータス (応答を受け取っていれば)。</summary>
        public HttpStatusCode? StatusCode { get; }

        /// <summary>応答の errorno (status = ng のとき)。</summary>
        public string ErrorNo { get; } = string.Empty;

        /// <summary>応答の errormessage (status = ng のとき)。</summary>
        public string ErrorMessage { get; } = string.Empty;

        /// <summary>応答の errmsgadd (status = ng のとき。エラーに関係するパラメーター名)。</summary>
        public string ErrorMessageAdd { get; } = string.Empty;

        /// <summary>応答の status が ng だったか (desknet's NEO が要求を受け付けて断った)。</summary>
        public bool IsStatusNg { get; internal init; }

        public DeskNetsException(string message, DeskNetsErrorKind kind = DeskNetsErrorKind.NotSupported, Exception? innerException = null)
            : base(message, innerException)
        {
            Kind = kind;
        }

        public DeskNetsException(string message, DeskNetsErrorKind kind, HttpStatusCode? statusCode, string errorNo, string errorMessage, string errorMessageAdd, Exception? innerException = null)
            : base(message, innerException)
        {
            Kind = kind;
            StatusCode = statusCode;
            ErrorNo = errorNo;
            ErrorMessage = errorMessage;
            ErrorMessageAdd = errorMessageAdd;
        }

        /// <summary>同じ応答の情報のまま、メッセージだけ変える。</summary>
        internal DeskNetsException WithMessage(string message, DeskNetsErrorKind? kind = null)
            => new(message, kind ?? Kind, StatusCode, ErrorNo, ErrorMessage, ErrorMessageAdd, this) { IsStatusNg = IsStatusNg };
    }
}
