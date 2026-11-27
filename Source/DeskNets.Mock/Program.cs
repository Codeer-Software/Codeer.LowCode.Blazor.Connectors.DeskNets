using DeskNets.Mock;
using System.Text.Json;

//desknet's NEO / AppSuite の API のモック。
//  dotnet run --project Source/DeskNets.Mock [-- --urls http://localhost:5086] [--data <mock-data.json>]
var builder = WebApplication.CreateBuilder(args);
builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);
if (string.IsNullOrEmpty(builder.Configuration["urls"])) builder.WebHost.UseUrls("http://localhost:5086");

var dataPath = builder.Configuration["data"];
dataPath = string.IsNullOrEmpty(dataPath) ? Path.Combine(AppContext.BaseDirectory, "mock-data.json") : Path.GetFullPath(dataPath);
MockDeskNets mock;
try
{
    mock = MockDeskNets.FromFile(dataPath);
}
catch (Exception e) when (e is InvalidDataException || e is JsonException || e is IOException)
{
    Console.Error.WriteLine($"データのファイルを読めません ({dataPath}): {e.Message}");
    return 1;
}

var app = builder.Build();
app.MapMockDeskNets(mock);

app.Lifetime.ApplicationStarted.Register(() =>
{
    var url = app.Urls.FirstOrDefault(e => e.StartsWith("http://", StringComparison.OrdinalIgnoreCase)) ?? app.Urls.FirstOrDefault() ?? "http://localhost:5086";
    var uri = new UriBuilder(url);
    if (uri.Host is "0.0.0.0" or "[::]" or "::" or "+" or "*") uri.Host = "localhost";
    var host = uri.Uri.GetLeftPart(UriPartial.Authority);

    Console.WriteLine();
    Console.WriteLine("desknet's NEO (AppSuite API) のモックを起動しました");
    Console.WriteLine($"  ログインの URL (コネクターの Url): {host}{MockDeskNets.BasePath}/dneo.cgi");
    Console.WriteLine($"  API: {host}{MockDeskNets.BasePath}/appsr.cgi・dneor.cgi・zrconst.cgi・appsuite.cgi");
    Console.WriteLine($"  状態の確認・リセット: {host}{MockDeskNetsEndpoints.ControlPath}/requests・/reset (POST)・/settings・/faults");
    Console.WriteLine("データ: " + dataPath);
    Console.WriteLine();
    Console.WriteLine("アプリ:");
    foreach (var a in mock.Apps)
    {
        Console.WriteLine($"  {a.Id} {a.Name}{(a.Alias.Length > 0 ? $" (@{a.Alias})" : "")} 部品の指定: {(a.UseFieldAlias ? "部品識別子" : "部品名")}");
    }
    Console.WriteLine("利用者 (ログイン ID / パスワード / アクセスキー):");
    foreach (var u in mock.Users) Console.WriteLine($"  {u.LoginId} / {u.Password} ({u.Name}){(u.AccessKeys.Count > 0 ? " キー " + string.Join(", ", u.AccessKeys) : "")}");
    Console.WriteLine();
    Console.WriteLine("データはこのプロセスの中だけにあります。止めると初期データに戻ります。終了は Ctrl+C。");
    Console.WriteLine();
});

app.Run();
return 0;

/// <summary>テストから WebApplicationFactory などで立てるための宣言。</summary>
public partial class Program { }
