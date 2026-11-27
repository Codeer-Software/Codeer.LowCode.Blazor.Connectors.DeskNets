using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.OperatingModel;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Script;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets
{
    /// <summary>
    /// desknet's NEO (AppSuite) の添付ファイルのフィールド。値 (JSON の文字) を、読んだファイル・足すファイル・消す印に読み解いて画面に出す。
    /// 変更が無ければ値は読んだ文字のまま (保存で送らない)。変更があれば、読んだファイル (消すものは deleted: true) と足すファイル (base64) の並びにする。
    /// </summary>
    public class DeskNetsAttachmentsField(DeskNetsAttachmentsFieldDesign design) : FieldBase<DeskNetsAttachmentsFieldDesign>(design)
    {
        /// <summary>画面に出すファイル 1 つ。</summary>
        internal sealed class Entry
        {
            /// <summary>読んだファイルの添付ファイルのシステム ID (desknet's NEO がレコードの値で返したもの。文字として扱う)。</summary>
            public string? Id { get; init; }
            public string Name { get; init; } = string.Empty;
            public long? Size { get; init; }
            public string? ContentType { get; init; }
            /// <summary>足すファイルの中身 (保存前)。null なら読んだファイル。</summary>
            public string? Base64 { get; init; }
            /// <summary>消す印 (読んだファイルだけ)。</summary>
            public bool Deleted { get; set; }
            public bool IsAdded => Base64 != null;
        }

        DeskNetsAttachmentsFieldData _source = new();
        DeskNetsAttachmentsFieldData _current = new();
        List<Entry> _entries = new();
        bool _initialized;

        public override bool IsModified => !IgnoreModification && _source.Value != _current.Value;

        internal IReadOnlyList<Entry> Entries => _entries;

        [ScriptHide]
        public override FieldDataBase? GetData() => _current;

        [ScriptHide]
        public override FieldSubmitData GetSubmitData() => new() { FieldData = IsModified ? _current : null };

        [ScriptHide]
        public override async Task InitializeDataAsync(FieldDataBase? data)
        {
            await Task.CompletedTask;
            //最初の初期化がデータなしなら何もしない。2 回目以降のデータなし (読んだレコードに列のキーが無い = 値が null) は空にする
            var first = !_initialized;
            _initialized = true;
            if (data is not DeskNetsAttachmentsFieldData src)
            {
                if (first) return;
                _source = new();
                _current = new();
                _entries = new();
                return;
            }
            _source = src;
            _current = src.Clone();
            _entries = Parse(_current.Value);
        }

        [ScriptHide]
        public override async Task SetDataAsync(FieldDataBase? data)
        {
            if (data == _current) return;
            SetCurrent(data as DeskNetsAttachmentsFieldData);
            ClearError();
            await InvokeOnDataChangedAsync();
        }

        [ScriptHide]
        public override async Task SetDataWithoutInteractionAsync(FieldDataBase? data)
        {
            await Task.CompletedTask;
            if (data == _current) return;
            SetCurrent(data as DeskNetsAttachmentsFieldData);
        }

        void SetCurrent(DeskNetsAttachmentsFieldData? data)
        {
            _current = data?.Clone() ?? new();
            _entries = Parse(_current.Value);
        }

        /// <summary>
        /// 保存で送った分を保存した状態にする (読み直さない保存の後のため): 送って消したファイルを外し、送って足したファイルは中身を捨てて名前だけ残す
        /// (添付の ID は読み直すまで分からないのでダウンロード・削除はできない)。送信の間に足した・印を付けた分は変更として残す
        /// (送った分まで残すと、次の保存で同じファイルがもう一度足される)。送って足したファイルを送信の間に取り消していたら、付いたので名前だけの行として足す。
        /// </summary>
        [ScriptHide]
        public override void AcceptChanges(SubmitAcceptInfo info)
        {
            if (!info.TryGetSubmittedData<DeskNetsAttachmentsFieldData>(this, out var submitted)) return;
            var sent = Parse(submitted!.Value);
            var sentAdded = sent.Where(e => e.IsAdded).ToList();
            var sentDeleted = sent.Where(e => e.Deleted && e.Id != null).Select(e => e.Id!).ToHashSet(StringComparer.Ordinal);
            if (sentAdded.Count == 0 && sentDeleted.Count == 0) return;
            var entries = new List<Entry>();
            foreach (var entry in _entries)
            {
                if (entry.IsAdded)
                {
                    var index = sentAdded.FindIndex(e => e.Name == entry.Name && e.Base64 == entry.Base64);
                    if (0 <= index)
                    {
                        sentAdded.RemoveAt(index);
                        entries.Add(new Entry { Name = entry.Name, Size = entry.Size });
                        continue;
                    }
                }
                else if (entry.Id != null && sentDeleted.Contains(entry.Id))
                {
                    continue;
                }
                entries.Add(entry);
            }
            //送って足したが送信の間に画面で取り消したファイル: desknet's NEO には付いたので名前だけの行として出す
            foreach (var added in sentAdded)
            {
                entries.Add(new Entry { Name = added.Name, Size = added.Size });
            }
            _entries = entries;
            //保存済みの状態 = 足す前のファイル (消す印なし)
            var saved = entries.Where(e => !e.IsAdded).Select(e => e.Deleted ? new Entry { Id = e.Id, Name = e.Name, Size = e.Size, ContentType = e.ContentType } : e).ToList();
            _source = new DeskNetsAttachmentsFieldData { Value = saved.Count == 0 ? null : Serialize(saved, true) };
            _current = entries.Any(e => e.IsAdded || e.Deleted) ? new DeskNetsAttachmentsFieldData { Value = Serialize(entries, false) } : _source.Clone();
            //表示が変わる (未保存の印・取り消しのボタンが消える) ので描き直す。本体の軽い保存はほかのフィールドの描き直しを呼ばない
            NotifyStateChanged();
        }

        [ScriptHide]
        public override async Task<bool> ValidateInput()
        {
            var tooLarge = _entries.FirstOrDefault(e => e.IsAdded && Design.MaxFileSizeBytes < (e.Size ?? 0));
            if (tooLarge != null)
            {
                SetError(TooLargeMessage(tooLarge.Name));
                return false;
            }
            if (Design.IsRequired && !_entries.Any(e => !e.Deleted))
            {
                SetError(IsJapanese ? "ファイルを添付してください。" : "Attach a file.");
                return false;
            }
            return await base.ValidateInput();
        }

        /// <summary>足すファイルを入れる。上限を超えていれば入力エラーにして入れない (false)。</summary>
        internal async Task<bool> AddFileAsync(string name, string? contentType, byte[] content)
        {
            if (Design.MaxFileSizeBytes < content.LongLength)
            {
                SetError(TooLargeMessage(name));
                return false;
            }
            ClearError();
            _entries.Add(new Entry { Name = name, ContentType = string.IsNullOrEmpty(contentType) ? null : contentType, Size = content.LongLength, Base64 = Convert.ToBase64String(content) });
            await ApplyEntriesAsync();
            return true;
        }

        /// <summary>上限を超えたファイルを選んだことを知らせる (中身を読まずに止めるとき)。</summary>
        internal void RejectTooLarge(string name) => SetError(TooLargeMessage(name));

        /// <summary>一度に選べる数を超えたことを知らせる。</summary>
        internal void RejectTooMany(int max) => SetError(IsJapanese ? $"一度に選べるファイルは {max} 個までです。" : $"Up to {max} files can be selected at once.");

        /// <summary>足したファイルを取り消す。</summary>
        internal async Task RemoveAddedAsync(Entry entry)
        {
            if (!entry.IsAdded || !_entries.Remove(entry)) return;
            await ApplyEntriesAsync();
        }

        /// <summary>消す印を付けられるか (読んだファイルで添付の ID が分かるものだけ。読み直さない保存の直後の足したファイルは、読み直すまで消せない)。</summary>
        internal static bool CanDelete(Entry entry) => !entry.IsAdded && !string.IsNullOrEmpty(entry.Id);

        /// <summary>読んだファイルの消す印を付ける / 外す。</summary>
        internal async Task SetDeletedAsync(Entry entry, bool deleted)
        {
            if (!CanDelete(entry) || entry.Deleted == deleted || !_entries.Contains(entry)) return;
            entry.Deleted = deleted;
            await ApplyEntriesAsync();
        }

        /// <summary>
        /// ダウンロードの URL (アプリのルートからの相対)。保存済みのレコードの、読んだときからあるファイルだけ (足したファイル・新しいレコードには無い)。
        /// </summary>
        internal string? GetDownloadUrl(Entry entry)
        {
            if (entry.IsAdded || string.IsNullOrEmpty(entry.Id) || Module.IsNewData) return null;
            var id = Module.GetIdText();
            if (string.IsNullOrEmpty(id)) return null;
            if (!Parse(_source.Value).Any(e => !e.IsAdded && string.Equals(e.Id, entry.Id, StringComparison.Ordinal))) return null;
            return DeskNetsAttachmentsFieldDesign.DownloadUrl +
                "?module=" + Uri.EscapeDataString(Module.Design.Name) +
                "&id=" + Uri.EscapeDataString(id) +
                "&field=" + Uri.EscapeDataString(Design.Name) +
                "&attachmentId=" + Uri.EscapeDataString(entry.Id);
        }

        async Task ApplyEntriesAsync()
        {
            //足すものも消すものも無ければ、読んだ値に戻す (変更なし = 保存で送らない)
            _current = new DeskNetsAttachmentsFieldData
            {
                Value = _entries.Any(e => e.IsAdded || e.Deleted) ? Serialize(_entries, false) : _source.Value,
            };
            await InvokeOnDataChangedAsync();
        }

        async Task InvokeOnDataChangedAsync()
        {
            if (Module.IsInitializing) return;
            await Module.ExecuteScriptAsync(Design.OnDataChanged);
            await NotifyDataChangedAsync();
        }

        static List<Entry> Parse(string? value)
        {
            var list = new List<Entry>();
            if (string.IsNullOrWhiteSpace(value)) return list;
            JsonNode? root;
            try
            {
                root = JsonNode.Parse(value);
            }
            catch (JsonException)
            {
                return list;
            }
            if (root is not JsonArray array) return list;
            foreach (var item in array.OfType<JsonObject>())
            {
                var base64 = GetString(item, "base64");
                list.Add(new Entry
                {
                    Id = base64 == null ? GetString(item, "id") : null,
                    Name = GetString(item, "name") ?? string.Empty,
                    Size = ReadSize(item["size"]) ?? (base64 == null ? null : Base64Length(base64)),
                    ContentType = GetString(item, "contentType"),
                    Base64 = base64,
                    Deleted = base64 == null && item["deleted"] is JsonValue d && d.TryGetValue<bool>(out var deleted) && deleted,
                });
            }
            return list;
        }

        //大きさは数値でも文字 ("1234") でも読む
        static long? ReadSize(JsonNode? node)
        {
            if (node is not JsonValue value) return null;
            if (value.TryGetValue<long>(out var number)) return number;
            if (value.TryGetValue<string>(out var text) && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)) return parsed;
            return null;
        }

        //足すファイルは {name, contentType, base64}、消すファイルは {id, name, size, deleted: true}、そのままのファイルは {id, name, size}
        static string Serialize(IEnumerable<Entry> entries, bool savedOnly)
        {
            var array = new JsonArray();
            foreach (var e in entries)
            {
                var item = new JsonObject();
                if (e.IsAdded && !savedOnly)
                {
                    item["name"] = e.Name;
                    if (e.ContentType != null) item["contentType"] = e.ContentType;
                    item["base64"] = e.Base64;
                }
                else
                {
                    if (e.Id != null) item["id"] = e.Id;
                    item["name"] = e.Name;
                    if (e.Size != null) item["size"] = e.Size.Value;
                    if (e.Deleted) item["deleted"] = true;
                }
                array.Add(item);
            }
            return array.ToJsonString();
        }

        static string? GetString(JsonObject item, string name)
            => item[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

        static long Base64Length(string base64)
            => base64.Length / 4 * 3 - (base64.EndsWith("==", StringComparison.Ordinal) ? 2 : base64.EndsWith('=') ? 1 : 0);

        internal static bool IsJapanese => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";

        string TooLargeMessage(string name)
            => IsJapanese
                ? $"「{name}」は {Design.MaxFileSizeMB} MB を超えています。"
                : $"'{name}' exceeds {Design.MaxFileSizeMB} MB.";
    }
}
