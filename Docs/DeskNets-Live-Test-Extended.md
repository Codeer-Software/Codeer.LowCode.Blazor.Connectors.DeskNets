# AppSuite 実機テスト指示書 (追加の設定で確かめるものすべて)

既存の実機テスト `Source/Codeer.LowCode.Blazor.Connectors.DeskNets.Test/LiveTest.cs` (カテゴリ `DeskNetsLive`。手順は [DeskNets-Live-Test.md](DeskNets-Live-Test.md)) に、desknet's NEO 側の設定を足すと確かめられる項目を**すべて**足す。
この指示書の「準備」がそろっていれば、「できませんでした」で終わる項目は無い。できなかった項目は、足りない準備の番号 (P1〜P8) を挙げる以外の理由を認めない。

対象外 (別の作業か、確かめない): Windows 版 (`.exe`)・添付ファイルのダウンロードの失敗の形・Example の画面のテスト (Selenium で別に作る)・デザイナのメニューの操作 (Friendly で別に作る)。

## 0. 前提と守ること

- 接続先・専用ユーザー `CLBコネクターテスト`・アクセスキーの扱いは [DeskNets-Live-Test.md](DeskNets-Live-Test.md) と同じ。環境変数 `DESKNETS_RUN_LIVE=1`・`DESKNETS_TEST_URL`・`DESKNETS_TEST_ACCESS_KEY`
- 公開リポジトリ。ホスト名・ログイン ID・パスワード・アクセスキーの実物をコード・テスト・ドキュメントに書かない (環境変数で渡す)。アプリ ID・部品名は書いてよい
- キー・パスワード・認証ヘッダー・login の応答 (`access_key` が入る) をテストの出力に出さない。`StatusLogHandler` の `DESKNETS_LIVE_TRACE=1` は `dneor.cgi` の応答を残さないように直す
- 書き込みは、テストが作る一時行 (試験コード `CLB-RUN-<GUID>`) と、このテストのために作った行 (P6 の `CLB-BULK-*`) だけ。準備で入れた基準行は読むだけ。途中で失敗しても一時行は消す
- 製品コード (Server / 無印 / Designer / Mock) は変えない。実機がコネクターの仕様 (リポの `CLAUDE.md`) と違ったら、テストは仕様どおりの期待値のまま失敗させ、操作・HTTP の状態・errorno・errormessage・実測値を報告する。モックの期待値で実機の結果を決めない
- 項目ごとに 1 テスト (または `TestCase`) にして、どの項目が通ったか報告で分かるようにする。実測値 (errorno など) は成否にかかわらず出力に残す
- 既存のオフラインのテスト (`TestCategory!=DeskNetsLive`) は実機なしで通るまま

## 1. 準備 (desknet's NEO 側。人が行う)

作ったアプリの ID・識別子は、下の「準備した値」の表に書く。テストはその値を定数で持つ (ID と部品名は秘密ではない)。

### P1. ログイン

- 専用ユーザーのパスワードを `.vs/DeskNetsTestPassword.dpapi` に Windows DPAPI で暗号化して置く (アクセスキーと同じ作り方)
- ログイン API (`dneor.cgi` の `action=login`) が使えるようにする (アクセスキーの使用とは別の設定があれば許可する)

### P2. 全部品のアプリ (部品名で読み書き)

アプリ名「CLB実機試験・全部品」。専用ユーザーに参照・追加・変更・削除を許可。部品 (部品名をこのとおりにする。必須にしない):

| 部品名 | 種類 | 設定 |
|---|---|---|
| 試験コード | 文字 (一行) | |
| 文字 | 文字 (一行) | |
| 複数行 | 文字 (複数行) | |
| リッチ | リッチテキスト | |
| ラジオ | ラジオボタン | 選択肢 `赤`・`青`・`緑` |
| プルダウン | プルダウン | 選択肢 `A`・`B`・`C`、「その他」を許可 |
| チェック | チェックボックス | 選択肢 `x`・`y`・`z` |
| リスト | リストボックス (複数選択) | 選択肢 `p`・`q`・`r` |
| 数値 | 数値 | 小数 2 桁 |
| 日付 | 日付 | |
| 時刻 | 時刻 | 単位 1 分 |
| 日時 | 日時 | 単位 1 分 |
| ユーザー | ユーザー選択 (複数) | |
| 組織 | 組織選択 (複数) | |
| 添付 | 添付ファイル (複数) | |
| 計算数値 | 自動計算 | 結果が数値 (`数値 × 2`) |
| 計算文字 | 自動計算 | 結果が文字 (`文字` と `ラジオ` をつなげる) |
| 明細 | 表部品 | 中に 品名 (文字一行)・数量 (数値)・納期 (日付)・資料 (添付ファイル) |

