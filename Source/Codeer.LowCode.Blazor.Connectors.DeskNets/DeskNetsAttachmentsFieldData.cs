using Codeer.LowCode.Blazor.Repository.Data;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets
{
    /// <summary>
    /// 添付のフィールドのデータ。Value は desknet's NEO (AppSuite) の添付ファイルの部品 (files) 1 つ分の JSON の配列の文字 (ファイルが無ければ null)。
    /// 読んだ値は [{"id","name","contentType","size"}...] (id は添付ファイルのシステム ID を文字にしたもの)。保存で送る値には、足すファイル {"name","contentType","base64"} と消すファイル {"id","deleted":true} が入る。
    /// </summary>
    public class DeskNetsAttachmentsFieldData() : ValueFieldDataBase<string>(typeof(DeskNetsAttachmentsFieldData).FullName!), ICloneable<DeskNetsAttachmentsFieldData>
    {
        public DeskNetsAttachmentsFieldData Clone() => (DeskNetsAttachmentsFieldData)MemberwiseClone();
    }
}
