using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>R. 上限と混み具合 (P7「CLB実機試験・部品多数」・P2)。</summary>
    public class LiveLimitsTest : LiveBase
    {
        protected override DesignData CreateDesign()
        {
            var d = new DesignData();
            LiveDesigns.AddAllParts(d);
            LiveDesigns.AddWide(d);
            return d;
        }

        [Test, Order(1)]
        public async Task R1_上限なしの接続で51個以上の部品を読む一覧はサーバーの上限の応答になる()
        {
            var log = new List<string>();
            var (_, _, accessor, io) = CreateIO(ConnectionString("MaxListFields=0"), log);
            using (accessor)
            {
                try
                {
                    var rows = await ListAsync(io, "Wide", null, 1);
                    Record("R1 MaxListFields=0 で 56 部品", $"成功 (行 {rows.Count}・F55={(rows.Count == 0 ? "-" : Text(rows[0], "F55"))})");
                    Assert.Fail("クラウド版の上限 (50) を超える fields は断られるはず");
                }
                catch (Exception e) when (e is not AssertionException)
                {
                    Record("R1 MaxListFields=0 で 56 部品", Describe(e));
                    Assert.That(FindDeskNetsException(e)?.ErrorNo, Is.Not.Empty, "サーバーのエラー番号");
                }
            }
            Assert.That(log, Has.Some.Contains("action=list_data"), "送った");
        }

        [Test, Order(2)]
        public void R2_既定の接続では送らずにNotSupported()
        {
            var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => ListAsync(IO, "Wide", null, 1))!;
            Record("R2 MaxListFields=50 で 56 部品", Describe(e));
            Assert.That(FindDeskNetsException(e)?.Kind, Is.EqualTo(DeskNetsErrorKind.NotSupported));
            Assert.That(HttpLines(), Has.None.Contains("action=list_data"), "送らない");
        }

        [Test, Order(3)]
        public async Task R3_fieldsを省いた読み出しが返す部品()
        {
            var (status, body, _) = await RawPostAsync("appsr", null, ("action", "list_data"), ("app_id", WideApp.ToString(CultureInfo.InvariantCulture)), ("offset", "0"), ("limit", "1"));
            Assert.That(status, Is.EqualTo(200));
            var item = JsonNode.Parse(body)!["list"]!["item"]!.AsArray().Single()!.AsObject();
            var keys = item.Select(e => e.Key).ToList();
            var parts = keys.Where(e => e.Length == 3 && e[0] == 'F').ToList();
            Record("R3 fields なしの list_data の部品", $"{keys.Count} 個: {string.Join(",", keys)}");
            Record("R3 F 系列", $"{parts.Count} 個 (先頭 {parts.FirstOrDefault()}・最後 {parts.LastOrDefault()})・revision={keys.Contains("revision")}");
            Assert.That(parts.Count, Is.LessThan(55), "fields を省くと全部の部品は返らない");
        }

        [Test, Order(3)]
        public async Task R5_版も部品の上限に数える()
        {
            //サーバーは版 ({"field_name":"revision"}) も fields の上限 (50) に数える (コネクターの MaxListFields の数え方の根拠)
            var app = WideApp.ToString(CultureInfo.InvariantCulture);
            Task<(int Status, string Body, TimeSpan Elapsed)> Read(IEnumerable<string> keys)
                => RawPostAsync("appsr", null, ("action", "list_data"), ("app_id", app), ("fields", DeskNetsConnection.FieldsJson(DeskNetsFieldKey.Name, keys)), ("offset", "0"), ("limit", "1"));
            var parts49 = new[] { "データID" }.Concat(Enumerable.Range(1, 48).Select(i => $"F{i:00}")).ToList();

            var ok = await Read(parts49.Append(DeskNetsTableDefinition.RevisionColumn));
            Record("R5 部品 49 個 + 版", $"HTTP={ok.Status} {StatusOf(ok.Body)}");
            Assert.That(StatusOf(ok.Body), Does.Contain("status=ok"));
            var item = JsonNode.Parse(ok.Body)!["list"]!["item"]!.AsArray().Single()!.AsObject();
            Assert.That(item.ContainsKey("revision") && item.ContainsKey("F48"), Is.True, "版と 49 個目の部品が返る");

            var parts50 = await Read(new[] { "データID" }.Concat(Enumerable.Range(1, 49).Select(i => $"F{i:00}")));
            Record("R5 部品 50 個", $"HTTP={parts50.Status} {StatusOf(parts50.Body)}");
            Assert.That(StatusOf(parts50.Body), Does.Contain("status=ok"));

            var over = await Read(parts49.Append("F49").Append(DeskNetsTableDefinition.RevisionColumn));
            Record("R5 部品 50 個 + 版", $"HTTP={over.Status} {StatusOf(over.Body)}");
            Assert.That(StatusOf(over.Body), Does.Contain("errorno=-8000809"), "版も数に入る");
        }

        [Test, Order(4)]
        public async Task R4_429が返る混み具合でもコネクターは待ってやり直して読める()
        {
            var app = AllPartsApp.ToString(CultureInfo.InvariantCulture);
            Task<(int Status, string Body, TimeSpan Elapsed)> Raw() => RawPostAsync("appsr", null, ("action", "list_data"), ("app_id", app), ("offset", "0"), ("limit", "1"));

            var watch = Stopwatch.StartNew();
            var burst = Enumerable.Range(0, 15).Select(_ => Raw()).ToList();
            //その最中にコネクターで 1 回読む
            await Task.Delay(200);
            var connectorRead = ListAsync(IO, "All", Match("Code.Value", MatchComparison.Like, "ALL-"));
            var results = await Task.WhenAll(burst);
            var statuses = results.Select(e => e.Status).ToList();
            Record("R4 同時 15 本の HTTP の状態", string.Join(",", statuses));
            var firstTooMany = results.Where(e => e.Status == 429).Select(e => e.Elapsed).DefaultIfEmpty().Min();

            //429 のあと、何秒で 200 に戻るか (1 秒ごとに 1 本)
            TimeSpan? recovered = null;
            if (statuses.Contains(429))
            {
                for (var i = 0; i < 60; i++)
                {
                    if ((await Raw()).Status == 200)
                    {
                        recovered = watch.Elapsed;
                        break;
                    }
                    await Task.Delay(1000);
                }
            }
            Record("R4 429 から 200 に戻るまで", recovered == null ? "429 なし" : $"{recovered.Value.TotalSeconds:0.0} 秒 (最初の 429 は {firstTooMany.TotalSeconds:0.0} 秒)");

            var rows = await connectorRead;
            Record("R4 コネクターの読み出し", $"{rows.Count} 行・{watch.Elapsed.TotalSeconds:0.0} 秒・要求 {string.Join(" | ", HttpLines())}");
            Assert.That(rows.Select(e => Text(e, "Code")).OrderBy(e => e, StringComparer.Ordinal), Is.EqualTo(AllCodes));
            //429 が返ったら、コネクターの要求にも 429 → やり直しが記録されているか (返らない混み具合なら記録だけ)
            if (statuses.Contains(429)) Record("R4 コネクターが受けた 429", HttpLines().Count(e => e.EndsWith("→ 429", StringComparison.Ordinal)).ToString(CultureInfo.InvariantCulture));
        }
    }
}