基準行 (専用ユーザー以外が登録。値をこのとおりに入れる。空欄はほんとうに空にする):

| 試験コード | 文字 | ラジオ | プルダウン | チェック | 数値 | 日付 | 時刻 | 日時 | 明細 |
|---|---|---|---|---|---:|---|---|---|---|
| ALL-1 | abc | 赤 | A | x, y | 10 | 2026-01-10 | 09:00 | 2026-01-10 09:00 | 2 行 (りんご/3/2026-02-01、みかん/5/空) |
| ALL-2 | ABC | 青 | B | (空) | 20 | 2026-01-20 | 09:30 | 2026-01-10 09:30 | 1 行 (ぶどう/1/2026-03-01)、資料に小さなファイル 1 つ |
| ALL-3 | (空) | (空) | その他 `D` | z | (空) | (空) | (空) | (空) | なし |
| ALL-4 | abc | 赤 | A | x | 10 | 2026-01-10 | 18:15 | 2026-01-10 18:15 | なし |

ほかの部品 (複数行・リッチ・リスト・ユーザー・組織・添付) は、ALL-1 に何か 1 つずつ入れ、ほかの行は空。ユーザー・組織は ALL-1 に専用ユーザーとその所属組織を入れる。

### P3. 部品識別子のアプリ

アプリ名「CLB実機試験・識別子」。アプリケーション識別子 `clb_alias`。専用ユーザーに参照・追加・変更・削除を許可。部品と識別子:

| 部品名 | 識別子 | 種類 |
|---|---|---|
| (システム) データID | `data_id` (既定のまま) | |
| 試験コード | `code` | 文字 (一行) |
| 数量 | `qty` | 数値 |
| 日付 | `day` | 日付 |
| 明細 | `lines` | 表部品 (中に 品名 `item`・数量 `count`) |
| メモ | (識別子なし) | 文字 (一行) |

基準行 1 行: code `ALIAS-1`・qty 7・day 2026-01-07・明細 1 行 (item `ねじ`・count 4)・メモ `識別子なし`。

### P4. 結び付きのアプリ (リンク・参照)

アプリ名「CLB実機試験・参照」。専用ユーザーに参照・追加・変更・削除を許可。部品:

| 部品名 | 種類 | 設定 |
|---|---|---|
| 試験コード | 文字 (一行) | |
| 親ID | 数値 | P2 のアプリのデータ ID を入れる |
| 親の文字 | 参照部品 | 親ID で P2 のアプリを参照し、P2 の「文字」を表示 |

P2 のアプリにも「子一覧」(参照データ一覧。このアプリ (P4) の 親ID が P2 のデータ ID と一致する行の 試験コード を出す) を足す。
基準行: `REF-1` (親ID = ALL-1 のデータ ID)・`REF-2` (親ID = ALL-1)・`REF-3` (親ID = ALL-2)・`REF-4` (親ID 空)。

### P5. 権限の違うユーザー

それぞれにアクセスキーを発行し、`.vs/` に DPAPI で置く。

| 番号 | ユーザー | 権限 | キーのファイル |
|---|---|---|---|
| P5-a | 閲覧だけ | P2 のアプリを参照だけ | `.vs/DeskNetsTestAccessKey.ReadOnly.dpapi` |
| P5-b | 削除不可 | P2 のアプリを参照・追加・変更 (削除なし) | `.vs/DeskNetsTestAccessKey.NoDelete.dpapi` |
| P5-c | 部品の権限 | P2 のアプリを参照・追加・変更・削除。部品の権限で「数値」を参照不可、「文字」を変更不可 | `.vs/DeskNetsTestAccessKey.FieldPerm.dpapi` |
| P5-d | 権限なし | P2 のアプリに権限なし (アクセスキーは有効) | `.vs/DeskNetsTestAccessKey.NoApp.dpapi` |

### P6. 大量の行

準備は不要 (テストが作る)。P2 のアプリに試験コード `CLB-BULK-0001`〜`CLB-BULK-1200` の 1,200 行を、テストが無ければ作る (数値は 3 種類の値の繰り返し = 同じ値の行が多い)。作った行は消さずに次回も使う (毎回作り直さない)。作成は 1 件ずつ・同時 1 つ。

