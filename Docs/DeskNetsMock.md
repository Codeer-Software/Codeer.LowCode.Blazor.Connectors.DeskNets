# desknet's NEO のモック

desknet's NEO の環境が無くても、コネクターを組み込んだアプリとデザイナを動かして試すための、手元で動く desknet's NEO / AppSuite の API の代わりです。
自分のマシンで起動し、コネクターの接続先をモックに向けると、次の操作を通しで試せます。

- アプリの定義の取得 (`get_app`: 部品の種類・部品 ID・部品名・部品識別子・読み込み専用・システム・参照・選択肢・時刻の単位・表部品の中の部品)
- データの取得 (`list_data` / `count_data` / `get_data`: 絞り込み条件 `filter`・並び・`offset` / `limit`・取得する部品の指定)
- データの追加・更新・削除と、そのときのエラー (必須・選択肢・値の書式・書けない部品・版の不一致・権限)
- 表部品の行の置き換え・添付ファイルの追加と削除 (表部品の行の添付も)・添付ファイルのダウンロード
- 参照部品・参照データ一覧・自動計算の値
- アクセスキーの認証 (ヘッダーかパラメーター)・ログイン (`login` / `logout`)・Web サーバーの Basic 認証
- ユーザー・組織の一覧、アプリの一覧、アプリケーションラベルの一覧 (コネクターは使っていません)

データはモックのプロセスの中 (メモリ) だけにあります。止めると、最初のデータに戻ります。

> **このモックは、公式の公開仕様 (AppSuite API・共通 API・絞り込み条件のページ) の記述から作ったものです。実物の desknet's NEO の動きを写したものではなく、実物の動きの裏付けにはなりません。**
> 公開仕様に書かれていない動き (エラー番号・空の値の扱い・並びの細部など) はモックが決めています。下の「モックが決めた動き」と「errorno」を読んでください。

## 起動

.NET 8 の SDK が要ります。リポジトリのフォルダで:

```
dotnet run --project Source/DeskNets.Mock
```

`http://localhost:5086` で待ち受けます。設定を変えるとき:

```
dotnet run --project Source/DeskNets.Mock -- --urls http://localhost:5090 --data C:\work\my-mock-data.json
```

| 引数 | 内容 |
|---|---|
| `--urls` | 待ち受ける URL (`;` 区切りで複数)。既定 `http://localhost:5086` |
| `--data` | アプリ・利用者・初期データのファイル。既定はモックに付いている `mock-data.json` (架空のサンプル) |

データのファイルに誤りがあると、どこが違うかを出して止まります (終了コード 1)。
起動すると、ログインの URL・API の URL・状態を見る口・アプリ (ID・名前・識別子・部品の指定のしかた)・利用者 (ログイン ID・パスワード・アクセスキー) がコンソールに出ます。終了は Ctrl+C です。

### URL

| URL | 内容 |
|---|---|
| `http://localhost:5086/cgi-bin/dneo/dneo.cgi` | ログインの URL (コネクターの `Url` に書くもの) |
| `http://localhost:5086/cgi-bin/dneo/{モジュール名}.cgi` | API。モジュール名は `appsr` (AppSuite)・`dneor` (ログイン)・`zrconst` (ユーザー・組織)・`appsuite` (添付ファイルのダウンロード)。拡張子は `.exe` でも同じに応えます (Windows 版の形) |
| `http://localhost:5086/mock/...` | 状態を見る・戻す口・障害を仕込む口 (下の「状態を見る・戻す口」) |

### コネクターの接続文字列

付属のデータに向けるときの例 (アクセスキーは下の「サンプルの利用者」の `clb_api` のもの):

```
Provider=DeskNets;Url=http://localhost:5086/cgi-bin/dneo/dneo.cgi;AccessKey=mock-key-clb-api-00000000000000000000;Apps=Customers:@customers:Name,Products:@products:Alias,Orders:@orders:Name
```

- `Apps` の 3 つ目は、サンプルのアプリの設定 (下の表の「部品の指定」) に合わせます。顧客・受注は部品名 (`Name`)、商品は部品識別子 (`Alias`) です。アプリは `@識別子` の代わりに ID (`Customers:1:Name`) でも指せます
- `AccessKeyIn=Parameter` (フォームの `access_key`)・`BasicUser` / `BasicPassword` (設定の `basicAuthUser` / `basicAuthPassword` を入れたとき) もモックで試せます
- `http://` はコネクターが `localhost` / `127.0.0.1` のときだけ受け付けます
- アクセスキー・パスワードは架空の値で、実物の desknet's NEO とは関係ありません

## サンプルのアプリ

付いている `mock-data.json` は架空のサンプルです。

| ID | 識別子 | アプリ | 部品の指定 | 件数 | 備考 |
|---|---|---|---|---|---|
| 1 | `customers` | 顧客 | 部品名 | 15 | ラベル: マスタ。作成者 1 |
| 2 | `products` | 商品 | 部品識別子 | 20 | ラベル: マスタ。作成者 1 |
| 3 | `orders` | 受注 | 部品名 | 20 | ラベル: 営業・受注管理。作成者 2。キーワード検索の対象: 件名・備考 |

どのアプリにも、次のシステムの部品が先頭にあります (読み込み専用)。

| 部品 ID | 部品名 | 部品識別子 | 種類 |
|---|---|---|---|
| 1 | ID | `id` | `id` (データ ID) |
| 2 | 登録日時 | `created_at` | `datetime` |
| 3 | 更新日時 | `updated_at` | `datetime` |
| 4 | 登録者 | `created_by` | `user` |
| 5 | 更新者 | `updated_by` | `user` |

表部品の中には、行のデータ ID の部品 (部品名 `表部品のデータID`・部品識別子 `data_id`・種類 `id`。部品 ID はモックが振る) が先頭に付きます。

### 1 顧客 (部品名)

| 部品 ID | 部品名 | 部品識別子 | 種類 | 備考 |
|---|---|---|---|---|
| 101 | 顧客コード | `code` | textbox | 必須 |
| 102 | 顧客名 | `name` | textbox | 必須 |
| 103 | ふりがな | なし | textbox | |
| 104 | 区分 | `category` | select | 法人 / 個人 / 官公庁 |
| 105 | ランク | `rank` | radio | A / B / C |
| 106 | 業種タグ | `tags` | checkbox | 製造 / 小売 / 卸 / サービス / 官公庁、その他の値も可 |
| 107 | 住所 | `address` | textarea | |
| 108 | 電話番号 | `phone` | textbox | |
| 109 | 与信限度額 | `credit_limit` | number | |
| 110 | 取引開始日 | `since` | date | |
| 111 | 担当者 | `owner` | users | |
| 112 | 担当部署 | `department` | groups | |
| 113 | 受注一覧 | `orders` | rel_list | 受注の `顧客ID` がこのデータの ID に等しいデータの 受注番号・件名・状態・受注日 |

