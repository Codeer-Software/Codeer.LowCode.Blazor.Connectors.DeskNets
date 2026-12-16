# Codeer.LowCode.Blazor.Connectors.DeskNets - Project Guide

引き継ぎの入口は `Docs/Handover.md` (人が最初に読む文書。いまの状態・準備・次にやること)。

## プロジェクト概要

製品名は Elaphos (旧称 Codeer.LowCode.Blazor。文中の CLB はその略)。パッケージ ID・名前空間・リポジトリ名は `Codeer.LowCode.Blazor` のまま。

Elaphos のモジュールを desknet's NEO の AppSuite のアプリに結び付けるコネクター。
NuGet パッケージ `Codeer.LowCode.Blazor.Connectors.DeskNets.Server` / `Codeer.LowCode.Blazor.Connectors.DeskNets` (画面の添付ファイルのフィールド) / `Codeer.LowCode.Blazor.Connectors.DeskNets.Designer` (MIT) として配布する。

- **ターゲット**: .NET 8.0 / C# (Nullable 有効, ImplicitUsings 有効)
- **本体**: NuGet パッケージ `Codeer.LowCode.Blazor` で参照する (データソースのコネクター `IDataSourceConnector` のある版 = 1.3.76 以降。NetSuite 版と同じ)。ビルドとテストはパッケージだけでできる。
  本体のソース (社内のリポジトリ `Codeer.LowCode.Blazor`。公開していない) は参照用で、直接編集しない。コネクターの約束 (条件の形・空の値・日時・並び・書き込み) は、マニュアルの「データソースのコネクターを作る」
  (https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Manual/blob/main/JP/user_code/data_source_connector.md) にある。本体のソースが手元にあれば `DataIO/Connectors/` の doc コメントが正本
- **作りの手本** (どれも公開リポ。手元に無ければこのリポの隣に clone して読む): `Codeer.LowCode.Blazor.Connectors.Kintone` (https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone 。プロジェクトの分け方・csproj・モック・テストのハーネス・Example・Designer の結線・添付ファイルのフィールド・テーブル = 親の JSON 配列の列・定義のファイル) と
  `Codeer.LowCode.Blazor.Connectors.Pleasanter` (https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Pleasanter 。検索条件を「正確に写せるものだけサーバーに任せ、写せないものは広めに読んでメモリで評価する」作り)。
  本体のコネクターの口への載せ方 (結線・Example・添付のダウンロードの口) は `Codeer.LowCode.Blazor.Connectors.NetSuite` (https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.NetSuite) と同じ。
  結合・集計をメモリで行う部品はコネクターごとの写しで持つ (共通化は先送り)