### P7. 部品の多いアプリ

アプリ名「CLB実機試験・部品多数」。文字 (一行) の部品を `F01`〜`F55` の 55 個。専用ユーザーに参照を許可。基準行 1 行 (全部の部品に `v`)。

### P8. 準備は不要 (このテストの中で用意する)

- **Basic 認証**: テストのプロセスの中に、Basic 認証を求める中継サーバー (ASP.NET Core。`http://localhost:<空きポート>/cgi-bin/dneo/*.cgi` を受けて、認証が合えばヘッダー・本文をそのまま `DESKNETS_TEST_URL` のホストへ転送) を立てる。ユーザー名・パスワードはテストの中で作る値
- **ヘッダーを渡さない Web サーバー**: 同じ中継サーバーの別の動き (`X-Desknets-Auth` ヘッダーを捨てて転送)
- **アクセスキーをパラメーターで渡す設定**: 接続文字列の `AccessKeyIn=Parameter` だけ

### 準備した値 (準備した人が書く)

| 項目 | 値 |
|---|---|
| P2 のアプリ ID | 3 |
| P3 のアプリ ID | 4（clb_alias） |
| P4 のアプリ ID | 5 |
| P7 のアプリ ID | 2 |
| P2 の基準行 ALL-1〜4 のデータ ID | 順に 1、2、3、4 |
| 専用ユーザーのユーザー ID / 所属組織 ID | 2 / 1 |

2026-12-07 に専用ユーザーのキーで確認した基準値:

- P2 の詳細 API で ALL-1 のチェックは x・y、ユーザー ID は 2、組織 ID は 1。明細は ALL-1 が2行、ALL-2 が1行。ALL-1 の親添付と ALL-2 の明細添付には `CLB-test-attachment.txt` を登録した。計算数値は順に 20、40、空、20、計算文字は「abc赤」「ABC青」空「abc赤」。
- P2 のプルダウンの選択肢は A・B・C。この版のプルダウン部品の設定画面では「選択肢にない値の入力を許可する」は表示されなかった。先に D を取り込んでから選択肢を変更し、ALL-3 の詳細 API で D を確認した。既存値の読み取りと、新規に選択肢外の値を書けるかは個別に検証する。
- P3 の詳細 API は `code=ALIAS-1`、`qty=7`、`day=2026-01-07`、`lines` に `item=ねじ`、`count=4` の1行を返した。「メモ」は識別子なし。
- P4 の「親の文字」は REF-1〜4 の順に「abc」「abc」「ABC」空。P2 の「子一覧」は ALL-1 に REF-1・REF-2、ALL-2 に REF-3、残りは空。
- P7 の基準行は ID 1。詳細 API で F01〜F55 の全55部品が v。一覧 API の fields 省略時は F 系列のうち44部品が v として返った。

## 2. 接続

接続文字列はテストで組み立てる (URL・キーは環境変数から)。`Apps` には次の表名を使う:

```
Apps=LiveCases:1:Name,AllParts:<P2>:Name,AliasApp:@clb_alias:Alias,AliasById:<P3>:Alias,RefApp:<P4>:Name,Wide:<P7>:Name
```

権限の違うユーザー (P5) は、同じ `Apps` で `AccessKey` だけ替えた接続を別に作る。

## 3. 項目

番号の後ろの括弧は必要な準備。

### L. ログイン (P1)

`DeskNetsConnection.VerifyAccountAsync(loginId, password)` (ログイン ID は環境変数 `DESKNETS_TEST_LOGIN_ID`、パスワードは `DESKNETS_TEST_PASSWORD`)。

- L1 正しいパスワード → Succeeded・`UserId` が「準備した値」の専用ユーザーのユーザー ID・`Name` が `CLBコネクターテスト`
- L2 誤ったパスワード → Invalid・`UserId` と `Name` が空・errorno を記録。**誤ったパスワードは 1 回の実行で 1 回だけ** (やり直さない)。ロックされたら以降を実行せずに報告
- L3 存在しないログイン ID (`clb-no-such-user-<GUID>`) → Invalid・errorno を記録 (L2 と同じ番号か)
- L4 空の ID・空のパスワード → 送らずに Invalid (`StatusLogHandler` の記録が 0 件)
- L5 テストの中で `dneor.cgi` に直接 `login` → そのキーで `get_app` (アプリ 1) が ok → `logout` → 同じキーで `get_app` が ng (応答を記録)。最後に必ず logout

