using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using DeskNets.Mock;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test
{
    /// <summary>
    /// 添付ファイルの部品 (受注の資料) を、画面の添付のフィールド (DeskNetsAttachmentsFieldDesign) で読む・足す・消す・ダウンロードする。
    /// モックの添付: 受注 1 の資料に 見積書.txt (ID 2)・地図.txt (ID 3)、明細の 1 行目に 仕様書.txt (ID 1)、受注 5 の資料に 発注書.csv (ID 4)。
    /// </summary>
    [SetUICulture("en-US")]
    [NonParallelizable]
    public class MockAttachmentsTest
    {
        MockHarness _h = null!;

        [SetUp]
        public async Task SetUp() => _h = await MockHarness.StartAsync();

        [TearDown]
        public async Task TearDown() => await _h.DisposeAsync();

        static string Addition(string name, string text, string? contentType = "text/plain")
        {
            var o = new JsonObject { ["name"] = name, ["base64"] = Convert.ToBase64String(Encoding.UTF8.GetBytes(text)) };
            if (contentType != null) o["contentType"] = contentType;
            return o.ToJsonString();
        }

        static string Deletion(string id) => new JsonObject { ["id"] = id, ["deleted"] = true }.ToJsonString();

        static DeskNetsAttachmentsFieldData Value(params string[] items) => new() { Value = "[" + string.Join(",", items) + "]" };

        async Task<ModuleSubmitResult> SaveAsync(long id, DeskNetsAttachmentsFieldData value, string module = "Order")
        {
            _h.Mock.ClearRequests();
            return (await _h.SubmitAsync(Update(module, id.ToString(CultureInfo.InvariantCulture), ("Documents", value)))).Single();
        }

        static void AssertSucceeded(ModuleSubmitResult result) => Assert.That(result.ExceptionMessage, Is.Empty, result.ExceptionMessage);

        List<(string Id, string Name)> Files(long id) => _h.Record(MockHarness.OrderApp, id)!.Files("資料");

        MockRecordedRequest UpdateRequest => _h.Requests("update_data").Single();

        // ---------------------------------------------------------------- 読む

        [Test]
        public async Task 読んだ値はIDと名前と種類と大きさでURLは入れない()
        {
            var order = (await _h.IO.GetListAsync(new SearchCondition("Order") { Condition = Match("Id.Value", MatchComparison.Equal, "1") }, 0)).Items.Single();

            var files = JsonNode.Parse(Field<DeskNetsAttachmentsFieldData>(order, "Documents")!.Value!)!.AsArray();
            Assert.That(files.Select(e => (e!["id"]!.GetValue<string>(), e["name"]!.GetValue<string>(), e["contentType"]!.GetValue<string>())),
                Is.EqualTo(new[] { ("2", "見積書.txt", "text/plain"), ("3", "地図.txt", "text/plain") }));
            Assert.That(files[0]!["size"]!.GetValue<long>(), Is.EqualTo(_h.Mock.GetAttachment(2)!.Content.LongLength));
            Assert.That(files.Select(e => e!.AsObject().ContainsKey("url")), Is.All.False);
        }

        // ---------------------------------------------------------------- 足す・消す

        [Test]
        public async Task ファイルを1つ足す()
        {
            AssertSucceeded(await SaveAsync(2, Value(Addition("追加.txt", "あいう"))));

            Assert.That(Files(2).Select(e => e.Name), Is.EqualTo(new[] { "追加.txt" }));
            var file = _h.Mock.GetAttachment(long.Parse(Files(2)[0].Id, CultureInfo.InvariantCulture))!;
            Assert.That((Encoding.UTF8.GetString(file.Content), file.MimeType), Is.EqualTo(("あいう", "text/plain")));
            Assert.That(UpdateRequest.ContentType, Does.StartWith("multipart/form-data"));
            Assert.That(UpdateRequest.Files.Select(e => e.Key), Is.EqualTo(new[] { "{{資料}}" }));
        }

        [Test]
        public async Task ファイルを2つ足すと2つ目は番号つきの名前で送る()
        {
            AssertSucceeded(await SaveAsync(1, Value(Addition("a.txt", "a"), Addition("b.bin", "bb", null))));

            Assert.That(Files(1).Select(e => e.Name), Is.EqualTo(new[] { "見積書.txt", "地図.txt", "a.txt", "b.bin" }));
            Assert.That(UpdateRequest.Files.Select(e => e.Key), Is.EqualTo(new[] { "{{資料}}", "{{資料#2}}" }));
            Assert.That(_h.Mock.GetAttachment(long.Parse(Files(1)[3].Id, CultureInfo.InvariantCulture))!.MimeType, Is.EqualTo("application/octet-stream"));
        }

        [Test]
        public async Task ファイルを1つ消す()
        {
            AssertSucceeded(await SaveAsync(1, Value(Deletion("2"))));

            Assert.That(Files(1).Select(e => e.Name), Is.EqualTo(new[] { "地図.txt" }));
            Assert.That(UpdateRequest.Get("{{資料}}.del_attachment_id"), Is.EqualTo("2"));
        }

        [Test]
        public async Task ファイルを2つ消す()
        {
            AssertSucceeded(await SaveAsync(1, Value(Deletion("2"), Deletion("3"))));

            Assert.That(Files(1), Is.Empty);
            Assert.That((UpdateRequest.Get("{{資料}}.del_attachment_id"), UpdateRequest.Get("{{資料#2}}.del_attachment_id")), Is.EqualTo(("2", "3")));
            //表の中の添付は消えない
            Assert.That(_h.Mock.GetAttachment(1), Is.Not.Null);
        }

        [Test]
        public async Task 足すと消すを一緒に送る()
        {
            AssertSucceeded(await SaveAsync(1, Value("{\"id\":\"3\",\"name\":\"地図.txt\"}", Deletion("2"), Addition("差し替え.txt", "new"))));

            Assert.That(Files(1).Select(e => e.Name), Is.EqualTo(new[] { "地図.txt", "差し替え.txt" }));
            Assert.That(_h.Requests("update_data"), Has.Count.EqualTo(1), "1 回の update_data で書く");
        }

        [Test]
        public async Task ほかのレコードの添付のIDを消そうとしても送らない()
        {
            //受注 5 の添付 (ID 4)・表の中の添付 (ID 1)・無い ID
            AssertSucceeded(await SaveAsync(1, Value(Deletion("4"), Deletion("1"), Deletion("999"))));

            Assert.That(Files(1).Select(e => e.Id), Is.EqualTo(new[] { "2", "3" }));
            Assert.That(_h.Record(MockHarness.OrderApp, 5)!.Files("資料").Select(e => e.Id), Is.EqualTo(new[] { "4" }));
            Assert.That(_h.Mock.GetAttachment(1), Is.Not.Null);
            Assert.That(_h.Requests("update_data").SelectMany(e => e.Parameters).Select(e => e.Key), Has.None.Contains("del_attachment_id"));
        }

        [Test]
        public async Task 作成で足す()
        {
            var result = (await _h.SubmitAsync(Add("Order", ("OrderNo", new TextFieldData { Value = "O-FILE" }), ("Documents", Value(Addition("x.txt", "x"), Addition("y.txt", "y"), Deletion("2")))))).Single();

            AssertSucceeded(result);
            Assert.That(Files(long.Parse(result.DestinationId, CultureInfo.InvariantCulture)).Select(e => e.Name), Is.EqualTo(new[] { "x.txt", "y.txt" }));
            Assert.That(Files(1), Has.Count.EqualTo(2), "作成の消すは無視");
            Assert.That(_h.Requests("insert_data").Single().Files.Select(e => e.Key), Is.EqualTo(new[] { "{{資料}}", "{{資料#2}}" }));
        }

        [Test]
        public async Task 楽観ロックつきのモジュールで添付を足すと版が進む()
        {
            var row = (await _h.IO.GetListAsync(new SearchCondition("OrderLocked") { Condition = Match("Id.Value", MatchComparison.Equal, "2") }, 0)).Items.Single();
            _h.Mock.ClearRequests();

            var result = (await _h.SubmitAsync(Update("OrderLocked", "2", ("Documents", Value(Addition("a.txt", "a"))), (SystemFieldNames.OptimisticLocking, row.Fields[SystemFieldNames.OptimisticLocking])))).Single();

            AssertSucceeded(result);
            Assert.That(_h.Record(MockHarness.OrderApp, 2)!.Revision(), Is.EqualTo(2));
            Assert.That(UpdateRequest.Get("{{revision}}"), Is.EqualTo("1"));
        }

        [Test]
        public async Task 形の違う値はエラーで書かない()
        {
            var result = await SaveAsync(1, Value("{\"name\":\"a.txt\",\"base64\":\"!!\"}"));

            Assert.That(result.ExceptionMessage, Is.Not.Empty);
            Assert.That(_h.WriteRequests, Is.Empty);
        }

        // ---------------------------------------------------------------- ダウンロード

        Task<Server.DeskNetsAttachmentFile?> DownloadAsync(string? module, string? id, string? field, string? attachmentId)
            => DeskNetsAttachments.GetAttachmentAsync(_h.Accessor, _h.IO, _h.Design, module, id, field, attachmentId);

        [Test]
        public async Task ダウンロードはそのレコードのその部品の添付だけ()
        {
            var file = await DownloadAsync("Order", "1", "Documents", "2");

            Assert.That(file, Is.Not.Null);
            Assert.That((file!.FileName, Encoding.UTF8.GetString(file.Content)), Is.EqualTo(("見積書.txt", Encoding.UTF8.GetString(_h.Mock.GetAttachment(2)!.Content))));

            Assert.That(await DownloadAsync("Order", "1", "Documents", "4"), Is.Null, "ほかのレコードの添付");
            Assert.That(await DownloadAsync("Order", "1", "Documents", "1"), Is.Null, "表の中の添付");
            Assert.That(await DownloadAsync("Order", "5", "Documents", "2"), Is.Null, "レコードを取り替えても読めない");
            Assert.That(await DownloadAsync("Order", "999", "Documents", "2"), Is.Null);
            Assert.That(await DownloadAsync("Order", "1", "Title", "2"), Is.Null, "添付のフィールドでない");
            Assert.That(await DownloadAsync("Nothing", "1", "Documents", "2"), Is.Null);
            Assert.That(await DownloadAsync("Order", "1", "Documents", null), Is.Null);
        }

        [Test]
        public async Task 添付のURLのホストが違っても接続先のホストにだけ送る()
        {
            _h.Mock.Settings.AccessUrl = "https://desknets.example.invalid/other/dneo.cgi";
            var record = _h.Mock.GetRecords("@orders")[0];
            _h.SentUris.Clear();

            var file = await DownloadAsync("Order", "1", "Documents", "3");

            Assert.That(file!.FileName, Is.EqualTo("地図.txt"));
            Assert.That(_h.SentUris.Select(e => e.GetLeftPart(UriPartial.Path)).Distinct(),
                Is.EquivalentTo(new[] { "http://localhost/cgi-bin/dneo/appsr.cgi", "http://localhost/cgi-bin/dneo/appsuite.cgi" }));
            Assert.That(_h.SentUris.Where(e => e.AbsolutePath.EndsWith("/appsuite.cgi", StringComparison.Ordinal)).Single().Query, Does.Contain("action=download_data_file").And.Contain("id=3"));
            Assert.That(record, Is.Not.Null);
        }
    }
}
