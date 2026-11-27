# desknet’s NEO・AppSuite 公開API一覧

**調査日 2026-11-26 ｜ 対象 desknet’s NEO V9.7時点の日本語公開仕様 ｜ 用途 CLBコネクタの実装・レビュー**

公式マニュアルのAPI目次を基準に、本体4操作とAppSuite 10操作の**全14操作**を掲載する。表は公式目次順。各行の「公式仕様」は、その操作のパラメーター、レスポンス、実行例を掲載した節に直接リンクする。AppSuiteから外部に送信するWebhookは別表にまとめた。以下は公開仕様の調査結果で、実機での動作検証は未実施。[公式API目次](https://www.desknets.com/neo/help_apps/ja_JP/appendix/format/menu.html) ・ [製品のリリース履歴](https://www.desknets.com/neo/releases/)

## 1. desknet’s NEO本体の共通API　4操作

表の入力欄では共通の `action` と認証キーを省略する。ログイン時はログインIDとパスワードを使用する。この4操作はクラウド版・パッケージ版のV6.1以降が対象。[本体APIの公式FAQ](https://faq.desknets.com/neo/faq/NEO-T0746)

| No. | 操作 | モジュール / action | 操作固有の入力 | 成功時の返り値・動作 |
|---|---|---|---|---|
| 01 | ログイン [公式仕様][n01] | `dneor` / `login` | `login_id`、`password` | `access_key`、`user_id`、`name`、`default_group_id`。発行キーは3日経過後の午前0時まで有効 |
| 02 | ログアウト [公式仕様][n02] | `dneor` / `logout` | ログインAPIで得たキーを認証に使用 | そのログインで発行されたキーを失効させる |
| 03 | ユーザー一覧 [公式仕様][n03] | `zrconst` / `list_users` | 任意の `group_id`、`name`、`offset`、`limit` | `allcnt` と `list.item`。ID、氏名、所属組織と代表組織フラグを取得。上限5,000人/回。group_id指定時はnameを無視。正のIDは組織、負は個人グループ、0は組織未所属 |
| 04 | 組織一覧 [公式仕様][n04] | `zrconst` / `list_groups` | 任意の `area`、`group_id`、`offset`、`limit` | `allcnt` と `list.item` のID、名称、子の件数。上限1,000件/回。既定はルート直下、親IDを渡すとその直下。`area=private` は個人グループを取得し親IDを無視 |

## 2. AppSuite API　10操作

以下の「版」は操作の提供開始版を示す。パラメーターや部品型の説明はV9.7時点のもの。データ操作とアプリ詳細で使う `app_id` は数値IDまたは先頭に `@` を付けたアプリ識別子。原則としてモジュールは `appsr`。No.08のみ、サーバーから返ったファイルURLを使う。[初期のAPI公開](https://www.desknets.com/neo/releases/v52/) ・ [AppSuite FAQ](https://faq.desknets.com/neo/faq/NEO-A0023) ・ [V9.6の追加操作](https://www.desknets.com/neo/releases/v96/)

| No. | 操作・版 | action または呼出先 | 操作固有の入力 | 成功時の返り値・動作 |
|---|---|---|---|---|
| 05 | データ一覧・V5.5 [公式仕様][a05] | `list_data` | 必須 `app_id`。任意 `fields`、`filter`、`keyword`、`sort_field_id`、`sort_order`、`offset`、`limit` | `list.item` にレコード。最大5,000件/回。並べ替えは部品ID 1つ、昇順または降順。部品によって詳細取得と返る内容が異なる |
| 06 | データ件数取得・V5.5 [公式仕様][a06] | `count_data` | 必須 `app_id`。任意 `fields`、`filter`、`keyword` | `allcnt` に絞り込み後の総件数。fieldsはキーワード検索の対象を決める用途に使われる |
| 07 | データ参照・V5.2 [公式仕様][a07] | `get_data` | 必須 `app_id`、`data_id`。任意 `load_rel_list` | `record` に部品値、版、操作権。load_rel_listの既定はon。offで参照データ一覧を空にできる |
| 08 | データダウンロード・V6.1 [公式仕様][a08] | 添付の `url`。公式例のactionは `download_data_file` | No.05または07で得た添付URLにアクセスキーを付ける | ファイルのバイナリ。呼出側でモジュール名・クエリを組み立てる必要はない |
| 09 | データ追加・V5.2 [公式仕様][a09] | `insert_data` | 必須 `app_id`。各部品値は `{{部品キー}}`。任意 `relookup_key_field`、`auto_action`。添付・表部品も指定可能 | 新規レコードの `ID`。部品の必須条件や入力制約は対象アプリに従う |
| 10 | データ変更・V5.2 [公式仕様][a10] | `update_data` | 必須 `app_id`、`data_id`、`{{revision}}`。変更する部品、任意の `relookup_key_field`、`auto_action`、添付追加・削除指定 | 更新したレコードの `ID`。更新前の版を渡して競合検出。0を指定すると版チェックを省略。成功応答のIDは新版番号ではない |
| 11 | データ削除・V5.2 [公式仕様][a11] | `delete_data` | `app_id`、`data_id`。複数IDはカンマ区切りまたは同名パラメーターの繰り返し | `delete_count` に実際の削除件数。公開仕様にrevision引数はない |
| 12 | アプリケーションラベル一覧・V9.6 [公式仕様][a12] | `list_applabels` | 操作固有の引数なし | `list.item` の `id`、`name`、`color`、`parent_id`。アプリ一覧をラベルで絞る際に使う |
| 13 | アプリケーション一覧・V9.6 [公式仕様][a13] | `list_apps` | 任意 `label_id`、`keyword`、`offset`、`limit`。label_idはラベルIDまたはall/self/favorite | `list.item` にID、名前、状態、`overview_text`、アイコンURL。最大5,000件/回。keywordは名前・説明を検索 |
| 14 | アプリケーション詳細・V9.6 [公式仕様][a14] | `get_app` | 必須 `app_id` | アプリのID、名前、状態、HTML形式の説明、アイコンURL、`fields.item` の部品定義。定義の取得にレコードは不要 |

**FAQと目次の差**　AppSuite FAQにはNo.05〜11の7操作が掲載されている。V9.6のリリースノートがNo.12〜14の追加を明記し、現行マニュアルにはこの3操作それぞれの仕様がある。コネクタのメタデータ取り込みに使うのはNo.13と14。[公式目次](https://www.desknets.com/neo/help_apps/ja_JP/appendix/format/menu.html) ・ [V9.6パッチの追加機能](https://www.desknets.com/neo/download/patch/updtov96r10pg.html)

## 3. 各操作で共通する通信・検索の契約

| 項目 | 公開仕様と実装時の読み方 |
|---|---|
| URL・送信形式 | NEOのURLと同じディレクトリでファイル名のモジュール部分を置き換える。たとえば `/cgi-bin/dneo/dneo.cgi` → `/cgi-bin/dneo/appsr.cgi`。基本はGETまたはPOST、UTF-8。通常のPOSTはフォーム値、ファイルを含む場合はmultipart。JSON指定のfieldsやfilterもフォームの各値に入れる。[共通仕様][common] |
| 認証 | 個人に発行したキー、またはNo.01のキーを `X-Desknets-Auth` ヘッダーか `access_key` パラメーターで渡す。ヘッダーに対応しないWebサーバーもある。前段のBasic認証は別途必要。統合Windows認証は非対応。[共通仕様][common] |
| 成否・混雑 | 通常のAPIはJSONの `status=ok/ng` で判定。失敗時の `errorno`、`errormessage`、`errmsgadd` を保持する。複数アクセスは順次処理され、待機中が10件を超えると約10秒間HTTP 429となる。書き込み後に応答が途切れた場合は実行結果が不明なため、自動再送は避ける。[共通仕様][common] |
| 部品の指定 | アプリのAPI設定に応じて部品名か部品識別子を使う。識別子モードで取得できるのは識別子設定済みの部品。fieldsに列挙する項目は `field_name` または `field_alias`。filterとsortは数値の部品IDを使う。[AppSuite API共通仕様][app] |
| 取得列 | No.05でfields省略時は先頭から最大50部品。この件数にrevisionを含み、権限情報は含めない。クラウド版ではNo.05・06とも、fieldsに51部品以上を明示するとエラーになる。[一覧仕様][a05] ・ [クラウド版の制約][cloud] |
| 検索 | `filter.item` の各条件に `field_id` と `operator`、必要に応じて `value`・`type` を渡す。複数条件はAND。比較・部分一致・空値など使える演算子と値の書式は部品型ごとに異なる。keywordの対象はアプリ側指定を優先し、指定がなければfields、どちらもなければ対象型の全列となる。一覧と件数には同じ検索条件を渡す。[検索条件・部品型別演算子][filter] ・ [件数仕様][a06] |
| クラウドでの定期バッチ | 公式の運用制限資料は、1,000レコード以上を定期的に登録・変更するバッチの設定時間帯を19:00〜翌6:00としている。一覧取得の1回あたり件数上限とは別の運用条件。[クラウド運用制限](https://www.desknets.com/neo/pdf/desknetscloud_operational_restrictions.pdf) |

## 4. 独立したactionを持たない操作

| やりたいこと | 使用するAPIとデータ |
|---|---|
| 最新版・操作権を調べる | No.07の `revision.val`、レコードの `\permissions.allow_write` / `allow_delete`、部品の `deny_write` を参照する。部品ごとの `error` は、参照権限なし、参照エラー、参照先メンテナンスなどを表す。[データ参照][a07] |
| 複写部品の値を取り直す | No.09・10の `relookup_key_field` にキー部品のIDを指定し、そのキー部品の値も送る。複数指定可。参照先には重複禁止設定が必要。[データ追加][a09] |
| 添付を列挙・追加・削除する | 列挙はNo.05・07で返る対象部品値の `attach.item`。名前、ID、サイズ、MIME、URLを取得する。追加はNo.09・10のmultipart。個別削除はNo.10で `{{部品キー}}.del_attachment_id` に添付IDを指定する。実体取得はNo.08。[取得][a08] ・ [変更][a10] |
| 明細行・明細内添付を操作する | 表の読取値は `child_records.item`。No.10で表を送る場合は変更後の全行と順序を指定する。既存行は行IDを含めて保持し、省いた行は削除される。追加行は行IDを省略。行の添付は表と共に `{{表}}0.{{添付}}` のように0始まりの行位置で指定し、削除はその末尾に `.del_attachment_id` を付ける。[データ変更][a10] |
| 部品・選択肢・子列を調べる | No.14の部品定義には `id`、`name`、`field_alias`、`type`、`readonly`、`system`、`is_ref` がある。型に応じて `options`（タブ区切り）、`allow_other`、`time_unit`、`child.list.item` を読む。[アプリ詳細][a14] |
| 自動処理を制御する | No.09・10は `auto_action` が省略またはonなら自動処理を実行し、offなら抑止。Webhook以外の自動処理にも影響する。[データ追加][a09] ・ [データ変更][a10] |

## 5. AppSuiteから外部へ送信するWebhook

| イベント | 発火条件 | 外部サービスが受け取る内容 |
|---|---|---|
| `added` | データ追加時にWebhookの自動処理が実行されたとき | 追加されたアプリ・データのID、レコード内容、通知設定の情報 |
| `updated` | データ変更時にWebhookの自動処理が実行されたとき | 変更されたアプリ・データのID、レコード内容、通知設定の情報 |

送信先は自動処理で設定する。形式はHTTP POSTのJSON。本文の項目は `type`、`app_id`、`data_id`、`data`、`app_name`、`action_name`、`access_token`、`url`、`external_url`。削除イベントは公式仕様に掲載されていない。HTTP 200以外、30秒以上の応答待ち、または200でも `result=ng` を返した場合はエラー記録の対象となる。[Webhook仕様][webhook]

`data` は更新者の部品参照権を越える値を含む場合があり、通常の取得APIの権限フラグも入らない。利用者向けに表示する処理では、通知のレコードIDから適切な権限でデータを取得する。同じアプリへの書き戻しでWebhookが再発火する場合は、自動処理条件または書き戻し時の `auto_action` を調整する。[Webhookの注意事項][webhook]

## 6. 標準機能との連携範囲

| 外部システムで行いたいこと | 公式資料で確認できた連携手段 |
|---|---|
| 標準スケジュールの予定を参照する | iCalendar連携モジュールでカレンダーデータを取得できる。上記の共通APIには予定の登録・更新・削除を行うactionは掲載されていない。[iCalendar公式ガイド](https://www.desknets.com/neo/download/doc/install/dneo_win_ical.html) |
| 設備予約、標準ワークフローの申請・承認を直接操作する | 本体の公開API一覧に該当するactionは掲載されていない。AppSuiteから標準ワークフローの申請画面に連携する製品機能はある。[本体API一覧](https://faq.desknets.com/neo/faq/NEO-T0746) ・ [標準アプリとの連携](https://www.desknets.com/neo/appsuite/feature5.html) |
| ユーザー・組織を登録する、アプリや部品定義を作成する | 公開API目次で確認できるのはユーザー・組織の列挙、アプリ・部品の参照。No.09〜11の書き込み対象は既存AppSuiteアプリ内のレコード。[公式目次][toc] |
| ファイルからデータを一括入出力する | AppSuiteにはインポート・エクスポート用のバッチとコマンドラインツールがある。公開マニュアルはAPIと別に起動方法・書式を定義している。[付録目次][toc] |

### 網羅性の確認方法

公式目次の「desknet’s NEO共通API仕様」と「AppSuite API仕様」で、共通ルールの解説を除く全操作見出しを1行ずつ掲載した。No.01〜04が本体、No.05〜14がAppSuiteに対応する。No.08はバイナリ取得を独立の1操作として数える。この一覧の対象は、外部開発者が公式公開仕様を参照して利用できる製品APIである。別製品のAPIや画面内部の通信は対象外。[公式目次][toc]

[toc]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/format/menu.html
[common]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html
[app]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html
[cloud]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/cloud/001.html
[filter]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/data_format/001.html
[webhook]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/webhook/001.html
[n01]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html#api_log_in
[n02]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html#api_log_out
[n03]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html#api_list_users
[n04]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html#api_list_groups
[a05]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_list_data
[a06]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_count_data
[a07]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_get_data
[a08]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_download_data_file
[a09]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_insert_data
[a10]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_update_data
[a11]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_delete_data
[a12]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_list_applabels
[a13]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_list_apps
[a14]: https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html#api_get_app