### T. 部品の種類の読み書き (P2)

モジュールは P2 の全部品 (表部品は ListField + 行のモジュールの JsonField。`MockHarness` の Order と同じ組み方) と `$revision` の楽観ロック。

- T1 定義: 全部品が `CLAUDE.md` の「型」の表どおりの列になる (列名・.NET の型・読み取り専用)。自動計算・登録者・更新者・データ ID 以外の ID は読み取り専用
- T2 基準行 ALL-1〜4 を詳細 (`get_data`) で読み、全部品の値が準備の値と一致 (チェックは `["x","y"]`、時刻は `TimeOnly`、日時は秒 0、ユーザー・組織は `[{"id","name"}]`、添付は id・名前・大きさ、プルダウンのその他 `D`、明細の行と行の `$id`、計算数値 = 数値 × 2、計算文字)
- T3 同じ行を一覧 (`list_data`。複数行の検索) で読み、詳細と同じ値か。**一覧で表部品・添付・参照データ一覧の値が返るか**を部品ごとに記録 (返らない部品は null になること)
- T4 一時行の作成で全部の書ける部品に値を入れ、詳細で読み直して一致 (チェック・リストは配列、ユーザー・組織は ID、日時は分まで (秒を付けて送ると切り捨て)、時刻、日付、その他の値)
- T5 一時行の更新で、書ける部品を 1 つずつ**空にする** (文字・数値・日付・時刻・日時・ラジオ・プルダウン・チェック・リスト・ユーザー・組織) → 読み直して null。空の文字で送って通らない種類があれば errorno を記録
- T6 表部品: 一時行で行を 2 行足す → 1 行目を変える・2 行目を消す・3 行目を足す → 読み直して、行の `$id` が保たれ、消した行が無く、足した行がある
- T7 表の中の添付 (ALL-2 の明細の資料) を詳細で読める (id・名前)。書き込みは対応していない (`CLAUDE.md`) ことを、表の中の添付に書く値を渡したときの扱いで確かめる
- T8 登録日時・更新日時の秒 (一時行を作った直後に読み、秒が入るか・0 か) を記録
- T9 選択肢に無い値 (ラジオに `黄`) の書き込み → 応答の errorno を記録し、コネクターがエラーで返すこと
- T10 同じ名前のファイルを同じ添付の部品に足す → errorno -8000128 を記録し、保存が失敗として返ること

### F. 絞り込み・並び (P2・P6)

条件は ModuleDataIO で渡す。各項目でサーバーに任せたか (`list_data` の `filter` に入ったか) も `StatusLogHandler` (要求の本文は残さない。テスト用に action と filter の部品 ID だけ記録する仕組みを足してよい) で確かめる。

- F1 文字 `= "abc"` → ALL-1・ALL-4 だけか、ALL-2 (`ABC`) も入るか (大文字と小文字) を記録。コネクターの仕様 (サーバーの答えに従う) と合っていること
- F2 文字の部分一致 `b` / `B` で同じく大文字と小文字を記録
- F3 文字 `<> "abc"` → ALL-3 (空) が入らない (3 値の論理)
- F4 文字 is null → ALL-3。is not null → 1・2・4
- F5 数値 `> 10` / `>= 10` / `< 20` / `<> 10` で空の ALL-3 が入らない
- F6 日付の大小・等しい・is null
- F7 時刻・日時の `>=` と `<` (分の境目)、`=` と `<=` (メモリで評価になる) の結果が、秒を含めて正しい (ALL-1 と ALL-4 の違いなど)
- F8 ラジオ `=`・In・`<>`・Not In、プルダウンのその他 `D` での `=`
- F9 チェック・ユーザー・組織・添付の is null / is not null (サーバー)、それ以外の比較は NotSupported のエラー
- F10 自動計算 (計算数値 `> 30`) → メモリで評価して正しい結果
- F11 並び: 文字・数値・日付・時刻・日時・ラジオの昇順と降順で、**空の行 (ALL-3) が先か後か**をサーバーに任せた場合とメモリの場合 (並び 2 列) で記録。コネクターの「知っている制限」と合っているか
- F12 同じ値の行の順: P6 の行を数値で並べて (同じ値が多い) ページを 5000 行未満で区切って全ページ読み、2 回読んで順が同じ・重なりも飛びも無い (1,200 行がちょうど 1 回ずつ)
- F13 ページなしの全件読み (`LimitCount` なし) で P6 の 1,200 行が全部・重複なく読める (500 行ずつの続き読み)
- F14 `MaxRows=1000` の接続で P6 を条件なしで読む → 黙って切らずにエラー

