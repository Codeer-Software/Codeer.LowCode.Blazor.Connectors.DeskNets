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

    /// <summary>
    /// <see cref="DeskNetsConnection.VerifyAccountAsync"/> / <see cref="DeskNetsConnection.LoginAsync"/> の結果。パスワードは入らない。
    /// アクセスキーは <see cref="DeskNetsConnection.LoginAsync"/> が成功したときだけ入る。
    /// </summary>
    public sealed class DeskNetsAccountResult
    {
        DeskNetsAccountResult(DeskNetsAccountStatus status, string userId, string name, string message, string accessKey)
        {
            Status = status;
            UserId = userId;
            Name = name;
            Message = message;
            AccessKey = accessKey;
        }

        public DeskNetsAccountStatus Status { get; }

        public bool Succeeded => Status == DeskNetsAccountStatus.Succeeded;

        /// <summary>desknet's NEO のユーザーシステム ID (login の user_id)。成功しなければ空。</summary>
        public string UserId { get; }

        /// <summary>氏名 (login の name)。成功しなければ空。</summary>
        public string Name { get; }

        /// <summary>失敗の理由 (ログ用。利用者に見せる文言ではない)。成功なら空。</summary>
        public string Message { get; }

        /// <summary>
        /// desknet's NEO がログインで発行したアクセスキー (<see cref="DeskNetsConnection.LoginAsync"/> が成功したときだけ。それ以外は空)。
        /// その人として desknet's NEO を操作できる秘密なので、ブラウザへ渡さず、ログに出さない。
        /// </summary>
        public string AccessKey { get; }

        //ToString でアクセスキーを出さない
        public override string ToString() => $"{Status} {UserId} {Message}";

        internal static DeskNetsAccountResult Success(string userId, string name, string accessKey) => new(DeskNetsAccountStatus.Succeeded, userId, name, string.Empty, accessKey);
        internal static DeskNetsAccountResult Invalid(string message) => new(DeskNetsAccountStatus.InvalidCredentials, string.Empty, string.Empty, message, string.Empty);
        internal static DeskNetsAccountResult Fail(string message) => new(DeskNetsAccountStatus.Failed, string.Empty, string.Empty, message, string.Empty);
        internal DeskNetsAccountResult WithoutAccessKey() => new(Status, UserId, Name, Message, string.Empty);
    }
}
