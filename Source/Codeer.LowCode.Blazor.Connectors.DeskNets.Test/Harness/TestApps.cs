using System.Text.Json.Nodes;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness
{
    /// <summary>
    /// テスト用のアプリの定義 (get_app の応答)。架空のアプリ。形は AppSuite API の公式の仕様の説明から書いたもので、実物の応答の採取ではない。
    /// </summary>
    public static class TestApps
    {
        public const string CustomerApp = "11";
        public const string RegionApp = "@regions";
        public const string OrderApp = "12";
        public const string TaskApp = "13";

        /// <summary>接続文字列の Apps。</summary>
        public const string Apps = "Customer:11,Region:@regions,Order:12,Tasks:13:Alias";

        /// <summary>データ ID の部品のキー (部品名のアプリ)。</summary>
        public const string IdKey = "データID";

        /// <summary>顧客。部品 ID は 100 + 番号。</summary>
        public const string Customer = """
            {
              "fields": { "item": [
                { "id": "101", "name": "データID", "type": "id", "system": "on" },
                { "id": "102", "name": "Name", "type": "textbox" },
                { "id": "103", "name": "Note", "type": "textarea" },
                { "id": "104", "name": "Rank", "type": "select", "options": "A\tB\tC" },
                { "id": "105", "name": "Credit", "type": "number" },
                { "id": "106", "name": "StartDate", "type": "date" },
                { "id": "107", "name": "OpenTime", "type": "time", "time_unit": "5" },
                { "id": "108", "name": "LastContact", "type": "datetime" },
                { "id": "109", "name": "Tags", "type": "checkbox", "options": "VIP\t新規", "allow_other": "off" },
                { "id": "110", "name": "Owner", "type": "users" },
                { "id": "111", "name": "Files", "type": "files" },
                { "id": "112", "name": "RegionCode", "type": "textbox" },
                { "id": "113", "name": "Deleted", "type": "number" },
                { "id": "114", "name": "Total", "type": "expression" },
                { "id": "115", "name": "登録者", "type": "user", "system": "on" },
                { "id": "116", "name": "RefName", "type": "textbox", "is_ref": "on" },
                { "id": "117", "name": "Kind", "type": "radio", "options": "X\tY" },
                { "id": "118", "name": "Body", "type": "richeditor" },
                { "id": "119", "name": "Fixed", "type": "textbox", "readonly": "on" },
                { "id": "120", "name": "Depts", "type": "groups" }
              ] }
            }
            """;

        /// <summary>地域 (アプリ識別子で指定・Code で顧客から結合)。</summary>
        public const string Region = """
            {
              "fields": { "item": [
                { "id": "201", "name": "データID", "type": "id", "system": "on" },
                { "id": "202", "name": "Code", "type": "textbox" },
                { "id": "203", "name": "RegionName", "type": "textbox" }
              ] }
            }
            """;

        /// <summary>受注 (表部品 Lines)。</summary>
        public const string Order = """
            {
              "fields": { "item": [
                { "id": "301", "name": "データID", "type": "id", "system": "on" },
                { "id": "302", "name": "OrderNo", "type": "textbox" },
                { "id": "303", "name": "CustomerId", "type": "number" },
                { "id": "304", "name": "Lines", "type": "input_list", "child": { "list": { "item": [
                  { "id": "341", "name": "表部品のデータID", "type": "id", "system": "on" },
                  { "id": "342", "name": "Product", "type": "textbox" },
                  { "id": "343", "name": "Qty", "type": "number" },
                  { "id": "344", "name": "ShipDate", "type": "date" },
                  { "id": "345", "name": "Amount", "type": "expression" },
                  { "id": "346", "name": "Doc", "type": "files" }
                ] } } }
              ] }
            }
            """;

        /// <summary>タスク (部品識別子で指定するアプリ)。</summary>
        public const string Task = """
            {
              "fields": { "item": [
                { "id": "401", "name": "データID", "field_alias": "data_id", "type": "id", "system": "on" },
                { "id": "402", "name": "件名", "field_alias": "title", "type": "textbox" },
                { "id": "403", "name": "メモ", "type": "textarea" },
                { "id": "404", "name": "登録日時", "type": "datetime", "system": "on", "readonly": "on" }
              ] }
            }
            """;

        public static JsonObject Parse(string json) => JsonNode.Parse(json)!.AsObject();

        /// <summary>偽物にアプリ全部の定義を入れる。</summary>
        public static void AddApps(FakeDeskNets fake)
        {
            fake.Apps[CustomerApp] = Parse(Customer);
            fake.Apps[RegionApp] = Parse(Region);
            fake.Apps[OrderApp] = Parse(Order);
            fake.Apps[TaskApp] = Parse(Task);
            fake.IdKeys[CustomerApp] = IdKey;
            fake.IdKeys[RegionApp] = IdKey;
            fake.IdKeys[OrderApp] = IdKey;
            fake.IdKeys[TaskApp] = "data_id";
            fake.IdFieldIds[CustomerApp] = "101";
            fake.IdFieldIds[RegionApp] = "201";
            fake.IdFieldIds[OrderApp] = "301";
            fake.IdFieldIds[TaskApp] = "401";
        }
    }
}
