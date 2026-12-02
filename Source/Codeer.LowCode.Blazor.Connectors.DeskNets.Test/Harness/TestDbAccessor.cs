using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DbAccess;
using Codeer.LowCode.Blazor.SystemSettings;

namespace Codeer.LowCode.Blazor.Connectors.DeskNets.Test.Harness
{
    /// <summary>
    /// テストで使う DbAccessor (コネクターは Connectors で渡す)。表の定義のキャッシュを持たない。
    /// DbAccessor の既定のキャッシュはプロセスで 1 つ (データソース名と表名で引く) なので、同じデータソース名 "DN" で表の中身が違うハーネスの間で定義が混ざらないようにする。
    /// </summary>
    public sealed class TestDbAccessor(DataSource[] dataSources) : DbAccessor(dataSources)
    {
        public override DbTableDefinitionCache? DbTableDefinitionCache => null;
    }
}