- **利用者向けドキュメント**: `Docs/DeskNets.md` / モックは `Docs/DeskNetsMock.md` / サンプルは `Docs/Example.md`
- **TODO**: `Docs/TODO.md` (これから対応する予定のもの。TODO はこのファイルに置いて Git で管理する)
- **調査資料**: `Docs/DeskNets-API-Inventory.md` (API 調査) / `Docs/DeskNets-AppSuite-Connector.md` (設計案。外部の調査者の提案で、このリポの決定ではない。採らなかった点は下の「決めてあること」)。
  公式の仕様: [AppSuite API](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html)・[共通 API](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html)・[絞り込み条件](https://www.desknets.com/neo/help_apps/ja_JP/appendix/data_format/001.html)

## リポジトリ構成

```
Source/
├── Codeer.LowCode.Blazor.Connectors.DeskNets.slnx
├── Codeer.LowCode.Blazor.Connectors.DeskNets.Server/   # サーバー側ライブラリ (WPF・ASP.NET に依存しない)
│   ├── DeskNetsConnector.cs           # 本体の IDataSourceConnector の実装 (公開の入口)。表の定義・読み出し・集計・書き込み (作成・更新・削除)
│   ├── DeskNetsConnection.cs          # 接続 1 つ: 認証・送信 (同時実行の制限・再試行・エラー分類)・アプリの定義 (get_app)・レコードの読み書き・利用者のアカウントの確認 (VerifyAccountAsync)
│   ├── DeskNetsAccountResult.cs       # VerifyAccountAsync の結果
│   ├── DeskNetsConnectionSettings.cs  # ConnectionString "Provider=DeskNets;..." の読み取り
│   ├── DeskNetsTableDefinition.cs     # get_app の部品の定義 → 表と列の定義 (部品の種類ごとの列の種類・読み取り専用)
│   ├── DeskNetsMetadataFile.cs        # 定義を保存したファイル (本体のサーバー専用ファイル。デザイナと Web アプリが読む)
│   ├── QueryPlanBuilder.cs / QueryPlans.cs # 本体が渡す部品 (ConnectorSelectQuery / ConnectorAggregateQuery / 条件) → 読み出し・集計の計画 (条件の構文木 FilterNode)
│   ├── DeskNetsFilter.cs              # 条件の構文木 → 絞り込み条件 (filter.item) と「正確か」・読んだ行のメモリでの評価
│   ├── QueryExecutor.cs               # 計画の実行 (ページ・メモリでの絞り込み / 並び / 集計・結合・値を集める条件)
│   ├── DeskNetsValues.cs              # 値の変換 (レコードの JSON ⇔ .NET・フォームに書く値)
│   ├── DeskNetsAttachments.cs / DeskNetsAttachmentFile.cs  # 添付の列の値・添付のダウンロード (GetAttachmentAsync)
│   └── DeskNetsException.cs
├── Codeer.LowCode.Blazor.Connectors.DeskNets/          # 画面用 (Razor クラスライブラリ)。添付ファイルのフィールド (DeskNetsAttachmentsField*) と DeskNetsFieldsInitializer。.Server は参照しない (型名の文字で見分ける)
├── Codeer.LowCode.Blazor.Connectors.DeskNets.Designer/ # デザイナ用 (WPF)。DeskNetsDesignerInitializer と SpecDocs/DeskNets.md
├── DeskNets.Mock/                                      # desknet's NEO / AppSuite の API のモック (ASP.NET Core)。パッケージにしない
├── Codeer.LowCode.Blazor.Connectors.DeskNets.Test/     # NUnit。HTTP の偽物 (Harness/FakeDeskNets) の単体テストと、モック (TestServer) + 本体の ModuleDataIO の結合テスト (Mock*Test・Harness/MockHarness)
├── Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest/ # NUnit の GUI テスト。Example のデザイナを起動して Friendly で操作する (Tools > desknet's NEO のメタ情報を更新)
├── Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest/ # NUnit のブラウザテスト (ヘッドレス Chrome)。Example の Web アプリを別プロセスで起動して操作する
└── Example/                                            # サンプル (パッケージにしない)。モックを相手に動く。動かし方は Docs/Example.md
```

ファイルの分け方は目安 (ほかのコネクターの同じ役目のファイルに揃える)。公開の型の名前は下の「公開の型」のとおりにする。

## ビルド・テスト

```bash
cd Source
MSBUILDDISABLENODEREUSE=1 dotnet build Codeer.LowCode.Blazor.Connectors.DeskNets.Server -m:1
MSBUILDDISABLENODEREUSE=1 dotnet test Codeer.LowCode.Blazor.Connectors.DeskNets.Test -m:1
```

実物の desknet's NEO を相手にした結合テスト (`LiveTest`・カテゴリ `DeskNetsLive`) は、環境変数 `DESKNETS_RUN_LIVE=1`・`DESKNETS_TEST_URL` (dneo.cgi の URL)・`DESKNETS_TEST_ACCESS_KEY` があるときだけ接続する (無ければ飛ばす。`DESKNETS_RUN_LIVE=1` で値が無ければ設定不足で失敗)。
`DESKNETS_LIVE_TRACE=1` で、失敗したテストの出力に応答の本文の先頭を出す (要求の本文・ヘッダーは出さない)。
**テスト環境を何も無い状態から作る手順 (アプリ・部品・基準のデータ・ユーザー・接続情報の置き方・流し方) は `Docs/TestEnvironment.md`。** 担当者と会話しながらその文書の順に進める。
追加の実機テスト (`Live/`) は、ほかに `DESKNETS_TEST_LOGIN_ID`・`DESKNETS_TEST_PASSWORD`・`DESKNETS_TEST_ACCESS_KEY_READONLY` / `_NODELETE` / `_FIELDPERM` (/ `_NOAPP`) を使う。準備と項目は `Docs/DeskNets-Live-Test-Extended.md`。
実機に書いてよいのは、テストが作る `CLB-RUN-<GUID>` の一時行と、P2 のアプリに置いてある `CLB-BULK-0001`〜`1200` だけ (基準行は読むだけ)。`L2` は誤ったパスワードを 1 回送る (同じ実行の `L5` が正しいログインをする。ロックまでの回数の設定は確かめていない)。

`.Designer` と `Example/LowCodeApp.Designer` は WPF なので dotnet CLI ではなく VS の MSBuild でビルドする
(`"C:/Program Files/Microsoft Visual Studio/2022/Professional/MSBuild/Current/Bin/MSBuild.exe" <csproj> -restore -m:1 -v:m -p:UseSharedCompilation=false`。パスは手元の Visual Studio の版・エディションに合わせる)。

### GUI テスト (DesignerTest)

`DesignerTest` も WPF なので VS の MSBuild でビルドする (DesignerTest をビルドすると Example のデザイナも先にビルドされる)。
テストの実行は別コマンドで `dotnet test --no-build`。

```bash
cd Source
MSBUILDDISABLENODEREUSE=1 "C:/Program Files/Microsoft Visual Studio/2022/Professional/MSBuild/Current/Bin/MSBuild.exe" Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest/Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest.csproj -restore -m:1 -v:m -p:UseSharedCompilation=false
dotnet test Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest/bin/Debug/net8.0-windows/Codeer.LowCode.Blazor.Connectors.DeskNets.DesignerTest.dll --no-build --filter "TestCategory!=DeskNetsLive"
```

- 実行するとデザイナの画面が実際に立ち上がる (テストごとに起動して閉じる)。操作中はマウス・キーボードに触らない
- CLB のライセンスを登録したマシンで動かす (起動時のライセンス確認を通る前提)
- モックはテストのプロセスの中で Kestrel に立てる (127.0.0.1 の空きポート・テストの間だけ)。部品を足す・消すときは、データの JSON を差し替えて同じポートで立て直す
  (`MockDeskNets.AddField` は使わない: 参照データ一覧のあるアプリで呼ぶと、その一覧の部品が呼ぶたびに重なって get_app に出る)
- デザインのプロジェクトはテストごとの一時フォルダに `Example/Design` を写したもの (Example/Design そのものは変えない)。設定 `designer.settings.Development.json` はその写しに書き、テストの後にフォルダごと消す
- 1 回の起動に上限 (120 秒) があり、超えるとそのテストが起動したデザイナだけを止める (プロセス名で一括に止めない)
- WebView (Blazor) の中は WPF のラッパーで触れないので、表からのモジュール作成とデザインチェックは対象プロセスの中の API を直接呼ぶ
  (作成は DB から取り込むときと同じ変換 `DbColumnFieldConverter.ConvertForModule` + デザイナの保存)
- 更新したメタ情報のファイルは `Example/Design/ServerFiles/desknets.DeskNets.metadata.json` と同じ内容になることを確かめる (モックの定義を変えたら、Example のファイルもメニューで更新し直す)
- 接続文字列の誤りのテスト (`UpdateMetadata_WithInvalidConnectionString_*`): 誤りのあるデータソースは飛ばし、デザインチェックで知らせる (デザイナは落ちない)
- 実物の desknet's NEO (`Live_*`・カテゴリ `DeskNetsLive`) は、上の `LiveTest` と同じ環境変数のときだけ。接続文字列 (`Apps=LiveCases:1:Name`) を一時フォルダの設定に書いてメタ情報を更新するだけで、データは書かない。キー・URL はテストの出力に出さない

### ブラウザのテスト (SeleniumTest)

```bash
cd Source
MSBUILDDISABLENODEREUSE=1 dotnet build Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest -m:1
dotnet test Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest --no-build
```

- ビルドすると Example の Server も同じ構成 (Debug / Release) でビルドされ、テストはその出力 (`bin/<構成>/net10.0`) を `dotnet` で起動する。CLB のライセンスを登録したマシンで動かす
- モックはテストのプロセスの中で Kestrel に立てる (127.0.0.1 の空きポート)。一時フォルダに SQLite (`Example/Data/main.sql`) と App.zip (`Example/Design` から作る) を作り、設定は環境変数で Web アプリに渡す
- 一覧・検索はモックの初期データ (mock-data.json) を前提にしている。保存の結果はモックのデータ (`MockDeskNets.GetRecords` など) で確かめる
- 画面の変化は条件待ち (上限 30 秒 = `WebDriverManager.WaitTimeout`)。超えたらフリーズとして失敗にする。失敗するとスクリーンショット (出力の `TestResults`) とサーバーの出力が残る
- モックのシナリオ (`Scenario`) は SetUpFixture (`ScenarioSetUp`) がモック・Web アプリ・Chrome を 1 つずつ立てる。desknet's NEO のアカウントでのログイン (`DeskNetsLoginTest`) は Chrome だけ別に立てる
- 実物の desknet's NEO (`Live/LiveCaseTest`・カテゴリ `DeskNetsLive`) は、上の `LiveTest` と同じ環境変数のときだけ (無ければ Ignore)。`Example/Design` を一時フォルダに写し、
  実機のアプリを指すモジュール `Live/LiveCase.mod.json` とメニューを足し、写しのメタ情報を実機の get_app から作り直して (`DeskNetsMetadataFile.UpdateAsync`。Example の Web アプリは表の定義をメタ情報のファイルから読む) から起動する。
  基準行は読むだけ。書くのは `CLB-RUN-<GUID>` の一時行だけで、失敗しても後始末 (コネクターで直接削除) する。キー・URL はテストの出力に出さない (サーバーの出力は伏せてから出す)

### リリース (NuGet)

- パッケージは 3 つ (`.Server`・無印・`.Designer`)。版は 3 つの csproj の `<Version>` (いま `.Server` 0.2.2・無印 / `.Designer` 0.2.1。0.2.1 までは nuget.org へ公開済み)。変わったパッケージだけ上げる
- `GeneratePackageOnBuild` なので、Release でビルドすると各プロジェクトの `bin/Release` に nupkg ができる。`.Designer` が WPF なので VS の MSBuild で `-restore -t:Rebuild -p:Configuration=Release -m:1`
  (0.1.0 は Visual Studio 2026 (18) の MSBuild で作った)。`.Designer` は `.Server` と無印をプロジェクト参照しているので、片方を変えたら `.Designer` も作り直す
- 公開する前に nuget.org でその版がまだ無いことを確かめる (公開済みの版の番号で作り直さない)。同じ版を手元で作り直したら、NuGet のグローバル パッケージ フォルダの `codeer.lowcode.blazor.connectors.desknets*` を消してから使う
- `PackageReleaseNotes` は英語で、その版の変更だけを短く書く (前の版の分は消す)
- コミットの前に、接続先のホスト名・アクセスキー・パスワード・ログイン ID の実物が差分に入っていないことを確かめる (公開リポ)

## 設計: 本体のデータソースのコネクター (IDataSourceConnector) の実装

本体は、モジュールの読み書きを「表と列の言葉のデータ操作」(リンク → 結合・一覧の項目での条件 → exists・権限と論理削除の除外 → 条件に合成) に直した部品を
コネクター (`IDataSourceConnector`。名前空間 `Codeer.LowCode.Blazor.DataIO.Connectors`) に渡す。このリポはそれを AppSuite の API に訳す `DeskNetsConnector` を持つ。
**SQL は読まない・作らない** (以前の版は IDbAccessor を包んで本体の SQL を読み直していた。その部分は捨てた)。

```
ModuleDataIO (認可・インターセプタ・一覧/保存の組み立て = 本体のまま)
  └─ ModuleDataIOForDb がデータソースを見る (IDbAccessor.GetConnector)
       ├─ コネクターのデータソース → 部品 (ConnectorSelectQuery / ConnectorAggregateQuery / Insert / Update / Delete)
       │     └─ DeskNetsConnector → QueryPlanBuilder (計画) → QueryExecutor / 書き込み → DeskNetsConnection (HTTP)
       └─ それ以外 → SQL → DbAccessor
```

結線はホストが `new DbAccessor(dataSources) { Connectors = connectors }` (DbAccess パッケージ) でコネクターを渡す。connectors は接続ごとの `new DeskNetsConnector(connection, metadataFile)`
(`DeskNetsConnection.FromDataSources(dataSources)` と `DeskNetsMetadataFile.FromDeployedDesign(designFileDirectory)`)。DI の登録は要らない。
ほかの製品のコネクターも同じ配列に並べられる。

### 設定

データソース (本体の DataSources) に書く。`DataSourceType` は `Connector` (本体の「SQL のデータソースではない」種別)。desknet's NEO のデータソースかどうかは `Provider=DeskNets;` で見分ける。

```
Provider=DeskNets;Url=https://example.com/cgi-bin/dneo/dneo.cgi;AccessKey=<アクセスキー>;Apps=Projects:@projects,Tasks:15
```

| キー | 内容 |
|---|---|
| `Provider` | `DeskNets` 固定 |
| `Url` | desknet's NEO のログインの URL (`.../dneo.cgi`・Windows 版は `.../dneo.exe` など)。API はこの URL のファイル名の拡張子より前をモジュール名 (`appsr`・`dneor`・`zrconst`) に置き換えて呼ぶ (ディレクトリと拡張子は URL のまま・決め打ちにしない)。`https://` 必須 (`http://` は `localhost` / `127.0.0.1` だけ = モック用)。クエリ・フラグメント・ユーザー名は不可 |
| `AccessKey` | 連携用の利用者のアクセスキー (管理者がアクセスキー設定で発行したもの)。接続文字列ごと秘密として扱う |
| `Apps` | `表名:アプリ[:Name\|Alias]` をカンマで並べる。表名はこの設定で付ける名前 (モジュールの DbTable。英数字と `_`)。アプリは数値のアプリケーション ID か `@アプリケーション識別子`。3 つ目はそのアプリの部品の指定のしかた (省略は `FieldKey`) |
| `FieldKey` | `Name` (既定) か `Alias`。AppSuite の [アプリケーション設定 > API 設定] の「部品識別子でデータの取得、設定を行う」がオンのアプリは `Alias`。API の応答からは見分けられないので設定で書く |
| `AccessKeyIn` | `Header` (既定。`X-Desknets-Auth`) か `Parameter` (フォームの `access_key`。ヘッダーでキーを受け取れない Web サーバー用) |
| `BasicUser` / `BasicPassword` | Web サーバーの Basic 認証 (あるときだけ) |
| `MaxRows` | ページングなしの読み出し・メモリで評価する読み出し・集計で読む行数の上限 (既定 10000。超えたら黙って切らずにエラー) |
| `MaxListFields` | 一覧 (list_data) の 1 回の要求で `fields` に書く要素の数の上限 (データ ID の部品と版も数える。既定 50 = クラウド版の上限。`0` で上限なし = パッケージ版) |
| `TimeoutSeconds` | 1 要求のタイムアウト (既定 100) |

書き方の誤りは黙って既定値にしない (`DeskNetsException`)。メッセージにアクセスキー・パスワードを入れない。

### 公開の型

| 型 | 内容 |
|---|---|
| `DeskNetsConnector(DeskNetsConnection connection, DeskNetsMetadataFile? metadataFile = null)` | 本体の `IDataSourceConnector` の実装 (接続 1 つ = データソース 1 つ)。`metadataFile` を渡すと表の定義 (列の契約) をそのファイルから読む (ファイルに無い表は「表が無い」)。null なら表ごとに最初の 1 回 get_app から作る |
| `static DeskNetsAttachments.GetAttachmentAsync(IDbAccessor db, ModuleDataIO io, DesignData designData, string? moduleName, string? id, string? fieldName, string? attachmentId)` | 添付のフィールドのファイル 1 つを現在の利用者の権限で読む (ホストのダウンロードの Controller が呼ぶ)。`db` は io に渡したアクセサ (コネクターを渡した `DbAccessor`)。読めなければ null (理由は区別しない・例外を投げない。ログインした人のキーが切れたときも null = リンクは download 属性つきで、エラーの本文を返しても利用者に見えないので投げない) |
| `DeskNetsAttachmentFile` | `GetAttachmentAsync` の結果 (`FileName`・`Content`) |
| `DeskNetsConnection` | `DeskNetsConnection(DeskNetsConnectionSettings)` / `static List<DeskNetsConnection> FromDataSources(IEnumerable<DataSource>)` (同じ設定には同じ接続) / `Settings` / `VerifyAccountAsync(loginId, password, cancellationToken)` |
| `DeskNetsConnectionSettings` | `FromDataSource(DataSource)` (desknet's 用でなければ null)・各設定のプロパティ・`ProviderName` |
| `DeskNetsMetadataFile` | `FromProject(projectDirectory)` / `FromDeployedDesign(designFileDirectory)` / `static UpdateAsync(DeskNetsConnection, projectDirectory)` |
| `DeskNetsException` | `Kind` (`DeskNetsErrorKind`: Authentication / NotFound / InvalidRequest / NotSupported / ServiceUnavailable / WriteResultUnknown / Unknown)・`StatusCode` (HTTP)・`ErrorNo` / `ErrorMessage` / `ErrorMessageAdd` (応答の errorno / errormessage / errmsgadd) |
| `DeskNetsAccountResult` / `DeskNetsAccountStatus` | `Status` (Succeeded / InvalidCredentials / Failed)・`UserId`・`Name`・`Message` |

デザイナ (`DeskNetsDesignerInitializer`): `CreateConnectors` は接続文字列に誤りがあるデータソースを飛ばす (例外にするとプロジェクトを開いた時点でデザイナが止まる)。誤りはモジュールが使うデータソースだけデザインチェック (`AppSettingsDesignCheckInfo`) とメタ情報の更新のエラーで知らせる。
`Setup` は本体の列の変換 (`AddDbColumnTransformHandler`) を足す: desknet's NEO のデータソースの `$id` → システムの Id (`IdFieldDesign`・Name = Id)、`$revision` → システムの楽観ロック (`IncrementVersion` = true)、`RawDbTypeName` が `desknets_files` の列 → `DeskNetsAttachmentsFieldDesign`。

表と列の定義の型・計画 (`QueryPlans`)・実行 (`QueryExecutor`) は internal (外へは定義のファイルと本体の DbTableDefinition で見せる)。画面のフィールドのパッケージは Kintone 版と同じ 5 つ (`DeskNetsAttachmentsFieldDesign` / `FieldData` / `Field` / `FieldComponent` / `DeskNetsFieldsInitializer`)。

### 名前の対応

- 表名 (DbTable) = `Apps` で付けた名前
- 列名 (DbColumn) = そのアプリの部品のキー (`FieldKey` が `Name` なら部品名、`Alias` なら部品識別子。日本語もそのまま)。`Alias` のアプリでは識別子の無い部品は列にしない (API が返さない。システムの部品でなければメタ情報の更新のときに警告として出す)
- レコードのデータ ID = `$id`、版 = `$revision` (どちらもこのコネクターが付ける名前)。データ ID の部品 (種類 `id`・`system` = on・参照部品でない・表の中でない最初のもの) は自分のキーでは列にせず `$id` として見せる。
  応答のレコードからデータ ID を読むキーはこの部品のキー。見つからないアプリは定義のエラー (理由を書く)
- 部品のキーが重なる (同じ名前が 2 つ)・`$id` / `$revision` と重なる・`.` や `"` を含むものは列にせず、メタ情報の更新のときに警告として出す
- キーに `#`・`{{`・`}}` を含む部品は読み取り専用にして警告する (`{{キー}}` に書くと、`#` より後ろを desknet's NEO が「重複を避ける文字」として外し、別の部品に書いてしまう)
- 読んだ行にデータ ID が無ければエラー (ID の部品のキーが定義と違う。同じ行として黙って捨てない)
- 絞り込み (`filter`) と並び (`sort_field_id`) は数値の部品 ID で書く決まり。部品 ID は環境 (開発・本番) で違うことがあるので定義のファイルには持たず、
  **実行時にアプリごとに最初の 1 回 `get_app` を呼んで「部品のキー → 部品 ID」を引いて接続が生きている間持つ** (定義のファイルは列の契約 = 名前と種類、部品 ID は接続先のもの)。
  定義にある列のキーが接続先に無ければ、その列を条件・並びに使ったときに `NotFound` (列の名前と「メタ情報を更新して配り直す」を書く)。別の部品には絶対に当てない
- `get_app` は V9.6 以降。失敗したら「アプリの定義の取得には desknet's NEO V9.6 以降が必要」をメッセージに足す (権限のエラーと混ぜない = 応答の errorno / errormessage もそのまま入れる)。認証・権限の失敗 (`Authentication`) には足さない (版と関係ない)
- `status` = ng の `Kind` は Unknown。ただし errorno -10008 (W10008 アクセス権がありません。実機で確認) だけは Authentication。ほかの errorno は公開の仕様に無いので種類を当てない (HTTP 401 / 403 も Authentication)

### 型 (DeskNetsTableDefinition)

| 部品 (get_app の type) | 列 | 備考 |
|---|---|---|
| textbox / textarea / richeditor / radio / select | string | 空の文字は null |
| checkbox / listbox | string (文字の JSON 配列) | API の値はタブ区切り。読むと `["a","b"]`、空は null。書くときは文字の JSON 配列 (タブ区切りにして送る。値にタブがあれば InvalidRequest) |
| number | decimal | カルチャに依らず読む。読めない値はエラーにせず null にしない = `InvalidRequest` でなく応答のエラー (Unknown) |
| id (`$id` 以外) | decimal・読み取り専用 | |
| date | DateOnly | `yyyy-MM-dd` |
| time | TimeOnly | API の値は 0:00:00 からの秒数 (読む・書く両方) |
| datetime | DateTime (種類なし) | 読む `yyyy-MM-ddTHH:mm:ss`・書く `yyyy-MM-ddTHH:mm` (秒は切り捨て)。タイムゾーンの変換をしない。列型名は `datetime`・`IsUtcInstant` は立てない (SaveAsUtc はオフのまま使う) |
| users / groups | string (JSON 配列 `[{"id","name"}]`) | 空は null。書くときは `[{"id"}]` か ID の文字の配列 (ID をタブ区切りにして送る) |
| user (登録者・更新者) | string (同じ形)・読み取り専用 | |
| files | string (JSON 配列 `[{"id","name","contentType","size"}]`) | 列型名 `desknets_files`。応答の `url` は列の値に入れない (画面へ出さない)。書き方は下の「添付ファイル」 |
| expression (自動計算) | string・読み取り専用 | 計算結果の種類は定義からは分からないので文字。値がエラー (hint つき) なら null |
| input_list (表部品) | string (行の JSON 配列) | 下の「表部品」 |
| rel_list (参照データ一覧) | string (行の JSON 配列)・読み取り専用 | 詳細 (get_data) でだけ値が入る |
| 参照部品 (`is_ref` = on) | 参照先の種類の列・読み取り専用 | `rel_field` (参照エラー) は string |
| 知らない種類 | string・読み取り専用 | メタ情報の更新のときに警告として出す (ほかの列は取り込む) |

- 読み取り専用 (`IsReadOnly`): `$id` / `$revision`・`readonly` = on・`system` = on・`is_ref` = on・上の表で読み取り専用のもの。作成で値があればエラー (null は送らない)、更新の対象に入っていたらエラー
- 列の定義は全部 null 可 (必須かどうかは AppSuite のアプリの設定が決める。定義からは取り込まない)。本体は空の値を null のまま渡す
- 値に `error` (unauthorized / reference_error / under_maintenance) が付いた部品は null として読む
- 選択肢 (`options`・`allow_other`)・時刻の単位 (`time_unit`) は定義のファイルに入れる (画面へは Enum の定義に写す。実行時は使わない)

### 読み出し: 本体の条件 → 絞り込み条件とメモリでの評価

AppSuite の絞り込み条件 (`filter.item`) は「部品 1 つ・演算子 1 つ」の並びの AND だけで、OR・NOT・括弧が無い。
本体が渡す条件 (`ConnectorCondition` の木。否定は葉まで押し下げ済み・定数は畳み済み・比較の値に null は来ない) を `QueryPlanBuilder` が構文木 (`FilterNode`) に直し、
**正確に写せる条件だけ filter に書く。写せない条件があれば、写せる分だけで広めに読み、読んだ行に条件の全体をメモリで評価する (3 値の論理 = 空の値との比較は不明)。**

- 正確なとき (条件の全部が正確に写せた・並びがサーバーに任せられる): ページ・件数ともサーバー (`list_data` の `offset` / `limit`、件数は `count_data` の `allcnt`)。1 回 5000 行までなので、それより大きいページは続きを読む
- 正確でないとき: 条件に合う行を全部読み (500 行ずつ・`MaxRows` を超えたらエラー)、メモリで絞り・並べ・ページを切る・件数を数える
- 否定は本体が葉に載せて渡す (`IsNot`・逆の比較)。and は子ごとに写す。or は丸ごと「真」(メモリ) にする
- 「空でない」を足す: 3 値の論理に合わせ、`!=`・大小の比較には同じ部品の `is_not_null` を並べる (AppSuite が空の行をどう扱っても結果が同じになる)

filter に写す葉 (`type` は自動計算のときだけ要るので書かない):

| 列の種類 | 本体の条件 | filter | 正確か |
|---|---|---|---|
| `$id` | `=` | `=` | 正確 |
| `$id` | In (値 50 個まで) | 値ごとに 1 回ずつ読んで合わせる (`$id =`) | 正確 (並びはメモリ) |
| textbox | `=` / `<>` | `=` / `!=` + `is_not_null` | 正確。値が空・タブを含むときは写さない |
| textbox / textarea / richeditor | 部分一致 (`ConnectorContainsCondition`) / その否定 | `includes` / `not_includes` + `is_not_null` | 正確 (AppSuite の「含む」の意味になる)。値にタブがあれば写さない。文字は元のまま (`%`・`_` も普通の文字)。前方一致・後方一致の形は本体から来ない (`starts_with` / `ends_with` は使っていない) |
| radio / select | `=` / In / `<>` / Not In | `=` / `!=` (値はタブ区切り。`!=` には `is_not_null`) | 正確 |
| number | `=` `<>` `<` `<=` `>` `>=` | 同じ演算子 (`=` 以外は `is_not_null` を足す) | 正確 |
| date | `=` `<>` `<` `<=` `>` `>=` | 同じ演算子・値 `yyyy-MM-dd` | 正確 |
| datetime / time | `>=` と `<` で値の秒が 0 | 同じ演算子・値 `yyyy-MM-ddTHH:mm` / `HH:mm` | 正確 |
| datetime / time | それ以外の比較 (`=`・`<=`・`>`・秒のある値) | 分に丸めた広めの範囲で写す | 正確でない (メモリで評価) |
| 公式の絞り込み条件の表に `is_null` がある種類 (文字・選択・数値・日付・時刻・日時・添付・ユーザー・組織) | `is null` / `is not null` | `is_null` / `is_not_null` | 正確。表に無い種類 (自動計算・ID の部品・参照エラー・知らない種類・`$revision`) は写さない (メモリ) |
| 表部品 / 参照データ一覧 | `is null` / `is not null` | — | `NotSupported` で拒否 (一覧の応答に値が入るとは限らず、読んだ行でも判定できない) |
| checkbox / listbox / users / groups / user / files | 上の null の判定以外 | — | `NotSupported` で拒否 (JSON の文字をメモリで比べない) |
| 自動計算・上に無い組み合わせ・In (textbox / number など) | | — | 写さない (メモリで評価) |

- 列の種類で表せない値 (数値の列に文字など) はどの行とも一致しない (メモリでも同じ)
- メモリでの評価: 文字の `=` は序数 (大文字と小文字を区別する)、部分一致は大文字と小文字を区別しない (AppSuite の `=` と `includes` に合わせる。実機で確認)、文字の `""` は null
- `keyword` (キーワード検索) は使わない (対象の部品がアプリの設定で変わる)
- 並び: `OrderBy` が 1 列 (または 1 列 + `$id` の昇順) で、列が textbox / radio / select / number / date / time / datetime / `$id` なら `sort_field_id` / `sort_order` (同じ値の行の順と空の位置は AppSuite のもの)。
  並びが無ければ `$id` の昇順で送る (ページがぶれないように)。それ以外の並び (複数列・結合先の列・並べられない種類は `NotSupported`) は条件に合う行を全部読んでメモリで並べる (空は昇順で後)
- 読む部品: `Columns` の列 + データ ID の部品を `fields` に書く (`field_name` か `field_alias`)。`$revision` を読むときは `fields` の最後に `{"field_name":"revision"}` を足し、応答の `revision.val` を読む。要素の数 (データ ID の部品と revision も含む。実機は revision も上限に数える) が `MaxListFields` を超えたら `NotSupported` (一覧の列を減らすよう案内する。分けて読んで突き合わせない)
- **条件が `$id = 値` を and で含み、ほかの条件がメモリで評価できる読み出しは `get_data` で 1 件読む** (詳細の表示。部品の数の上限が無く、表部品・参照データ一覧の値も入る)。読んだ行に条件の全体をメモリで評価してから返す (論理削除・行の条件を落とさない)
- **`get_data` が `status` = ng のとき、それだけで「無い」にしない** (アクセスキーの誤り・権限なしも ng)。同じアプリに `list_data` を「データ ID の部品 `=` その ID・`limit=1`」で送って確かめる (`DeskNetsConnection.GetDataAsync` → `ExistsAsync`):
  `list_data` が ok で 0 件 → 無い (0 行)・`list_data` も ng → そのエラーを投げる・1 件あった → 元の `get_data` のエラーを投げる。更新・削除の ng のあとの読み直しもここを通る
- 件数 (`IncludeTotalCount`。一覧のページ読みは行と件数を 1 回の `SelectAsync` で返す): 正確なら `count_data`、そうでなければ読んで数える。`Limit` が無い読み出しは読んだ行の数
- 結合 (`ConnectorJoin` = LinkField。相手の表を別に読んでメモリで突き合わせ。`CompareAsText` なら文字にして比べる)・値を集める条件 (結合先の列の条件・`ConnectorExistsCondition`) は、相手の表を読んで集めた値との一致 (主表の In) に直す。
  `$id` 以外の列ではメモリで評価する。exists は「子の列 = 親の列」の結び付きが 1 つ・and の直下にあるものだけ (結び付きが or の中・2 つ以上・等しい以外・結合先の列越しは `NotSupported`)
- 集計 (`AggregateAsync`): 行を読んでメモリで集計する (軸・表示名の列 `DisplayColumn` → `GroupDisplayValues`・count / count distinct / sum / avg / min / max・Having・日付の軸 `DateBucket`・`WithinGroupsOf`・本体が段に分けた並び `OrderBy`・`Limit`)。`TotalCount` は対象の行数、`GroupCount` は Having の後のグループ数
- 受け付けない形 (上の exists の形・JSON の列のノード = 本体が先に断る・知らない条件の型) は `NotSupported` で拒否する (条件を落として続けない)
- 本体が元から断るもの (コネクターには来ない): QueryField のモジュール・ExecuteSql のあるモジュールの書き込み・退避つきの削除・JSON のノードの条件と並び・フィールドが作る SQL の条件・DB とまたぐ exists

本体が渡す部品の形が変わるとここが壊れる。テストは本体の `ModuleDataIO` を実際に通す (本体が作らない形は `Harness/Parts` で部品を直接渡す)。

### 書き込み

全部フォーム (`application/x-www-form-urlencoded`・UTF-8) の POST。部品の値は `{{部品のキー}}` という名前のパラメーター。ファイルを送るときだけ multipart。

- 作成 (`InsertAsync`): `insert_data`。値が null の列は送らない (アプリの初期値を潰さない)。応答の `ID` を返す (`KeyValues`。`KeyColumnNames` は `$id` だけ)。一括の追加は本体が 1 件ずつ渡す (途中で失敗したら、本体がそこまでに書けた行を結果の `UnrevertedRecords` に載せる。文言はホスト)
- 更新 (`UpdateAsync`。`Key` は `$id` だけ): `update_data` (`data_id`・`{{revision}}`)。`ExpectedVersion` が `$revision` ならその値、無ければ `0` (AppSuite が版を確かめない)。`ExpectedVersion` の値が null (版が空) なら書かずに `IsUpdated` = false。
  空にする値は空の文字で送る。書く値の `$revision` は送らない (AppSuite が版を進める = 本体の `IncrementVersion` と同じ値になる前提)。書けたら `IsUpdated` = true・行が無い / 版が違うなら false
- **版の不一致・無いレコードのエラー番号は公開の仕様に無い。** `update_data` が `status` = ng を返したら `get_data` でそのレコードを読み直し、無い → `IsUpdated` = false・版が送ったものと違う → false (本体が競合として扱う)・どちらでもない → 応答のエラーをそのまま投げる。エラー番号を推測で決め打ちしない
- 削除 (`DeleteAsync`。`Key` は `$id` だけ): `delete_data` (1 件)。ng なら読み直し、無ければ何もしない (例外にしない)・あれば応答のエラーを投げる。
  **本体は削除にキーだけを渡す (版・ほかの条件は来ない)** ので、楽観ロックつきのモジュールでも古い版のまま削除できる。版を見て消したいなら論理削除 (更新) にする
- 読み直しそのものが失敗したら、読み直しのエラーでなく元の書き込みのエラーを投げる
- `Where` (論理削除の除外など) のある更新・`$revision` 以外の列の `ExpectedVersion` は、先に `get_data` で読んでメモリで確かめてから書く (その間は防げない。`$revision` の版は AppSuite が弾く)
- 書き込みは送り直さない。送ったあとの通信の失敗・タイムアウト・5xx・JSON でない応答は `WriteResultUnknown`
- 保存はレコードごとに確定する (トランザクションに入らない・ロールバックで戻らない)。DB と混ざる保存も拒否しない。失敗した保存の中で書き込み済みの行は、本体が結果の `ModuleSubmitResult.UnrevertedRecords` に載せる (Example は `ExceptionHandlerUtils` が文言にする)
- `auto_action`・`relookup_key_field` は送らない (自動処理は実行される = 既定)

### 表部品 (input_list)

親の列の値 = 行の JSON 配列の文字 (Kintone 版のテーブルと同じ形。本体の列モードの一覧 = ListField の DbColumn + 行のモジュールの JsonField)。

- 読む: 応答の `child_records.item` → `[{"$id": "行のデータ ID", "部品のキー": 値, ...}]`。値の形は親の列と同じ規則 (数値は JSON の数値、日付・日時は文字、時刻は `HH:mm:ss` の文字、複数選択は配列)。行が無ければ null。
  行のデータ ID のキーは、行の部品のうち種類 `id`・`system` = on のもののキー (`Alias` のアプリでは `data_id`、`Name` のアプリでは「表部品のデータID」と公式の仕様にある)
- 書く: 変更後の全部の行を送る (AppSuite の仕様: 送らなかった行は消える・送った順に並ぶ)。`$id` のある行はその行、無ければ新しい行。読み取り専用の項目・定義に無いキーは送らない。コネクターで差分を計算しない
- 表の中の添付ファイルは読むだけ (行の JSON に添付の値があっても送らない = 保存は成功し、行の添付は変わらない。実機で確認。読んだ行の JSON には `親データID` も入る)
- 一覧 (`list_data`) は表部品・参照データ一覧の値を返さない (実機で確認)。一覧では null、詳細 (`get_data`) で入る。添付は一覧でも返る
- 参照データ一覧 (rel_list) は同じ形で読むだけ

### 添付ファイル (files)

画面は `DeskNetsAttachmentsFieldDesign` (無印パッケージ。DbColumn・MaxFileSizeMB 既定 10・`NeedCopy` false・検索の部品なし・スクリプトに出さない)。Kintone 版の添付のフィールドの写し。

- 書く値: JSON 配列の要素のうち `base64` があるもの = 足す (`name` 必須・`contentType` 省略で octet-stream)、`deleted: true` = 消す (`id` 必須)。それ以外の要素は見ない。形が違えば InvalidRequest
- 更新: `update_data` を multipart で 1 回 (ファイルの追加 = `{{部品のキー}}` のファイル、削除 = `{{部品のキー}}.del_attachment_id`)。AppSuite は 1 回の要求で版の確認・値・添付をまとめて書くので、Kintone 版のような先のアップロードは無い。
  消す ID は、更新の前に `get_data` で読んだそのレコードのその部品に今ある添付の ID だけ送る (無いものは黙って外す)
- ファイルを 2 つ以上足す・消すときも同じ名前 (`{{資料}}` / `{{資料}}.del_attachment_id`) を繰り返す。実機 (V9.7) では `{{資料#2}}` は部品が無い (E111)、`{{資料}}#2.del_attachment_id` は不正な要求 (E10002) で断られた (`{{資料}}#2` のファイルは通るが、削除と形をそろえて繰り返しにした)
- multipart のファイルの部分は `Content-Disposition` を `Content-Type` より先に書く (逆だと実機は本文なしの HTTP 409 を返す)
- 同じレコードの同じ部品に同じ名前のファイルを足すと、実機は W8000128 (添付ファイル名が重複) で断る
- 作成: 足すものだけ (消すは無視)
- ダウンロード: `DeskNetsAttachments.GetAttachmentAsync` (static。`db.GetConnector(データソース名)` が `DeskNetsConnector` であることも確かめる)。Kintone 版と同じ確かめ (モジュール・フィールドの型名・列が files か・Id が `$id` か) のあと `io.GetListAsync` (現在の利用者の権限) で 1 件読み、その値に添付の ID があるときだけ、
  `get_data` の応答の添付の `url` からファイル名とクエリだけを取り、**接続文字列の `Url` と同じホスト・同じディレクトリに付け替えて**アクセスキーつきで読む (応答の URL のホストへアクセスキーを送らない。クライアントが指定した URL も使わない)。失敗は全部 null。
  アクセスキーはヘッダー (GET)。`AccessKeyIn=Parameter` のときはヘッダーに付けず POST のフォームで送る (URL に書かない = アクセスログに残さない)。
  実機は POST では URL のクエリを読まない (クエリを残してフォームにキーだけ入れると、ログイン画面への 302 になる) ので、クエリの項目もフォームに移してクエリなしの URL へ送る
- Controller は Example だけ。ライブラリに持たない
- 添付・表部品の列は条件 (null の判定以外)・並び・集計に使えない (`NotSupported`)

### 接続 (DeskNetsConnection)

- 長生きのオブジェクト (HttpClient・アプリごとの部品 ID の対応を持つ)。`FromDataSources` は設定が同じなら同じ接続を返す
- **成功は「HTTP が成功 かつ JSON の `status` が `ok`」。** `ng` は `errorno` / `errormessage` / `errmsgadd` を例外に入れる。リダイレクト (3xx) には従わない
- API は desknet's 側で 1 つずつ順に処理され、待ちが 10 件を超えると約 10 秒 HTTP 429 になる。接続ごとに同時に送る要求を 4 つまでに抑える (SemaphoreSlim)
- 再試行: 読み出しは 429 (10 秒待つ)・502 / 503 / 504・通信失敗を 3 回まで。書き込みは送り直さない (429 は処理されていないので `ServiceUnavailable`、それ以外の不明は `WriteResultUnknown`)
- エラー: `DeskNetsException`。アクセスキー・パスワード・接続文字列・ホスト名は入れない
- 定義 (メタ情報のファイルを渡さないとき): アプリごとに最初の 1 回 `get_app` から作る

### 定義のファイル (メタ情報)

`desknets.<データソース名>.metadata.json` に表 (部品の指定のしかた) と列 (キー・部品名・部品識別子・種類・読み取り専用・システム・参照・選択肢・時刻の単位・表の中の部品) を書く。接続先・アプリの指定・部品 ID・アクセスキー・レコードは書かない。
**置き場所は本体のサーバー専用ファイル** (デザインのプロジェクトの ServerFiles)。書く・読む・キャッシュ・ファイル名の決まりは Kintone 版の `KintoneMetadataFile` と同じ
(`UpdateAsync` は Apps の全部の `get_app` が成功してから置き換える・ファイルを渡したコネクターは列の契約をファイルから読み、ファイルに無い表は「表が無い」(`GetTableDefinitionAsync` が null)・表の一覧は「ファイルにあって `Apps` にもある表」)。
実行時の `get_app` は部品 ID を引くためだけに呼ぶ (列の契約はファイル)。

### desknet's NEO のアカウントでのログイン

- **ライブラリはアカウントの確認と、ログインした人のアクセスキーで送る接続まで。Controller・Cookie・利用者の表はホスト (Example)。** 失敗は例外でなく `DeskNetsAccountResult`
- `VerifyAccountAsync(loginId, password)`: `dneor` の `login` を 1 回 (送り直さない)。`status` = ok なら発行されたアクセスキーをすぐ `logout` で捨て (失敗しても結果は変えない)、`user_id` と `name` を返す。`status` = ng は InvalidCredentials、通信の失敗などは Failed。
  データの読み書きは連携用のアクセスキーのまま
- **ログインした人の権限で読み書きする (2026-12-16)**: `LoginAsync` は `VerifyAccountAsync` と同じ login を送り、発行されたアクセスキーを捨てずに結果の `AccessKey` で返す (`user_id` が無い応答ならキーを捨てて Failed)。`LogoutAsync(key)` は例外を投げずに捨てる。
  `ForUser(Func<Task<string?>>)` は接続の写し (HTTP の接続・同時に送る数の枠・定義と部品 ID の控えは共有) を返し、データの読み書き (list / count / get / insert / update / delete / 添付のダウンロード) は送るたびにそのキーで送る。null なら連携用のキー。
  `get_app` (定義・部品 ID) はいつも連携用のキー (控えを利用者の間で共有するため)。ログインした人のキーが HTTP 401 / 403 で断られたら Authentication の例外 (ログインし直しを求める文言・`DeskNetsException.RequiresSignIn` = true。連携用のキーの誤り・権限なしと見分けてホストが案内を出すため) で、**連携用のキーで送り直さない** (その人の権限で読む設定なのに連携用の利用者の権限で読んだ内容を返さない)。
  `LoginAsync` は login が ok でもキーが無ければ Failed (成功にすると呼ぶ側が黙って連携用のキーで送る)。
  Example は `DeskNetsLogin.UseUserAccess` (既定 false) で、キーを Cookie の認証プロパティ (トークン `desknets_access_key`) に入れ、`DataService` が `DeskNetsUserAccess.Apply` で接続を差し替え、ログアウトで `LogoutAsync`。
  desknet's NEO のログインなのに Cookie にキーが無い (オンにする前のログイン) ときは連携用に落とさず RequiresSignIn の例外。サインインまで行かなかったログイン・ログインし直しの前のログインのキーは捨てる。
  `ExceptionHandlerUtils` は RequiresSignIn を利用者向けの「ログインし直して」の文言にする (本番でも)。要求の外で動く処理のうち、利用者の依頼で自由に読む AI チャットのエージェントは、その利用者のログインのキーで読む (要求のたびにミドルウェアが `DeskNetsUserAccess.RememberAsync` で利用者 ID → キーをプロセスのメモリに控え、`new DataService(userId, asSignedInUser: true)` が `ApplyRemembered` で使う。ログアウトでは控えを消さない = ログアウト後も動いているジョブは捨てたキーで断られ、連携用のキーで読み続けない。ほかの方法でログインした要求が来たら消す。控えは利用者 ID ごとなので、同じ利用者が別のブラウザに ID / パスワードで入っていると AI チャットは最後の要求の側のキーになる = その利用者が ID / パスワードの画面で元から読める範囲で、権限は広がらない)。アプリが決めた処理 (ジョブ・意味検索の再索引) は連携用のキー。NetSuite の `NetSuiteUserAccess` と同じ形 (ただし Cookie の扱いはホスト)
- 実物 (V9.7) で確かめた: ログインで発行されたキーで list_data が通る・`logout` の後のキーは HTTP 403 (= ログインし直しの例外)・同じ利用者が 2 回 login するとキーは別で、片方の logout はもう片方に効かない・連携用のキーを閲覧だけの利用者のキーにした接続でも、ログインした人 (書ける利用者) のキーで作成・更新・削除が通り登録者・更新者がその人になる (= 送っているのはログインした人のキー)・逆に連携用が書けるキーでも、閲覧だけの利用者のキーを渡した接続の書き込みは -10008 で断られて連携用へ落ちない・ログアウト後は HTTP 403 で連携用へ落ちない・Example の画面から desknet's NEO のアカウントでログインして一覧を読みログアウトまで。権限の違いはキーごとの確認 (下の「権限」) と同じ仕組み。
  未確認: ログインで発行されたキーの期限 (コメントの「3 日」は出所未確認)・連携用と別の利用者でログインしたときの登録者・更新者 (テスト環境のパスワードの分かる利用者が連携用と同じ人だけ)

## 決めてあること (2026-11-27。2026-12-01 に本体のコネクターの口へ載せ替え)

- **本体の `IDataSourceConnector` を実装する。** IDbAccessor を包んで SQL を読み直さない。本体の口で足りないことは回り込まずに「未対応」にして、本体の側に相談する
- **`DataSourceType` は `Connector`。** desknet's NEO のデータソースかどうかは接続文字列の `Provider=DeskNets;` で見分ける (調査資料 `Docs/DeskNets-AppSuite-Connector.md` の `PostgreSQL` は載せ替え前の案)
- **1 データソース = 複数アプリ (`Apps`)。表名は設定で付ける。** アプリ ID・アプリ名を表名にしない
- **アクセスキーは接続文字列に直接書く** (ほかのコネクターと同じ。秘密の置き場所はホストの設定の仕組みに任せる)。調査資料の `AccessKeySecret` (間接参照) は採らない
- **列名は部品のキーそのまま・`$id` / `$revision`。** 調査資料の「論理列名と通信キーを分ける」は採らない (部品 ID だけ実行時に引く)
- **部品の指定のしかた (部品名 / 部品識別子) は設定で書く。** 識別子の有無から推測しない
- **アプリの選択の画面は作らない。** 対象のアプリは接続文字列の `Apps` (ほかのコネクターと同じ)
- **保存はレコードごとに確定する。** トランザクションに入らない
- **連携用のアクセスキー 1 つでつなぐ (既定)。** AppSuite が見る権限は連携用の利用者のもの。利用者ごとの認可は CLB (モジュールの権限) が担保する。アクセスキーを使った汎用の API の中継は作らない。
  2026-12-16 にユーザーの依頼で「ログインした人のアクセスキーで読み書きする」を選べるようにした (`ForUser`・上の「desknet's NEO のアカウントでのログイン」)
- **楽観ロックは AppSuite の revision。** 更新は `{{revision}}` で AppSuite が弾く。削除は版を確かめない (本体が削除に版を渡さない)
- **条件は正確に写せるものだけ AppSuite に任せ、残りはメモリ。** 条件を落として続けない・`keyword` は使わない
- **集計は行を読んでメモリ。**
- **定義はメタ情報のファイルから読む。部品 ID だけ実行時に `get_app`。**
- **SQL・ストアドプロシージャは使えない。** コネクターのデータソースへの SQL は `DbAccessor` (DbAccess パッケージ) が断る
- **Webhook・ユーザー / 組織の一覧 (`zrconst`)・ラベル・アプリの一覧 (`list_apps`) は使っていない** (Docs/TODO.md)
- **Starter (ホストのテンプレート) には組み込まない。** 使うアプリが結線を足す
- **添付ファイルは専用のフィールド (Kintone 版と同じ作り)。**

## 守ること

- 本体は core のリポで変える (このリポから直接編集しない)。足りない口はユーザーに相談
- ホスト (Starter) に置くべきもの (Controller・DI の要求) をライブラリに持ち込まない
- 実物の desknet's NEO で確かめていないことを「確認済み」と書かない。公開の仕様に無い識別子・エラー番号を推測で決め打ちしない
- 公開リポジトリ。ホスト名・アカウント・アクセスキー・パスワードの実物をコード・テスト・ドキュメントに書かない
- 利用者向けの文書 (README・Docs) は日本語。会社名の表記は Codeer

## 未検証・未実装

2026-12-07 に、実物 (desknet's NEO V9.7 R1.0b・クラウド) に `LiveTest` と `Live/` の実機テスト (指示書 `Docs/DeskNets-Live-Test-Extended.md`) でつないだ。確かめたこと:

- 定義 (`get_app`) と、データ ID の部品 (部品名「データID」・識別子 `data_id`) が `$id` になること。全部品の種類の列の型・読み取り専用 (自動計算は結果が数値でも文字の列)
- 作成 (版 1)・版つきの更新 (版が 1 進む)・古い版の更新は `status` = ng・errorno -8000801 (W8000801。HTTP 200)・削除
- `list_data` は `fields` を書くと `revision` を返さない。`{"field_name":"revision"}` を足すと返す (部品識別子のアプリでも通る)。`get_data` は返す。`fields` を省くと先頭の 44 部品とシステムの部品・`revision`。51 部品以上は W8000809
- 無い ID: `get_data` / `update_data` は ng・errorno -110 (W110)。`delete_data` は **status = ok・delete_count 1** (無い行でも成功として返る)
- 絞り込み: 文字の `=` は大文字と小文字を区別し、`includes` は区別しない。`<>`・比較・In / Not In は空の行を含まない (3 値の論理)。日時・時刻の比較は秒まで正しい。選択肢に無い値 (`D`) での `=`
- 並び: サーバーに任せた並びは空が昇順で先・降順で後 (メモリで並べると逆)。同じ値の行の順は要求ごとに変わらない (1,200 行を 450 行ずつ 2 回読んで同じ・重なりも飛びも無い)。ページなしの全件読みは 500 行ずつ続けて読める
- 書き込み: 全部の書ける部品を空の文字で空にできる。日時は秒を切り捨てて保存 (登録日時・更新日時は秒まで入る)。選択肢に無い値は E8000100。同じ名前の添付は W8000128。自動計算の数値は `"24.68"` のような文字で返る
- 表部品: 行の `$id` は更新の後も保たれる。表の中の添付は読める (行の JSON に書く値があってもコネクターは送らない)。一覧は表部品・参照データ一覧を返さない (添付は返す)
- 部品識別子のアプリ: `@識別子` と数値の ID のどちらでも読める・表部品の行のキーは `data_id`・識別子の無い部品は列にならずメタ情報の更新で警告
- 結合 (LinkField)・一覧の項目での条件 (exists)・参照部品 (読み取り専用)・集計 (月の軸・選択の軸・空の軸が 1 つ)
- 添付: 日本語名のテキストとバイナリを 1 回の更新で足す・ダウンロード (URL の付け替え) の中身・2 つの添付を 1 回で消す。書き方は上の「添付ファイル」
- アクセスキーの誤り・ログアウトしたキーは本文なしの **HTTP 403** (`Kind` = Authentication)。`login` の失敗は、誤ったパスワードも存在しない ID も ng・errorno -11004 (見分けられない)。正しいパスワードの `login` は user_id と名前を返し、`logout` が通る
- 権限: 権限の無い操作 (閲覧だけのユーザーの作成・更新・削除、削除できないユーザーの削除、権限の無いアプリの get_app・list_data・get_data・insert_data) はどれも HTTP 200・ng・errorno -10008 (W10008)。
  部品の権限で参照できない部品は値が null で返り、その部品で絞ると 1 行も当たらない。変更できない部品は、そのユーザーのキーで読んだ定義で読み取り専用になる (コネクターが送る前に断る)
- 混み具合: 同時に 15 本送ると 14 本が 429 で、約 10 秒で戻る。コネクターは 429 を待って読み直す
- Web サーバーの設定 (テストの中の中継サーバーで): `AccessKeyIn=Parameter` での読み書きと添付のダウンロード・Basic 認証 (誤ったパスワードは 401 = Authentication)・ヘッダーを捨てる Web サーバーでは Header が 403 で Parameter が通る・リダイレクトに従わない

実物でまだ確かめていないこと:

- アプリに権限の無い専用のユーザー (P5-d) は、ユーザー数の上限で作れなかった。K4 は閲覧だけのユーザーで、権限の無い P4 のアプリを読んで確かめた (専用のキーを置けばそちらを使う)
- 添付のダウンロードの失敗が HTTP 200 + JSON 以外 (HTML など) で返らないか (返ると、その本文をファイルの中身として渡してしまう)
- 実際の Basic 認証の Web サーバー (テストは中継サーバーで確かめた)・Windows 版 (`.exe`)

知っている制限:

- サーバーに任せた並びの空の位置は AppSuite のもの (実物は昇順で先・降順で後。モックの既定も同じ)。メモリで並べたときは昇順で後 = 条件が正確かどうかで空の位置が変わりうる
- 並びが 1 列のとき、同じ値の行の順は AppSuite のもの (本体は `$id` の並びを足さない)
- 大文字と小文字は、`=` は区別し「含む」は区別しない (実物の AppSuite)。メモリで評価する条件 (or の中など) も同じ規則にそろえてある (区別しない比較は序数の大文字小文字無視 = AppSuite の内部の比べ方と細部が違う可能性はある)
- 結合 (LinkField) の相手の表は `$id` の値ごとに 1 回ずつ読む (一覧の行の相手が多いと要求が増える)
- 物理削除は版を確かめない (上の「書き込み」)
- 無い ID の削除は、実物が成功 (delete_count 1) を返すので、コネクターも成功で終わる (行が無いことは確かめない)
- 前方一致・後方一致は使えない (本体が部分一致しか渡さない。AppSuite の `starts_with` / `ends_with` は使っていない)
