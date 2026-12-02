using Codeer.LowCode.Blazor.Connectors.DeskNets.Designer;
using Codeer.LowCode.Blazor.DataIO.Db;
using Codeer.LowCode.Blazor.DbAccess;
using Codeer.LowCode.Blazor.Designer;
using Codeer.LowCode.Blazor.SystemSettings;

namespace LowCodeApp.Designer
{
    public class DbAccessorFactory : IDbAccessorFactory
    {
        //desknet's NEO のデータソースはコネクターが、それ以外は DbAccessor が受け持つ
        public IDbAccessor Create(DataSource[] dataSources)
            => new DbAccessor(dataSources) { Connectors = DeskNetsDesignerInitializer.CreateConnectors(dataSources) };
    }
}
