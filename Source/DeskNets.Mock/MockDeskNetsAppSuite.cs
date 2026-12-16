using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DeskNets.Mock
{
    public sealed partial class MockDeskNets
    {
        // ---------------------------------------------------------------- アプリ・権限

        MockApp ResolveApp(Params p)
        {
            var text = p.Required("app_id");
            return ResolveAppForData(text) ?? throw new MockDeskNetsException(MockErrorNo.AppNotFound, $"アプリケーションが見つかりません ({text})。", "app_id");
        }

        static void RequireRunning(MockApp app)
        {
            if (app.AppStatus != "running") throw new MockDeskNetsException(MockErrorNo.AppNotRunning, $"アプリケーションが公開中ではありません ({app.AppStatus})。", "app_id");
        }

        static void RequirePermission(MockUser caller, MockApp app, MockPermission permission)
        {
            if ((caller.GetPermission(app.Id) & permission) != permission)
            {
                var what = permission switch { MockPermission.Write => "変更", MockPermission.Delete => "削除", _ => "参照" };
                throw new MockDeskNetsException(MockErrorNo.NoPermission, $"このアプリケーションのデータの{what}権がありません。", "app_id");
            }
        }

        // ---------------------------------------------------------------- 値 (保存の形)

        static object? EmptyValue(MockField field) => field.Type switch
        {
            MockFieldTypes.Checkbox or MockFieldTypes.Listbox => new List<string>(),
            MockFieldTypes.Users or MockFieldTypes.Groups => new List<long>(),
            MockFieldTypes.Files => new List<MockAttachment>(),
            MockFieldTypes.InputList => new List<StoredRow>(),
            MockFieldTypes.Textbox or MockFieldTypes.Textarea or MockFieldTypes.RichEditor or MockFieldTypes.Radio or MockFieldTypes.Select => string.Empty,
            _ => null,
        };

        /// <summary>保存する値を持つ部品か (システム・参照・自動計算・参照データ一覧は持たない)。</summary>
        static bool HasStoredValue(MockField field) => !field.System && !field.IsRef && field.Type is not (MockFieldTypes.Expression or MockFieldTypes.RelList);

        sealed class CalcResult
        {
            public string Text { get; init; } = string.Empty;
            public decimal? Number { get; init; }
            public string? Error { get; init; }
        }

        int _calcDepth;

        /// <summary>部品の値 (保存の形。参照部品は参照先の値・自動計算は CalcResult・システムの部品は記録の値)。row は表部品の中の部品のとき。</summary>
        object? ValueOf(MockApp app, StoredRecord record, StoredRow? row, MockField field)
        {
            switch (field.Role)
            {
                case MockSystemRole.DataId: return record.Id;
                case MockSystemRole.RowId: return row?.Id;
                case MockSystemRole.CreatedAt: return (DateTime?)record.CreatedAt;
                case MockSystemRole.UpdatedAt: return (DateTime?)record.UpdatedAt;
                case MockSystemRole.CreatedBy: return new List<long> { record.CreatedBy };
                case MockSystemRole.UpdatedBy: return new List<long> { record.UpdatedBy };
            }
            if (field.Reference is { } r)
            {
                if (field.Broken || r.TargetField == null) return null;
                var target = FindReferenced(app, record, r);
                return target == null ? EmptyValue(r.TargetField) : ValueOf(r.TargetApp!, target, null, r.TargetField);
            }
            if (field.Type == MockFieldTypes.Expression) return Calculate(app, record, row, field);
            if (field.Type == MockFieldTypes.RelList) return null;
            var values = row?.Values ?? record.Values;
            return values.TryGetValue(field.Id, out var value) ? value : EmptyValue(field);
        }

        StoredRecord? FindReferenced(MockApp app, StoredRecord record, MockReference r)
        {
            var key = ValText(ValueOf(app, record, null, r.KeyField!));
            if (key.Length == 0) return null;
            return r.TargetApp!.Records.OrderBy(e => e.Id).FirstOrDefault(e => ValText(ValueOf(r.TargetApp, e, null, r.MatchField!)) == key);
        }

        CalcResult Calculate(MockApp app, StoredRecord record, StoredRow? row, MockField field)
        {
            if (_calcDepth > 20) return new CalcResult { Error = "計算の参照が循環しています。" };
            _calcDepth++;
            try
            {
                var result = _expressions[field].Evaluate(
                    f => CalcInput(ValueOf(app, record, f.Parent == null ? null : row, f)),
                    (table, child) => (ValueOf(app, record, null, table) as List<StoredRow> ?? new()).Select(e => CalcInput(ValueOf(app, record, e, child))).ToList());
                if (field.ResultType == "number" || result is decimal)
                {
                    var number = MockExpression.ToNumber(result);
                    return new CalcResult { Text = MockExpression.FormatNumber(number), Number = number };
                }
                var text = MockExpression.ToText(result);
                return new CalcResult { Text = text, Number = decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null };
            }
            catch (DivideByZeroException)
            {
                return new CalcResult { Error = "0 で割っています。" };
            }
            catch (FormatException e)
            {
                return new CalcResult { Error = e.Message };
            }
            finally
            {
                _calcDepth--;
            }
        }

        static object? CalcInput(object? value) => value switch
        {
            null => null,
            decimal d => d,
            long l => (decimal)l,
            int seconds => (decimal)seconds,
            string s => s,
            CalcResult c => c.Error != null ? throw new FormatException(c.Error) : c.Number ?? (object)c.Text,
            _ => ValText(value),
        };

        /// <summary>値の文字 (get_data の val の書式。複数の値はタブ区切り)。</summary>
        static string ValText(object? value) => value switch
        {
            null => string.Empty,
            string s => s,
            decimal d => MockExpression.FormatNumber(d),
            long l => l.ToString(CultureInfo.InvariantCulture),
            int seconds => seconds.ToString(CultureInfo.InvariantCulture),
            DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DateTime dt => dt.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            List<string> list => string.Join('\t', list),
            List<long> list => string.Join('\t', list.Select(e => e.ToString(CultureInfo.InvariantCulture))),
            List<MockAttachment> list => string.Join('\t', list.Select(e => e.Name)),
            CalcResult c => c.Error != null ? string.Empty : c.Text,
            _ => string.Empty,
        };

        static bool IsEmpty(object? value) => value switch
        {
            null => true,
            string s => s.Length == 0,
            System.Collections.ICollection c => c.Count == 0,
            CalcResult c => c.Error != null || c.Text.Length == 0,
            _ => false,
        };

        // ---------------------------------------------------------------- 値 (応答の JSON)

        /// <summary>添付ファイル・アイコンの URL のディレクトリ (末尾の / まで) と拡張子。</summary>
        (string Directory, string Extension, string Origin) UrlBase(MockRequest? request)
        {
            string url;
            if (!string.IsNullOrEmpty(Settings.AccessUrl)) url = Settings.AccessUrl;
            else if (request != null) url = request.Origin + request.Path;
            else url = "http://localhost" + BasePath + "/appsr.cgi";
            var uri = new Uri(url);
            var path = uri.AbsolutePath;
            var slash = path.LastIndexOf('/');
            var file = path[(slash + 1)..];
            var dot = file.LastIndexOf('.');
            var origin = uri.GetLeftPart(UriPartial.Authority);
            return (origin + path[..(slash + 1)], dot < 0 ? ".cgi" : file[dot..], origin);
        }

        sealed class OutputContext
        {
            public MockUser Caller { get; init; } = null!;
            public bool CanWriteRecord { get; init; }
            public bool LoadRelList { get; init; } = true;
            public (string Directory, string Extension, string Origin) Url { get; init; }
        }

        JsonObject RecordJson(MockApp app, StoredRecord record, IEnumerable<MockField> fields, bool includeRevision, OutputContext context)
        {
            var permission = context.Caller.GetPermission(app.Id);
            var o = new JsonObject
            {
                ["\\permissions"] = new JsonObject
                {
                    ["allow_write"] = (permission & MockPermission.Write) != 0 ? "on" : "off",
                    ["allow_delete"] = (permission & MockPermission.Delete) != 0 ? "on" : "off",
                },
            };
            if (includeRevision) o["revision"] = new JsonObject { ["val"] = Id(record.Revision), ["deny_write"] = "on" };
            foreach (var field in fields)
            {
                var key = app.KeyOf(field);
                if (key == null) continue;
                o[key] = FieldJson(app, record, null, field, context);
            }
            return o;
        }

        JsonObject FieldJson(MockApp app, StoredRecord record, StoredRow? row, MockField field, OutputContext context)
        {
            var permission = context.Caller.GetFieldPermission(app.Id, (field.Parent ?? field).Id);
            if (permission == MockFieldPermission.None) return new JsonObject { ["error"] = "unauthorized", ["deny_write"] = "on" };
            if (field.Reference is { } r)
            {
                if (field.Broken || r.TargetField == null) return new JsonObject { ["error"] = "reference_error", ["deny_write"] = "on" };
                if (r.TargetApp!.AppStatus == "maintenance") return new JsonObject { ["error"] = "under_maintenance", ["deny_write"] = "on" };
            }
            if (field.Type == MockFieldTypes.Expression)
            {
                var calc = Calculate(app, record, row, field);
                //自動計算のエラーは公式の仕様の形 ({"val", "hint"})
                if (calc.Error != null) return new JsonObject { ["val"] = string.Empty, ["hint"] = calc.Error };
                return new JsonObject { ["val"] = calc.Text, ["deny_write"] = "on", ["type"] = field.ResultType };
            }
            var o = new JsonObject();
            if (field.Type == MockFieldTypes.RelList) o["val"] = RelListJson(app, record, field, context);
            else
            {
                var (ownerApp, ownerField) = field.Reference is { } rr ? (rr.TargetApp!, rr.TargetField!) : (app, field);
                o["val"] = ValJson(ownerApp, ownerField, ValueOf(app, record, row, field), app, record, context);
            }
            if (!field.IsWritable || !context.CanWriteRecord || permission == MockFieldPermission.Read) o["deny_write"] = "on";
            return o;
        }

        JsonNode ValJson(MockApp ownerApp, MockField ownerField, object? value, MockApp app, StoredRecord record, OutputContext context)
        {
            switch (ownerField.Type)
            {
                case MockFieldTypes.Files:
                    var attachments = new JsonArray();
                    foreach (var a in value as List<MockAttachment> ?? new())
                    {
                        attachments.Add(new JsonObject
                        {
                            ["id"] = Id(a.Id),
                            ["attachdisp"] = a.Name,
                            ["mimetype"] = a.MimeType,
                            ["url"] = $"{context.Url.Directory}appsuite{context.Url.Extension}?action=download_data_file&app_id={ownerApp.Id}&field_id={ownerField.Id}&id={a.Id}",
                            ["size"] = Id(a.Content.LongLength),
                        });
                    }
                    return new JsonObject { ["attach"] = new JsonObject { ["item"] = attachments } };
                case MockFieldTypes.Users:
                case MockFieldTypes.User:
                    var users = new JsonArray();
                    foreach (var id in value as List<long> ?? new())
                    {
                        //公式の仕様の例のとおり "Name" (先頭が大文字)
                        users.Add(new JsonObject { ["id"] = Id(id), ["Name"] = Users.FirstOrDefault(e => e.Id == id)?.Name ?? string.Empty });
                    }
                    return new JsonObject { ["users"] = new JsonObject { ["item"] = users } };
                case MockFieldTypes.Groups:
                    var groups = new JsonArray();
                    foreach (var id in value as List<long> ?? new()) groups.Add(new JsonObject { ["id"] = Id(id), ["Name"] = Groups.FirstOrDefault(e => e.Id == id)?.Name ?? string.Empty });
                    return new JsonObject { ["groups"] = new JsonObject { ["item"] = groups } };
                case MockFieldTypes.InputList:
                    var rows = new JsonArray();
                    foreach (var row in value as List<StoredRow> ?? new())
                    {
                        var r = new JsonObject();
                        foreach (var child in ownerField.Children)
                        {
                            var key = app.KeyOf(child);
                            if (key == null) continue;
                            r[key] = FieldJson(app, record, row, child, context);
                        }
                        rows.Add(r);
                    }
                    return new JsonObject { ["child_records"] = new JsonObject { ["item"] = rows } };
                default:
                    return JsonValue.Create(ValText(value))!;
            }
        }

        JsonNode RelListJson(MockApp app, StoredRecord record, MockField field, OutputContext context)
        {
            var l = field.RelList!;
            var target = l.TargetApp!;
            var rows = new JsonArray();
            //自身が部品識別子・参照先が部品名で取得する設定なら値は設定されない (公式の仕様)。load_rel_list = off も空
            if (context.LoadRelList && !(app.UseFieldAlias && !target.UseFieldAlias))
            {
                var key = ValText(ValueOf(app, record, null, l.KeyField!));
                var targetContext = new OutputContext { Caller = context.Caller, CanWriteRecord = false, Url = context.Url };
                foreach (var t in key.Length == 0 ? new List<StoredRecord>() : target.Records.Where(e => ValText(ValueOf(target, e, null, l.MatchField!)) == key).OrderBy(e => e.Id).ToList())
                {
                    var r = new JsonObject();
                    foreach (var f in l.TargetFields)
                    {
                        //キーは自身のアプリの設定で決まる
                        var k = app.UseFieldAlias ? (f.Alias.Length == 0 ? null : f.Alias) : f.Name;
                        if (k == null) continue;
                        r[k] = FieldJson(target, t, null, f, targetContext);
                    }
                    rows.Add(r);
                }
            }
            return new JsonObject { ["child_records"] = new JsonObject { ["item"] = rows } };
        }

        // ---------------------------------------------------------------- 読み出し (list_data / count_data / get_data)

        List<MockField>? ParseFieldsParam(MockApp app, Params p)
        {
            var text = p.Get("fields");
            if (string.IsNullOrEmpty(text)) return null;
            JsonArray array;
            try
            {
                array = JsonNode.Parse(text) as JsonArray ?? throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "fields は JSON の配列にしてください。", "fields");
            }
            catch (JsonException)
            {
                throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "fields が JSON として読めません。", "fields");
            }
            var result = new List<MockField>();
            var withRevision = false;
            foreach (var item in array)
            {
                if (item is not JsonObject o) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "fields の要素はオブジェクトにしてください。", "fields");
                MockField? field;
                //{"field_name":"revision"} は部品でなく版 (ListData が見る)
                if (AsString(o["field_name"]) == "revision") { withRevision = true; continue; }
                if (AsString(o["field_name"]) is { Length: > 0 } name) field = app.Fields.FirstOrDefault(e => e.Name == name);
                else if (AsString(o["field_alias"]) is { Length: > 0 } alias) field = app.Fields.FirstOrDefault(e => e.Alias == alias);
                else throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "fields の要素には field_name か field_alias が要ります。", "fields");
                if (field == null) throw new MockDeskNetsException(MockErrorNo.FieldNotFound, $"fields の部品が見つかりません ({o.ToJsonString(WriteOptions)})。", "fields");
                if (!result.Contains(field)) result.Add(field);
            }
            //実物 (V9.7) は版も上限に数える
            if (Settings.CloudEdition && result.Count + (withRevision ? 1 : 0) > Settings.CloudMaxFields)
                throw new MockDeskNetsException(MockErrorNo.TooManyFields, $"fields に指定できる部品は {Settings.CloudMaxFields} 件までです。", "fields");
            return result;
        }

        //fields (形は ParseFieldsParam で確かめ済み) に {"field_name":"revision"} があるか
        static bool FieldsHaveRevision(Params p)
            => JsonNode.Parse(p.Get("fields")!) is JsonArray array && array.Any(e => e is JsonObject o && AsString(o["field_name"]) == "revision");

        /// <summary>filter と keyword で絞った記録 (data_id の昇順)。</summary>
        List<StoredRecord> Select(MockApp app, Params p, List<MockField>? fields)
        {
            var predicates = ParseFilter(app, p.Get("filter"));
            IEnumerable<StoredRecord> records = app.Records.OrderBy(e => e.Id);
            foreach (var predicate in predicates) records = records.Where(predicate);
            if (p.Get("keyword") is { Length: > 0 } keyword)
            {
                var terms = keyword.Split(new[] { ' ', '　', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                var targets = KeywordTargets(app, fields);
                var comparison = Settings.IgnoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
                records = records.Where(rec => terms.All(term => targets.Any(f => ValText(ValueOf(app, rec, null, f)).Contains(term, comparison))));
            }
            return records.ToList();
        }

        static readonly IReadOnlySet<string> KeywordTypes = new HashSet<string>
        {
            MockFieldTypes.Textbox, MockFieldTypes.Textarea, MockFieldTypes.RichEditor, MockFieldTypes.Radio, MockFieldTypes.Select,
            MockFieldTypes.Checkbox, MockFieldTypes.Listbox, MockFieldTypes.Expression,
        };

        static List<MockField> KeywordTargets(MockApp app, List<MockField>? fields)
        {
            IEnumerable<MockField> targets = app.KeywordFields.Count > 0
                ? app.KeywordFields.Select(k => app.FindByNameOrAlias(app.Fields, k)).OfType<MockField>()
                : fields ?? (IEnumerable<MockField>)app.Fields;
            return targets.Where(e => KeywordTypes.Contains(e.Type)).ToList();
        }

        MockResponse ListData(Params p, MockUser caller, MockRequest request)
        {
            var app = ResolveApp(p);
            RequireRunning(app);
            RequirePermission(caller, app, MockPermission.Read);
            var selected = ParseFieldsParam(app, p);
            var records = Select(app, p, selected);
            records = Sort(app, records, p);
            var offset = p.NonNegative("offset") ?? 0;
            var limit = Math.Min(p.NonNegative("limit") ?? 5000, 5000);
            var page = records.Skip((int)Math.Min(offset, int.MaxValue)).Take((int)limit).ToList();

            List<MockField> output;
            bool includeRevision;
            var omitted = Settings.ListOmittedTypes;
            if (selected == null)
            {
                //省略したときは前の部品から順に最大 50 件 (revision を含む・\permissions は含まない)
                output = app.Fields.Where(e => app.KeyOf(e) != null && !omitted.Contains(e.Type)).Take(Math.Max(0, Settings.DefaultListFieldCount - 1)).ToList();
                includeRevision = true;
            }
            else
            {
                output = selected.Where(e => !omitted.Contains(e.Type)).ToList();
                includeRevision = Settings.ListRevisionWithFields || FieldsHaveRevision(p);
            }
            var context = new OutputContext { Caller = caller, CanWriteRecord = (caller.GetPermission(app.Id) & MockPermission.Write) != 0, LoadRelList = true, Url = UrlBase(request) };
            var items = new JsonArray();
            foreach (var record in page) items.Add(RecordJson(app, record, output, includeRevision, context));
            return Ok(new JsonObject { ["list"] = new JsonObject { ["item"] = items } });
        }

        MockResponse CountData(Params p, MockUser caller)
        {
            var app = ResolveApp(p);
            RequireRunning(app);
            RequirePermission(caller, app, MockPermission.Read);
            var selected = ParseFieldsParam(app, p);
            return Ok(new JsonObject { ["allcnt"] = Id(Select(app, p, selected).Count) });
        }

        MockResponse GetData(Params p, MockUser caller, MockRequest request)
        {
            var app = ResolveApp(p);
            RequireRunning(app);
            RequirePermission(caller, app, MockPermission.Read);
            var record = FindRecord(app, p.Required("data_id"));
            var load = p.Get("load_rel_list");
            if (!string.IsNullOrEmpty(load) && load is not ("on" or "off")) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "load_rel_list は on か off にしてください。", "load_rel_list");
            var context = new OutputContext { Caller = caller, CanWriteRecord = (caller.GetPermission(app.Id) & MockPermission.Write) != 0, LoadRelList = load != "off", Url = UrlBase(request) };
            return Ok(new JsonObject { ["record"] = RecordJson(app, record, app.Fields, true, context) });
        }

        static StoredRecord FindRecord(MockApp app, string dataId)
        {
            if (!long.TryParse(dataId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "data_id は整数にしてください。", "data_id");
            return app.Records.FirstOrDefault(e => e.Id == id) ?? throw new MockDeskNetsException(MockErrorNo.DataNotFound, $"データが見つかりません (data_id {id})。", "data_id");
        }

        static readonly IReadOnlySet<string> SortableTypes = new HashSet<string>
        {
            MockFieldTypes.Textbox, MockFieldTypes.Radio, MockFieldTypes.Select, MockFieldTypes.Number, MockFieldTypes.Date, MockFieldTypes.Time,
            MockFieldTypes.DateTime, MockFieldTypes.Id, MockFieldTypes.Expression,
        };

        List<StoredRecord> Sort(MockApp app, List<StoredRecord> records, Params p)
        {
            var order = p.Get("sort_order");
            if (!string.IsNullOrEmpty(order) && order is not ("asc" or "desc")) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "sort_order は asc か desc にしてください。", "sort_order");
            var text = p.Get("sort_field_id");
            //並びの指定が無ければデータ ID の昇順 (モックが決めた動き)
            if (string.IsNullOrEmpty(text)) return records;
            if (!long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var fieldId)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "sort_field_id は部品の ID にしてください。", "sort_field_id");
            var field = app.Fields.FirstOrDefault(e => e.Id == fieldId) ?? throw new MockDeskNetsException(MockErrorNo.FieldNotFound, $"sort_field_id の部品が見つかりません ({fieldId})。", "sort_field_id");
            if (!SortableTypes.Contains(field.Type) || field.Broken) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"この種類の部品では並べ替えられません ({field.Type})。", "sort_field_id");
            var descending = order == "desc";
            var emptyFirst = Settings.EmptyFirstInAscending;
            var keyed = records.Select(e => (Record: e, Key: SortKey(ValueOf(app, e, null, field)))).ToList();
            keyed.Sort((a, b) =>
            {
                int c;
                if (a.Key == null && b.Key == null) c = 0;
                else if (a.Key == null || b.Key == null)
                {
                    //空の位置は昇順で決め、降順では下の反転で逆になる (EmptyFirstInAscending = 昇順で先・降順で後)
                    c = (a.Key == null ? -1 : 1) * (emptyFirst ? 1 : -1);
                }
                else c = a.Key.CompareTo(b.Key);
                if (descending) c = -c;
                //同じ値はデータ ID の昇順 (モックが決めた動き)
                return c != 0 ? c : a.Record.Id.CompareTo(b.Record.Id);
            });
            return keyed.Select(e => e.Record).ToList();
        }

        IComparable? SortKey(object? value) => value switch
        {
            null => null,
            string s => s.Length == 0 ? null : new OrdinalKey(s, Settings.IgnoreCase),
            decimal d => d,
            long l => (decimal)l,
            int seconds => (decimal)seconds,
            DateOnly date => date,
            DateTime dt => dt,
            CalcResult c => c.Error != null || c.Text.Length == 0 ? null : c.Number.HasValue ? c.Number.Value : new OrdinalKey(c.Text, Settings.IgnoreCase),
            _ => null,
        };

        sealed record OrdinalKey(string Text, bool IgnoreCase) : IComparable
        {
            public int CompareTo(object? obj) => obj is OrdinalKey o ? (IgnoreCase ? string.CompareOrdinal(Text.ToUpperInvariant(), o.Text.ToUpperInvariant()) : string.CompareOrdinal(Text, o.Text)) : 1;
        }

        // ---------------------------------------------------------------- 書き込み (insert_data / update_data / delete_data)

        //{{部品}}・{{部品}}.del_attachment_id・{{表部品}}行.{{部品}}・{{表部品}}行.{{部品}}.del_attachment_id
        static readonly Regex ParamName = new(@"^\{\{(?<k>.+?)\}\}(?:(?<row>\d+)\.\{\{(?<k2>.+?)\}\})?(?<del>\.del_attachment_id)?$", RegexOptions.CultureInvariant);


        sealed class RowInput
        {
            public long? Id { get; set; }
            public Dictionary<MockField, object?> Values { get; } = new(ReferenceEqualityComparer.Instance);
        }

        sealed class WriteSet
        {
            public string? Revision { get; set; }
            public Dictionary<MockField, (object? Value, string Param)> Values { get; } = new(ReferenceEqualityComparer.Instance);
            public Dictionary<MockField, List<RowInput>> Rows { get; } = new(ReferenceEqualityComparer.Instance);
            public List<(MockField Field, MockRequestFile File)> Files { get; } = new();
            public List<(MockField Field, long Id, string Param)> Deletes { get; } = new();
            public List<(MockField Table, int Row, MockField Field, MockRequestFile File, string Param)> RowFiles { get; } = new();
            public List<(MockField Table, int Row, MockField Field, long Id, string Param)> RowDeletes { get; } = new();
        }

        WriteSet ParseWrite(MockApp app, MockRequest request, MockUser caller)
        {
            var set = new WriteSet();
            MockField Top(string key, string param)
            {
                var field = app.FindByKey(key) ?? throw new MockDeskNetsException(MockErrorNo.FieldNotFound, $"部品が見つかりません ({param})。", param);
                CheckWritable(app, field, caller, param);
                return field;
            }
            MockField Child(MockField table, string key, string param)
            {
                if (table.Type != MockFieldTypes.InputList) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"表部品ではありません ({param})。", param);
                var field = table.Children.FirstOrDefault(e => app.KeyOf(e) == key) ?? throw new MockDeskNetsException(MockErrorNo.FieldNotFound, $"表部品の中の部品が見つかりません ({param})。", param);
                if (field.Type != MockFieldTypes.Files) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"添付ファイルの部品ではありません ({param})。", param);
                return field;
            }

            foreach (var (name, value) in request.Parameters)
            {
                var m = ParamName.Match(name);
                if (!m.Success) continue;
                var key = m.Groups["k"].Value;
                if (key == "revision" && !m.Groups["row"].Success && !m.Groups["del"].Success)
                {
                    set.Revision = value;
                    continue;
                }
                var field = Top(key, name);
                if (m.Groups["row"].Success)
                {
                    var child = Child(field, m.Groups["k2"].Value, name);
                    if (!m.Groups["del"].Success) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"表部品の行の添付ファイルはファイルで送ってください ({name})。", name);
                    set.RowDeletes.Add((field, int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture), child, AttachmentId(value, name), name));
                    continue;
                }
                if (m.Groups["del"].Success)
                {
                    if (field.Type != MockFieldTypes.Files) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"添付ファイルの部品ではありません ({name})。", name);
                    set.Deletes.Add((field, AttachmentId(value, name), name));
                    continue;
                }
                if (field.Type == MockFieldTypes.Files) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"添付ファイルは multipart のファイルで送ってください ({name})。", name);
                if (set.Values.ContainsKey(field)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"同じ部品に値が 2 つあります ({name})。", name);
                if (field.Type == MockFieldTypes.InputList)
                {
                    set.Rows[field] = ParseRows(app, field, value, name, caller);
                    set.Values[field] = (null, name);
                }
                else set.Values[field] = (ParseApiValue(field, value, name), name);
            }
            foreach (var file in request.Files)
            {
                var m = ParamName.Match(file.Name);
                if (!m.Success || m.Groups["del"].Success) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"ファイルのパラメーター名が読めません ({file.Name})。", file.Name);
                var field = Top(m.Groups["k"].Value, file.Name);
                if (m.Groups["row"].Success)
                {
                    set.RowFiles.Add((field, int.Parse(m.Groups["row"].Value, CultureInfo.InvariantCulture), Child(field, m.Groups["k2"].Value, file.Name), file, file.Name));
                    continue;
                }
                if (field.Type != MockFieldTypes.Files) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"添付ファイルの部品ではありません ({file.Name})。", file.Name);
                set.Files.Add((field, file));
            }
            return set;
        }

        static long AttachmentId(string value, string param)
            => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"添付ファイルシステム ID は整数にしてください ({param})。", param);

        static void CheckWritable(MockApp app, MockField field, MockUser caller, string param)
        {
            if (!field.IsWritable) throw new MockDeskNetsException(MockErrorNo.FieldNotWritable, $"この部品の値は変更できません ({param})。", param);
            if (caller.GetFieldPermission(app.Id, field.Id) != null) throw new MockDeskNetsException(MockErrorNo.FieldNotWritable, $"この部品の変更権がありません ({param})。", param);
        }

        List<RowInput> ParseRows(MockApp app, MockField table, string text, string param, MockUser caller)
        {
            JsonArray array;
            try
            {
                array = JsonNode.Parse(text) as JsonArray ?? throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"表部品の値は JSON のオブジェクトの配列にしてください ({param})。", param);
            }
            catch (JsonException)
            {
                throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"表部品の値が JSON として読めません ({param})。", param);
            }
            var rowIdKey = app.KeyOf(table.Children.First(e => e.Role == MockSystemRole.RowId));
            var rows = new List<RowInput>();
            foreach (var item in array)
            {
                if (item is not JsonObject o) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"表部品の行はオブジェクトにしてください ({param})。", param);
                var row = new RowInput();
                foreach (var (key, node) in o)
                {
                    var valueText = node switch
                    {
                        null => string.Empty,
                        JsonValue v when v.TryGetValue<string>(out var s) => s,
                        JsonValue v when v.GetValueKind() is JsonValueKind.Number => v.ToJsonString(),
                        _ => throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"表部品の値は文字か数値にしてください ({param} の {key})。", param),
                    };
                    if (rowIdKey != null && key == rowIdKey)
                    {
                        if (!long.TryParse(valueText, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"{key} は整数にしてください ({param})。", param);
                        row.Id = id;
                        continue;
                    }
                    var child = table.Children.FirstOrDefault(e => app.KeyOf(e) == key && e.Role == MockSystemRole.None)
                        ?? throw new MockDeskNetsException(MockErrorNo.FieldNotFound, $"表部品の中の部品が見つかりません ({param} の {key})。", param);
                    if (!child.IsWritable || child.Type == MockFieldTypes.Files) throw new MockDeskNetsException(MockErrorNo.FieldNotWritable, $"表部品の中のこの部品の値は送れません ({param} の {key})。", param);
                    row.Values[child] = ParseApiValue(child, valueText, param);
                }
                rows.Add(row);
            }
            return rows;
        }

        static readonly Regex DateFormat = new(@"^\d{4}-\d{2}-\d{2}$", RegexOptions.CultureInvariant);

        /// <summary>API で送られた値 (文字) を保存の形にする (公式の仕様の「部品ごとの値」の書式)。</summary>
        object? ParseApiValue(MockField field, string text, string param)
        {
            MockDeskNetsException Invalid(string message) => new(MockErrorNo.InvalidValue, $"{message} ({param})", param);
            switch (field.Type)
            {
                case MockFieldTypes.Textbox:
                case MockFieldTypes.Textarea:
                case MockFieldTypes.RichEditor:
                    return text;
                case MockFieldTypes.Radio:
                case MockFieldTypes.Select:
                    if (text.Length > 0 && !field.Options.Contains(text) && !(field.AllowOther && field.Type == MockFieldTypes.Radio)) throw Invalid($"選択肢にない値です: {text}");
                    return text;
                case MockFieldTypes.Checkbox:
                case MockFieldTypes.Listbox:
                    var values = text.Length == 0 ? new List<string>() : text.Split('\t').ToList();
                    foreach (var v in values)
                    {
                        if (!field.Options.Contains(v) && !(field.AllowOther && field.Type == MockFieldTypes.Checkbox)) throw Invalid($"選択肢にない値です: {v}");
                    }
                    return values.Distinct().ToList();
                case MockFieldTypes.Number:
                    if (text.Length == 0) return null;
                    return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : throw Invalid("数値ではありません");
                case MockFieldTypes.Date:
                    if (text.Length == 0) return null;
                    return DateFormat.IsMatch(text) && DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : throw Invalid("日付は yyyy-MM-dd にしてください");
                case MockFieldTypes.Time:
                    if (text.Length == 0) return null;
                    return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds < 86400 ? seconds : throw Invalid("時刻は 00:00:00 からの秒数 (0〜86399) にしてください");
                case MockFieldTypes.DateTime:
                    if (text.Length == 0) return null;
                    return System.DateTime.TryParseExact(text, "yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt) ? dt : throw Invalid("日時は yyyy-MM-ddTHH:mm にしてください");
                case MockFieldTypes.Users:
                case MockFieldTypes.Groups:
                    var ids = new List<long>();
                    foreach (var part in text.Length == 0 ? Array.Empty<string>() : text.Split('\t'))
                    {
                        if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) throw Invalid($"ID は整数にしてください: {part}");
                        var exists = field.Type == MockFieldTypes.Users ? Users.Any(e => e.Id == id) : Groups.Any(e => e.Id == id);
                        if (!exists) throw Invalid($"{(field.Type == MockFieldTypes.Users ? "ユーザー" : "組織")} {id} がありません");
                        if (!ids.Contains(id)) ids.Add(id);
                    }
                    return ids;
                default:
                    throw new MockDeskNetsException(MockErrorNo.FieldNotWritable, $"この部品の値は変更できません ({param})。", param);
            }
        }

        static readonly Dictionary<string, string> MimeTypes = new(StringComparer.OrdinalIgnoreCase)
        {
            [".txt"] = "text/plain", [".csv"] = "text/csv", [".pdf"] = "application/pdf", [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg",
            [".gif"] = "image/gif", [".zip"] = "application/zip", [".xlsx"] = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            [".docx"] = "application/vnd.openxmlformats-officedocument.wordprocessingml.document", [".json"] = "application/json",
        };

        MockAttachment NewAttachment(string name, string? contentType, byte[] content)
        {
            var mime = string.IsNullOrEmpty(contentType) ? MimeTypes.GetValueOrDefault(Path.GetExtension(name), "application/octet-stream") : contentType;
            return new MockAttachment { Id = _nextAttachmentId++, Name = name, MimeType = mime, Content = content };
        }

        /// <summary>書き込みを記録 (コピー) に当てる。insert なら表部品の行に data_id は書けない。</summary>
        void ApplyWrite(MockApp app, StoredRecord record, WriteSet set, bool insert)
        {
            foreach (var (field, (value, _)) in set.Values)
            {
                if (field.Type != MockFieldTypes.InputList) record.Values[field.Id] = value;
            }
            foreach (var (table, inputs) in set.Rows)
            {
                var param = set.Values[table].Param;
                var existing = record.Values.TryGetValue(table.Id, out var v) && v is List<StoredRow> list ? list : new List<StoredRow>();
                var rows = new List<StoredRow>();
                foreach (var input in inputs)
                {
                    StoredRow row;
                    if (input.Id != null)
                    {
                        if (insert) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"追加するデータの表部品の行に行のデータ ID は書けません ({param})。", param);
                        var found = existing.FirstOrDefault(e => e.Id == input.Id) ?? throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"表部品に行のデータ ID {input.Id} の行がありません ({param})。", param);
                        if (rows.Any(e => e.Id == found.Id)) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"表部品の行のデータ ID {input.Id} が重なっています ({param})。", param);
                        row = found.Clone();
                    }
                    else
                    {
                        row = new StoredRow { Id = _nextRowId++ };
                        foreach (var child in table.Children.Where(HasStoredValue)) row.Values[child.Id] = EmptyValue(child);
                    }
                    foreach (var (child, value) in input.Values) row.Values[child.Id] = value;
                    foreach (var child in table.Children.Where(e => e.Required && input.Values.ContainsKey(e) || e.Required && input.Id == null))
                    {
                        if (IsEmpty(row.Values.GetValueOrDefault(child.Id))) throw new MockDeskNetsException(MockErrorNo.RequiredValue, $"表部品の {child.Name} は必須です ({param})。", param);
                    }
                    rows.Add(row);
                }
                record.Values[table.Id] = rows;
            }
            foreach (var (field, file) in set.Files) ((List<MockAttachment>)record.Values[field.Id]!).Add(NewAttachment(file.FileName, file.ContentType, file.Content));
            foreach (var (field, id, param) in set.Deletes)
            {
                if (insert) continue;
                var list = (List<MockAttachment>)record.Values[field.Id]!;
                if (list.RemoveAll(e => e.Id == id) == 0) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"この部品に添付ファイル {id} はありません ({param})。", param);
            }
            foreach (var (table, index, field, id, param) in set.RowDeletes)
            {
                if (insert) continue;
                if (RowFilesOf(table, index, field, param).RemoveAll(e => e.Id == id) == 0) throw new MockDeskNetsException(MockErrorNo.InvalidValue, $"この行の部品に添付ファイル {id} はありません ({param})。", param);
            }
            foreach (var (table, index, field, file, param) in set.RowFiles) RowFilesOf(table, index, field, param).Add(NewAttachment(file.FileName, file.ContentType, file.Content));

            List<MockAttachment> RowFilesOf(MockField table, int index, MockField field, string param)
            {
                //表部品の行の添付ファイルは表部品自体のパラメーターと一緒に渡す (公式の仕様)。行は送った配列の位置 (0 開始)
                if (!set.Rows.ContainsKey(table)) throw new MockDeskNetsException(MockErrorNo.MissingParameter, $"表部品の行の添付ファイルには表部品自体のパラメーターが要ります ({param})。", "{{" + app.KeyOf(table) + "}}");
                var rows = (List<StoredRow>)record.Values[table.Id]!;
                if (index >= rows.Count) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, $"表部品に {index} 行目がありません ({param})。", param);
                if (rows[index].Values.GetValueOrDefault(field.Id) is not List<MockAttachment> files) rows[index].Values[field.Id] = files = new List<MockAttachment>();
                return files;
            }
        }

        static void CheckRequired(MockApp app, StoredRecord record, WriteSet set, bool insert)
        {
            foreach (var field in app.Fields.Where(e => e.Required && HasStoredValue(e)))
            {
                if (!insert && !set.Values.ContainsKey(field)) continue;
                if (IsEmpty(record.Values.GetValueOrDefault(field.Id)))
                {
                    var param = "{{" + app.KeyOf(field) + "}}";
                    throw new MockDeskNetsException(MockErrorNo.RequiredValue, $"{field.Name} は必須です。", param);
                }
            }
        }

        StoredRecord NewRecord(MockApp app, long? id, long userId)
        {
            var record = new StoredRecord { Id = id ?? app.NextDataId, CreatedAt = Now, UpdatedAt = Now, CreatedBy = userId, UpdatedBy = userId };
            foreach (var field in app.Fields.Where(HasStoredValue)) record.Values[field.Id] = EmptyValue(field);
            return record;
        }

        MockResponse InsertData(Params p, MockRequest request, MockUser caller)
        {
            var app = ResolveApp(p);
            RequireRunning(app);
            RequirePermission(caller, app, MockPermission.Write);
            var set = ParseWrite(app, request, caller);
            var record = NewRecord(app, null, caller.Id);
            ApplyWrite(app, record, set, true);
            CheckRequired(app, record, set, true);
            app.Records.Add(record);
            app.NextDataId = record.Id + 1;
            return Ok(new JsonObject { ["ID"] = Id(record.Id) });
        }

        MockResponse UpdateData(Params p, MockRequest request, MockUser caller)
        {
            var app = ResolveApp(p);
            RequireRunning(app);
            RequirePermission(caller, app, MockPermission.Write);
            var record = FindRecord(app, p.Required("data_id"));
            var set = ParseWrite(app, request, caller);
            if (string.IsNullOrEmpty(set.Revision)) throw new MockDeskNetsException(MockErrorNo.MissingParameter, "{{revision}} を指定してください。", "{{revision}}");
            if (!long.TryParse(set.Revision, NumberStyles.None, CultureInfo.InvariantCulture, out var revision)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "{{revision}} は整数にしてください。", "{{revision}}");
            //0 は版を確かめない (公式の仕様)
            if (revision != 0 && revision != record.Revision) throw new MockDeskNetsException(MockErrorNo.RevisionMismatch, "他のユーザーによってデータが変更されています。", "{{revision}}");
            var copy = record.Clone();
            ApplyWrite(app, copy, set, false);
            CheckRequired(app, copy, set, false);
            copy.Revision = record.Revision + 1;
            copy.UpdatedAt = Now;
            copy.UpdatedBy = caller.Id;
            app.Records[app.Records.IndexOf(record)] = copy;
            return Ok(new JsonObject { ["ID"] = Id(copy.Id) });
        }

        MockResponse DeleteData(Params p, MockUser caller)
        {
            var app = ResolveApp(p);
            RequireRunning(app);
            RequirePermission(caller, app, MockPermission.Delete);
            var ids = new List<long>();
            foreach (var value in p.GetAll("data_id"))
            {
                foreach (var part in value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
                {
                    if (!long.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "data_id は整数 (カンマ区切りで複数) にしてください。", "data_id");
                    ids.Add(id);
                }
            }
            if (ids.Count == 0) throw new MockDeskNetsException(MockErrorNo.MissingParameter, "data_id を指定してください。", "data_id");
            //無い ID は数えないだけ (エラーにしない)
            var count = app.Records.RemoveAll(e => ids.Contains(e.Id));
            return Ok(new JsonObject { ["delete_count"] = Id(count) });
        }

        // ---------------------------------------------------------------- ラベル・アプリの一覧・アプリの詳細・ダウンロード

        MockResponse ListAppLabels()
        {
            var items = new JsonArray();
            foreach (var l in Labels.OrderBy(e => e.Id))
            {
                items.Add(new JsonObject { ["id"] = Id(l.Id), ["name"] = l.Name, ["color"] = l.Color, ["parent_id"] = l.ParentId == null ? string.Empty : Id(l.ParentId.Value) });
            }
            return Ok(new JsonObject { ["list"] = new JsonObject { ["item"] = items } });
        }

        MockResponse ListApps(Params p, MockUser caller, MockRequest request)
        {
            IEnumerable<MockApp> apps = _apps.Where(e => (caller.GetPermission(e.Id) & MockPermission.Read) != 0);
            var label = p.Get("label_id");
            switch (label)
            {
                case null or "" or "all":
                    break;
                case "self":
                    apps = apps.Where(e => e.OwnerId == caller.Id);
                    break;
                case "favorite":
                    apps = apps.Where(e => caller.Favorites.Contains(e.Id));
                    break;
                default:
                    if (!long.TryParse(label, NumberStyles.None, CultureInfo.InvariantCulture, out var labelId)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "label_id はラベル ID か all / self / favorite にしてください。", "label_id");
                    apps = apps.Where(e => e.Labels.Contains(labelId));
                    break;
            }
            if (p.Get("keyword") is { Length: > 0 } keyword) apps = apps.Where(e => e.Name.Contains(keyword, StringComparison.Ordinal) || OverviewText(e).Contains(keyword, StringComparison.Ordinal));
            var url = UrlBase(request);
            var items = new JsonArray();
            foreach (var app in Page(apps.ToList(), p, 5000))
            {
                var item = new JsonObject { ["id"] = Id(app.Id), ["name"] = app.Name, ["app_status"] = app.AppStatus, ["overview_text"] = OverviewText(app) };
                AddIcons(item, url.Origin);
                items.Add(item);
            }
            return Ok(new JsonObject { ["list"] = new JsonObject { ["item"] = items } });
        }

        static string OverviewText(MockApp app)
        {
            var text = System.Net.WebUtility.HtmlDecode(Regex.Replace(app.Overview, "<[^>]*>", string.Empty));
            return text.Length > 256 ? text[..256] : text;
        }

        static void AddIcons(JsonObject item, string origin)
        {
            item["portal_icon"] = origin + "/dneores/dneo/images/cdb/app/menu_icon/app_icon_001.png";
            item["pallet_menu_icon"] = origin + "/dneores/dneo/images/cdb/app/menu_pallet/pmenu_icon_001.png";
        }

        MockResponse GetAppApi(Params p, MockUser caller, MockRequest request)
        {
            var app = ResolveApp(p);
            RequirePermission(caller, app, MockPermission.Read);
            var item = new JsonObject { ["id"] = Id(app.Id), ["name"] = app.Name, ["app_status"] = app.AppStatus, ["overview"] = app.Overview };
            AddIcons(item, UrlBase(request).Origin);
            var fields = new JsonArray();
            foreach (var f in app.Fields) fields.Add(FieldDefinitionJson(f));
            item["fields"] = new JsonObject { ["item"] = fields };
            return Ok(item);
        }

        static JsonObject FieldDefinitionJson(MockField f)
        {
            var type = f.EffectiveType;
            var o = new JsonObject
            {
                ["id"] = Id(f.Id),
                ["name"] = f.Name,
                ["field_alias"] = f.Alias,
                ["is_ref"] = f.IsRef ? "on" : "off",
                ["readonly"] = f.ReadOnly ? "on" : "off",
                //参照部品は参照先の部品がシステムの部品か
                ["system"] = (f.Reference?.TargetField?.System ?? f.System) ? "on" : "off",
                ["type"] = type,
            };
            if (MockFieldTypes.HasOptions(type)) o["options"] = string.Join('\t', f.Options);
            if (MockFieldTypes.HasAllowOther(type)) o["allow_other"] = f.AllowOther ? "on" : "off";
            if (MockFieldTypes.HasTimeUnit(type)) o["time_unit"] = Id(f.TimeUnit);
            if (type == MockFieldTypes.InputList)
            {
                var children = new JsonArray();
                foreach (var c in f.Children) children.Add(FieldDefinitionJson(c));
                o["child"] = new JsonObject { ["list"] = new JsonObject { ["item"] = children } };
            }
            if (type == MockFieldTypes.RelList)
            {
                var children = new JsonArray();
                foreach (var c in f.RelList!.TargetFields) children.Add(FieldDefinitionJson(c));
                o["child"] = new JsonObject { ["list"] = new JsonObject { ["item"] = children } };
            }
            return o;
        }

        MockResponse DownloadDataFile(Params p, MockUser caller)
        {
            var app = ResolveApp(p);
            RequirePermission(caller, app, MockPermission.Read);
            var fieldText = p.Required("field_id");
            var idText = p.Required("id");
            if (!long.TryParse(fieldText, NumberStyles.None, CultureInfo.InvariantCulture, out var fieldId)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "field_id は整数にしてください。", "field_id");
            if (!long.TryParse(idText, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) throw new MockDeskNetsException(MockErrorNo.InvalidParameter, "id は整数にしてください。", "id");
            var field = app.FindField(fieldId);
            if (field == null || field.Type != MockFieldTypes.Files || field.IsRef) throw new MockDeskNetsException(MockErrorNo.FieldNotFound, "添付ファイルの部品が見つかりません。", "field_id");
            if (caller.GetFieldPermission(app.Id, (field.Parent ?? field).Id) == MockFieldPermission.None) throw new MockDeskNetsException(MockErrorNo.NoFieldPermission, "この部品の参照権がありません。", "field_id");
            var attachment = app.Records.SelectMany(r => field.Parent == null
                    ? (r.Values.GetValueOrDefault(field.Id) as List<MockAttachment> ?? new())
                    : (r.Values.GetValueOrDefault(field.Parent.Id) as List<StoredRow> ?? new()).SelectMany(row => row.Values.GetValueOrDefault(field.Id) as List<MockAttachment> ?? new()))
                .FirstOrDefault(e => e.Id == id)
                ?? throw new MockDeskNetsException(MockErrorNo.AttachmentNotFound, "添付ファイルが見つかりません。", "id");
            var response = new MockResponse { Status = 200, BinaryBody = attachment.Content, ContentType = attachment.MimeType };
            response.Headers["Content-Disposition"] = $"attachment; filename*=UTF-8''{Uri.EscapeDataString(attachment.Name)}";
            return response;
        }

        // ---------------------------------------------------------------- データのファイル・テスト用の口: データ

        static readonly MockUser Administrator = new() { Id = 0, Name = "(モック)" };

        /// <summary>データのファイルの形 (部品名か部品識別子 → 値) の 1 件を足す。</summary>
        StoredRecord AddRecordCore(MockApp app, JsonObject o, long? userId)
        {
            long? id = null;
            long? revision = null;
            DateTime? createdAt = null, updatedAt = null;
            long? createdBy = null, updatedBy = null;
            var values = new List<(MockField Field, JsonNode? Node, string Key)>();
            foreach (var (key, node) in o)
            {
                switch (key)
                {
                    case "$id": id = AsLong(node) ?? throw new FormatException("$id は整数にしてください。"); continue;
                    case "$revision": revision = AsLong(node) ?? throw new FormatException("$revision は整数にしてください。"); continue;
                    case "$createdAt": createdAt = DataDateTime(node, key); continue;
                    case "$updatedAt": updatedAt = DataDateTime(node, key); continue;
                    case "$createdBy": createdBy = AsLong(node) ?? throw new FormatException("$createdBy はユーザーの ID にしてください。"); continue;
                    case "$updatedBy": updatedBy = AsLong(node) ?? throw new FormatException("$updatedBy はユーザーの ID にしてください。"); continue;
                }
                var field = app.FindByNameOrAlias(app.Fields, key) ?? throw new FormatException($"部品 '{key}' がありません。");
                if (!HasStoredValue(field)) throw new FormatException($"部品 '{key}' は値を持てません (システム・参照・自動計算・参照データ一覧)。");
                values.Add((field, node, key));
            }
            if (id != null && (id < 1 || app.Records.Any(e => e.Id == id))) throw new FormatException($"$id {id} は使えません (1 以上・重ならない値)。");
            var user = userId ?? Users.FirstOrDefault()?.Id ?? 0;
            var record = NewRecord(app, id, createdBy ?? user);
            record.Revision = revision ?? 1;
            record.CreatedAt = createdAt ?? Now;
            record.UpdatedAt = updatedAt ?? record.CreatedAt;
            record.UpdatedBy = updatedBy ?? record.CreatedBy;
            foreach (var (field, node, key) in values) record.Values[field.Id] = ParseDataValue(app, field, node, key);
            app.Records.Add(record);
            app.NextDataId = Math.Max(app.NextDataId, record.Id + 1);
            return record;
        }

        static DateTime DataDateTime(JsonNode? node, string key)
        {
            var text = AsString(node) ?? throw new FormatException($"{key} は日時の文字にしてください。");
            return System.DateTime.TryParseExact(text, new[] { "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd'T'HH:mm" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)
                ? dt : throw new FormatException($"{key} は yyyy-MM-ddTHH:mm[:ss] にしてください。");
        }

        /// <summary>データのファイルの値 (JSON) を保存の形にする。API の書式に加えて、配列・数値・"HH:mm"・秒つきの日時も受ける。</summary>
        object? ParseDataValue(MockApp app, MockField field, JsonNode? node, string key)
        {
            object? Api(string text)
            {
                try
                {
                    return ParseApiValue(field, text, key);
                }
                catch (MockDeskNetsException e)
                {
                    throw new FormatException(e.Message);
                }
            }
            if (node == null) return EmptyValue(field);
            switch (field.Type)
            {
                case MockFieldTypes.Checkbox:
                case MockFieldTypes.Listbox:
                case MockFieldTypes.Users:
                case MockFieldTypes.Groups:
                    if (node is JsonArray array) return Api(string.Join('\t', array.Select(e => e is JsonValue v ? (AsString(v) ?? v.ToJsonString()) : throw new FormatException($"{key} の要素は文字か数値にしてください。"))));
                    break;
                case MockFieldTypes.Time:
                    if (AsString(node) is { } t && TimeOnly.TryParseExact(t, new[] { "HH:mm", "HH:mm:ss" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
                        return (int)time.ToTimeSpan().TotalSeconds;
                    break;
                case MockFieldTypes.DateTime:
                    if (AsString(node) is { } s && s.Length > 0) return DataDateTime(node, key);
                    break;
                case MockFieldTypes.Files:
                    var files = new List<MockAttachment>();
                    foreach (var (item, i) in Items(node, key))
                    {
                        var f = Obj(item, $"{key}[{i}]");
                        Known(f, $"{key}[{i}]", "name", "mimetype", "text", "base64");
                        var content = AsString(f["base64"]) is { } b64 ? Convert.FromBase64String(b64) : Encoding.UTF8.GetBytes(AsString(f["text"]) ?? string.Empty);
                        files.Add(NewAttachment(Str(f, "name", $"{key}[{i}]"), AsString(f["mimetype"]), content));
                    }
                    return files;
                case MockFieldTypes.InputList:
                    var rows = new List<StoredRow>();
                    foreach (var (item, i) in Items(node, key))
                    {
                        var r = Obj(item, $"{key}[{i}]");
                        var row = new StoredRow();
                        foreach (var child in field.Children.Where(HasStoredValue)) row.Values[child.Id] = EmptyValue(child);
                        foreach (var (k, v) in r)
                        {
                            if (k == "$id")
                            {
                                row.Id = AsLong(v) ?? throw new FormatException($"{key}[{i}].$id は整数にしてください。");
                                continue;
                            }
                            var child = app.FindByNameOrAlias(field.Children, k) ?? throw new FormatException($"{key}[{i}]: 表部品の中に部品 '{k}' がありません。");
                            if (!HasStoredValue(child)) throw new FormatException($"{key}[{i}]: 部品 '{k}' は値を持てません。");
                            row.Values[child.Id] = ParseDataValue(app, child, v, $"{key}[{i}].{k}");
                        }
                        if (row.Id == 0) row.Id = _nextRowId++;
                        else _nextRowId = Math.Max(_nextRowId, row.Id + 1);
                        rows.Add(row);
                    }
                    return rows;
            }
            if (node is JsonValue value)
            {
                if (AsString(value) is { } text) return Api(text);
                if (value.GetValueKind() == JsonValueKind.Number) return Api(value.ToJsonString());
            }
            throw new FormatException($"{key} の値の形が {field.Type} に合いません。");
        }

        /// <summary>
        /// データを足す (権限・必須は見ない)。record は mock-data.json の records の 1 件と同じ形 (部品名か部品識別子 → 値。"$id" などの指定も可)。
        /// 登録者は userId (省略すると最初の利用者)。戻り値はデータ ID。足せなければ InvalidOperationException。
        /// </summary>
        public long AddRecord(string app, object record, long? userId = null)
        {
            lock (_lock)
            {
                try
                {
                    return AddRecordCore(GetApp(app), ToObject(record), userId).Id;
                }
                catch (FormatException e)
                {
                    throw new InvalidOperationException(e.Message, e);
                }
            }
        }

        public long AddRecord(long appId, object record, long? userId = null) => AddRecord(appId.ToString(CultureInfo.InvariantCulture), record, userId);

        /// <summary>
        /// データを書き換える (書いた部品だけ・表部品は書いた行で置き換え・版を 1 上げる。権限と版は見ない)。別の利用者が先に更新した状況を作るのに使う。戻り値は新しい版。
        /// </summary>
        public long UpdateRecord(string app, long dataId, object values, long? userId = null)
        {
            lock (_lock)
            {
                var target = GetApp(app);
                var record = target.Records.FirstOrDefault(e => e.Id == dataId) ?? throw new InvalidOperationException($"データ {dataId} がありません。");
                var copy = record.Clone();
                try
                {
                    foreach (var (key, node) in ToObject(values))
                    {
                        var field = target.FindByNameOrAlias(target.Fields, key) ?? throw new FormatException($"部品 '{key}' がありません。");
                        if (!HasStoredValue(field)) throw new FormatException($"部品 '{key}' は値を持てません。");
                        copy.Values[field.Id] = ParseDataValue(target, field, node, key);
                    }
                }
                catch (FormatException e)
                {
                    throw new InvalidOperationException(e.Message, e);
                }
                copy.Revision++;
                copy.UpdatedAt = Now;
                copy.UpdatedBy = userId ?? copy.UpdatedBy;
                target.Records[target.Records.IndexOf(record)] = copy;
                return copy.Revision;
            }
        }

        public long UpdateRecord(long appId, long dataId, object values, long? userId = null) => UpdateRecord(appId.ToString(CultureInfo.InvariantCulture), dataId, values, userId);

        /// <summary>データを消す。無ければ false。</summary>
        public bool DeleteRecord(string app, long dataId)
        {
            lock (_lock) return GetApp(app).Records.RemoveAll(e => e.Id == dataId) > 0;
        }

        public bool DeleteRecord(long appId, long dataId) => DeleteRecord(appId.ToString(CultureInfo.InvariantCulture), dataId);

        /// <summary>データ 1 件を get_data の record と同じ形で (権限の制限なし・参照データ一覧も入れる)。無ければ null。</summary>
        public JsonObject? GetRecord(string app, long dataId)
        {
            lock (_lock)
            {
                var target = GetApp(app);
                var record = target.Records.FirstOrDefault(e => e.Id == dataId);
                return record == null ? null : RecordJson(target, record, target.Fields, true, new OutputContext { Caller = Administrator, CanWriteRecord = true, Url = UrlBase(null) });
            }
        }

        public JsonObject? GetRecord(long appId, long dataId) => GetRecord(appId.ToString(CultureInfo.InvariantCulture), dataId);

        /// <summary>データを全部 (データ ID の昇順・get_data の record と同じ形)。</summary>
        public IReadOnlyList<JsonObject> GetRecords(string app)
        {
            lock (_lock)
            {
                var target = GetApp(app);
                var context = new OutputContext { Caller = Administrator, CanWriteRecord = true, Url = UrlBase(null) };
                return target.Records.OrderBy(e => e.Id).Select(e => RecordJson(target, e, target.Fields, true, context)).ToList();
            }
        }

        public IReadOnlyList<JsonObject> GetRecords(long appId) => GetRecords(appId.ToString(CultureInfo.InvariantCulture));

        /// <summary>データの版 (無ければ null)。</summary>
        public long? GetRevision(string app, long dataId)
        {
            lock (_lock) return GetApp(app).Records.FirstOrDefault(e => e.Id == dataId)?.Revision;
        }

        /// <summary>データ ID の一覧 (昇順)。</summary>
        public IReadOnlyList<long> GetDataIds(string app)
        {
            lock (_lock) return GetApp(app).Records.Select(e => e.Id).OrderBy(e => e).ToList();
        }

        /// <summary>添付ファイル (添付ファイルシステム ID で。無ければ null)。</summary>
        public MockAttachment? GetAttachment(long attachmentId)
        {
            lock (_lock)
            {
                foreach (var app in _apps)
                {
                    foreach (var record in app.Records)
                    {
                        foreach (var value in record.Values.Values)
                        {
                            if (value is List<MockAttachment> files && files.FirstOrDefault(e => e.Id == attachmentId) is { } a) return a;
                            if (value is List<StoredRow> rows)
                            {
                                foreach (var row in rows)
                                {
                                    foreach (var v in row.Values.Values)
                                    {
                                        if (v is List<MockAttachment> f && f.FirstOrDefault(e => e.Id == attachmentId) is { } b) return b;
                                    }
                                }
                            }
                        }
                    }
                }
                return null;
            }
        }
    }
}
