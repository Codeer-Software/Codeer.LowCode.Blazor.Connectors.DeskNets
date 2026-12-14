# Codeer.LowCode.Blazor.Connectors.DeskNets

[Elaphos](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Manual) (NuGet: `Codeer.LowCode.Blazor`) のモジュールを、desknet's NEO の AppSuite のアプリに結び付けるコネクターです。

desknet's NEO をデータソースの 1 つとして登録すると、DB のテーブルと同じ手順で AppSuite のアプリからモジュールを作れます。
一覧・検索・詳細・保存といったいつもの操作が、そのまま AppSuite のデータの読み書きになります。

- 一覧・検索・件数・作成・更新・削除は AppSuite API
- 認証は連携用の利用者のアクセスキー
- 表部品は親のモジュールの一覧として、親と一緒に読み書き
- 楽観ロックは AppSuite の版で、AppSuite が古い版の更新を弾く
- desknet's NEO のアカウントでアプリにログインする部品 (アカウントの確認) つき
- 添付ファイルの一覧・ダウンロード・追加・削除ができるフィールドつき
- desknet's NEO 側へのカスタマイズの配備は不要 (アプリの定義の取得に V9.6 以降が要ります)

> この版は実物の desknet's NEO での動作確認がまだ済んでいません (テストの相手は HTTP の偽物と手元で動くモックだけです)。検証用の desknet's NEO の環境で動作を確かめてから使ってください。

## 使い方

アプリ (サーバー) に `Codeer.LowCode.Blazor.Connectors.DeskNets.Server`、デザイナに `Codeer.LowCode.Blazor.Connectors.DeskNets.Designer` を追加します。
添付ファイルのフィールドを使うときは、アプリの画面のプロジェクトに `Codeer.LowCode.Blazor.Connectors.DeskNets` も追加します (組み込みは [Docs/DeskNets.md](Docs/DeskNets.md) の「添付ファイル」)。

データソースに desknet's NEO の接続を書き、

```json
{
  "Name": "DeskNets",
  "DataSourceType": "Connector",
  "ConnectionString": "Provider=DeskNets;Url=https://example.com/cgi-bin/dneo/dneo.cgi;AccessKey=<アクセスキー>;Apps=Customers:@customers,Orders:15:Alias"
}
```

アプリとデザイナの `DbAccessor` の `Connectors` に、コネクターを渡します。

```csharp
//アプリ (サーバー。アプリの定義は、デザインと一緒に配られたメタ情報のファイルから読む)
var metadataFile = DeskNetsMetadataFile.FromDeployedDesign(designFileDirectory);
var dbAccess = new DbAccessor(dataSources)
{
    Connectors = DeskNetsConnection.FromDataSources(dataSources).Select(e => new DeskNetsConnector(e, metadataFile)).ToArray(),
};

//デザイナ (アプリの定義は、Tools > desknet's NEO のメタ情報を更新 でプロジェクトに保存したファイルから読む)
var deskNets = new DbAccessor(dataSources) { Connectors = DeskNetsDesignerInitializer.CreateConnectors(dataSources) };
```

デザイナのアプリの `OnStartup` では、`base.OnStartup` の前に `DeskNetsDesignerInitializer.Initialize(DesignerEnvironment)`、後に `DeskNetsDesignerInitializer.Setup(DesignerEnvironment)` を呼びます。

設定の項目・モジュールの作り方・動きと制限は [Docs/DeskNets.md](Docs/DeskNets.md) にあります。

desknet's NEO の環境が無くても、手元で動くモック (`dotnet run --project Source/DeskNets.Mock`) にアプリとデザイナをつないで試せます。使い方と、実物と違う点は [Docs/DeskNetsMock.md](Docs/DeskNetsMock.md) にあります。

コネクターを組み込んだ Web アプリとデザインのサンプルが `Source/Example` にあります。モックにつないで動かす手順は [Docs/Example.md](Docs/Example.md) にあります。

## 制限

- desknet's NEO への保存はデータ 1 件ごとに確定し、ロールバックしません
- AppSuite の絞り込み条件で表せない検索・並び (または・複数の列の並びなど) と集計は、条件に合うデータを読んでコネクターが処理します (読む件数に上限があります)
- 値が複数の部品 (チェックボックス・ユーザー選択など) は、検索に「空欄」しか使えません
- SQL・ストアドプロシージャ (ExecuteSqlField・QueryField) は使えません
- 楽観ロックのあるモジュールでも、削除は版を確かめません

ほかの制限は [Docs/DeskNets.md](Docs/DeskNets.md) の「制限」にあります。

## ライセンス

MIT