### 2 商品 (部品識別子)

| 部品 ID | 部品名 | 部品識別子 | 種類 | 備考 |
|---|---|---|---|---|
| 201 | 商品コード | `product_code` | textbox | 必須 |
| 202 | 商品名 | `product_name` | textbox | |
| 203 | 分類 | `category` | select | 文具 / 紙製品 / 事務機器 / 家具 |
| 204 | 単価 | `unit_price` | number | |
| 205 | 原価 | `cost` | number | |
| 206 | 在庫数 | `stock` | number | |
| 207 | 販売チャネル | `channels` | listbox | 店舗 / 通販 / 法人営業 |
| 208 | 説明 | `description` | richeditor | |
| 209 | 社内メモ | なし | textarea | 識別子が無いので API では読み書きできない |
| 210 | 発売日 | `release_date` | date | |
| 211 | 価格履歴 | `price_history` | input_list | 中は 212 適用日 `applied_on` (date)・213 価格 `price` (number)・214 備考 `note` (textbox) |
| 215 | 粗利 | `margin` | expression | `[単価]-[原価]` (number) |

### 3 受注 (部品名)

| 部品 ID | 部品名 | 部品識別子 | 種類 | 備考 |
|---|---|---|---|---|
| 301 | 受注番号 | `order_no` | textbox | 必須 |
| 302 | 件名 | `title` | textbox | |
| 303 | 顧客ID | `customer_id` | number | 顧客のデータ ID |
| 304 | 顧客名 | `customer_name` | 参照部品 (textbox) | `顧客ID` で顧客を引いた `顧客名` |
| 305 | 状態 | `status` | select | 見積中 / 受注 / 出荷済 / 完了 / 失注 |
| 306 | 担当 | `assignee` | users | |
| 307 | 受注日 | `order_date` | date | |
| 308 | 納期日時 | `due_at` | datetime | 時刻の単位 30 分 |
| 309 | 訪問時刻 | `visit_time` | time | 時刻の単位 15 分 |
| 310 | 条件 | `conditions` | checkbox | 急ぎ / 分納可 / 請求書要、その他の値も可 |
| 311 | 明細 | `items` | input_list | 中は 312 商品コード `product_code` (textbox)・313 品名 `item_name` (textbox)・314 数量 `quantity` (number)・315 単価 `unit_price` (number)・316 金額 `amount` (expression `[数量]*[単価]`)・317 添付 `attachment` (files) |
| 318 | 合計金額 | `total` | expression | `SUM([明細].[金額])` (number) |
| 319 | 資料 | `documents` | files | |
| 320 | 備考 | `note` | textarea | |
| 321 | 顧客ランク | `customer_rank` | 参照部品 (radio) | `顧客ID` で顧客を引いた `ランク` |

検索・並び・ページングを試しやすいよう、次のような値を混ぜてあります。