### A. 部品識別子のアプリ (P3)

- A1 定義: `$id` (識別子 `data_id`)・`code`・`qty`・`day`・`lines` が列になり、識別子の無い「メモ」は列にならない。メタ情報の更新 (`DeskNetsMetadataFile.UpdateAsync` を一時フォルダに) の警告にメモが出るか記録 (出ないなら `Docs/TODO.md` の「気づいたこと」の件)
- A2 `AliasApp` (`@clb_alias`) と `AliasById` (数値の ID) で同じ行が読める
- A3 一覧で版を読む (`{"field_name":"revision"}` が識別子のアプリでも通るか)。通らなければ応答を記録
- A4 一時行の作成・版つき更新・古い版の拒否・削除 (LiveTest の項目 3 と同じ流れ)
- A5 表部品 `lines` の読み書き (行のデータ ID のキー = `data_id`)
- A6 `code = "ALIAS-1"` の絞り込み・`qty` の並び (識別子でサーバーに任せる)

### J. 結び付き (P4)

- J1 LinkField: RefApp のモジュールに 親ID → AllParts の `$id` のリンク。一覧でリンク越しの項目 (親の 文字) を表示・その項目で絞り込み・並び
- J2 一覧の項目での条件 (exists): AllParts のモジュールに RefApp の 親ID で結ぶ ListField を置き、「子の試験コードが REF-3 の行がある親」で絞ると ALL-2 だけ
- J3 参照部品 (親の文字): 読み取り専用の列・値が AllParts の 文字 と一致・書き込むとエラー
- J4 参照データ一覧 (AllParts の 子一覧): 詳細で ALL-1 に REF-1・REF-2、一覧では null (T3 と同じく記録)
- J5 集計: RefApp を 親ID で集計 (件数)、リンクの軸の表示名 (親の 文字)
- J6 集計: AllParts を 日付 の月・ラジオ で軸にして 数値 の合計・平均・最小・最大、空の軸が 1 つにまとまる

### K. 権限 (P5)

- K1 閲覧だけ (P5-a): 読める・作成・更新・削除がエラー。それぞれの HTTP の状態・errorno を記録。コネクターの `DeskNetsException.Kind` を記録
- K2 削除不可 (P5-b): 自分の一時行の作成・更新はできて削除がエラー (errorno を記録)。後始末は専用ユーザーの接続で消す
- K3 部品の権限 (P5-c): 「数値」が null で読める (値の `error` = unauthorized)・「数値」で絞ったときの結果と応答を記録・「文字」を書くとエラー (errorno)・ほかの部品は書ける
- K4 アプリに権限なし (P5-d。キーが無ければ P5-a のキーで権限の無い P4 のアプリを読む = ユーザー数の上限のため): `get_app`・一覧・詳細・作成のエラー (HTTP・errorno) を記録。定義の取得の失敗のメッセージに「V9.6 以降が必要」と権限のエラーが混ざらずに出ること
- K5 誤ったアクセスキー (`DESKNETS_TEST_ACCESS_KEY` の末尾を変えた値。出力に出さない): 応答の形を記録し、本文なしの HTTP 403 でコネクターの `Kind` が Authentication・メッセージに V9.6 の案内が付かないこと (2026-12-07 の実物の答え)
- K6 存在しないデータ ID の詳細 (`get_data`) の応答 (errorno) を記録し、コネクターが 0 行で返すこと

### W. Web サーバーの設定 (P8)

- W1 `AccessKeyIn=Parameter` の接続で、LiveTest の項目 1〜4 (定義・検索・作成・更新・競合・削除・添付の追加・ダウンロード・削除) が全部通る。添付のダウンロードが POST (ダウンロードの URL のパラメーターもフォームに入れる) で通ること
- W2 Basic 認証の中継サーバー (テストのプロセスの中の Kestrel) 経由 (`Url=http://localhost:<port>/cgi-bin/dneo/dneo.cgi;BasicUser=…;BasicPassword=…`): 一覧と一時行の作成・削除・添付のダウンロードが通る。中継サーバーで、全部の要求に Basic 認証とアクセスキーの両方が付いていたことを確かめる。BasicPassword を誤ると 401 → コネクターのエラーの Kind と文言を記録
- W3 ヘッダーを捨てる中継サーバー経由: `AccessKeyIn=Header` (既定) では失敗 (応答を記録)、`AccessKeyIn=Parameter` では W1 と同じく通る
- W4 中継サーバーが 3xx を返す設定で、コネクターがリダイレクトに従わずエラーにする (転送先へ要求が届かないこと)

