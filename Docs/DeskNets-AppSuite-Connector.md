# desknet’s NEO / AppSuite コネクタ　API調査とCLB実装仕様案

2026-11-26 ｜ 実装担当 Claude Code 向け ｜ 提案名 `Codeer.LowCode.Blazor.Connectors.DeskNets`

## Claude Codeへの依頼

下記を基に、AppSuiteの業務アプリをCodeer.LowCode.Blazorのデータソースとして使用できるコネクタを実装する。最初の完成形は、**既存のAppSuiteアプリを選び、Designerで列定義を取り込み、標準のCLBモジュールから一覧・検索・詳細・登録・更新・削除を行えること**。HTTPクライアント単体の完成をもって完了としない。既存のKintone、Pleasanterコネクタを参照し、実装先のCLBバージョンと公開拡張点を先に確認する。

**対応バージョン案はV9.6以降**。V9.6でアプリ列挙・アプリ詳細・ラベルのAPIが追加された。アプリ詳細には部品定義が含まれるので、空の台帳も取り込める。V9.5以前でも一部のデータAPIは存在するが、自動取り込みの要件が異なる。旧版では「メタ情報取得にはV9.6以降が必要」と案内する。権限エラーと旧版を同じ理由として扱わない。本資料は公開仕様と既存ソースの調査で、desknet’s実機での通信検証は未実施。[V9.6の変更点](https://www.desknets.com/neo/releases/v96/) ・ [AppSuite API](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html)

## 1. APIの対象と接続条件

| 提供元 | 操作 | CLBでの使い道 |
|---|---|---|
| AppSuite | 業務アプリ、部品定義、レコード、添付ファイル | 外部テーブルの設計と読み書き。利用先にAppSuiteの利用権と対象アプリへの権限が必要 |
| desknet’s NEO本体 | login / logout、ユーザー・組織の列挙 | 接続資格情報の選択肢、担当者・所属の選択候補。本体の公開共通API一覧ではスケジュール・設備・標準ワークフローの直接CRUDは確認できない |
| AppSuite Webhook | 追加・変更時に設定した外部サービスへ通知 | 将来的なイベント受信。通常のCLBモジュールの読み書きはAPI単独で成立する |

根拠　[本体API](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html) ・ [本体FAQ](https://faq.desknets.com/neo/faq/NEO-T0746) ・ [AppSuite設定](https://www.desknets.com/neo/help_apps/ja_JP/public/apps/003.html) ・ [Webhook仕様](https://www.desknets.com/neo/help_apps/ja_JP/appendix/webhook/001.html)

### HTTPと認証

- NEOのログイン用URLと同じディレクトリ・拡張子で、AppSuiteは `appsr`、ユーザー・組織は `zrconst`、ログイン・ログアウトは `dneor` を呼ぶ。例として `/cgi-bin/dneo/dneo.cgi` に対しては `/cgi-bin/dneo/appsr.cgi`。仮想ディレクトリやWindows版の拡張子を固定値にしない。
- 通常はHTTPS POST、UTF-8のフォーム。JSON指定のパラメーターはフォーム値として1回シリアライズする。ファイル送信はmultipart。返却JSONの `status` が `ok` か判定する。HTTPが成功でも `ng` の場合は失敗。`errorno`、`errormessage`、`errmsgadd` を区別する。
- 初版の認証は管理者が利用者ごとに発行するアクセスキー。標準で `X-Desknets-Auth` ヘッダーを使い、ヘッダー非対応のWebサーバー向けにフォームの `access_key` を選択可能にする。Basic認証が前段にあれば別途必要。統合Windows認証は非対応。`login` による期限付きキーの取得と `logout` は将来選べる方式とする。
- キーはサーバーまたはDesignerのローカル設定で解決し、配布デザインやクライアントに入れない。共有の連携ユーザーを使う場合、AppSuiteが判定する権限はそのユーザーのものになる。CLB側の利用者・モジュール・レコードのアクセス判定も通常の入口で適用し、共有キーを使った汎用API中継を公開しない。
- APIは順次処理され、待機が10件を超えると約10秒HTTP 429が返る。接続先ごとに並行処理を抑える。参照では待機後に回数を限って再試行する。追加・更新・削除がタイムアウトして結果が不明な場合は、二重登録・自動処理の二重実行を避けるため自動再送しない。

根拠　[共通仕様・認証・流量制限](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html) ・ [キー発行と識別子設定](https://faq.desknets.com/neo/faq/NEO-T0524)

## 2. AppSuiteの操作とCLBへの割り当て

以下の操作は原則 `appsr` に `action` を渡す。アプリ指定は数値IDまたは `@アプリケーション識別子`。添付のダウンロードは取得済みデータ内のURLを使用する。

| 操作 | リクエストと返り値の要点 | 実装上の用途 |
|---|---|---|
| `list_apps` | ラベル・キーワード・offset・limit。結果は `list.item` にアプリID、名称、公開状態等 | Designerで候補表示。全アプリの自動公開はせず、選んだアプリを論理表に割り当てる |
| `list_applabels` | ラベルID、名称、親ラベルID等 | 選択画面の任意の絞り込み |
| `get_app` | `app_id` → `fields.item`、子部品は `child` 配下 | 型・名前・識別子・読み取り専用・参照・システム属性、選択肢、時刻の単位を取り込む |
| `list_data` | `fields`, `filter`, `keyword`, `sort_field_id`, `sort_order`, `offset`, `limit` → `list.item` | 一覧。1回の最大5,000行、クラウドは指定50部品まで。fields省略時も先頭最大50部品で、revisionを含む |
| `count_data` | 一覧と同じ検索条件・キーワードスコープ → `allcnt` | 件数とページング。クライアント側で絞り込む場合には未加工の件数を流用しない |
| `get_data` | `data_id`、任意の `load_rel_list` → `record` | 主キー指定の詳細。表や参照一覧等、一覧と詳細で取得可能な値が異なる |
| `insert_data` | フォームの `{{部品識別子または部品名}}` に値を設定 → `ID` | 新規登録。CLBへ生成IDを返す。参照の複写を使う場合の `relookup_key_field` は部品ID |
| `update_data` | `data_id`、必須の `{{revision}}`、変更項目 → `ID` | 編集開始時の版による楽観ロック。戻り値IDを新版番号と誤認しない |
| `delete_data` | `data_id` → `delete_count` | 標準モジュールは1レコード単位。APIは複数IDも受付。版を指定する引数は公開仕様にない |
| 添付取得・変更 | `val.attach.item` のID・名前・URL等。取得は返却URL+認証。追加・変更はmultipart、個別削除は対応する部品の `.del_attachment_id` | CLB側で対象レコードと添付IDの対応を確認し、サーバー経由でストリーム転送 |
| `list_users` / `list_groups`（本体） | ページング可能。`list_groups` は既定でルート直下、子は親ID指定 | 氏名・組織名の候補。保存には表示名でなくシステムIDを使う |

根拠　[AppSuite操作別マニュアル](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html) ・ [本体の操作別マニュアル](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/002.html)

### リクエスト組み立て例

以下は部品識別子モードの架空の案件台帳。UTF-8フォームの**エンコード前**のキーと値を示す。`105` は金額部品のID、`amount` はその識別子。`app_id`、部品ID、レコードIDは別々に管理する。

```text
# Designerで空の台帳から列を取得
action = get_app
app_id = @projects

# 金額10万円以上を金額の降順で50件取得（説明用の最小投影）
action = list_data
app_id = @projects
fields = [{"field_alias":"title"},{"field_alias":"amount"}]
filter = {"item":[{"field_id":"105","operator":">=","value":"100000"}]}
sort_field_id = 105
sort_order = desc
offset = 0
limit = 50

# 一覧・詳細で取得した版が7の案件42を変更
action = update_data
app_id = @projects
data_id = 42
{{revision}} = 7
{{amount}} = 120000
```

実際の一覧投影にはCLBが使うレコードIDや版も含める。JSON全体をAPIにPOSTする実装ではこのフォーム契約を満たせない。[公式リクエスト例](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html)

## 3. メタデータ設計と環境間移行

**論理表名、アプリの接続先、CLBの列名、部品ID、通信時の部品キーを分ける。** たとえばCLBの論理表名を `Projects`、アプリを `@projects`、金額列を `amount` とする。APIで検索・ソートするときには接続先の数値の部品ID、データを読み書きするときにはアプリの設定に合う部品識別子または部品名を使う。

1. Designerで接続を選択し `list_apps` をページング。公開状態を表示し、選択したアプリと安定した論理表名を対応付ける。既知のアプリIDを設定済みなら、それを使って直接 `get_app` を呼べる。
2. `get_app` の定義を再帰的に取り込む。部品識別子モードと部品名モードはアプリ単位で設定する。識別子モードでは識別子の無い部品はデータAPIの返却対象外。部品名モードでは改名時に通信キーが変わる。識別子の有無だけからモードを決めない。同名、予約列との衝突、IDが一意に解決できない部品を検出し、該当列と理由を表示する。
3. 論理列を `DbTableDefinition` に変換する。ラベルと通信キーを別に保存。主キーは親アプリのデータID。表示用採番や参照先IDと区別する。revisionは制御用の読み取り専用列。必須・一意・数値精度・画面レイアウトなど、公開レスポンスに無い情報は「不明」にして、コネクタで勝手に制約を作らない。
4. 推奨保存先は `Design/ServerFiles/deskNets.<データソース名>.metadata.json`。形式バージョン、論理表・列、型、ラベル・選択肢、子構造、識別方法を保存。実レコード・キー・URLは含めない。全取得・検証が成功してから置換する。Designerとheadless CLIは保存済み定義を使用可能にする。更新前後の削除・改名・型変更を示し、既存モジュールを自動改変しない。
5. **別環境で同じ `@projects` と `amount` を使っても部品IDが同じとは限らない**。提案は、デプロイ済み定義をCLB列の契約とし、実行先への初回接続時に `get_app` で通信キー→部品IDを解決・キャッシュする方式。設計時の部品IDは同一環境の診断用。アプリ・認証主体・設定変更ごとにキャッシュを分離し、デザイン更新時に無効化。対応する列が無い、型が違う、改名されて対応が曖昧な場合は、対象列と再取り込み方法を案内する。別の部品へ書き込まない。

### 型変換の契約

| AppSuiteの型 | CLBでの表現案・往復時の注意 |
|---|---|
| textbox / textarea / richeditor | 文字列、長文、HTML。リッチテキストは安全な表示経路を用意するまで文字列表示 |
| number / id | 金額等はカルチャ非依存でdecimalに変換し範囲外を診断。データIDは整数相当の主キーとして扱い、CLBのId文字列との往復を確認 |
| date / time / datetime | 日付は年月日。時刻は午前0時からの秒数。日時は読み取りが秒単位、書き込みは分単位でタイムゾーン表記なし。UTCへの暗黙変換は行わず、編集精度はtime_unitに合わせる |
| radio / select / checkbox / listbox | 単一／複数選択。複数値と選択肢定義はタブ区切り。checkboxは複数選択可能で、bool変換すると情報が落ちる。allow_otherも保持 |
| users / groups / user | 参照値はIDと表示名を保持。複数選択の書き込みはIDのタブ区切り。登録者等のシステム部品は参照専用 |
| expression / 参照部品 | 計算結果の値・型またはエラーを読み取る。参照先の型とis_refの両方を見る。更新の対象外を明示 |
| input_list / rel_list | 親に属する明細と参照一覧。子部品定義を保持。初版は詳細で読み取り、一覧への自動展開や明細編集は後段で対応 |
| files | 複数添付のメタデータと実体を分離。添付が初版で未実装でも、通常の保存で消えないこと |
| 今後増えた型 | 未対応型・部品名を診断して定義には残す。他の列の取り込みを継続。書き込み対象から除く |

根拠　[部品定義・型別の値・追加と変更の書式](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html)

## 4. 一覧、検索、更新の実装判断

- CLBが通常生成するSQLとバインド値を解析し、部品の型ごとの対応表を使って検索を変換する。AppSuiteの `filter.item` の複数項目はAND。単一キーのソート、limit/offset、条件付きCOUNTを優先する。`keyword` はアプリ側設定で検索列が変わるため、任意の列のLIKEやORの代用にしない。AND条件の一部を無視すると件数・取得レコード・削除対象が変わるため、変換できない条件は送信前に明示エラー。
- 複数列ソートやOR、JOIN、GROUP BYは、単純な単一アプリAPIには対応する引数がない。後続で既存コネクタのローカル評価を移植する場合は、候補行数の上限を設け、評価→ソート→ページングの順を守る。上限超過時は結果を打ち切って返さずエラーにする。帳票の合計と一覧の件数にも同じ規則を適用する。
- 一覧の50部品制限は要求時にシステム列を含めて計数する。要求が超過したときの初版は「一覧の表示列を減らすか、詳細表示を利用」を表示。分割取得で別レコードを位置結合しない。APIの1ページ件数上限とアプリ全体の件数は別扱い。ページ境界、ID順、同値ソート時の挙動を実機で確認する。
- 更新では通常編集経路で読んだrevisionを保持し、WHEREの元値からAPIに渡す。保存直前に読み直した最新版へのすり替えや0指定は競合を見逃す。更新成功後に必要なら再取得して次回編集の版を得る。競合と確定できたものだけ既存のCLB競合表現に変換。権限や入力違反を「更新0件」として隠さない。
- 削除は件数を返す。IDだけの削除と、版一致を条件にした削除を区別する。後者は公開APIで原子的に保証できないため、要求を拒否し理由を提示する。確認読取→削除には競合窓がある。モジュールの通常削除が版条件を含むかをテストし、保証できない場合は削除UIと説明を合わせる。
- 更新時は「変更なし」「空にする」「取得不能」を区別する。レコード権限、部品別のdeny_write、参照権なし・参照エラー・メンテナンス、システム部品の制約を尊重。空欄として上書きしない。コネクタが実際の権限を判定できないときはサーバーの判定を受け、そのエラーを返す。
- 将来の明細編集は**親1件の更新**とする。明細配列を送ると、送らなかった既存行が削除され得る。元の全行と行ID・順序を保持し、親の取得時revisionを付ける。部分表示・ページング済みの明細をそのまま全置換しない。参照一覧は読み取り専用。
- 添付ダウンロードは、ログイン中の利用者が読めるモジュール・レコードを確認後、取得結果から添付IDとURLを解決する。クライアント指定URLへ資格情報を転送しない。外部／内部アクセスURLとリダイレクトも含め、接続先として構成した宛先に限定する。
- AppSuite書き込みは各API呼び出しで確定する。CLBのSQLトランザクションや他のアプリの失敗で巻き戻らない。複数件処理では成功済みIDと結果不明の操作を区別する。
- Webhookは拡張扱い。イベントはadded/updated。削除通知を前提に同期を作らない。受信bodyには参照権のない部品値も含まれ得るので、そのまま配信・記録せず必要なら適切な権限で読み直す。通常書き込みの `auto_action` は既定動作を維持。Webhookへの書き戻しでoffを設定する場合は他の自動処理も止まる点を考慮する。

根拠　[検索条件と部品別演算子](https://www.desknets.com/neo/help_apps/ja_JP/appendix/data_format/001.html) ・ [AppSuiteデータAPI](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html) ・ [Webhookと自動処理](https://www.desknets.com/neo/help_apps/ja_JP/appendix/webhook/001.html)

### 接続設定例（新コネクタで実装する案）

```json
{
  "Name": "Groupware",
  "DataSourceType": "PostgreSQL",
  "ConnectionString": "Provider=DeskNets;BaseUrl=https://example.invalid/cgi-bin/dneo/dneo.cgi;Apps=Projects:@projects;AccessKeySecret=DeskNetsGroupware"
}
```

`Groupware` はCLBのDataSourceName、`Projects` はDbTable、`@projects` は接続先のアプリケーション識別子。アプリ識別子未設定の環境は `Apps=Projects:14` のように数値IDを指定できる。例の `AccessKeySecret` はサーバー側の秘密情報を引く設定名であり、NEOのAPIパラメーターではない。実装先に既存の接続文字列上書き／シークレット管理機構があればそれを優先する。`DataSourceType` は既存コネクタがCLBに生成させるSQL方言の指定で、AppSuiteとの通信はHTTP。上記のオプション名と大文字小文字をExample・README・接続文字列パーサーで統一する。

## 5. 既存コネクタからの実装手順

### 5.1 既存実装の参照点

両リポジトリは外部アプリを CLB のテーブルとして公開する。通常の一覧・検索・保存には既存の `ModuleDataIO` を通し、データソース名に応じて `IDbAccessor` が HTTP API へ変換する。サーバーとデザイナの両方で同じ表定義と変換を使う。以下のリンクは調査したコミットに固定している。

| 実装箇所 | 確認した契約と AppSuite での使い方 |
|---|---|
| サーバー | `DataService` が `DbAccessor` を包み、`CustomizedModuleDataIO` に渡す。AppSuite も専用プロバイダーの接続だけを処理し、通常の DB や別のコネクターは内側のアクセサへ引き渡す。一時ファイルなど元の DB を要する機能は従来のアクセサを使う。[kintone の DataService](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Example/LowCodeApp.Server/Infrastructure/DataService.cs) |
| スキーマ・実行 | `GetDataSource` は CLB の SQL 生成向けに `DataSourceType.PostgreSQL` を返す。`GetCustomTableDefinitionsAsync` の一覧・単一の両方を実装し、`QueryAsync` で読み出し、`InsertAsync` で採番値、`ExecuteAsync` で更新・削除件数を返す。AppSuite への接続は HTTP。任意 SQL、DDL、ストアドプロシージャに対応する契約は設けない。[PleasanterDbAccessor](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Pleasanter/blob/6eb8697266f4f8501da5f1f0b488f249c08acd40/Source/Codeer.LowCode.Blazor.Connectors.Pleasanter.Server/PleasanterDbAccessor.cs)・[KintoneDbAccessor](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Server/KintoneDbAccessor.cs) |
| デザイナ | `IDbAccessorFactory.Create` に同じデコレータを組み込む。既存例は WPF の `OnStartup` の基底呼び出し前に `Initialize`、後に `Setup` で Tools の更新メニューを追加する。AppSuite の対象アプリを選択し、定義更新の成功後に `RefreshDatabase()` して「テーブルからモジュール作成」へ進める。[既存の初期化実装](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Designer/KintoneDesignerInitializer.cs) |
| 配布 | Tools 更新で定義をプロジェクトのサーバー専用ファイルに保存し、配布先では `App.zip` から読む。既存の `FromProject`・`FromDeployedDesign`・`DesignDataFileManager.WriteProjectServerFile` の使い方を踏襲する。アクセスキー、利用者情報、実データをスキーマに含めない。[既存のメタデータ保存実装](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Server/KintoneMetadataFile.cs) |

Server と Designer を別プロジェクトにし、単純な型は CLB 標準フィールドを使う。添付など専用 UI を実装する段階で Client.Shared と Designer から参照するフィールドライブラリを加える。参考版の Server は `net8.0` と CLB `1.3.70`、Designer は `net8.0-windows` と Designer `1.3.71`。開発時は対象ホストの実バージョンを固定して生成 SQL を収集する。kintone の README は製品実機での動作確認が未了と明記している。[Server プロジェクト](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Server/Codeer.LowCode.Blazor.Connectors.Kintone.Server.csproj)・[Designer プロジェクト](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Designer/Codeer.LowCode.Blazor.Connectors.Kintone.Designer.csproj)・[kintone README](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/README.md)

新設するサーバー側の型は `DeskNetsDbAccessor`（振り分け）、`DeskNetsConnection`（接続と HTTP）、`DeskNetsMetadataFile`（表定義）、`DeskNetsQueryTranslator`（生成 SQL を API 操作へ変換）を想定する。`DeskNetsConnection.FromDataSources` は `Provider=DeskNets` のものを選択する。次は既存ホストに合わせた配線案である。

```csharp
var deskNets = new DeskNetsDbAccessor(
    DbAccess,
    DeskNetsConnection.FromDataSources(SystemConfig.Instance.DataSources),
    DeskNetsMetadataFile.FromDeployedDesign(SystemConfig.Instance.DesignFileDirectory));
ModuleDataIO = new CustomizedModuleDataIO(
    Design.DesignData, this, deskNets, TemporaryFileManager);
```

デザイナ側の `IDbAccessorFactory.Create` は `DeskNetsDesignerInitializer.CreateDbAccessor(new DbAccessor(dataSources), dataSources)` を返す。すでに他のコネクタを使っているホストは、既存のデコレータを `inner` として渡す。

### 5.2 DesignerとAI用仕様の登録

KintoneDesignerInitializer と同様に、Designerプロジェクトの `SpecDocs/DeskNets.md` を埋め込み、Initialize時に `SpecDocCatalog.RegisterEmbedded` で登録する。Designerの `ai-refresh` が生成する仕様に、対応列型、Id・楽観ロックの設定、未対応のSQL、添付・明細の段階別対応が反映されることを確認する。これによりモジュールを生成するAIも、接続先が実際に扱える機能を参照できる。[既存の登録処理](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Designer/KintoneDesignerInitializer.cs)

単独ID指定を `get_data` に最適化する場合、元のSQLに行権限・論理削除・業務条件があれば、すべて評価してからレコードを返す。主キー一致だけで済ませると、本来一覧に出ない行が詳細に出る。

### 5.3 レコード ID・リビジョンと画面操作の契約

CLB の `IdFieldDesign` をシステムのデータ ID に結び、`OptimisticLockingFieldDesign`（`Name = SystemFieldNames.OptimisticLocking`、`IncrementVersion = true`）を `revision` に対応付ける。主キーの応答キーは現在の設定と部品定義から解決する。追加の応答 `ID`、GET/更新の引数 `data_id`、レコード内の ID 部品のキーはそれぞれの位置で扱う。読取り専用の `revision.val` はクライアントが読んだ元の版を保持する。更新 SQL の版の WHERE パラメーターを取り出し、通常の SET 列と分けて送る。API が版を進めるため、保存後は再取得して実値を表示する。[CLB フィールド設定の実例](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Test/Harness/KintoneHarness.cs)・[AppSuite データ API](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html)

例として「備品」アプリを `@assets`、名称の部品識別子を `asset_name` とする。ID・版・部品識別子は説明用の値である。

| 利用者の操作 | 期待する HTTP と CLB の結果 |
|---|---|
| 名称を入力して追加 | 通常の CLB の `SubmitWithTransactionAsync` 経由で `insert_data`。フォームの `{{asset_name}}` に値を渡す。新規仮 ID は送らず、レスポンスの `ID="42"` を `InsertAsync` の戻り値とし、`ModuleSubmitResult.DestinationId` が `42` になることを確かめる。 |
| 詳細を開いて編集 | `get_data(app_id=@assets, data_id=42)` で名称、`revision.val=7`、レコード・部品の操作権を取得する。画面で変更した名称を `update_data` の `{{asset_name}}`、読んだ版を `{{revision}}=7` として送る。未入力・未変更・値を消す操作は区別する。 |
| 別画面から同じ行を先に保存 | 新しい版が確定した後、元画面の版 7 を使った更新を競合として CLB に返し、入力値と再読込の選択を示す。元画面の版が欠落した場合は再読込を促す。0 や更新直前に読み直した版で代用すると、利用者の編集期間を保護できない。 |
| 削除 | 物理削除を有効にしたモジュールは `delete_data` の `delete_count` を照合する。1 件の削除結果が 0 件で利用者に失敗を伝える要件なら、アクセサで明示的なエラーにする。CLB の先行テストでは物理 DELETE の件数を本体が見ない。AppSuite の `delete_data` に版引数はない。版の一致が必要な場合は、専用状態列を設けた論理削除を `update_data` 経由で設計し、一覧・件数・詳細に同じ非表示条件を適用する。 |

kintone 版の実装テストでも CLB の物理 DELETE に版の条件が載らないことを確認できる。先行 README の機能表だけで互換性を判定しない。また `SubmitWithTransactionAsync` の DB トランザクションで AppSuite の確定済み HTTP 書込みを取り消すことはできない。複数レコード保存を対応させる場合は成功済み ID、失敗位置、結果不明の操作を区別し、応答を失った書込みを自動再送しない。[先行版の実際の保存・物理削除・通信断テスト](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Test/MockWriteTest.cs)・[更新・削除 API](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html)

### 5.4 高度な機能の互換性

| 機能 | 既存コネクターの挙動 | AppSuite での設計判断 |
|---|---|---|
| LinkField・結合・集計 | 先行実装は相手アプリの取得・突き合わせや件数上限付きのローカル集計を行う。kintone ではリンク先での検索・ソートもテストがある。 | 初版は単表条件と単純件数を対象にする。後続の結合は同一接続・同一アクセス主体の一意キーの参照から着手する。関連項目で検索・ソートするときはページ分割より先に評価し、取得上限超過は明示する。一般の OR、複数ソート、GROUP BY などで条件を落として続行すると、一覧・件数が一致しなくなる。 |
| 表部品・参照データ一覧 | kintone は親レコードと一緒にサブテーブルを保存する。 | 表部品は `child_records.item` に展開され、更新に部品を含めると行 ID と順番を含む全行指定になる。一部の行を省くと削除されるため、編集は全行を読める契約と親の版照合を満たす段階で追加する。参照データ一覧は読取り用に区別し、一覧と詳細の取得可能な部品も区別する。 |
| 添付 | 両先行実装は専用フィールドとサーバー側ダウンロードを持つ。 | 取得済みレコードの添付 ID と利用者の CLB 権限を照合し、許可した接続先の添付 URL に限りサーバーからアクセスキーを渡す。追加は multipart、既存添付の削除は該当部品の `.del_attachment_id`。設計時に添付メタ情報の表示と、バイナリ転送・編集の対応段階を区別する。 |
| 参照・計算・ユーザー・組織 | ベンダーごとに返却値、結合条件、書込書式が異なる。 | 参照・計算・システム部品は読取から始める。`is_ref` と部品の `error` を見る。ユーザー・組織は ID と表示名を分離して表示し、選択用マスタと権限を検証後に ID で書込みを追加する。 |
| アプリ認証とデータ権限 | 先行のログイン連携と、データを読む連携用主体は独立している。 | 共有アクセスキーなら AppSuite は連携ユーザーの権限で実行する。CLB の行・部品・添付権限をサーバーで適用する。個人別の AppSuite 権限が要件なら、利用者別アクセスキーの方式を選び、キャッシュ・接続・参照先も同じ主体に限定する。 |

参照実装は [kintone の結合テスト](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Source/Codeer.LowCode.Blazor.Connectors.Kintone.Test/MockJoinedReadTest.cs)・[kintone の設計・機能範囲](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone/blob/ab0664d7e26f80152a643bdfb3b86bf3559a7fcc/Docs/Kintone.md)・[Pleasanter の設計・機能範囲](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Pleasanter/blob/6eb8697266f4f8501da5f1f0b488f249c08acd40/Docs/Pleasanter.md)。通信書式は [AppSuite API](https://www.desknets.com/neo/help_apps/ja_JP/appendix/api/001.html) による。

### 5.5 実装後の受入試験

- **生成 SQL の契約試験**。実際の対象バージョンの `ModuleDataIO.GetListAsync` と `SubmitWithTransactionAsync` を使い、HTTP モックでフォーム名・値・回数、SQL の列別名に対応する戻り列、`DestinationId`、競合、通常 DB への委譲を検査する。SQL 解析器単体の試験には収まらない CLB 固有の ID・版の扱いをここで検知する。

## 6. 実機で埋める確認票

まず検証用にV9.6以降のAppSuiteに空の「案件」アプリを作る。件名・金額・進捗・訪問日時・添付・2行の明細を用意し、編集可能な連携ユーザーと参照のみのユーザーを各1人用意する。この確認は利用許可のある試験データで行う。実機がない時点でもモックとCLBの統合実装は進められる。

| 観測項目 | 操作と合格条件 |
|---|---|
| 空アプリと権限 | データ0件で取り込み、選択肢・明細の子列が生成される。アクセス不能、未対応バージョン、空アプリを異なる結果として表示できる |
| モードと環境差 | 日本語部品名と識別子の両モードを確認。テスト用に同一識別子・異なる部品IDのアプリを作り、デザインを変更せず正しい列で検索／更新できる |
| 一覧と詳細 | 50部品境界を跨ぐ定義、ID・revisionを含む一覧、空値、閲覧不可部品を確認。日本語、改行、タブ、引用符、プラス記号、小数、日時を往復させる |
| 更新競合 | 2画面で同じ案件を開き、Aで金額変更、Bで古い版のまま件名変更。Bに競合を表示し、Aの更新を保持。実際のHTTPステータス・errornoを匿名化してテストに追加 |
| 削除と権限 | IDのみの削除、既に消えたID、権限不足を区別。参照専用キーで編集不可。共有キーを使う構成では、CLBの別ユーザーから読めないレコードの添付も取得不可 |
| 明細・添付の保全 | 初版の親項目だけを更新し、既存明細2行と添付2個が残る。後続の明細編集では1行を変更して別行を保持、添付1個の削除で他を保持 |
| 異常系 | 429、通信失敗、HTTP成功＋status=ng、途中の定義取得失敗を再現。前回の定義が利用でき、結果不明の追加は再送されない |
| 配布 | 接続情報の異なる実行先でApp.zipを使い、Designerなしで標準CLB画面が動く。App.zip、フロントレスポンス、アプリログのいずれにもキーを含めない |

**実装後の報告**には、サポートしたCLB操作と型、動かしたExample、実行したテスト、実機の製品版・認証構成、モックだけで確認した項目、残った制約を記載する。仕様にない識別子・エラーコード・認証方式を推測して互換対応済みとしない。
