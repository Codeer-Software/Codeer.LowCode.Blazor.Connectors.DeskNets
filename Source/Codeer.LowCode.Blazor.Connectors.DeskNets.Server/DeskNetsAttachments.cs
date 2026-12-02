using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Server
{
    /// <summary>
    /// 添付ファイル (files) の列の値の読み解き。読んだ値は [{"id" (文字), "name", "contentType", "size" (数値)}]。
    /// 書くときに意味を持つのは、base64 を持つ要素 (追加: name・contentType・base64) と deleted が true の要素 (削除: id) だけ。
    /// それ以外の要素 (読んだままのファイル)・ほかのキーは見ない (クライアントの値で残すファイルを決めない)。
    /// ホストのダウンロードの口は <see cref="GetAttachmentAsync"/> を呼ぶ。
    /// </summary>
    public static class DeskNetsAttachments
    {
        /// <summary>添付のフィールド (画面のフィールドのパッケージの DeskNetsAttachmentsFieldDesign) の型の名前。このパッケージは画面のパッケージを参照しないので名前で見る。</summary>
        internal const string AttachmentsFieldDesignTypeFullName = "Codeer.LowCode.Blazor.Connectors.DeskNets.DeskNetsAttachmentsFieldDesign";

        /// <summary>
        /// 添付のフィールドのファイル 1 つの中身を、現在の利用者の権限で読む (ホストのダウンロードの Controller から呼ぶ)。
        /// 手順: モジュールが desknet's NEO のデータソース (db のコネクターが <see cref="DeskNetsConnector"/>) で、フィールドが添付のフィールド (表の添付ファイルの列) で、Id が $id であることを確かめる →
        /// io の通常の読み出し (モジュール・行・フィールドの権限・論理削除が効く) で Id が一致するレコードのそのフィールドだけを読む →
        /// その値に attachmentId があることを確かめる → get_data の添付の URL のファイル名とクエリを接続文字列の Url のディレクトリに付け替えて読む。
        /// どれかが満たせなければ null (理由は区別しない。失敗でも例外を投げない)。
        /// 連携用のアクセスキーはアプリのどの添付も読めるので、添付の ID だけで中身を返す口をホストに作らない。
        /// </summary>
        /// <param name="db">io に渡したアクセサ (Connectors に DeskNetsConnector を渡した DbAccessor)。</param>
        /// <param name="io">現在の利用者の ModuleDataIO。</param>
        /// <param name="designData">io と同じデザイン。</param>
        /// <param name="moduleName">モジュール名。</param>
        /// <param name="id">レコードの Id (モジュールの Id のフィールドの値 = データ ID)。</param>
        /// <param name="fieldName">添付のフィールドの名前。</param>
        /// <param name="attachmentId">添付ファイルのシステム ID (レコードを読んだときの値の id)。</param>
        public static async Task<DeskNetsAttachmentFile?> GetAttachmentAsync(IDbAccessor db, ModuleDataIO io, DesignData designData, string? moduleName, string? id, string? fieldName, string? attachmentId)
        {
            try
            {
                if (string.IsNullOrEmpty(moduleName) || string.IsNullOrEmpty(fieldName) || string.IsNullOrEmpty(id) || !IsAttachmentId(attachmentId)) return null;

                var module = designData.Modules.Find(moduleName);
                if (module == null || string.IsNullOrEmpty(module.DataSourceName)) return null;
                if (db.GetConnector(module.DataSourceName) is not DeskNetsConnector connector) return null;
                var connection = connector.Connection;
                var field = module.Fields.FirstOrDefault(e => e.Name == fieldName);
                if (field?.TypeFullName != AttachmentsFieldDesignTypeFullName) return null;
                var dbColumn = field.GetDbColumn("Value");
                if (string.IsNullOrEmpty(dbColumn)) return null;
                var definition = await connector.GetDefinitionAsync(module.DbTable);
                if (definition.FindColumn(dbColumn) is not { Kind: DeskNetsColumnKind.Files } column) return null;
                var idField = module.Fields.OfType<IdFieldDesign>().FirstOrDefault();
                if (idField == null || idField.DbColumn != DeskNetsTableDefinition.IdColumn) return null;

                var condition = new SearchCondition(moduleName)
                {
                    Condition = MultiMatchCondition.And(new FieldValueMatchCondition
                    {
                        SearchTargetVariable = idField.Name + ".Value",
                        Comparison = MatchComparison.Equal,
                        Value = MultiTypeValue.Create(id),
                    }),
                };
                condition.SelectFields.Add(fieldName);
                var rows = (await io.GetListAsync(condition, 0)).Items;
                if (rows.Count != 1 || !rows[0].Fields.TryGetValue(fieldName, out var data) || data is not ValueFieldDataBase<string> value) return null;
                //クライアントの文字は突き合わせだけに使い、desknet's NEO へはレコードの値にあった ID で URL を引く
                var file = ReadFiles(value.Value).FirstOrDefault(e => string.Equals(e.Id, attachmentId, StringComparison.Ordinal));
                if (file.Id == null) return null;

                var recordId = DeskNetsConnector.IntegerText(id);
                if (recordId == null) return null;
                var record = await connection.GetDataAsync(definition, recordId);
                if (record == null || !record.Value.TryGetProperty(column.Name, out var part)) return null;
                if (!DeskNetsValues.ReadAttachmentUrls(part).TryGetValue(file.Id, out var url)) return null;
                var target = connection.ToDownloadUrl(url);
                if (target == null) return null;
                var content = await connection.DownloadAsync(target);
                return new DeskNetsAttachmentFile(string.IsNullOrEmpty(file.Name) ? "download" : file.Name, content);
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>送るときに contentType が無いファイルの種類。</summary>
        internal const string DefaultContentType = "application/octet-stream";

        /// <summary>添付ファイルシステム ID として受け付ける長さの上限。</summary>
        const int MaxIdLength = 64;

        /// <summary>足すファイル 1 つ。</summary>
        internal sealed record Addition(string Name, string ContentType, byte[] Content);

        /// <summary>1 列分の変更 (足すファイルと消すファイルの ID)。</summary>
        internal sealed class Change
        {
            public List<Addition> Additions { get; } = new();
            public List<string> Deletions { get; } = new();
            public bool IsEmpty => Additions.Count == 0 && Deletions.Count == 0;
        }

        /// <summary>添付ファイルシステム ID の形 (空でない・長すぎない・制御文字・空白・区切りの文字を含まない)。</summary>
        internal static bool IsAttachmentId(string? text)
            => !string.IsNullOrEmpty(text) && text.Length <= MaxIdLength && !text.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is ',' or '&' or '=' or '/' or '?' or '#');

        /// <summary>
        /// 書き込みの値 → 変更。null・空の文字は変更なし。形が不正 (JSON の配列でない・要素が JSON のオブジェクトでない・追加に name か base64 が無い / 読めない・
        /// 削除に id が無い・base64 と deleted の両方を持つ) なら DeskNetsException (InvalidRequest)。
        /// </summary>
        internal static Change ParseChange(string table, string column, object? value)
        {
            var change = new Change();
            if (value is DBNull) value = null;
            if (value == null) return change;
            if (value is not string text) throw Invalid(table, column, "the value is not text");
            if (string.IsNullOrWhiteSpace(text)) return change;

            JsonNode? root;
            try
            {
                root = JsonNode.Parse(text);
            }
            catch (JsonException e)
            {
                throw new DeskNetsException(Message(table, column, "the value is not JSON"), DeskNetsErrorKind.InvalidRequest, e);
            }
            if (root is not JsonArray array) throw Invalid(table, column, "the value is not a JSON array");

            foreach (var node in array)
            {
                if (node is not JsonObject item) throw Invalid(table, column, "an element is not a JSON object");
                var deleted = item["deleted"] is JsonValue d && d.TryGetValue<bool>(out var flag) && flag;
                var hasBase64 = item["base64"] != null;
                if (deleted && hasBase64) throw Invalid(table, column, "an element has both base64 and deleted");
                if (deleted)
                {
                    var id = GetId(item);
                    if (!IsAttachmentId(id)) throw Invalid(table, column, "an element to delete has no valid id");
                    if (!change.Deletions.Contains(id!, StringComparer.Ordinal)) change.Deletions.Add(id!);
                    continue;
                }
                if (!hasBase64) continue;

                var name = GetString(item, "name");
                var base64 = GetString(item, "base64");
                if (string.IsNullOrEmpty(name)) throw Invalid(table, column, "an element to add has no name");
                if (base64 == null) throw Invalid(table, column, $"the base64 of '{name}' is not text");
                var content = FromBase64(base64) ?? throw Invalid(table, column, $"the base64 of '{name}' cannot be read");
                var contentType = GetString(item, "contentType");
                change.Additions.Add(new Addition(name, string.IsNullOrWhiteSpace(contentType) ? DefaultContentType : contentType, content));
            }
            return change;
        }

        /// <summary>読んだ値 (列の値) にあるファイル (ID と名前)。ID の無い要素・deleted が true の要素は入れない。読めなければ空。</summary>
        internal static List<(string Id, string? Name)> ReadFiles(string? stored)
        {
            var list = new List<(string, string?)>();
            if (string.IsNullOrWhiteSpace(stored)) return list;
            JsonNode? root;
            try
            {
                root = JsonNode.Parse(stored);
            }
            catch (JsonException)
            {
                return list;
            }
            if (root is not JsonArray array) return list;
            foreach (var item in array.OfType<JsonObject>())
            {
                if (item["deleted"] is JsonValue d && d.TryGetValue<bool>(out var flag) && flag) continue;
                var id = GetId(item);
                if (IsAttachmentId(id)) list.Add((id!, GetString(item, "name")));
            }
            return list;
        }

        //id は文字で書く約束 (数値も受け付ける)
        static string? GetId(JsonObject item)
        {
            if (item["id"] is not JsonValue value) return null;
            return value.GetValueKind() switch
            {
                JsonValueKind.String => value.GetValue<string>(),
                JsonValueKind.Number => value.ToJsonString(),
                _ => null,
            };
        }

        /// <summary>
        /// 同じ名前のパラメーターを 2 つ以上送るときの名前 (公式の仕様の「# で始まる文字列を付けてパラメーター名の重複を避ける」)。
        /// index は 0 始まり。1 つ目は {{キー}}、2 つ目から {{キー#2}}・{{キー#3}}…。suffix は }} の後ろ (.del_attachment_id など)。
        /// </summary>
        internal static string ParameterName(string key, int index, string suffix = "")
            => "{{" + key + (index == 0 ? string.Empty : "#" + (index + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)) + "}}" + suffix;

        static byte[]? FromBase64(string text)
        {
            if (text.Length % 4 != 0) return null;
            var buffer = new byte[text.Length / 4 * 3];
            return Convert.TryFromBase64String(text, buffer, out var written) ? buffer[..written] : null;
        }

        static string? GetString(JsonObject item, string name)
            => item[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

        static string Message(string table, string column, string reason)
            => $"The value of the attachment field '{column}' of desknet's NEO table '{table}' is invalid: {reason}. " +
               "Write a JSON array of files to add ({\"name\",\"contentType\",\"base64\"}) and files to delete ({\"id\",\"deleted\":true}).";

        static DeskNetsException Invalid(string table, string column, string reason)
            => new(Message(table, column, reason), DeskNetsErrorKind.InvalidRequest);
    }
}