- 空の値 (区分・与信限度額・取引開始日・住所・担当者・受注 7 と 14 の受注日 / 納期日時 / 訪問時刻・明細の単価など)・同じ値の行
- `"` を含む値 (顧客 6・受注 6。顧客 6 の住所は `\` も)・改行を含む値 (顧客 7 の住所)・小数 (顧客 13 の与信限度額)
- 大文字と小文字だけが違う値 (顧客 13 / 14 の `Blue Harbor` / `blue harbor`・商品 16 / 17 の `multi-pen ABC` / `MULTI-PEN abc`)
- 選択肢に無い「その他」の値 (顧客 10 の業種タグ `出版`・受注の条件 `要相談`)
- 版が 3 のデータ (顧客 2)・参照先の無いデータ (受注 20 の顧客ID 999)
- 添付ファイル (受注 1 の資料 2 つと明細 1 行目の添付・受注 5 の資料 1 つ。中身は短い文字)

### 組織・ラベル

- 組織: 1 本社 › 2 営業部 › 3 東京営業課・4 大阪営業課、1 本社 › 5 管理部 › 6 経理課
- アプリケーションラベル: 1 営業 (blue)・2 マスタ (green)・3 受注管理 (yellow。親は 1)

## サンプルの利用者

| ID | ログイン ID | パスワード | 名前 | 所属 | アクセスキー | 権限 |
|---|---|---|---|---|---|---|
| 1 | `clb_api` | `mock-clb-api-pass` | CLB 連携 | 管理部 | `mock-key-clb-api-00000000000000000000` | 全部のアプリを読む・書く・消す |
| 2 | `yamada` | `mock-yamada-pass` | 山田 太郎 | 東京営業課 | `mock-key-yamada-000000000000000000000` | 全部。お気に入り: 受注。個人グループ 1 プロジェクトA (2・3・5) |
| 3 | `suzuki` | `mock-suzuki-pass` | 鈴木 花子 | 大阪営業課 | なし (ログインして使う) | 全部 |
| 4 | `tanaka` | `mock-tanaka-pass` | 田中 一郎 | 経理課 | `mock-key-tanaka-readonly-00000000000` | 3 つのアプリを読むだけ |
| 5 | `sato` | `mock-sato-pass` | 佐藤 美咲 | 東京営業課・経理課 (代表は経理課) | `mock-key-sato-nodelete-000000000000` | 3 つのアプリを読む・書く (消せない)。商品の 原価 は読めない (`error: unauthorized`)・単価 は読めるが書けない |
| 6 | `kimura` | `mock-kimura-pass` | 木村 健 | なし | なし (ログインして使う) | 全部 |

アクセスキーは「アクセスキー設定で発行したキー」の代わりです。`login` で発行したキーも使えます。

## 対応している操作

`/cgi-bin/dneo/{モジュール名}.cgi` に GET でも POST でも応えます。パラメーターは GET ではクエリ文字列、POST ではフォーム (`application/x-www-form-urlencoded`)・multipart から読み (実物と同じく POST では URL のクエリを読みません)、同じ名前が複数あれば全部読みます。
応答は JSON (`status` が先頭) で、失敗も HTTP 200 の `{"status":"ng","errorno":9020,"errormessage":"...","errmsgadd":"app_id"}` です (Basic 認証・429・404 と、仕込んだ障害を除く)。下の表のほかの操作は `errorno` 9012 です。

| モジュール | action | 内容 |
|---|---|---|
| `dneor` | `login` | `login_id` / `password` → `access_key`・`user_id`・`name`・`default_group_id`。アクセスキーは要らない |
| `dneor` | `logout` | ログインで発行したキーを無効にする |
| `appsr` | `get_app` | `app_id` → `id`・`name`・`app_status`・`overview`・アイコンの URL・`fields.item` (部品ごとに `id`・`name`・`field_alias`・`is_ref`・`readonly`・`system`・`type`・`options` (タブ区切り)・`allow_other`・`time_unit`・表部品と参照データ一覧は `child.list.item`) |
| `appsr` | `list_data` | `app_id`・`fields`・`filter`・`keyword`・`sort_field_id`・`sort_order`・`offset`・`limit` → `list.item` |
| `appsr` | `count_data` | `app_id`・`fields`・`filter`・`keyword` → `allcnt` |
| `appsr` | `get_data` | `app_id`・`data_id`・`load_rel_list` (`on` / `off`) → `record` |
| `appsr` | `insert_data` | `app_id`・部品の値 → `ID` |
| `appsr` | `update_data` | `app_id`・`data_id`・`{{revision}}`・部品の値 → `ID` |
| `appsr` | `delete_data` | `app_id`・`data_id` → `delete_count` |
| `appsr` | `list_apps` | `label_id` (ラベル ID か `all` / `self` / `favorite`)・`keyword`・`offset`・`limit` → その利用者が読めるアプリ (`id`・`name`・`app_status`・`overview_text`・アイコンの URL) |
| `appsr` | `list_applabels` | → ラベル (`id`・`name`・`color`・`parent_id`) |
| `zrconst` | `list_users` | `group_id` (正 = 組織・0 = 所属なし・負 = 自分の個人グループ) か `name` (名前・ふりがなの部分一致)・`offset`・`limit` → `allcnt`・`list.item` (`id`・`name`・`assigned_groups`) |
| `zrconst` | `list_groups` | `area` (`public` / `private`)・`group_id` (親)・`offset`・`limit` → `allcnt`・`list.item` (`id`・`name`・`children`) |
| `appsuite` | `download_data_file` | `app_id`・`field_id`・`id` (添付ファイルシステム ID) → ファイルの中身 (`Content-Type` はファイルの種類・`Content-Disposition` にファイル名) |

- `app_id` は数値の ID か `@識別子` です
- `list_data` の `limit` は 5000 まで (省略も 5000)、`list_apps` / `list_users` は 5000 まで、`list_groups` は 1000 まで
- `get_app`・`download_data_file`・`list_apps` のほかは、アプリが公開中 (`running`) でなければ `errorno` 9080 です

### 認証

| 渡し方 | 内容 |
|---|---|
| ヘッダー `X-Desknets-Auth: アクセスキー` | 両方あればこちらを使う。設定 `acceptHeaderKey` が false なら、ヘッダーは無いものとして扱う |
| パラメーター `access_key` | GET はクエリ文字列・POST はフォーム |

- 使えるキーは、`users` の `accessKeys` (アクセスキー設定で発行したキーの代わり) と、`login` で発行したキー (`mock-login-...`。ログインした日の 4 日後の 0 時まで有効) です
- 設定 `basicAuthUser` を入れると、全部の要求に Basic 認証が要ります。違えば HTTP 401 (JSON でない本文・`WWW-Authenticate` つき)

### 権限

- アプリの権限 (読む・書く・消す) は利用者ごとです。読み出し (`list_data` / `count_data` / `get_data` / `get_app` / ダウンロード) は読む、`insert_data` / `update_data` は書く、`delete_data` は消すが要ります。無ければ `errorno` -10008
- 部品の権限 (`fieldPermissions`): `none` は値が `{"error":"unauthorized"}` になりダウンロードも 9030、`read` は `deny_write` が付きます。どちらでも、その部品に値を送ると 9031 です
- データの `\permissions` (`allow_write`・`allow_delete`) は利用者のアプリの権限です

### データの形

`get_data` の `record` と `list_data` の `list.item` の要素は、部品のキー (アプリの設定で部品名か部品識別子。識別子の無い部品は出さない) → `{"val": 値}` です。

```json
{
  "\\permissions": {"allow_write": "on", "allow_delete": "on"},
  "revision": {"val": "3", "deny_write": "on"},
  "ID": {"val": "2", "deny_write": "on"},
  "顧客コード": {"val": "C-002"},
  "業種タグ": {"val": "卸\t小売"},
  "担当者": {"val": {"users": {"item": [{"id": "2", "Name": "山田 太郎"}]}}}
}
```

| 種類 | `val` |
|---|---|
| textbox / textarea / richeditor / radio / select | 文字 (空は `""`) |
| checkbox / listbox | 選んだ値をタブ区切りにした文字 |
| number | 数字の文字 (末尾の 0 を付けない。空は `""`) |
| date | `yyyy-MM-dd` |
| time | 0:00:00 からの秒数の文字 (`"32400"`) |
| datetime・登録日時・更新日時 | `yyyy-MM-ddTHH:mm:ss` (タイムゾーンなし) |
| id (データ ID) | 数字の文字 |
| users・user (登録者・更新者) | `{"users": {"item": [{"id", "Name"}]}}` |
| groups | `{"groups": {"item": [{"id", "Name"}]}}` |
| files | `{"attach": {"item": [{"id", "attachdisp", "mimetype", "url", "size"}]}}` |
| input_list・rel_list | `{"child_records": {"item": [{部品のキー: {"val": ...}, ...}]}}` (表部品の行には行のデータ ID の部品も入る) |
| expression | `{"val": "結果", "deny_write": "on", "type": "number"}`。計算できなければ `{"val": "", "hint": "理由"}` |
| 参照部品 | 参照先の部品の値。参照先が無ければ空。参照エラー (`broken`) は `{"error": "reference_error"}`、参照先のアプリがメンテナンス中なら `{"error": "under_maintenance"}` |

- `deny_write: "on"` は、書けない部品 (読み込み専用・システム・参照・自動計算・参照データ一覧)・その利用者がアプリに書けないとき・部品の権限が `read` のときに付きます
- 添付ファイルの `url` は `.../appsuite.cgi?action=download_data_file&app_id=..&field_id=..&id=..` です。ディレクトリは設定 `accessUrl`、無ければ要求の URL のディレクトリで作ります
- `list_data` で `fields` を省略すると、先頭の部品から順に 49 個 (設定 `defaultListFieldCount` から 1 を引いた数) と `revision` を返します。参照データ一覧は `fields` に書いても返しません (設定 `listOmittedTypes`)
- 参照データ一覧は、自分のアプリが部品識別子・参照先が部品名のアプリなら空です。`load_rel_list=off` でも空です

### 絞り込み条件 (filter)

`{"item": [{"field_id": "101", "operator": "=", "value": "C-001"}, ...]}`。複数の条件は AND です。`field_id` は表の外の部品 (システムの部品を含む) の部品 ID です。
公式の仕様の「検索条件の組み合わせ一覧」の組み合わせだけを受け、それ以外は `errorno` 9060 です。値の中のタブで複数の値に分けます。

| 種類 | operator | value | type |
|---|---|---|---|
| データ ID | `=` | 1 以上の整数 | |
| textbox | `=` `!=` / `starts_with` `ends_with` | 文字 | |
| textbox | `includes` `not_includes` | 文字 (タブ区切りで複数・どれかを含む) | |
| textarea / richeditor | `includes` `not_includes` | 同上 | |
| checkbox | `contains` `not_contains` / `includes` | 選択肢の値 (複数) / 文字 | |
| radio | `=` `!=` / `includes` | 選択肢の値 (複数) / 文字 | |
| select | `=` `!=` | 選択肢の値 (複数) | |
| listbox | `contains` `not_contains` | 選択肢の値 (複数) | |
| number | `=` `!=` `<` `<=` `>` `>=` | 数値 | |
| date / datetime | `=` `!=` `<` `<=` `>` `>=` | 日付の書式 (下) か、比べる同じ種類の部品の ID | 部品の ID のときは `field_id` |
| time | `=` `!=` `<` `<=` `>` `>=` | `hh:mm` | |
| files | `includes` / `matches` | 文字 (ファイル名。`matches` は中身の文字も) | |
| expression | textbox / number / date / datetime の組み合わせ・`includes` | 文字・数値・日付・日時・秒 (interval) | `textbox` `number` `date` `datetime` `interval` のどれか (必須) |
| users / user / groups | `contains` `not_contains` | ID (複数) | `id` (必須) |
| 全部 (データ ID のほか) | `is_null` `is_not_null` | 書かない | |

- 日付の書式: `yyyy`・`yyyy-MM`・`yyyy-MM-dd` (datetime はさらに `yyyy-MM-ddThh`・`yyyy-MM-ddThh:mm`) はその期間、`N days` (今日から N 日)・`N months:日` (日は `*` = 月全体・`e` = 末日・数字)・`N years:月:日` は今日を基準にした日 (モックの時計の現地時刻)。`hh:mm` はその 1 分の間です
- 期間と比べるとき: `=` は期間の中、`!=` は外、`<` は始まりより前、`<=` は終わりより前、`>` は終わり以降、`>=` は始まり以降
- `keyword` (キーワード検索): 空白で分けた語の全部が、対象の部品のどれかに含まれる行。対象はアプリの `keywordFields`、無ければ `fields` に書いた部品 (省略なら全部) のうち文字・選択の部品と自動計算

### 並び

`sort_field_id` (表の外の部品の部品 ID) と `sort_order` (`asc` / `desc`。省略は昇順)。並べられるのは textbox / radio / select / number / date / time / datetime / id / expression だけで、それ以外は `errorno` 9011 です。

### 書き込み (insert_data / update_data)

部品の値は `{{部品のキー}}` という名前のパラメーターで送ります (キーはアプリの設定で部品名か部品識別子)。`{{部品のキー#2}}` のように括弧の中に `#` を書くと、部品が見つからないエラーです (実物と同じ)。ファイルを 2 つ以上足す・消すときは同じ名前を繰り返します。`{{` で始まらないパラメーターは無視します。

| 種類 | 送る値 |
|---|---|
| textbox / textarea / richeditor | 文字 |
| radio / select | 選択肢の値 (空も可。radio で `allowOther` ならほかの値も可) |
| checkbox / listbox | 選択肢の値のタブ区切り (checkbox で `allowOther` ならほかの値も可) |
| number | `-12.5` の形 (空は空) |
| date | `yyyy-MM-dd` |
| time | 0:00:00 からの秒数 (0〜86399) |
| datetime | `yyyy-MM-ddTHH:mm` |
| users / groups | ユーザー・組織の ID のタブ区切り (無い ID はエラー) |
| input_list | 行の JSON 配列 `[{"表部品のデータID": "12", "数量": 3}, {"数量": 1}]` (値は文字か数値) |
| files | multipart のファイル `{{資料}}` (足す)・`{{資料}}.del_attachment_id` = 添付ファイルシステム ID (消す) |

- 更新は `{{revision}}` が要ります。データの版と違えば `errorno` 9040、`0` なら版を確かめません。更新のたびに版は 1 上がります (追加は 1)
- 追加で送らなかった部品は空です。更新は送った部品だけを変えます。必須の確かめは、追加では全部の必須の部品、更新では送った部品だけです (空なら 9051)
- 表部品: 送った配列の順が行の順になります。行のデータ ID のある行はその行を残して送った項目だけ変え、無い行は新しい行 (行のデータ ID はモックが振る)、送らなかった行は消えます。追加では行のデータ ID を書けません
- 表部品の行の添付ファイル: `{{明細}}0.{{添付}}` (ファイル) / `{{明細}}0.{{添付}}.del_attachment_id` で、表部品自体のパラメーター `{{明細}}` と一緒に送ります。番号は送った配列の位置 (0 から) です
- 添付ファイルの種類は、ファイルの `Content-Type`、無ければ拡張子 (`.txt` `.csv` `.pdf` `.png` `.jpg` `.gif` `.zip` `.xlsx` `.docx` `.json`。ほかは `application/octet-stream`) で決めます
- 登録者・更新者はアクセスキーの利用者、登録日時・更新日時はモックの時計です

### 削除 (delete_data)

`data_id` はカンマ区切りか、同じ名前を繰り返して複数書けます。無い ID は数えないだけで、エラーにしません。版の引数はありません。

## 状態を見る・戻す口 (/mock)

| 要求 | 内容 |
|---|---|
| `GET /mock/requests` | 受けた要求の記録 (古い順。`method`・`pathAndQuery`・`module`・`action`・`accessKeyIn`・`basicUser`・`contentType`・`parameters` (`password` は `***`)・`files` (パラメーター名とファイル名)・`responseStatus` (切ったときは 0)・`errorno`)。認証に失敗した要求・障害を仕込んだ要求も含む |
| `DELETE /mock/requests` | 記録を消す |
| `POST /mock/reset` | 全部を起動したときの状態に戻す (データのファイルの内容・設定に戻し、ログインで発行したキー・要求の記録・仕込んだ障害・時計の変更を捨てる) |
| `GET /mock/settings` | 設定 (下の「設定」) を JSON で |
| `POST /mock/settings` | 本文 `{"ignoreCase": true}` のように書いた項目だけ変える。知らない項目・型の違いは 400 |
| `POST /mock/faults` | 障害を仕込む (下の「障害を起こす口」) |
| `DELETE /mock/faults` | 仕込んだ障害を全部取り消す |

## 設定

データのファイルの `settings`・`/mock/settings`・テストからは `MockDeskNets.Settings` で変えます。

| 項目 | 既定 | 内容 |
|---|---|---|
| `acceptHeaderKey` | true | `X-Desknets-Auth` を受け付けるか。false = ヘッダーでキーを受け取れない Web サーバーを真似る |
| `basicAuthUser` / `basicAuthPassword` | null | Web サーバーの Basic 認証 (null なら無し) |
| `accessUrl` | null | [URL 設定] のアクセス URL の代わり (例 `https://desknets.example.invalid/cgi-bin/dneo/dneo.cgi`)。添付ファイル・アイコンの URL を作るのに使う |
| `cloudEdition` / `cloudMaxFields` | false / 50 | クラウド版を真似る。`list_data` / `count_data` の `fields` の要素 (版 `{"field_name":"revision"}` も数える。実物と同じ) が上限を超えたら `errorno` 9061 |
| `emulateQueue` | false | 「待ちが一定の件数を超えると 429」を真似る。オフでも要求は 1 つずつ順に処理する |
| `queueLimit` | 10 | 待ちがこの件数を超えたら 429 |
| `tooManyRequestsSeconds` | 10 | 429 を返し続ける秒数 |
| `processingMilliseconds` | 0 | 1 要求の処理にかける時間 (`emulateQueue` のときだけ。待ちを作るため) |
| `emptyMatchesNegation` | true | 否定の比較 (`!=`・`not_includes`・`not_contains`) が空の行を含むか |
| `emptyMatchesComparison` | false | 大小の比較 (`<` `<=` `>` `>=`) が空の行を含むか |
| `ignoreCase` | false | 文字の比較 (`=`・`!=`・`starts_with`・`ends_with`・`contains`・キーワード) と並びで大文字と小文字を区別しないか (`includes` / `not_includes` はこの設定によらず区別しない) |
| `emptyFirstInAscending` | true | 並びで空を先にするか (下の「モックが決めた動き」の並び) |
| `listRevisionWithFields` | false | `list_data` で `fields` を書いたとき、`fields` に `{"field_name":"revision"}` が無くても `revision` を返すか (実物は返さない。`revision` を書けば設定によらず返す) |
| `listOmittedTypes` | `["rel_list"]` | `list_data` が値を返さない部品の種類 |
| `defaultListFieldCount` | 50 | `fields` を省略したときに返す部品の数 (`revision` を含む) |

## 障害を起こす口

`POST /mock/faults` の本文:

```json
{"kind": "status", "status": 503, "count": 1, "module": "appsr", "action": "list_data"}
```

| `kind` | 内容 | ほかの項目 |
|---|---|---|
| `status` | 何も実行せずに HTTP `status` を返す (既定 500)。本文は `body` (省略すると JSON でない HTML) | `status`・`body` |
| `ng` | 何も実行せずに HTTP 200 の `status: ng` を返す | `errorno` (既定 9099)・`message`・`errmsgadd` |
| `disconnect` | 何も実行せずに接続を切る | |
| `delay` | `delayMs` (既定 5000) 待ってから処理する | `delayMs` |
| `afterWrite` | 書き込み (`insert_data` / `update_data` / `delete_data` のうち成功したもの) を実行したうえで、`status` があればその HTTP の状態 (JSON でない本文)、無ければ接続を切る | `status`・`body` |

- `count` (既定 1) の回数だけ効きます。`module`・`action` を書くと、合う要求だけに効きます
- 順は「記録 → 遅延 → 実行しない障害 → Basic 認証 → 429 → 認証 → 処理 → 書いたあとの障害」です。書き込みが失敗した要求 (`status: ng`) には書いたあとの障害は使われません
- `body` が `{` で始まれば `Content-Type` は `application/json`、そうでなければ `text/html` です

## データのファイル (mock-data.json)

```json
{
  "settings": { "ignoreCase": false },
  "groups": [ {"id": 1, "name": "本社", "parentId": 0} ],
  "labels": [ {"id": 1, "name": "営業", "color": "blue"} ],
  "users": [
    {"id": 1, "loginId": "clb_api", "password": "mock-clb-api-pass", "name": "CLB 連携", "groups": [1], "accessKeys": ["mock-key-clb-api-00000000000000000000"]},
    {"id": 2, "loginId": "tanaka", "password": "mock-tanaka-pass", "name": "田中 一郎", "permissions": {"@orders": ["read"]}}
  ],
  "apps": [
    {
      "id": 3, "alias": "orders", "name": "受注", "useFieldAlias": false,
      "fields": [
        {"id": 301, "name": "受注番号", "alias": "order_no", "type": "textbox", "required": true},
        {"id": 311, "name": "明細", "type": "input_list", "fields": [
          {"name": "数量", "type": "number"}, {"name": "単価", "type": "number"},
          {"name": "金額", "type": "expression", "expression": "[数量]*[単価]"}]},
        {"id": 318, "name": "合計金額", "type": "expression", "expression": "SUM([明細].[金額])"},
        {"id": 319, "name": "資料", "type": "files"}
      ],
      "records": [
        {"受注番号": "O-1", "明細": [{"数量": 2, "単価": 480}],
         "資料": [{"name": "見積書.txt", "text": "見積書"}], "$createdAt": "2026-01-01T09:00:00", "$createdBy": 1}
      ]
    }
  ]
}
```

- 項目は `settings`・`systemFields`・`groups`・`users`・`labels`・`apps` だけです (知らない項目はエラー)。コメント (`//`) と末尾のカンマは書けます
- `settings`: 上の「設定」の項目
- `systemFields`: システムの部品の ID・名前・識別子を変える (`dataId`・`createdAt`・`updatedAt`・`createdBy`・`updatedBy`・`rowId` に `{"id","name","alias"}`)。アプリの `systemFields` でアプリごとにも変えられます。既定は上の「サンプルのアプリ」の表
- `groups`: `id`・`name`・`parentId` (ルート直下は 0)
- `labels`: `id`・`name`・`color` (`blue` / `green` / `yellow` / `pink` / `red` / `gray`)・`parentId`
- `users`: `id`・`loginId`・`password`・`name`・`kana`・`groups` (組織の ID)・`defaultGroupId` (省略は最初の組織)・`accessKeys`・`permissions` (アプリ → `read` / `write` / `delete`。書かなければ全部のアプリに全部。書いたら書いていないアプリは権限なし)・`fieldPermissions` (アプリ → 部品名か部品識別子 → `read` / `none`)・`favorites` (アプリ)・`personalGroups` (`id`・`name`・`members`)。アプリは ID か `@識別子`
- `apps`: `id` (必須)・`name` (必須)・`alias` (アプリケーション識別子)・`useFieldAlias` (部品識別子で取得・設定するか。既定 false)・`appStatus` (`running` / `maintenance` / `stopped`)・`overview` (HTML)・`labels`・`owner` (作成者の利用者 ID)・`keywordFields` (キーワード検索の対象)・`systemFields`・`fields` (必須)・`records`
- `fields`: `id` (省略すると、100 とアプリの中の最大の ID の大きい方の次から順に振る)・`name` (必須)・`alias`・`type`・`required`・`readonly`・`options` (checkbox / radio / select / listbox に必須)・`allowOther` (checkbox / radio)・`timeUnit` (time / datetime)・`expression`・`resultType` (`number` (既定) / `textbox` / `date` / `datetime` / `interval`)・`ref`・`relList`・`broken`・`fields` (表部品の中)
  - 種類: `textbox` `textarea` `richeditor` `checkbox` `radio` `select` `listbox` `number` `date` `time` `datetime` `files` `expression` `users` `groups` `input_list` `rel_list`。表部品の中には `input_list` / `rel_list` と参照部品は置けません
  - 参照部品は `type` を書かずに `ref` (`key` = このアプリのキーの部品・`app` = 参照先のアプリ・`match` = 参照先で突き合わせる部品 (省略はデータ ID)・`field` = 見せる部品)。種類と選択肢は参照先の部品から写します。`broken: true` で参照エラーを真似ます
  - 参照データ一覧 (`rel_list`) は `relList` (`key`・`app`・`match`・`fields` = 見せる部品の配列)
  - 部品名・部品識別子は同じ階層で重ならないこと。`}}` と `#` は使えません。キーが `revision` になる部品は置けません。部品 ID は表部品の中も含めてアプリの中で重ならないこと
- `expression`: モックが読める範囲の式で、AppSuite の式の書き方を真似たものではありません。数値・`"文字"`・`[部品名か部品識別子]`・`+ - * /`・単項の `-`・`&` (文字の連結)・括弧・`SUM([表部品].[部品])` だけ書けます。表部品の中の式は同じ行の部品だけを使えます。空は 0、0 で割ると計算できない (`hint`) になります
- `records`: 部品名か部品識別子 → 値。値は API で送る文字の形か数値のほか、checkbox / listbox / users / groups は配列、time は `"HH:mm"` / `"HH:mm:ss"`、datetime は秒つきも可、files は `[{"name", "mimetype", "text" か "base64"}]`、表部品は行のオブジェクトの配列 (行に `$id` も可)。
  ほかに `$id` (データ ID。書かなければ順に振る)・`$revision` (初めの版。既定 1)・`$createdAt` / `$updatedAt` (`yyyy-MM-ddTHH:mm[:ss]`)・`$createdBy` / `$updatedBy` (利用者 ID。既定は最初の利用者) を書けます。値の書式と選択肢は書き込みと同じに確かめます (必須は確かめません)

## テストから使う

モックは `MockDeskNets` (アプリ・データ・設定を持つ) と、HTTP に結び付ける拡張メソッド `MapMockDeskNets` に分かれています。
テストごとにインスタンスを作ると、それぞれが自分のデータを持ち、互いに影響しません。

```csharp
var mock = MockDeskNets.FromJson(json);                 // FromFile(path) / FromObject(匿名型など) でも作れる
mock.SetTime(new DateTime(2026, 11, 1, 9, 0, 0));

var builder = WebApplication.CreateBuilder();
builder.WebHost.UseTestServer();                        // Microsoft.AspNetCore.TestHost
var app = builder.Build();
app.MapMockDeskNets(mock);
await app.StartAsync();
var client = app.GetTestClient();
```

`Program` は `public partial class Program` なので、`WebApplicationFactory<Program>` でも立てられます。
TestServer で立てると、モックが接続を切ったとき (`DisconnectNext` / `DisconnectAfterWrite`) にクライアントへ届く例外は `HttpRequestException` ではなく `OperationCanceledException` などになります。実際の通信で接続が切れたときと同じにするには、TestServer の `CreateHandler()` を `DelegatingHandler` で包んで置き換えてください。

| メンバー | 内容 |
|---|---|
| `FromJson(string)` / `FromFile(string)` / `FromObject(object)` | `mock-data.json` の形から作る。誤りがあれば `InvalidDataException` (どこが違うかを含む) |
| `Reset()` | 作ったときの状態に戻す (`/mock/reset` と同じ。テストの口で足したアプリ・データも消える) |
| `Settings` | 設定 (`MockSettings`)。書き換えてよい。`GetSettingsJson()` / `UpdateSettings(json)` で JSON でも |
| `Apps` / `GetApp(appId)` / `GetApp("@識別子")` | アプリ (`MockApp`: `Id`・`Alias`・`Name`・`UseFieldAlias`・`AppStatus`・`Overview`・`Labels`・`OwnerId`・`KeywordFields`・`Fields`。`MockField`: `Id`・`Name`・`Alias`・`Type`・`EffectiveType`・`ReadOnly`・`System`・`Role`・`Required`・`Options`・`AllowOther`・`TimeUnit`・`Expression`・`ResultType`・`Reference`・`RelList`・`Broken`・`Children`・`IsRef`・`IsWritable`)。`GetApp` は無ければ `ArgumentException` |
| `AddApp(definition)` | アプリを足す (`apps` の 1 つと同じ形・`records` も可) |
| `AddField(app, definition)` | 表の外の最後に部品を足す (`fields` の 1 つと同じ形)。既にあるデータではその部品は空 |
| `Users` / `AddUser(definition)` / `Groups` / `Labels` | 利用者 (`MockUser`)・組織・ラベル。`Users` は足す・書き換えてよい |
| `IssueAccessKey(userId)` / `IssuedAccessKeys` | `login` と同じアクセスキーを発行する / 発行してまだ有効なキー |
| `Clock` / `SetTime(time)` / `AdvanceTime(span)` | 登録日時・更新日時・相対の日付の条件・ログインのキーの期限に使う時計。既定はこのマシンの現地の今の時刻 |
| `GetRecord(app, dataId)` / `GetRecords(app)` | データを `get_data` の `record` と同じ形 (`JsonObject`。権限の制限なし・参照データ一覧も入れる) で。無ければ null / データ ID の昇順 |
| `GetRevision(app, dataId)` / `GetDataIds(app)` | 版 (無ければ null) / データ ID の一覧 (昇順)。`app` は文字 (`"3"` か `"@orders"`) |
| `AddRecord(app, record, userId = null)` | データを足す (`records` の 1 件と同じ形。権限・必須は見ない)。戻り値はデータ ID。足せなければ `InvalidOperationException` |
| `UpdateRecord(app, dataId, values, userId = null)` | データを書き換える (書いた部品だけ・表部品は書いた行で置き換え・版を 1 上げる。権限と版は見ない)。別の利用者が先に更新した状況を作るのに使う。戻り値は新しい版 |
| `DeleteRecord(app, dataId)` | データを消す。無ければ false |
| `GetAttachment(attachmentId)` | 添付ファイル (`MockAttachment`: `Id`・`Name`・`MimeType`・`Content`)。無ければ null |
| `Requests` / `ClearRequests()` / `GetRequestsJson()` | 受けた要求の記録 (`MockRecordedRequest`: `Method`・`Path`・`PathAndQuery`・`Module`・`Action`・`Parameters`・`Files`・`AccessKey`・`AccessKeyIn`・`BasicUser`・`ContentType`・`ResponseStatus`・`ErrorNo`・`Get(name)`) |
| `FailNext(status, body = null, when = null, count = 1)` | 次の count 回の要求 (`when` に合うものだけ) に、何も実行せずに HTTP status を返す (`body` を省略すると JSON でない本文) |
| `NgNext(errorNo = 9099, message, errMsgAdd, when = null, count = 1)` | 何も実行せずに `status: ng` を返す |
| `DisconnectNext(when = null, count = 1)` | 何も実行せずに接続を切る |
| `DelayNext(delay, when = null, count = 1)` | delay だけ待ってから処理する (タイムアウトを試す) |
| `FailAfterWrite(status = 500, body = null, when = null, count = 1)` | 成功した書き込みを実行したうえで status を返す |
| `DisconnectAfterWrite(when = null, count = 1)` | 成功した書き込みを実行したうえで接続を切る (書き込みは済んだのに応答だけ失われる状況) |
| `ClearFaults()` | 仕込んだ障害を全部取り消す |
| `HandleAsync(MockRequest)` | 要求 1 つを HTTP を通さずに処理する (`MapMockDeskNets` が使っている) |

`when` の例: `r => r.Module == "appsr" && r.Action == "update_data"`。

## モックが決めた動き (公式の仕様に無い・実物は未確認)

公式の仕様に書かれていないので、モックが決めた動きです。実物が同じとは限りません。設定で切り替えられるものは、どちらの動きでも試せます。

- **errorno・errormessage・errmsgadd**: 番号は全部モックが決めた値です (下の「errorno」)。メッセージの文言と `errmsgadd` に入れるもの (パラメーター名など) もモックのものです。失敗はどれも HTTP 200 の `status: ng` で返します
- **空の値と比較**: 否定の比較 (`!=`・`not_includes`・`not_contains`) は空の行も合うとし (`emptyMatchesNegation`)、大小の比較は空の行を合わないとします (`emptyMatchesComparison`)。`=`・`includes` などは空の行に合いません
- **文字の比較**: 文字コード順 (序数) で、大文字と小文字を区別します (`ignoreCase`)。`includes` は部分一致で、実物 (V9.7) と同じく大文字と小文字を区別しません
- **並び**: 並びの指定が無ければデータ ID の昇順、同じ値の行はデータ ID の昇順です。空の値は、既定では昇順で先頭・降順で最後になります (`emptyFirstInAscending` を false にすると昇順で最後・降順で先頭)。文字は序数順です
- **並べられる種類**: textbox / radio / select / number / date / time / datetime / id / expression だけです (ほかは 9011)
- **`list_data` の `revision`**: `fields` を書いたときは、`fields` に `{"field_name":"revision"}` があるときだけ返します (実物と同じ。`listRevisionWithFields` で変えられます)。参照データ一覧は返しません (`listOmittedTypes`)
- **`fields` の書き方**: `field_name` と `field_alias` はアプリの設定 (部品名 / 部品識別子) に関係なく、どちらでも受けます。表の外の部品だけです。無い部品は 9022
- **書けない部品への書き込み**: 読み込み専用・システム・参照・自動計算・参照データ一覧・部品の権限 (`read` でも `none` でも) のある部品に値を送ると 9031 にします (無視しません)。知らない部品のキーは 9022、同じ部品に値を 2 つ送ると 9011 です
- **値の書式**: 書式・選択肢に合わない値・無いユーザー / 組織の ID は 9050 です。datetime に秒を付けると 9050 です。number は `-12.5` の形 (指数・桁区切りなし) だけを受けます
- **空にする書き込み**: 空の文字を送ると、文字・選択の部品は空の文字、number / date / time / datetime は空、checkbox / listbox / users / groups は 0 件になります
- **表部品**: 追加で行のデータ ID を書く・更新で無い行のデータ ID を書く・同じ行のデータ ID を 2 回書くのは 9050 です。表部品の中の添付ファイルを行の JSON に書くと 9031 です
- **添付ファイルの削除**: その部品に無い添付ファイルシステム ID を消そうとすると 9050 です。追加 (`insert_data`) では削除の指定を無視します
- **添付ファイルの URL とダウンロード**: URL の形 (`appsuite.cgi?action=download_data_file&...`) と、ダウンロードの応答の形はモックのものです。添付ファイルシステム ID と表部品の行のデータ ID はモック全体で順に振ります
- **`update_data` で無いデータ ID**: 版の確かめより先に 9021 です
- **`delete_data`**: カンマ区切り・繰り返しで複数の ID を受け、無い ID は数えないだけです (エラーにしない)
- **公開中でないアプリ**: `maintenance` / `stopped` のアプリは、データの読み書きを 9080 にします。`get_app` と添付のダウンロードは通します
- **`logout`**: ログインで発行したキーだけを無効にします。アクセスキー設定のキー (`accessKeys`) で `logout` しても成功し、キーは使えるままです
- **ログインのキーの期限**: 公式の仕様の「3 日経過後の午前 0 時」を、ログインした日の 4 日後の 0 時 (モックの時計) としています
- **ヘッダーとパラメーター**: 両方にアクセスキーがあればヘッダーを使います
- **部品の権限と自動計算**: 自動計算は部品の権限を見ずに計算します (読めない部品を使った式の結果も見えます)。表部品の中の部品の権限は、表部品自体の権限で決まります
- **参照部品**: 参照先は、キーの値の文字が等しいデータのうちデータ ID の最も小さいものです
- **自動計算**: 式の書き方はモックのものです。空は 0 として計算し、0 で割る・数値でない値は `{"val": "", "hint": "理由"}` にします。`resultType` が `number` でも、結果が数値なら数値の書式です
- **相対の日付**: `N months:日` / `N years:月:日` で日がその月の日数を超えたら末日にします。今日はモックの時計の現地の日付です
- **キーワード検索**: 対象の部品・空白での分け方・全部の語を含む行とする扱いはモックのものです (コネクターは使っていません)
- **`list_apps`**: `overview_text` は説明の HTML のタグを外して 256 文字までにしたもの、アイコンの URL は固定の値です
- **429**: 待ちが `queueLimit` を超えたら、それから `tooManyRequestsSeconds` 秒の間すべての要求に 429 (JSON でない本文) を返します (`emulateQueue` のときだけ)

## errorno

**-10008 のほかは全部モックが決めた値で、実物の desknet's NEO の番号とは関係ありません** (見て分かるように 9000 番台にしています)。公式の仕様にエラー番号の一覧はありません。コネクターが種類を見分けるのは -10008 (アクセス権が無い。実物 V9.7 で確かめた番号) だけです。テストからは `MockErrorNo` の定数で参照できます。

アクセスキーが無い・正しくない・期限切れ・ログアウト済みのときは、`status` = ng ではなく、実物と同じ**本文なしの HTTP 403** を返します。

| errorno | `MockErrorNo` | いつ | `errmsgadd` |
|---|---|---|---|
| 9002 | `LoginFailed` | `login` のログイン ID かパスワードが違う | (空) |
| 9010 | `MissingParameter` | 必須のパラメーターが無い (`action`・`app_id`・`data_id`・`login_id`・`password`・`{{revision}}`・`field_id`・`id`・行の添付に要る表部品のパラメーター) | パラメーター名 |
| 9011 | `InvalidParameter` | パラメーターの値の誤り (整数でない `offset` / `limit` / `data_id` / `sort_field_id` など・`sort_order`・`load_rel_list`・`fields` の形・並べられない部品・同じ部品に値が 2 つ・読めないファイルのパラメーター名・無い行の番号・`area`・`group_id`・`label_id`) | パラメーター名 |
| 9012 | `UnknownAction` | モックが応えないモジュール / action | `action` |
| 9020 | `AppNotFound` | アプリが無い | `app_id` |
| 9021 | `DataNotFound` | データが無い (`get_data` / `update_data`) | `data_id` |
| 9022 | `FieldNotFound` | 部品が無い (`fields`・`sort_field_id`・書き込みのキー・表部品の中のキー・ダウンロードの `field_id`) | パラメーター名 |
| 9023 | `AttachmentNotFound` | ダウンロードの添付ファイルが無い | `id` |
| -10008 | `NoPermission` | アプリの権限 (読む・書く・消す) が無い (実物と同じ番号) | `app_id` |
| 9030 | `NoFieldPermission` | ダウンロードで部品の権限が `none` | `field_id` |
| 9031 | `FieldNotWritable` | 書けない部品・部品の権限のある部品に値を送った | パラメーター名 |
| 9040 | `RevisionMismatch` | `{{revision}}` がデータの版と違う | `{{revision}}` |
| 9050 | `InvalidValue` | 部品の値の誤り (書式・選択肢・無い ID・表部品の値・無い添付の削除・表部品の行のデータ ID) | パラメーター名 |
| 9051 | `RequiredValue` | 必須の部品が空 (表部品の中も) | パラメーター名 |
| 9060 | `InvalidFilter` | `filter` の誤り (書き方・部品・使えない組み合わせ・値の書式) | `filter` |
| 9061 | `TooManyFields` | `cloudEdition` で `fields` の部品が上限を超えた | `fields` |
| 9080 | `AppNotRunning` | アプリが公開中でない (メンテナンス中・停止中) | `app_id` |
| 9099 | `InjectedFault` | 仕込んだ障害 (`ng`) の既定の番号 | 指定したもの |

JSON の `status` でない応答:

| HTTP | いつ |
|---|---|
| 401 | Basic 認証が違う (`basicAuthUser` を入れたとき) |
| 404 | `/cgi-bin/dneo/` の下で、ファイル名の拡張子が `.cgi` / `.exe` でない |
| 429 | `emulateQueue` で待ちがあふれた |

## 実装していないもの

- 上の「対応している操作」のほかの API (表の外は 9012)。Webhook もありません
- アプリの部品の初期値・入力チェック (文字数・数値の桁数や範囲・時刻の単位に合うか)。`get_app` に必須 (`required`) は出しません
- `auto_action`・`relookup_key_field` などの、書き込みの付帯の動き (知らないパラメーターとして無視します)
- 表部品の中の参照部品・自動計算の関数 (`SUM` のほか)・AppSuite の式の書き方
- 部品の種類: 上の「データのファイル」の種類のほか (ラベル・区切りなどの表示用の部品など) はありません
- データ単位のアクセス権・ワークフロー・アプリの管理の権限
- タイムゾーン (日時はタイムゾーンなしの値のまま扱います)
- 同時の処理 (要求は 1 つずつ順に処理します)・要求の大きさや回数の制限 (`emulateQueue` の 429 のほか)。障害 (5xx・切断・遅延) はテストから仕込んだときだけ起きます
