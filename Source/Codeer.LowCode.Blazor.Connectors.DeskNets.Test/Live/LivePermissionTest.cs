using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.DesignLogic;
using Codeer.LowCode.Blazor.Repository;
using Codeer.LowCode.Blazor.Repository.Data;
using Codeer.LowCode.Blazor.Repository.Match;
using System.Globalization;
using static Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness.MockTestUtil;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Live
{
    /// <summary>
    /// K. 権限 (P5 の権限の違うユーザーのアクセスキー: 環境変数 DESKNETS_TEST_ACCESS_KEY_READONLY / _NODELETE / _FIELDPERM / _NOAPP)。
    /// 書き込みは専用ユーザーの接続で作った一時行だけに向け、後始末も専用ユーザーの接続で行う (基準行には書かない)。
    /// </summary>
    public class LivePermissionTest : LiveBase
    {
        protected override DesignData CreateDesign()
        {
            var d = new DesignData();
            LiveDesigns.AddAllParts(d);
            return d;
        }

        (TestDbAccessor Accessor, ModuleDataIO IO, DeskNetsConnector Connector, DeskNetsConnection Connection) Other(string env)
        {
            var key = RequireEnv(env, "P5");
            var (connection, connector, accessor, io) = CreateIO(ConnectionString(key: key));
            return (accessor, io, connector, connection);
        }

        static string Result(ModuleSubmitResult r) => string.IsNullOrEmpty(r.ExceptionMessage) ? "ok" : r.ExceptionMessage;

        [Test, Order(1)]
        public async Task K1_閲覧だけのユーザーは読めて作成更新削除がエラー()
        {
            var other = Other("DESKNETS_TEST_ACCESS_KEY_READONLY");
            using var _ = other.Accessor;
            var rows = await ListAsync(other.IO, "All", Match("Code.Value", MatchComparison.Like, "ALL-"));
            Assert.That(rows.Select(e => Text(e, "Code")).OrderBy(e => e, StringComparer.Ordinal), Is.EqualTo(AllCodes));

            var code = NewRunCode();
            try
            {
                var add = (await SubmitAsync(other.IO, Add("All", ("Code", new TextFieldData { Value = code })))).Single();
                Record("K1 作成", Result(add));
                Assert.That(add.ExceptionMessage, Is.Not.Empty);

                var id = await AddRunRowAsync("All", code);
                var update = (await SubmitAsync(other.IO, Update("All", id, ("Text", new TextFieldData { Value = "x" })))).Single();
                Record("K1 更新", Result(update));
                Assert.That(update.ExceptionMessage, Is.Not.Empty);
                var delete = (await SubmitAsync(other.IO, Delete("All", id))).Single();
                Record("K1 削除", Result(delete));
                Assert.That(delete.ExceptionMessage, Is.Not.Empty);
                Assert.That(await ByIdAsync("All", id), Has.Count.EqualTo(1), "消えていない");

                //コネクターの例外の Kind
                var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => other.Connector.DeleteAsync(Harness.Parts.Delete("AllParts", decimal.Parse(id, CultureInfo.InvariantCulture))))!;
                Record("K1 削除 (コネクター)", Describe(e));
                Assert.That(FindDeskNetsException(e)?.Kind, Is.EqualTo(DeskNetsErrorKind.Authentication), "アクセス権が無い (W10008) は Authentication");
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }

        [Test, Order(2)]
        public async Task K2_削除不可のユーザーは作成と更新ができ削除がエラー()
        {
            var other = Other("DESKNETS_TEST_ACCESS_KEY_NODELETE");
            using var _ = other.Accessor;
            var code = NewRunCode();
            try
            {
                var add = (await SubmitAsync(other.IO, Add("All", ("Code", new TextFieldData { Value = code })))).Single();
                AssertSucceeded(add);
                AssertSucceeded((await SubmitAsync(other.IO, Update("All", add.DestinationId, ("Text", new TextFieldData { Value = "K2" })))).Single());
                var delete = (await SubmitAsync(other.IO, Delete("All", add.DestinationId))).Single();
                Record("K2 削除", Result(delete));
                Assert.That(delete.ExceptionMessage, Is.Not.Empty);
                Assert.That(await ByIdAsync("All", add.DestinationId), Has.Count.EqualTo(1));
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }

        [Test, Order(3)]
        public async Task K3_部品の権限で読めない部品は空で書けない部品はエラー()
        {
            var other = Other("DESKNETS_TEST_ACCESS_KEY_FIELDPERM");
            using var _ = other.Accessor;
            var all1 = (await ByIdAsync("All", "1", other.IO)).Single();
            Record("K3 数値 (参照不可)", Num(all1, "Num")?.ToString() ?? "null");
            Assert.That(Num(all1, "Num"), Is.Null);
            Assert.That(Text(all1, "Text"), Is.EqualTo("abc"), "ほかの部品は読める");

            try
            {
                var filtered = await ListAsync(other.IO, "All", MultiMatchCondition.And(Match("Code.Value", MatchComparison.Like, "ALL-"), Match("Num.Value", MatchComparison.GreaterThanOrEqual, 10m)));
                Record("K3 数値 >= 10 で絞る", string.Join(",", filtered.Select(e => Text(e, "Code"))));
            }
            catch (Exception e)
            {
                Record("K3 数値 >= 10 で絞る", Describe(e));
            }

            var code = NewRunCode();
            try
            {
                var add = (await SubmitAsync(other.IO, Add("All", ("Code", new TextFieldData { Value = code }), ("Radio", new TextFieldData { Value = "青" })))).Single();
                AssertSucceeded(add);
                var text = (await SubmitAsync(other.IO, Update("All", add.DestinationId, ("Text", new TextFieldData { Value = "書けない" })))).Single();
                Record("K3 文字 (変更不可) に書く", Result(text));
                Assert.That(text.ExceptionMessage, Is.Not.Empty);
                AssertSucceeded((await SubmitAsync(other.IO, Update("All", add.DestinationId, ("Radio", new TextFieldData { Value = "緑" })))).Single());
                Assert.That(Text((await ByIdAsync("All", add.DestinationId)).Single(), "Radio"), Is.EqualTo("緑"));
            }
            finally
            {
                await CleanupAsync("All", code);
            }
        }

        [Test, Order(4)]
        public async Task K4_アプリに権限の無いユーザーは定義も読み書きもエラー()
        {
            //P5-d のキーが無ければ、閲覧だけのユーザー (P5-a。権限は P2 のアプリだけ) で権限の無い P4 のアプリを読む (同じ「アプリに権限なし」。ユーザー数の上限のため)
            var noAppKey = Environment.GetEnvironmentVariable("DESKNETS_TEST_ACCESS_KEY_NOAPP");
            var (env, table, app) = string.IsNullOrEmpty(noAppKey)
                ? ("DESKNETS_TEST_ACCESS_KEY_READONLY", "RefApp", RefAppId)
                : ("DESKNETS_TEST_ACCESS_KEY_NOAPP", "AllParts", AllPartsApp);
            Record("K4 使ったキー / アプリ", $"{env} / {app}");
            var key = RequireEnv(env, "P5");
            var other = Other(env);
            using var _ = other.Accessor;
            var definition = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => other.Connector.GetTableDefinitionAsync(table))!;
            Record("K4 定義 (get_app)", Describe(definition));
            var error = FindDeskNetsException(definition);
            Assert.That(error?.ErrorNo, Is.Not.Empty, "応答の errorno もそのまま入る");
            //アクセス権の無い応答 (W10008) は Authentication で、版の案内を足さない。ほかの番号なら版の案内を足す
            if (error!.ErrorNo == "-10008")
            {
                Assert.That(error.Kind, Is.EqualTo(DeskNetsErrorKind.Authentication));
                Assert.That(definition.Message, Does.Not.Contain("V9.6"));
            }
            else Assert.That(definition.Message, Does.Contain("V9.6"));

            var appId = app.ToString(CultureInfo.InvariantCulture);
            var noApp = await RawPostAsync("appsr", key, ("action", "list_data"), ("app_id", appId), ("limit", "1"));
            Record("K4 一覧 (list_data)", $"HTTP={noApp.Status} {StatusOf(noApp.Body)}");
            var detail = await RawPostAsync("appsr", key, ("action", "get_data"), ("app_id", appId), ("data_id", "1"));
            Record("K4 詳細 (get_data)", $"HTTP={detail.Status} {StatusOf(detail.Body)}");
            var insert = await RawPostAsync("appsr", key, ("action", "insert_data"), ("app_id", appId), ("{{試験コード}}", NewRunCode()));
            Record("K4 作成 (insert_data)", $"HTTP={insert.Status} {StatusOf(insert.Body)}");
            Assert.That(new[] { noApp.Body, detail.Body, insert.Body }.Select(StatusOf), Has.All.Contains("status=ng"));
        }

        [Test, Order(5)]
        public async Task K5_誤ったアクセスキーの応答の形()
        {
            var wrong = AccessKey[..^1] + (AccessKey[^1] == 'x' ? 'y' : 'x');
            var raw = await RawPostAsync("appsr", wrong, ("action", "get_app"), ("app_id", "1"));
            Record("K5 誤ったキーで get_app", $"HTTP={raw.Status} {StatusOf(raw.Body)}");
            var (_, connector, accessor, _) = CreateIO(ConnectionString(key: wrong));
            using (accessor)
            {
                var e = Assert.ThrowsAsync(Is.InstanceOf<Exception>(), () => connector.GetTableDefinitionAsync("AllParts"))!;
                //キーは出力に出さない (Describe はメッセージだけ)
                Record("K5 コネクター", Describe(e).Replace(wrong, "<key>"));
                //実物 (V9.7) は本文なしの HTTP 403 で返す
                Assert.That(raw.Status, Is.EqualTo(403));
                Assert.That(FindDeskNetsException(e)?.Kind, Is.EqualTo(DeskNetsErrorKind.Authentication));
                Assert.That(e.Message, Does.Not.Contain("V9.6"), "認証の失敗に版の案内を足さない");
            }
        }

        [Test, Order(6)]
        public async Task K6_存在しないデータIDの詳細は0行()
        {
            var raw = await RawPostAsync("appsr", null, ("action", "get_data"), ("app_id", AllPartsApp.ToString(CultureInfo.InvariantCulture)), ("data_id", "999999999"));
            Record("K6 無い ID の get_data", $"HTTP={raw.Status} {StatusOf(raw.Body)}");
            Assert.That(await ByIdAsync("All", "999999999"), Is.Empty);
            Assert.That(HttpLines(), Has.Some.Contains("action=get_data").And.Some.Contains("action=list_data"), "get_data の ng のあと list_data で確かめる");
        }
    }
}
