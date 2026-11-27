namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>desknet's NEO のアカウントの確認の結果の種類。</summary>
    public enum DeskNetsAccountStatus
    {
        /// <summary>ログイン ID とパスワードで desknet's NEO に入れた。</summary>
        Succeeded,
        /// <summary>ログイン ID かパスワードが違う (login が status = ng を返した・入力が空)。</summary>
        InvalidCredentials,
        /// <summary>確かめられなかった (desknet's NEO に届かない・応答が読めない など)。</summary>
        Failed,
    }

    /// <summary><see cref="DeskNetsConnection.VerifyAccountAsync"/> の結果。パスワード・アクセスキーは入らない。</summary>
    public sealed class DeskNetsAccountResult
    {
        DeskNetsAccountResult(DeskNetsAccountStatus status, string userId, string name, string message)
        {
            Status = status;
            UserId = userId;
            Name = name;
            Message = message;
        }

        public DeskNetsAccountStatus Status { get; }

        public bool Succeeded => Status == DeskNetsAccountStatus.Succeeded;

        /// <summary>desknet's NEO のユーザーシステム ID (login の user_id)。成功しなければ空。</summary>
        public string UserId { get; }

        /// <summary>氏名 (login の name)。成功しなければ空。</summary>
        public string Name { get; }

        /// <summary>失敗の理由 (ログ用。利用者に見せる文言ではない)。成功なら空。</summary>
        public string Message { get; }

        internal static DeskNetsAccountResult Success(string userId, string name) => new(DeskNetsAccountStatus.Succeeded, userId, name, string.Empty);
        internal static DeskNetsAccountResult Invalid(string message) => new(DeskNetsAccountStatus.InvalidCredentials, string.Empty, string.Empty, message);
        internal static DeskNetsAccountResult Fail(string message) => new(DeskNetsAccountStatus.Failed, string.Empty, string.Empty, message);
    }
}
