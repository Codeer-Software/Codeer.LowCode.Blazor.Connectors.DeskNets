namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>desknet's NEO の添付ファイル 1 つ (<see cref="DeskNetsAttachments.GetAttachmentAsync"/> の結果)。</summary>
    public sealed class DeskNetsAttachmentFile
    {
        internal DeskNetsAttachmentFile(string fileName, byte[] content)
        {
            FileName = fileName;
            Content = content;
        }

        /// <summary>ファイル名 (レコードの値の名前)。応答のヘッダに入れるときはホストが安全な形にする。</summary>
        public string FileName { get; }

        /// <summary>中身。</summary>
        public byte[] Content { get; }
    }
}
