# サンプルアプリ (Source/Example) を手元で動かす

`Source/Example` は、コネクターを組み込んだ Web アプリ (Cookie 認証のテンプレート) とデザイナ、そのデザインのプロジェクトです。
desknet's NEO のモックにつないで、顧客・商品・受注 (表部品の明細つき) の一覧・検索・詳細・保存と、
リンク越しの項目での検索と並び・集計・添付ファイル・desknet's NEO のアカウントでのログインを試せます。

| フォルダ | 内容 |
|---|---|
| `LowCodeApp.Server` / `LowCodeApp.Client` / `LowCodeApp.Client.Shared` | Web アプリ。コネクターの組み込みは `LowCodeApp.Server/Infrastructure/DataService.cs` (`DbAccess`)。添付ファイルのフィールドの組み込みは下の「添付ファイル」 |
| `LowCodeApp.Designer` | コネクターを組み込んだデザイナ |
| `Design` | デザインのプロジェクト (`app.clprj`)。モジュール `Customer` / `Product` / `PriceHistoryLine` / `Order` / `OrderLine` (desknet's NEO)、`OrdersByCustomer` (見本の画面) と `AppUser` (ログインするユーザー・SQLite) |
| `Data/main.sql` | ログインするユーザーの表と、最初のユーザー (admin / admin)・desknet's NEO のアカウントでログインするユーザー (山田 太郎) |

.NET 10 の SDK が要ります (デザイナとモックは .NET 8)。Elaphos のライセンスを登録したマシンで動かします。
以下のパスは例です。変えるときは、それぞれの設定を同じ値にそろえます。

## 1. モックを起動する

```
dotnet run --project Source/DeskNets.Mock
```

`http://localhost:5086` で待ち受けます。モックのアプリは 顧客 (識別子 `customers`。部品名で読み書き)・商品 (`products`。部品識別子で読み書き)・受注 (`orders`。部品名で読み書き) です。
接続文字列は次のとおりで、このあと 2 か所で使います。

```
Provider=DeskNets;Url=http://localhost:5086/cgi-bin/dneo/dneo.cgi;AccessKey=mock-key-clb-api-00000000000000000000;Apps=Customers:@customers:Name,Products:@products:Alias,Orders:@orders:Name
```

- `Apps` の `Customers` / `Products` / `Orders` は、デザインのモジュールの表名 (`DbTable`) です。実物の desknet's NEO につなぐときは、アプリの指定をその環境のものにします (表名は変えません)
- `AccessKey` はモックの連携用の利用者 (`clb_api`) のアクセスキー (架空のもの) です

モックを止めるとデータは最初に戻ります。モックの使い方は [DeskNetsMock.md](DeskNetsMock.md) にあります。

## 2. デザイナの設定を作る

`Source/Example/Design/designer.settings.Development.json` を作ります (リポジトリには入れません)。

```json
{
  "ConnectionStrings": {
    "Main": "Data Source=C:/Codeer.LowCode.Blazor.Local/Data/desknets_example.db;",
    "DeskNets": "Provider=DeskNets;Url=http://localhost:5086/cgi-bin/dneo/dneo.cgi;AccessKey=mock-key-clb-api-00000000000000000000;Apps=Customers:@customers:Name,Products:@products:Alias,Orders:@orders:Name"
  },
  "CurrentDeployInfoName": "local",
  "DeployInfo": {
    "local": {
      "DeployMethod": "FileSystem",
      "AppName": "App",
      "Directory": "C:\\Codeer.LowCode.Blazor.Local\\Designs\\DeskNets"
    }
  }
}
```

コマンドで送る (下の 4.) ときは、`local` に `"AllowCliDeploy": true` も書きます。

アプリと部品の定義は `Design/ServerFiles/desknets.DeskNets.metadata.json` (モックの定義から作ったもの) から読みます。デザイナも Web アプリもこのファイルを読み、desknet's NEO (モック) に列の定義を取りに行きません (Web アプリはデプロイした `App.zip` の中のものを読みます)。
モックのデータのファイルを変えたときは、デザイナで Tools > desknet's NEO のメタ情報を更新 を実行してから、デザインを送り直します。

## 3. ログインするユーザーの DB を作る

`C:\Codeer.LowCode.Blazor.Local\Data` のフォルダを作ってから、デザイナをビルドして (WPF なので VS の MSBuild)、`sql` コマンドで `Data/main.sql` を流します。

```
LowCodeApp.Designer.exe sql Source/Example/Design --datasource Main --file Source/Example/Data/main.sql --out sql-result.json
```

## 4. デザインを送る

デザイナで `Source/Example/Design/app.clprj` を開き、デプロイします。`C:\Codeer.LowCode.Blazor.Local\Designs\DeskNets\App.zip` ができます。
コマンドなら `LowCodeApp.Designer.exe deploy Source/Example/Design --out deploy-result.json` です (設定に `AllowCliDeploy` が要ります)。

## 5. アプリを起動する

desknet's NEO の接続文字列は `appsettings` に書かず、環境変数で渡します (PowerShell の例)。

```
$env:ConnectionStrings__DeskNets = "Provider=DeskNets;Url=http://localhost:5086/cgi-bin/dneo/dneo.cgi;AccessKey=mock-key-clb-api-00000000000000000000;Apps=Customers:@customers:Name,Products:@products:Alias,Orders:@orders:Name"
dotnet run --project Source/Example/LowCodeApp.Server --launch-profile http
```

`http://localhost:5087` を開き、admin / admin でログインします。メニューの「顧客」から一覧・検索・詳細・保存を試せます。保存はモックのデータに入ります。

### desknet's NEO のアカウントでログインする

ログインの画面で「desknet's NEO のアカウントでログイン」にチェックを付け、モックのユーザー `yamada` / `mock-yamada-pass` (架空のもの) でログインします。ホームに「ログイン中: 山田 太郎」と出ます。

- アプリ (`AccountController.LoginDeskNets`) は、desknet's NEO (モック) にそのログイン ID とパスワードで入れるかを確かめ、desknet's NEO のユーザーの ID (モックの山田 太郎は `2`) で `AppUser` の desknet's NEO ユーザー ID の列 (`desknets_user_id`) を引いてログインさせます
- `AppUser` に行が無いユーザー (モックの `suzuki`) と、パスワードの違うユーザーはログインできません
- ログインのあとのデータの読み書きは、既定では接続文字列のアクセスキーのままです (desknet's NEO の更新者は連携用の利用者になります)。
  `appsettings.json` の `DeskNetsLogin` の `UseUserAccess` を `true` にすると、ログインした人のアクセスキー (ログインのときに desknet's NEO が発行したもの) で読み書きします。
  キーは暗号化された認証 Cookie の中に入れ (`Infrastructure/DeskNetsUserAccess.cs`)、ログアウトのときに desknet's NEO のログアウトで捨てます。AI チャットのエージェントも、依頼した人のアクセスキーで読みます。ID / パスワードでログインした admin と、ジョブ・意味検索の再索引 (アプリが決めた処理) は、連携用のアクセスキーのままです。
  オンにする前に desknet's NEO のアカウントでログインしていた人は、ログインし直すまで読み書きがエラーになります
- 設定は `appsettings.json` の `DeskNetsLogin` (`DataSourceName` = 確かめる desknet's NEO のデータソース)。`DataSourceName` を空にすると、チェックボックスは出ません
- 失敗が続いたログイン ID は、ID / パスワードのログインと同じ設定 (`LoginLockout`) でロックします

| モジュール | 内容 |
|---|---|
| `Customer` (メニューの「顧客」) | AppSuite の 顧客 アプリ (部品名で読み書き)。Id はデータ ID (`$id`)。区分・ランク は Enum の選択、業種タグ (チェックボックス)・担当者 (ユーザー選択)・更新日時は表示だけ。楽観ロック (`$revision`)。詳細の下に「この顧客の受注」の一覧 (参照データ一覧に当たるもの) |
| `Product` (「商品」) | 商品 アプリ (部品識別子で読み書き)。分類は Enum の選択、粗利 (自動計算) は表示だけ。楽観ロック (`$revision`)。価格の履歴 (表部品) を詳細の中で足す・直す・消す |
| `PriceHistoryLine` | 商品の表部品 `price_history` の行 (行の JSON をノードにした JsonField)。メニューには出しません |
| `Order` (「受注」) | 受注 アプリ。顧客へのリンク (データ ID を入れた数値の部品 `顧客ID`)・参照部品の顧客名・自動計算の合計金額・担当 (ユーザー選択)・条件 (チェックボックス) (どれも表示だけ)・資料 (添付ファイル)・楽観ロック (`$revision`) と、表部品の明細 |
| `OrderLine` | 受注の表部品 `明細` の行。商品コードは商品のモジュールを候補にした選択、金額 (自動計算) は表示だけ。メニューには出しません |
| `OrdersByCustomer` (「顧客別の受注」) | 受注の件数を 顧客 × 状態 で集計するクロス集計 (スクリプトの `ModuleAggregator`)。件数の多い 5 社だけを出す |

そのほかの見本:

- 受注の一覧に顧客名 (リンク越しの項目 `Customer.CustomerName`) を出し、顧客名で検索・並べ替えます
- 明細は受注の詳細の中で足す・直す・消すことができ、受注と一緒に 1 回で保存されます。金額と合計金額は保存のあとで読み直すと出ます
- 合計金額は自動計算の部品なので、列は文字です。そのため集計の見本は合計でなく件数にしています
- 受注の資料 (`Documents`) は desknet's NEO の添付ファイルのフィールドです。詳細でファイルを足す・消す・ダウンロードでき、一覧ではファイル名だけが並びます。
  モックの受注 1 (2 つ)・受注 5 (1 つ) には最初からファイル (中身は短い文字) があります。明細の中の添付は表示だけです
- 選択肢の Enum (`Design/Enums/受注状態.enum.json` など) は、メタ情報のファイルの選択肢 (`Options`) を写したものです。desknet's NEO には選択肢の文字がそのまま入ります
- 顧客の更新日時のフィールドの名前は `UpdatedTime` です (`UpdatedAt` は本体が保存のたびに値を入れる名前なので、読み取り専用の列には使えません)

### 添付ファイル

添付ファイルのフィールドのために、Example には次の組み込みがあります。

- `LowCodeApp.Client.Shared` がフィールドのプロジェクト (`Codeer.LowCode.Blazor.Connectors.DeskNets`) を参照し、`AppInfoService` のコンストラクタと `LowCodeApp.Server/Program.cs` で `DeskNetsFieldsInitializer.Initialize()` を呼びます
- `DataService` の `DbAccess` プロパティ (コネクターを渡した `DbAccessor`)
- ダウンロードの口 `LowCodeApp.Server/Controllers/DeskNetsAttachmentsController.cs` (ログインが要る・そのレコードのその部品のファイルだけ返す)

DB とデザインの置き場所は `LowCodeApp.Server/appsettings.Development.json` (`ConnectionStrings:Main`・`DesignFileDirectory`) です。環境変数 `ConnectionStrings__Main`・`DesignFileDirectory` でも上書きできます。

## ブラウザのテスト

`Source/Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest` は、ここまでの手順を一時フォルダで自動で行い (モック・DB・App.zip・アプリの起動)、ヘッドレスの Chrome で操作します。
上の手順で作った設定や DB は使いません。Chrome と、Elaphos のライセンスを登録したマシンが要ります。

```
cd Source
MSBUILDDISABLENODEREUSE=1 dotnet build Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest -m:1
dotnet test Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest --no-build
```

顧客の一覧・検索・作成・更新・削除と楽観ロックの競合、受注のリンク越しの検索と並び・表部品の明細の編集、添付ファイルの追加・ダウンロード・削除、顧客別の受注の集計、desknet's NEO のアカウントでのログインを試します。
