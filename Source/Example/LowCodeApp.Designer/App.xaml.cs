using Codeer.LowCode.Blazor.Connectors.DeskNets.Designer;
using Codeer.LowCode.Blazor.Designer;
using Codeer.LowCode.Blazor.Extras.Designer;
using Microsoft.Extensions.DependencyInjection;
using System.Windows;

namespace LowCodeApp.Designer;

public partial class App : DesignerApp
{
    protected override void OnStartup(StartupEventArgs e)
    {
        //DB への接続 (desknet's NEO のデータソースは DbAccessorFactory で包む)
        Services.AddSingleton<IDbAccessorFactory, DbAccessorFactory>();

        //Extras のフィールド (Example/Design のユーザーモジュールのログイン設定)
        ExtrasDesignerInitializer.Initialize(BlazorRuntime);

        //desknet's NEO: AI 用の仕様ドキュメントの登録と、メタ情報をファイルから読む設定。base.OnStartup より前に呼ぶ
        DeskNetsDesignerInitializer.Initialize(DesignerEnvironment);

        base.OnStartup(e);

        //desknet's NEO: メニュー Tools > desknet's NEO のメタ情報を更新。base.OnStartup の後に呼ぶ
        DeskNetsDesignerInitializer.Setup(DesignerEnvironment);
    }
}
