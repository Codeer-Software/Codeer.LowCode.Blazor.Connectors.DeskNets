using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Design;
using Codeer.LowCode.Blazor.Repository.Match;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>実機の試験アプリ (P2〜P4・P7) のモジュール。</summary>
    static class LiveDesigns
    {
        static ModuleDesign Module(string name, string table)
            => new() { Name = name, DataSourceName = TestConnections.DataSourceName, DbTable = table, CanCreate = true, CanUpdate = true, CanDelete = true };

        /// <summary>LiveTest と同じ「CLBコネクター実機試験」(アプリ ID 1): LiveCase・LiveCaseLocked。</summary>
        public static void AddLiveCases(DesignData d)
        {
            var modules = (IEditableModuleDesign)d.Modules;
            var cases = Module("LiveCase", "LiveCases");
            cases.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            cases.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            cases.Fields.Add(new TextFieldDesign { Name = "Category", DbColumn = "分類" });
            cases.Fields.Add(new NumberFieldDesign { Name = "Quantity", DbColumn = "数量" });
            cases.Fields.Add(new DeskNetsAttachmentsFieldDesign { Name = "Files", DbColumn = "添付" });
            modules.Add(cases);

            var locked = Module("LiveCaseLocked", "LiveCases");
            locked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            locked.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            locked.Fields.Add(new NumberFieldDesign { Name = "Quantity", DbColumn = "数量" });
            locked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(locked);
        }

        /// <summary>P2「CLB実機試験・全部品」: All (全部品)・AllLocked (版つき)・AllLine (明細の行)。</summary>
        public static void AddAllParts(DesignData d)
        {
            var modules = (IEditableModuleDesign)d.Modules;
            var all = Module("All", "AllParts");
            all.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            all.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            all.Fields.Add(new TextFieldDesign { Name = "Text", DbColumn = "文字" });
            all.Fields.Add(new TextFieldDesign { Name = "Multi", DbColumn = "複数行" });
            all.Fields.Add(new TextFieldDesign { Name = "Rich", DbColumn = "リッチ" });
            all.Fields.Add(new TextFieldDesign { Name = "Radio", DbColumn = "ラジオ" });
            all.Fields.Add(new TextFieldDesign { Name = "Select", DbColumn = "プルダウン" });
            all.Fields.Add(new TextFieldDesign { Name = "Check", DbColumn = "チェック" });
            all.Fields.Add(new TextFieldDesign { Name = "List", DbColumn = "リスト" });
            all.Fields.Add(new NumberFieldDesign { Name = "Num", DbColumn = "数値" });
            all.Fields.Add(new DateFieldDesign { Name = "Date", DbColumn = "日付" });
            all.Fields.Add(new TimeFieldDesign { Name = "Time", DbColumn = "時刻" });
            all.Fields.Add(new DateTimeFieldDesign { Name = "DateTime", DbColumn = "日時" });
            all.Fields.Add(new TextFieldDesign { Name = "Users", DbColumn = "ユーザー" });
            all.Fields.Add(new TextFieldDesign { Name = "Groups", DbColumn = "組織" });
            all.Fields.Add(new DeskNetsAttachmentsFieldDesign { Name = "Files", DbColumn = "添付" });
            all.Fields.Add(new ListFieldDesign
            {
                Name = "Lines",
                DbColumn = "明細",
                SearchCondition = new SearchCondition("AllLine") { LimitCount = null },
                CanCreate = true,
                CanUpdate = true,
                CanDelete = true,
            });
            all.Fields.Add(new TextFieldDesign { Name = "CalcNum", DbColumn = "計算数値" });
            all.Fields.Add(new TextFieldDesign { Name = "CalcText", DbColumn = "計算文字" });
            all.Fields.Add(new TextFieldDesign { Name = "Children", DbColumn = "子一覧" });
            all.Fields.Add(new DateTimeFieldDesign { Name = "Created", DbColumn = "登録日時" });
            all.Fields.Add(new DateTimeFieldDesign { Name = "Updated", DbColumn = "更新日時" });
            all.Fields.Add(new TextFieldDesign { Name = "CreatedBy", DbColumn = "登録者" });
            modules.Add(all);

            var locked = Module("AllLocked", "AllParts");
            locked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            locked.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            locked.Fields.Add(new NumberFieldDesign { Name = "Num", DbColumn = "数値" });
            locked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(locked);

            var line = new ModuleDesign { Name = "AllLine" };
            var json = new JsonFieldDesign { Name = "Json" };
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "品名", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "数量", NodeType = JsonNodeType.Number });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "納期", NodeType = JsonNodeType.Date });
            line.Fields.Add(json);
            line.Fields.Add(new TextFieldDesign { Name = "ItemName", DbColumn = "品名" });
            line.Fields.Add(new NumberFieldDesign { Name = "Qty", DbColumn = "数量" });
            line.Fields.Add(new DateFieldDesign { Name = "Due", DbColumn = "納期" });
            modules.Add(line);
        }

        /// <summary>P3「CLB実機試験・識別子」: Alias (@clb_alias)・AliasById (アプリ ID)・AliasLocked・AliasLine。</summary>
        public static void AddAlias(DesignData d)
        {
            var modules = (IEditableModuleDesign)d.Modules;
            foreach (var (name, table) in new[] { ("Alias", "AliasApp"), ("AliasById", "AliasById") })
            {
                var alias = Module(name, table);
                alias.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
                alias.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "code" });
                alias.Fields.Add(new NumberFieldDesign { Name = "Qty", DbColumn = "qty" });
                alias.Fields.Add(new DateFieldDesign { Name = "Day", DbColumn = "day" });
                alias.Fields.Add(new ListFieldDesign
                {
                    Name = "Lines",
                    DbColumn = "lines",
                    SearchCondition = new SearchCondition("AliasLine") { LimitCount = null },
                    CanCreate = true,
                    CanUpdate = true,
                    CanDelete = true,
                });
                modules.Add(alias);
            }
            var locked = Module("AliasLocked", "AliasApp");
            locked.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            locked.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "code" });
            locked.Fields.Add(new NumberFieldDesign { Name = "Qty", DbColumn = "qty" });
            locked.Fields.Add(new OptimisticLockingFieldDesign { Name = SystemFieldNames.OptimisticLocking, DbColumn = "$revision", IncrementVersion = true });
            modules.Add(locked);

            var line = new ModuleDesign { Name = "AliasLine" };
            var json = new JsonFieldDesign { Name = "Json" };
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "item", NodeType = JsonNodeType.Text });
            json.JsonFieldSettings.JsonNodes.Add(new JsonFieldNodeSettings { Key = "count", NodeType = JsonNodeType.Number });
            line.Fields.Add(json);
            line.Fields.Add(new TextFieldDesign { Name = "Item", DbColumn = "item" });
            line.Fields.Add(new NumberFieldDesign { Name = "Count", DbColumn = "count" });
            modules.Add(line);
        }

        /// <summary>P4「CLB実機試験・参照」: Ref (親ID → All の Id のリンク・リンク越しの 文字)。All に子の一覧 (Refs) を足した AllWithRefs も作る。</summary>
        public static void AddRef(DesignData d)
        {
            var modules = (IEditableModuleDesign)d.Modules;
            var r = Module("Ref", "RefApp");
            r.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            r.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            r.Fields.Add(new LinkFieldDesign
            {
                Name = "Parent",
                DbColumn = "親ID",
                SearchCondition = new SearchCondition("All"),
                ValueVariable = "Id.Value",
                DisplayTextVariable = "Text.Value",
            });
            r.Fields.Add(new TextFieldDesign { Name = "ParentText", DbColumn = "親の文字" });
            r.Fields.Add(new TextFieldDesign { Name = "Parent.Text", DbColumn = "文字" });
            modules.Add(r);

            var withRefs = Module("AllWithRefs", "AllParts");
            withRefs.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            withRefs.Fields.Add(new TextFieldDesign { Name = "Code", DbColumn = "試験コード" });
            withRefs.Fields.Add(new ListFieldDesign
            {
                Name = "Refs",
                SearchCondition = new SearchCondition("Ref")
                {
                    Condition = MultiMatchCondition.And(new FieldVariableMatchCondition { SearchTargetVariable = "Parent.Value", Comparison = MatchComparison.Equal, Variable = "Id.Value" }),
                },
            });
            modules.Add(withRefs);
        }

        /// <summary>P7「CLB実機試験・部品多数」: F01〜F55 を全部読む Wide。</summary>
        public static void AddWide(DesignData d)
        {
            var wide = Module("Wide", "Wide");
            wide.Fields.Add(new IdFieldDesign { Name = "Id", DbColumn = "$id" });
            for (var i = 1; i <= 55; i++) wide.Fields.Add(new TextFieldDesign { Name = $"F{i:00}", DbColumn = $"F{i:00}" });
            ((IEditableModuleDesign)d.Modules).Add(wide);
        }
    }
}
