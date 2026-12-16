using LowCodeApp.Server.Extras;
using Codeer.LowCode.Blazor.DataIO;
using Codeer.LowCode.Blazor.Extras.Server.Auth;
using Codeer.LowCode.Blazor.Extras.Server.FileManagement;
using Codeer.LowCode.Blazor.DbAccess;
using Codeer.LowCode.Blazor.Connectors.DeskNets.Server;

namespace LowCodeApp.Server.Infrastructure
{
    public class DataService : IAuthenticationContext, IAsyncDisposable
    {
        //モジュールとユーザーの表を読み書きするアクセサ (desknet's NEO のデータソースはコネクター、それ以外は SQL)。
        //ログイン (LoginAccountStore など)・添付ファイルのダウンロードの口にもこれを渡す
        public DbAccessor DbAccess { get; }
        public TemporaryFileManager TemporaryFileManager { get; }
        public CustomizedModuleDataIO ModuleDataIO { get; }
        //このリクエストが使うデザイン (最初に参照した時点の版に固定)
        public RequestDesign Design { get; }
        readonly IHttpContextAccessor? _httpContextAccessor;
        readonly string? _fixedUserId;

        public DataService(IHttpContextAccessor? httpContextAccessor = null, RequestDesign? design = null)
            : this(httpContextAccessor, design, e => DeskNetsUserAccess.Apply(e, httpContextAccessor))
        {
        }

        DataService(IHttpContextAccessor? httpContextAccessor, RequestDesign? design, Func<DeskNetsConnection, DeskNetsConnection> userAccess)
        {
            _httpContextAccessor = httpContextAccessor;
            Design = design ?? new RequestDesign();
            //desknet's NEO のデータソースはコネクターが、それ以外は DbAccessor が SQL で受け持つ。アプリの定義は配られたデザインのメタ情報のファイルから読む
            var metadataFile = DeskNetsMetadataFile.FromDeployedDesign(SystemConfig.Instance.DesignFileDirectory);
            DbAccess = new DbAccessor(SystemConfig.Instance.DataSources)
            {
                Connectors = DeskNetsConnection.FromDataSources(SystemConfig.Instance.DataSources)
                    .Select(e => new DeskNetsConnector(userAccess(e), metadataFile)).ToArray(),
            };
            TemporaryFileManager = new TemporaryFileManager(DbAccess, SystemConfig.Instance.TemporaryFileTableInfo, FileStorageTable.Storages, this);
            ModuleDataIO = new CustomizedModuleDataIO(Design.DesignData, this, DbAccess, TemporaryFileManager);
        }

        //リクエストの外 (ジョブなど) で、そのユーザーの権限で使う DataService。
        //asSignedInUser = desknet's NEO も、その利用者の今のログインのアクセスキーで読み書きする (DeskNetsLogin の UseUserAccess のとき。利用者の依頼で自由に読む AI チャット用)。
        //false ならアプリが決めた処理 (ジョブ・再索引) として、連携用のアクセスキーで読み書きする
        public DataService(string userId, bool asSignedInUser = false)
            : this(null, null, e => asSignedInUser ? DeskNetsUserAccess.ApplyRemembered(e, userId) : e)
            => _fixedUserId = userId;

        public Task<string> GetCurrentUserIdAsync()
            => Task.FromResult(_fixedUserId ?? LoginPrincipal.GetUserId(_httpContextAccessor?.HttpContext?.User));

        public async ValueTask DisposeAsync()
            => await DbAccess.DisposeAsync();
    }
}