### R. 上限と混み具合 (P7・P2)

- R1 Wide (P7) で 51 個以上の部品を読む一覧を、`MaxListFields=0` の接続で送る → クラウド版の上限 (50) の応答 (errorno) を記録
- R2 同じ一覧を既定 (`MaxListFields=50`) で送る → 送らずに NotSupported
- R3 `fields` を省いた読み出し (コネクターは使わない。生の HTTP で) が先頭の何部品と `revision` を返すか記録
- R4 429: 生の HTTP で P2 の `list_data` を同時に 15 本送り、429 が返るか・何秒で戻るかを記録。その最中にコネクターで一覧を 1 回読み、待ってやり直して成功すること (コネクター自身は同時 4 本まで)。この項目は 1 回の実行で 1 回だけ・ほかの項目と同時に流さない

## 4. 実行と完了条件

```powershell
$project = 'Source/Codeer.LowCode.Blazor.Connectors.DeskNets.Test'
dotnet test $project -m:1 --filter 'TestCategory!=DeskNetsLive'
function Read-Dpapi($path) { $s = (Get-Content -Raw $path).Trim() | ConvertTo-SecureString; [System.Net.NetworkCredential]::new('', $s).Password }
$env:DESKNETS_TEST_URL = '<テスト環境のログインURL>'
$env:DESKNETS_TEST_ACCESS_KEY = Read-Dpapi '.vs/DeskNetsTestAccessKey.dpapi'
$env:DESKNETS_TEST_ACCESS_KEY_READONLY = Read-Dpapi '.vs/DeskNetsTestAccessKey.ReadOnly.dpapi'
$env:DESKNETS_TEST_ACCESS_KEY_NODELETE = Read-Dpapi '.vs/DeskNetsTestAccessKey.NoDelete.dpapi'
$env:DESKNETS_TEST_ACCESS_KEY_FIELDPERM = Read-Dpapi '.vs/DeskNetsTestAccessKey.FieldPerm.dpapi'
$env:DESKNETS_TEST_ACCESS_KEY_NOAPP = Read-Dpapi '.vs/DeskNetsTestAccessKey.NoApp.dpapi'
$env:DESKNETS_TEST_LOGIN_ID = '<専用ユーザーのログインID>'
$env:DESKNETS_TEST_PASSWORD = Read-Dpapi '.vs/DeskNetsTestPassword.dpapi'
$env:DESKNETS_RUN_LIVE = '1'
dotnet test $project -m:1 --filter 'TestCategory=DeskNetsLive'
Get-ChildItem Env:DESKNETS_* | ForEach-Object { Remove-Item "Env:$($_.Name)" }
```

`DESKNETS_RUN_LIVE=1` で、ある項目に要る環境変数が無ければ、その項目は「設定不足: P?」で失敗させる (黙って飛ばさない)。

完了条件:

- 実機テスト (既存の 7 件 + この指示書の全項目) を 2 回連続で実行し、両方の件数・成功件数を報告する (R4 と L2 は 2 回目の実行でも 1 回ずつ。合計の誤パスワードは 2 回)
- 項目ごとに「成功」か「実機の差分 (仕様と違う)」のどちらか。差分は 操作・HTTP の状態・errorno・errormessage・実測値・仕様のどこと違うか を書く。「できませんでした」は準備 (P1〜P8) の不足だけで、その番号を挙げる
- 記録する項目 (F1・F2・F11・T3・T8・R3・R4 など) の実測値の一覧
- 基準行 (LiveCases の CLB-SEED-A〜C・P2〜P4 の基準行・P7) が元の値で残り、`CLB-RUN-*` の一時行が残っていないこと (`CLB-BULK-*` は残す)
- オフラインのテストの結果
- 確かめた結果を、リポの `CLAUDE.md` の「未検証・未実装」と `Docs/DeskNets.md` の「実物の desknet's NEO で確かめていないこと」に反映する (確かめた項目は「確かめたこと」へ移し、差分は「知っている制限」か不具合として書く)
