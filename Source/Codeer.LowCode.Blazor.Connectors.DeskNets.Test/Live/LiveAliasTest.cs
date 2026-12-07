using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>A. 部品識別子のアプリ (P3「CLB実機試験・識別子」・アプリケーション識別子 clb_alias)。</summary>
    public class LiveAliasTest : LiveBase
    {
        protected override DesignData CreateDesign()
        {
            var d = new DesignData();
            LiveDesigns.AddAlias(d);
            return d;
        }

        static ListFieldData Lines(ModuleData data) => Field<ListFieldData>(data, "Lines") ?? new ListFieldData();

        static string? RowId(ModuleData line) => JsonNode.Parse(Field<JsonFieldData>(line, "Json")!.Value!)!["$id"]?.GetValue<string>();

        [Test, Order(1)]
        public async Task A1_識別子が列になり識別子の無いメモは列にならず更新で警告する()
        {
            var definition = await Connection.GetTableDefinitionAsync("AliasApp");
            Record("A1 列", string.Join(", ", definition.Columns.Select(e => $"{e.Name}({e.PartName})")));
            Assert.That(definition.FieldKey, Is.EqualTo(DeskNetsFieldKey.Alias));
            Assert.That(definition.IdKey, Is.EqualTo("data_id"));
            Assert.That(definition.Columns.Select(e => e.Name), Is.EqualTo(new[] { "$id", "$revision", "code", "qty", "day", "lines" }));
            Assert.That(definition.FindColumn("lines")!.Children!.Select(e => e.Name), Is.EqualTo(new[] { "item", "count" }));
            Assert.That(definition.FindColumn("lines")!.RowIdKey, Is.EqualTo("data_id"));

            var dir = Path.Combine(Path.GetTempPath(), "DeskNetsLive_" + Guid.NewGuid().ToString("N"));
            try
            {
                var warnings = await DeskNetsMetadataFile.UpdateAsync(Connection, dir);
                foreach (var w in warnings) Record("A1 メタ情報の更新の警告", w);
                Assert.That(warnings.Where(e => e.Contains("'メモ'", StringComparison.Ordinal)).ToList(), Has.Count.EqualTo(2), "AliasApp と AliasById の両方でメモを警告する");
                Assert.That(warnings.Where(e => e.Contains("'メモ'", StringComparison.Ordinal)), Has.All.Contains("no identifier"));
            }
            finally
            {
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
            }
        }

        [Test, Order(2)]
        public async Task A2_アプリケーション識別子とアプリIDで同じ行を読める()
        {
            var byAlias = (await ListAsync("Alias", CodeIn("ALIAS-1"))).Single();
            var byId = (await ListAsync("AliasById", CodeIn("ALIAS-1"))).Single();
            Assert.That((Id(byAlias), Text(byAlias, "Code"), Num(byAlias, "Qty"), Field<DateFieldData>(byAlias, "Day")?.Value),
                Is.EqualTo((Id(byId), "ALIAS-1", (decimal?)7m, (DateOnly?)new DateOnly(2026, 1, 7))));
            //Id での 1 件読み (get_data) も両方
            var detail = (await ByIdAsync("AliasById", Id(byAlias))).Single();
            Assert.That(Text(detail, "Code"), Is.EqualTo("ALIAS-1"));
        }

        [Test, Order(3)]
        public async Task A3_識別子のアプリでも一覧で版を読める()
        {
            ClearHttp();
            var rows = await ListAsync("AliasLocked", MultiMatchCondition.And(Match("Code.Value", MatchComparison.Like, "ALIAS-")));
            Assert.That(HttpLines(), Has.Some.Contains("action=list_data"));
            var row = rows.Single(e => Text(e, "Code") == "ALIAS-1");
            Record("A3 一覧の版", Revision(row).ToString());
            Assert.That(Revision(row), Is.GreaterThan(0L));
            Assert.That(Revision((await ByIdAsync("AliasLocked", Id(row))).Single()), Is.EqualTo(Revision(row)));
        }

        [Test, Order(4)]
        public async Task A4_作成と版つき更新と古い版の拒否と削除()
        {
            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync("AliasLocked", code, ("Qty", new NumberFieldData { Value = 1m }));
                var created = (await ByIdAsync("AliasLocked", id)).Single();
                Record("A4 作成後の版", Revision(created).ToString());
                AssertSucceeded((await SubmitAsync(Update("AliasLocked", id, ("Qty", new NumberFieldData { Value = 2m }),
                    (SystemFieldNames.OptimisticLocking, created.Fields[SystemFieldNames.OptimisticLocking])))).Single());
                var updated = (await ByIdAsync("AliasLocked", id)).Single();
                Assert.That((Num(updated, "Qty"), Revision(updated) > Revision(created)), Is.EqualTo(((decimal?)2m, true)));

                var stale = (await SubmitAsync(Update("AliasLocked", id, ("Qty", new NumberFieldData { Value = 3m }),
                    (SystemFieldNames.OptimisticLocking, created.Fields[SystemFieldNames.OptimisticLocking])))).Single();
                Record("A4 古い版の更新", stale.ExceptionMessage);
                Assert.That(stale.ExceptionMessage, Is.EqualTo("The record has been updated by another user. Reload it and try again"));
                Assert.That(Num((await ByIdAsync("AliasLocked", id)).Single(), "Qty"), Is.EqualTo(2m));

                AssertSucceeded((await SubmitAsync(Delete("AliasLocked", id))).Single());
                Assert.That(await ByIdAsync("AliasLocked", id), Is.Empty);
            }
            finally
            {
                await CleanupAsync("Alias", code);
            }
        }

        static ModuleData NewLine(string item, decimal? count)
        {
            var line = new ModuleData { Name = "AliasLine" };
            line.Fields["Item"] = new TextFieldData { Value = item };
            line.Fields["Count"] = new NumberFieldData { Value = count };
            return line;
        }

        [Test, Order(5)]
        public async Task A5_表部品の行の読み書き()
        {
            var seed = Lines((await ListAsync("Alias", CodeIn("ALIAS-1"))).Single());
            var detailSeed = Lines((await ByIdAsync("Alias", Id((await ListAsync("Alias", CodeIn("ALIAS-1"))).Single()))).Single()).Children;
            Assert.That(detailSeed.Select(e => (Text(e, "Item"), Num(e, "Count"))), Is.EqualTo(new[] { ("ねじ", (decimal?)4m) }));
            Assert.That(detailSeed.Select(RowId), Has.All.Not.Null);
            Record("A5 一覧での明細の行数", seed.Children.Count.ToString());

            var code = NewRunCode();
            try
            {
                var id = await AddRunRowAsync("Alias", code);
                var lines = new ListFieldData();
                lines.Children.Add(NewLine("ボルト", 1m));
                lines.Children.Add(NewLine("ナット", 2m));
                AssertSucceeded((await SubmitAsync(Update("Alias", id, ("Lines", lines)))).Single());
                var read = Lines((await ByIdAsync("Alias", id)).Single());
                var firstId = RowId(read.Children[0]);
                Record("A5 足した行の $id (data_id)", string.Join(",", read.Children.Select(RowId)));
                read.Children[0].Fields["Count"] = new NumberFieldData { Value = 5m };
                read.Children.RemoveAt(1);
                AssertSucceeded((await SubmitAsync(Update("Alias", id, ("Lines", read)))).Single());
                var after = Lines((await ByIdAsync("Alias", id)).Single()).Children;
                Assert.That(after.Select(e => (Text(e, "Item"), Num(e, "Count"))), Is.EqualTo(new[] { ("ボルト", (decimal?)5m) }));
                Assert.That(RowId(after[0]), Is.EqualTo(firstId));
            }
            finally
            {
                await CleanupAsync("Alias", code);
            }
        }

        [Test, Order(6)]
        public async Task A6_識別子での絞り込みと並びをサーバーに任せる()
        {
            var ids = await Connection.GetFieldIdsAsync("AliasApp");
            ClearHttp();
            var rows = await ListAsync("Alias", MultiMatchCondition.And(Match("Code.Value", MatchComparison.Equal, "ALIAS-1")), new SortCondition { Variable = "Qty.Value", IsDescending = true });
            Record("A6 要求", string.Join(" | ", ListRequests()));
            Assert.That(rows.Select(e => Text(e, "Code")), Is.EqualTo(new[] { "ALIAS-1" }));
            Assert.That(ListRequests(), Has.Some.Contains($"{ids["code"]}:=").And.Some.Contains($"sort={ids["qty"]}:desc"));
        }
    }
}
