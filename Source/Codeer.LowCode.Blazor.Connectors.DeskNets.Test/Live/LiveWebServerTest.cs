using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Text;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>W. Web サーバーの設定 (P8。テストの中の中継サーバー LiveRelay を通して実機へ)。</summary>
    public class LiveWebServerTest : LiveBase
    {
        protected override DesignData CreateDesign()
        {
            var d = new DesignData();
            LiveDesigns.AddLiveCases(d);
            return d;
        }

        static readonly string[] SeedCodes = ["CLB-SEED-A", "CLB-SEED-B", "CLB-SEED-C"];

        static string Files(params JsonObject[] items) => new JsonArray(items.Select(e => (JsonNode?)e).ToArray()).ToJsonString();

        /// <summary>LiveTest の項目 1〜4 と同じ流れ (定義・検索・作成・版つき更新・競合・添付の追加・ダウンロード・削除・行の削除) を、渡した接続で通す。</summary>
        async Task RunLiveCaseFlowAsync(DeskNetsConnector connector, ModuleDataIO io, TestDbAccessor accessor, bool full)
        {
            var definition = await connector.GetTableDefinitionAsync("LiveCases");
            Assert.That(definition!.Columns.Select(e => e.Name), Is.SupersetOf(new[] { "$id", "$revision", "試験コード", "分類", "数量", "添付" }));

            var seeds = await ListAsync(io, "LiveCase", CodeIn(SeedCodes), null, 0, new SortCondition { Variable = "Quantity.Value", IsDescending = true });
            Assert.That(seeds.Select(e => Text(e, "Code")), Is.EqualTo(new[] { "CLB-SEED-C", "CLB-SEED-B", "CLB-SEED-A" }));
            if (full)
            {
                var west = await ListAsync(io, "LiveCase", MultiMatchCondition.And(CodeIn(SeedCodes), Match("Category.Value", MatchComparison.Equal, "西")), null, 0, new SortCondition { Variable = "Code.Value" });
                Assert.That(west.Select(e => Text(e, "Code")), Is.EqualTo(new[] { "CLB-SEED-B", "CLB-SEED-C" }));
            }

            var code = NewRunCode();
            try
            {
                var add = (await SubmitAsync(io, Add("LiveCase", ("Code", new TextFieldData { Value = code }), ("Category", new TextFieldData { Value = "試験" }), ("Quantity", new NumberFieldData { Value = 1m })))).Single();
                AssertSucceeded(add);
                var id = add.DestinationId;
                if (full)
                {
                    var created = (await ByIdAsync("LiveCaseLocked", id, io)).Single();
                    AssertSucceeded((await SubmitAsync(io, Update("LiveCaseLocked", id, ("Quantity", new NumberFieldData { Value = 2m }),
                        (SystemFieldNames.OptimisticLocking, created.Fields[SystemFieldNames.OptimisticLocking])))).Single());
                    var stale = (await SubmitAsync(io, Update("LiveCaseLocked", id, ("Quantity", new NumberFieldData { Value = 3m }),
                        (SystemFieldNames.OptimisticLocking, created.Fields[SystemFieldNames.OptimisticLocking])))).Single();
                    Assert.That(stale.ExceptionMessage, Is.EqualTo("The record has been updated by another user. Reload it and try again"));
                    Assert.That(Num((await ByIdAsync("LiveCase", id, io)).Single(), "Quantity"), Is.EqualTo(2m));
                }

                var content = Encoding.UTF8.GetBytes("中継の試験");
                var addition = new JsonObject { ["name"] = "relay.txt", ["base64"] = Convert.ToBase64String(content), ["contentType"] = "text/plain" };
                AssertSucceeded((await SubmitAsync(io, Update("LiveCase", id, ("Files", new DeskNetsAttachmentsFieldData { Value = Files(addition) })))).Single());
                var files = JsonOf((await ByIdAsync("LiveCase", id, io)).Single(), "Files")!.AsArray();
                Assert.That(files.Select(e => e!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "relay.txt" }));
                var download = await DeskNetsAttachments.GetAttachmentAsync(accessor, io, Design, "LiveCase", id, "Files", files[0]!["id"]!.GetValue<string>());
                Assert.That(download, Is.Not.Null, "添付のダウンロード");
                Assert.That(download!.Content, Is.EqualTo(content));
                if (full)
                {
                    var deletion = new JsonObject { ["id"] = files[0]!["id"]!.GetValue<string>(), ["deleted"] = true };
                    AssertSucceeded((await SubmitAsync(io, Update("LiveCase", id, ("Files", new DeskNetsAttachmentsFieldData { Value = Files(deletion) })))).Single());
                    Assert.That(JsonOf((await ByIdAsync("LiveCase", id, io)).Single(), "Files")?.AsArray().Count ?? 0, Is.EqualTo(0));
                }
                AssertSucceeded((await SubmitAsync(io, Delete("LiveCase", id))).Single());
                Assert.That(await ByIdAsync("LiveCase", id, io), Is.Empty);
            }
            finally
            {
                //後始末は中継を通さない接続で
                await CleanupAsync("LiveCase", code);
            }
        }

        static void RecordEntries(string item, LiveRelay relay)
            => Record(item, string.Join(" | ", relay.Entries.Select(e => $"{e.Method} {e.File} {e.Action ?? "?"} basic={e.BasicOk} header={e.HasHeaderKey} param={e.HasParamKey} → {e.Status}")));

        [Test, Order(1)]
        public async Task W1_パラメーターでキーを渡す接続でLiveTestの流れが通りダウンロードはPOST()
        {
            await using var relay = await LiveRelay.StartAsync(Url, LiveRelay.Modes.PassThrough);
            var (_, connector, accessor, io) = CreateIO(ConnectionString("AccessKeyIn=Parameter", url: relay.Url, apps: "LiveCases:1:Name"));
            using (accessor) await RunLiveCaseFlowAsync(connector, io, accessor, true);
            RecordEntries("W1 中継が受けた要求", relay);
            var entries = relay.Entries;
            Assert.That(entries, Is.Not.Empty);
            Assert.That(entries, Has.All.Matches<LiveRelay.Entry>(e => e.HasParamKey && !e.HasHeaderKey), "キーはパラメーターだけ");
            var downloads = entries.Where(e => e.Action == "download_data_file").ToList();
            Assert.That(downloads, Is.Not.Empty);
            Assert.That(downloads, Has.All.Matches<LiveRelay.Entry>(e => e.Method == "POST" && e.Status == 200), "ダウンロードは POST で通る");
        }

        [Test, Order(2)]
        public async Task W2_Basic認証の中継を通して読み書きとダウンロードが通り誤ったパスワードは401()
        {
            await using var relay = await LiveRelay.StartAsync(Url, LiveRelay.Modes.Basic);
            var basic = $"BasicUser={relay.BasicUser};BasicPassword={relay.BasicPassword}";
            var (_, connector, accessor, io) = CreateIO(ConnectionString(basic, url: relay.Url, apps: "LiveCases:1:Name"));
            using (accessor) await RunLiveCaseFlowAsync(connector, io, accessor, false);
            RecordEntries("W2 中継が受けた要求", relay);
            Assert.That(relay.Entries, Has.All.Matches<LiveRelay.Entry>(e => e.BasicOk && e.HasHeaderKey && e.Forwarded), "全部の要求に Basic 認証とアクセスキー");

            relay.Clear();
            var (_, _, wrongAccessor, wrongIo) = CreateIO(ConnectionString($"BasicUser={relay.BasicUser};BasicPassword=wrong", url: relay.Url, apps: "LiveCases:1:Name"));
            using (wrongAccessor)
            {
                var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => ListAsync(wrongIo, "LiveCase", CodeIn(SeedCodes)))!;
                Record("W2 誤った BasicPassword", Describe(e));
                Assert.That(FindDeskNetsException(e)?.Kind, Is.EqualTo(DeskNetsErrorKind.Authentication));
                Assert.That(FindDeskNetsException(e)?.StatusCode, Is.EqualTo(System.Net.HttpStatusCode.Unauthorized));
            }
            Assert.That(relay.Entries, Has.All.Matches<LiveRelay.Entry>(e => !e.Forwarded && e.Status == 401));
        }

        [Test, Order(3)]
        public async Task W3_ヘッダーを捨てる中継ではヘッダーで失敗しパラメーターで通る()
        {
            await using var relay = await LiveRelay.StartAsync(Url, LiveRelay.Modes.StripHeader);
            var (_, headerConnector, headerAccessor, headerIo) = CreateIO(ConnectionString(url: relay.Url, apps: "LiveCases:1:Name"));
            using (headerAccessor)
            {
                var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => ListAsync(headerIo, "LiveCase", CodeIn(SeedCodes)))!;
                Record("W3 ヘッダーで渡す (捨てられる)", Describe(e));
                Assert.That(FindDeskNetsException(e), Is.Not.Null);
            }

            relay.Clear();
            var (_, connector, accessor, io) = CreateIO(ConnectionString("AccessKeyIn=Parameter", url: relay.Url, apps: "LiveCases:1:Name"));
            using (accessor) await RunLiveCaseFlowAsync(connector, io, accessor, true);
            RecordEntries("W3 パラメーターで渡す", relay);
            Assert.That(relay.Entries, Has.All.Matches<LiveRelay.Entry>(e => e.HasParamKey && e.Status == 200));
        }

        [Test, Order(4)]
        public async Task W4_リダイレクトには従わずエラーにする()
        {
            await using var relay = await LiveRelay.StartAsync(Url, LiveRelay.Modes.Redirect);
            var log = new List<string>();
            var (_, _, accessor, io) = CreateIO(ConnectionString(url: relay.Url, apps: "LiveCases:1:Name"), log);
            using (accessor)
            {
                var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => ListAsync(io, "LiveCase", CodeIn(SeedCodes)))!;
                Record("W4 302", Describe(e));
                Assert.That(FindDeskNetsException(e)?.Kind, Is.EqualTo(DeskNetsErrorKind.InvalidRequest));
                Assert.That(e.Message, Does.Contain("redirect"));
            }
            //要求は中継で止まり、実機へは届かない (コネクターは転送先へ送り直さない)
            Assert.That(relay.Entries, Has.All.Matches<LiveRelay.Entry>(e => !e.Forwarded && e.Status == 302));
            Assert.That(log.Count, Is.EqualTo(relay.Entries.Count), "コネクターが送った要求は全部中継が受けた");
        }
    }
}
