# テスト環境の構築手順 (実物の desknet's NEO)

実物の desknet's NEO (AppSuite) を相手にしたテスト (カテゴリ `DeskNetsLive`) が通る環境を、何も無い状態から作る手順です。
前任者の環境・接続情報は使えない前提で書いています。テストのコードが正本で、この文書の表はコードから拾ったものです。

## Claude Code への進め方

- 上の手順から順に進めます。各手順の「確かめ方」が通ってから次へ進みます
- 「担当者に聞くこと」は会話で確かめます。答えを推測で埋めて設定を進めません
- 管理画面の操作は担当者が行います。この文書に場所が書いていない画面・項目は、担当者に見えているもの (メニューの名前・項目の名前) を聞いてから案内します。画面の手順を作り話にしません
- 秘密 (アクセスキー・パスワード・ログイン ID・接続先の URL) は、担当者が自分で入力します。Claude Code は値を聞かない・会話に貼らせない・表示しない・ファイルの中身を読まない (「5. 接続情報の置き方」)
- テストのコード・csproj を変えるのは、手順 11 の「ID が違うときに定数を合わせる」だけで、そのときも先に担当者に確かめます

## 1. この環境で何が動くようになるか

### 実物を相手にするテスト (この環境が要る)

| プロジェクト | クラス (カテゴリ `DeskNetsLive`) | 件数 | 要る準備 (下の手順の番号) |
|---|---|---:|---|
| `.Test` | `LiveTest` (接続と定義・検索・作成 / 更新 / 競合 / 削除・添付) | 7 | 手順 4〜6 |
| `.Test` | `Live/LiveTypesTest` (T1〜T10。全部品の読み書き) | 8 | 手順 7〜10 |
| `.Test` | `Live/LiveFilterTest` (F1〜F14。絞り込み・並び・大量の行) | 12 | 手順 7〜10 |
| `.Test` | `Live/LiveAliasTest` (A1〜A6。部品識別子のアプリ) | 6 | 手順 9 |
| `.Test` | `Live/LiveJoinTest` (J1〜J6。リンク・参照部品・参照データ一覧・集計) | 6 | 手順 7〜10 |
| `.Test` | `Live/LiveLimitsTest` (R1〜R5。部品数の上限・429) | 5 | 手順 7〜10 |
| `.Test` | `Live/LivePermissionTest` (K1〜K6。権限の違うユーザー) | 6 | 手順 7〜10・12 |
| `.Test` | `Live/LiveLoginTest` (L1〜L5。desknet's NEO のアカウントの確認) | 5 | 手順 13 |
| `.Test` | `Live/LiveWebServerTest` (W1〜W4。テストの中の中継サーバー経由) | 4 | 手順 6 (追加の準備なし) |
| `.DesignerTest` | `Live_UpdateMetadata_WritesLiveApp` (デザイナのメタ情報の更新。データは書かない) | 1 | 手順 6 |
| `.SeleniumTest` | `Live/LiveCaseTest` (Example の Web アプリを画面で操作) | 3 | 手順 6 |

`.Test` の 59 件は、前任者の環境 (desknet's NEO V9.7・クラウド版) で 2026-12-07 に全部成功しています。
テストの項目の意味と記録する値は [DeskNets-Live-Test-Extended.md](DeskNets-Live-Test-Extended.md) (指示書) にあります。

### この環境が無くても動くテスト

- `.Test` のオフラインのテスト (HTTP の偽物とモック。332 件)
- `.SeleniumTest` のモックのシナリオ (15 件)・`.DesignerTest` のモックのテスト (12 件)

実物のテストは環境変数 `DESKNETS_RUN_LIVE=1` のときだけ接続し、無ければ Ignore (飛ばす) になります。`DESKNETS_RUN_LIVE=1` で必要な環境変数が無いテストは「設定不足」で失敗します (黙って飛ばしません)。

### 対象外

Example を手で実物につなぐこと (Example の顧客・商品・受注のアプリを実物に作る) はテストには要りません。試すときは [Example.md](Example.md) の接続文字列の `Apps` をその環境のアプリに替えます。

## 2. 要るもの

### desknet's NEO の環境

- **desknet's NEO V9.6 以降** (アプリの定義の取得 `get_app` が V9.6 以降)。確かめてあるのは V9.7 のクラウド版です
- **AppSuite が使えること** (アプリを作れる)
- **業務のデータが無い、テスト専用の環境**。本番や業務で使っている環境は使いません
- 入手のしかた: desknet's NEO の公式サイト (www.desknets.com。CLAUDE.md の公式の仕様のリンクと同じサイト) の案内から、担当者がクラウド版のお試しや評価用の環境を申し込みます。申し込みの種類・期間・費用・ユーザー数の上限・AppSuite が含まれるかは、公式の案内と申し込みの画面で担当者が確かめます (このリポジトリでは確かめていません)
- パッケージ版 (自社のサーバーに置く版) でも大半は動くはずですが、`R1`・`R5` はクラウド版の「一覧で読む部品は 50 個まで」を前提にしているので、パッケージ版では違う結果になりえます (確かめていません)

### 権限とユーザーの数

- **システム管理者の権限** (ユーザーの作成・アクセスキーの設定・AppSuite のアプリの作成と権限の設定)
- **ユーザー**: 基準の行を登録する人 (管理者でよい)・専用ユーザー 1 人・権限の違うユーザー 3 人 (任意でもう 1 人)。前任者の環境はユーザー数の上限で「アプリに権限の無いユーザー」(P5-d) を作れませんでした (無くてもテストは閲覧だけのユーザーで代わりに確かめます)
- **アクセスキー**: 専用ユーザーと権限の違うユーザーの分。前任者は有効期間 1 年で発行しました

### 手元の PC

- Visual Studio (.NET デスクトップ開発)・.NET 8 SDK と .NET 10 SDK・Chrome ([Handover.md](Handover.md) の「準備」)
- `.DesignerTest`・`.SeleniumTest` は CLB のライセンスを登録したマシンで動かします
- Windows (接続情報を DPAPI で暗号化して置くため)

### 担当者が先に決めること

- どの環境を使うか (申し込む種類・期間・費用の負担)
- アクセスキーの有効期間 (切れると全部のテストが HTTP 403 で失敗します)
- 作った環境の ID (アプリ ID など) が前任者の環境と違ったとき、テストの定数を変えてコミットしてよいか (手順 11)

## 3. テストが前提にするアプリ・部品・データ

全部、テストのコード (`Source/Codeer.LowCode.Blazor.Connectors.DeskNets.Test/LiveTest.cs`・`Live/LiveBase.cs`・`Live/LiveDesigns.cs` ほか) から拾ったものです。
部品名・選択肢・値は 1 文字でも違うとテストが失敗します。部品は必須にしません。

### アプリの一覧

| 指示書の番号 | アプリ名 (目安) | テストの表名 | テストが決め打ちしている ID | 部品の指定 |
|---|---|---|---:|---|
| (基本) | CLBコネクター実機試験 | `LiveCases` | 1 | 部品名 |
| P7 | CLB実機試験・部品多数 | `Wide` | 2 | 部品名 |
| P2 | CLB実機試験・全部品 | `AllParts` | 3 | 部品名 |
| P3 | CLB実機試験・識別子 (アプリケーション識別子 `clb_alias`) | `AliasApp` / `AliasById` | 4 | 部品識別子 |
| P4 | CLB実機試験・参照 | `RefApp` | 5 | 部品名 |

アプリ名はテストが見ていません (ID・識別子で指します)。ID はこの順に作った結果です。新しい環境で同じ ID になるとは限らないので、手順 11 で合わせます。

### LiveCases (アプリ ID 1)

| 部品名 | 種類 | 設定 |
|---|---|---|
| 試験コード | 文字 (一行) | |
| 分類 | 文字 (一行) | |
| 数量 | 数値 | |
| 添付 | 添付ファイル | 複数のファイルを添付できる |

ほかの部品があってもかまいません (テストは上の 4 つがあることだけを見ます)。

基準行 (専用ユーザー以外が登録。添付は全部空):

| 試験コード | 分類 | 数量 |
|---|---|---:|
| CLB-SEED-A | 東 | 10 |
| CLB-SEED-B | 西 | 20 |
| CLB-SEED-C | 西 | 30 |

### Wide (P7・アプリ ID 2)

- 文字 (一行) の部品 `F01`〜`F55` の 55 個 (2 桁の数字)
- データ ID の部品の名前は既定の `データID` のまま (`R5` がこの名前で読みます)
- 基準行 1 行: 全部の部品に `v`

### AllParts (P2・アプリ ID 3)

部品 (`T1` はシステムの部品も含めて、部品の集まりがちょうどこれになることを確かめます。下に無い部品を足しません):

| 部品名 | 種類 | 設定 | テストの列の型 |
|---|---|---|---|
| (システム) データID | ID | 既定 | `$id` |
| (システム) 登録日時・登録者・更新日時・更新者 | | 既定 | 読み取り専用 |
| 試験コード | 文字 (一行) | | string |
| 文字 | 文字 (一行) | | string |
| 複数行 | 文字 (複数行) | | string |
| リッチ | リッチテキスト | | string |
| ラジオ | ラジオボタン | 選択肢 `赤`・`青`・`緑` (この順) | string |
| プルダウン | プルダウン | 選択肢 `A`・`B`・`C` (下の「その他 `D`」の作り方) | string |
| チェック | チェックボックス | 選択肢 `x`・`y`・`z` (この順) | string (JSON 配列) |
| リスト | リストボックス (複数選択) | 選択肢 `p`・`q`・`r` | string (JSON 配列) |
| 数値 | 数値 | 小数 2 桁 | decimal |
| 日付 | 日付 | | DateOnly |
| 時刻 | 時刻 | 単位 1 分 (`T1` が確かめる) | TimeOnly |
| 日時 | 日時 | 単位 1 分 | DateTime |
| ユーザー | ユーザー選択 | 複数 | string (JSON) |
| 組織 | 組織選択 | 複数 | string (JSON) |
| 添付 | 添付ファイル | 複数 | string (JSON) |
| 計算数値 | 自動計算 | `数値` × 2 (結果は数値) | string・読み取り専用 |
| 計算文字 | 自動計算 | `文字` と `ラジオ` をつなげる (結果は文字) | string・読み取り専用 |
| 明細 | 表部品 | 中に 品名 (文字一行)・数量 (数値)・納期 (日付)・資料 (添付ファイル) | string (行の JSON 配列) |
| 子一覧 | 参照データ一覧 | RefApp (P4) の行のうち `親ID` がこの行のデータ ID と一致するものの `試験コード` を出す (P4 を作ってから足す) | string・読み取り専用 |

基準行 (専用ユーザー以外が登録。**このアプリで最初に登録する 4 行にして、データ ID を 1〜4 にする**。空欄はほんとうに空にする):

| 試験コード | 文字 | ラジオ | プルダウン | チェック | 数値 | 日付 | 時刻 | 日時 |
|---|---|---|---|---|---:|---|---|---|
| ALL-1 | abc | 赤 | A | x, y | 10 | 2026-01-10 | 09:00 | 2026-01-10 09:00 |
| ALL-2 | ABC | 青 | B | (空) | 20 | 2026-01-20 | 09:30 | 2026-01-10 09:30 |
| ALL-3 | (空) | (空) | D (選択肢に無い値) | z | (空) | (空) | (空) | (空) |
| ALL-4 | abc | 赤 | A | x | 10 | 2026-01-10 | 18:15 | 2026-01-10 18:15 |

ALL-2 の日時は 01-**10** です (日付の 01-20 と違います。テストはこの値を前提にしています)。

ほかの部品の基準の値 (ALL-1 だけに入れ、ALL-2〜4 は空):

| 部品 | ALL-1 の値 |
|---|---|
| 複数行 | `テスト本文` |
| リッチ | `テスト装飾` (書式を付けずに文字だけ。読んだ値がこの文字と一致することを確かめます) |
| リスト | `p` |
| ユーザー | 専用ユーザー 1 人 |
| 組織 | 専用ユーザーの所属組織 1 つ |
| 添付 | `CLB-test-attachment.txt` (24 バイト) 1 つ |

明細 (表部品):

| 行 | 品名 | 数量 | 納期 | 資料 |
|---|---|---:|---|---|
| ALL-1 の 1 行目 | りんご | 3 | 2026-02-01 | |
| ALL-1 の 2 行目 | みかん | 5 | (空) | |
| ALL-2 の 1 行目 | ぶどう | 1 | 2026-03-01 | `CLB-test-attachment.txt` 1 つ |

ALL-3・ALL-4 の明細は行なし。自動計算の結果は、計算数値が順に `20`・`40`・空・`20`、計算文字が `abc赤`・`ABC青`・空・`abc赤` になるはずです。

### AliasApp / AliasById (P3・アプリ ID 4)

- アプリケーション識別子 `clb_alias`
- AppSuite の [アプリケーション設定 > API 設定] の「部品識別子でデータの取得、設定を行う」をオンにする (CLAUDE.md の設定の `FieldKey`)

部品 (`A1` は列がこの順でちょうど `$id`・`$revision`・`code`・`qty`・`day`・`lines` になることを確かめます。識別子を付けるのは下の部品だけ):

| 部品名 | 識別子 | 種類 |
|---|---|---|
| (システム) データID | `data_id` (既定のまま) | ID |
| 試験コード | `code` | 文字 (一行) |
| 数量 | `qty` | 数値 |
| 日付 | `day` | 日付 |
| 明細 | `lines` | 表部品。中に 品名 `item` (文字一行)・数量 `count` (数値)。行のデータ ID の識別子は既定の `data_id` |
| メモ | (識別子なし) | 文字 (一行)。識別子が無いので列にならず、メタ情報の更新で警告に出ることを確かめる |

基準行 1 行: code `ALIAS-1`・qty `7`・day `2026-01-07`・明細 1 行 (item `ねじ`・count `4`)・メモ `識別子なし`。

### RefApp (P4・アプリ ID 5)

| 部品名 | 種類 | 設定 |
|---|---|---|
| 試験コード | 文字 (一行) | |
| 親ID | 数値 | AllParts のデータ ID を入れる |
| 親の文字 | 参照部品 | `親ID` で AllParts を参照し、AllParts の `文字` を表示 |

基準行: `REF-1` (親ID = ALL-1 のデータ ID)・`REF-2` (親ID = ALL-1)・`REF-3` (親ID = ALL-2)・`REF-4` (親ID は空)。
参照部品の値は順に `abc`・`abc`・`ABC`・空 になるはずです。

### ユーザーと権限

| 指示書の番号 | ユーザー | 権限 | 環境変数 |
|---|---|---|---|
| (基本) | 専用ユーザー。表示名は **`CLBコネクターテスト`** (`L1`・`T2` がこの名前を確かめる)。組織に 1 つ所属 | 5 つのアプリ全部に参照・追加・変更・削除 (Wide は参照だけでよい) | `DESKNETS_TEST_ACCESS_KEY`・`DESKNETS_TEST_LOGIN_ID`・`DESKNETS_TEST_PASSWORD` |
| P5-a | 閲覧だけ | AllParts に参照だけ。**RefApp には権限を付けない** (P5-d が無いとき `K4` がこのユーザーで RefApp を読んで「権限なし」を確かめる) | `DESKNETS_TEST_ACCESS_KEY_READONLY` |
| P5-b | 削除不可 | AllParts に参照・追加・変更 (削除なし) | `DESKNETS_TEST_ACCESS_KEY_NODELETE` |
| P5-c | 部品の権限 | AllParts に参照・追加・変更・削除。部品の権限で `数値` を参照不可、`文字` を変更不可 | `DESKNETS_TEST_ACCESS_KEY_FIELDPERM` |
| P5-d (任意) | 権限なし | AllParts に権限なし (アクセスキーは有効) | `DESKNETS_TEST_ACCESS_KEY_NOAPP` |

テストが決め打ちしているユーザーの値: 専用ユーザーのユーザー ID `2`・所属組織の組織 ID `1` (`Live/LiveBase.cs` の `TestUserId`・`TestGroupId`)。違えば手順 11 で合わせます。

### テストが自分で作って消すもの・作って残すもの

- `CLB-RUN-<GUID>` の一時行: テストごとに作り、途中で失敗しても消す (LiveCases・AllParts・AliasApp・RefApp)
- `CLB-BULK-0001`〜`CLB-BULK-1200` (AllParts。数値は 1・2・3 の繰り返し): `LiveFilterTest` が無ければ 1 件ずつ作り、**消さずに次回も使う**
- ログインのテスト (`L1`・`L5`) は、ログインで発行されたアクセスキーをすぐログアウトで捨てる
- 基準行は読むだけ (書かない)

## 4. 構築の手順

### 手順 1. 環境と方針を確かめる

- **担当者に聞くこと**
  - テスト用の desknet's NEO の環境はもうあるか。あるなら、版 (V9.6 以降か)・クラウド版かパッケージ版か・AppSuite が使えるか
  - その環境に業務のデータが無いか (あれば使わない。別の環境を用意してもらう)
  - システム管理者の権限で入れるか
  - 作れるユーザーの数 (5 人以上要る。P5-d まで作るなら 6 人)
  - 「2. 要るもの」の「担当者が先に決めること」の 3 つ
- **担当者が画面でやること**: 環境が無ければ、公式サイトの案内から申し込む (「2. 要るもの」)
- **Claude Code がやること**: 答えを短くまとめて担当者に確認する。実在の URL・組織名は会話に出さないでよい (版と種類だけ聞けば足ります)
- **確かめ方**: 担当者が管理者として desknet's NEO にログインでき、AppSuite のアプリの一覧の画面が開ける

### 手順 2. 手元の PC でオフラインのテストを通す

- **担当者に聞くこと**: Visual Studio・.NET 8 / 10 SDK・Chrome が入っているか。CLB のライセンスを登録したマシンか (GUI とブラウザのテストに要る。登録のしかたは担当者に確かめる)
- **担当者が画面でやること**: なし
- **Claude Code がやること**: リポジトリのルートで次を実行する

  ```bash
  cd Source
  MSBUILDDISABLENODEREUSE=1 dotnet test Codeer.LowCode.Blazor.Connectors.DeskNets.Test -m:1
  ```

- **確かめ方**: 失敗が 0 件 (成功が 332 件前後。実物のテストは Ignore と出る)。ここで失敗するなら環境の問題ではないので、先にそれを直す

### 手順 3. 専用ユーザーとアクセスキーの使用

- **担当者に聞くこと**: 専用ユーザーを置く組織 (既存の組織でよいか)
- **担当者が画面でやること**
  1. 組織を 1 つ用意し、専用ユーザーを作る。**表示名は `CLBコネクターテスト`**。ログイン ID とパスワードは担当者が決める (会話に書かない)
  2. アクセスキーを使えるようにする。前任者の環境では、管理者設定の「外部サービス連携設定」に「個人毎のアクセスキー設定」があり、全体の「アクセスキーの使用」を許可していました。画面の場所は版で違うことがあるので、見つからなければ見えているメニューを Claude Code に伝える
  3. 専用ユーザーのアクセスキーを発行する (有効期間は手順 1 で決めたもの)
- **Claude Code がやること**: 画面の項目名が分からないときは、担当者に見えているものを聞いてから案内する。値は聞かない
- **確かめ方**: 担当者がアクセスキーの設定の画面で、専用ユーザーのキーが「有効」になっているのを見る (実際につながるかは手順 6 で確かめる)

### 手順 4. 接続情報を手元に置く

「5. 接続情報の置き方」のとおりにします。

- **担当者に聞くこと**: 自分の PowerShell (Claude Code の外の窓) で、リポジトリのルートにいるか
- **担当者が画面でやること**: 自分の PowerShell で、「5.」のひな形のコマンドを実行し、接続先の URL (`.../dneo.cgi`)・専用ユーザーのアクセスキーを入力する (この時点ではこの 2 つだけでよい)
- **Claude Code がやること**: ファイルがあるかだけを確かめる (中身は読まない)

  ```powershell
  'DeskNetsTestUrl', 'DeskNetsTestAccessKey' | ForEach-Object { "$_ : $(Test-Path ".vs/$_.dpapi")" }
  ```

- **確かめ方**: 2 つとも `True`

### 手順 5. LiveCases のアプリと基準行

- **担当者に聞くこと**: AppSuite に、すでにアプリがあるか (あると新しいアプリの ID が 1 にならない。手順 11 で合わせる)
- **担当者が画面でやること**
  1. 「3.」の LiveCases のアプリを作り、公開する。専用ユーザーに参照・追加・変更・削除を許可する
  2. 専用ユーザー**以外** (管理者など) で、基準行 CLB-SEED-A〜C を登録する (専用ユーザーが基準行を書き換えないようにするため)
  3. アプリを開いたときのブラウザのアドレスにある `app_id=<数>` を Claude Code に伝える (アプリ ID は秘密ではない。ホスト名は伝えなくてよい)
- **Claude Code がやること**: アプリ ID が 1 でなければ、手順 11 の表に控えておく (この時点では直さない)
- **確かめ方**: 手順 6 の 1 つ目のテストで確かめる

### 手順 6. 最初の実物のテスト (LiveTest)

- **担当者に聞くこと**: いま実物のテストを流してよいか (同じ環境で同時にほかのテストを流していないか)
- **担当者が画面でやること**: なし
- **Claude Code がやること**: アプリ ID が 1 でなければ、先に手順 11 を済ませる。「6. テストの流し方」の 1 回の呼び出しで、`--filter` を `TestCategory=DeskNetsLive&FullyQualifiedName~DeskNets.Test.LiveTest.` にして流す
- **確かめ方**: `LiveTest` の 7 件が成功。続けて、ほかの 2 つの実物のテストもここで通せます (どちらも LiveCases だけを使う)
  - `.DesignerTest` の `Live_UpdateMetadata_WritesLiveApp` (1 件。デザイナの画面が立ち上がるので、担当者にマウス・キーボードに触らないよう伝える。ビルドは CLAUDE.md の「GUI テスト」)
  - `.SeleniumTest` の `Live/LiveCaseTest` (3 件。Chrome が立ち上がる)
  - `.Test` の `Live/LiveWebServerTest` (4 件。テストの中に中継サーバーを立てるだけで、追加の準備は要らない)

うまくいかないとき: `DESKNETS_LIVE_TRACE=1` を足すと、失敗したテストの出力に応答の本文の先頭が出ます (ログインの応答は出しません)。本文なしの HTTP 403 はアクセスキーの誤り・期限切れ・アクセスキーの使用が許可されていない、のどれかです (「7. つまずく所」)。

### 手順 7. Wide (P7) と AllParts (P2) のアプリ

前任者の環境の ID の順 (LiveCases 1 → Wide 2 → AllParts 3 → 識別子 4 → 参照 5) に合わせるなら、この順に作ります。

- **担当者に聞くこと**: 手順 5 と同じく、アプリ ID を伝えてもらう
- **担当者が画面でやること**
  1. Wide を作る (`F01`〜`F55`・専用ユーザーに参照)。基準行 1 行 (全部 `v`) を登録する
  2. AllParts を「3.」の部品の表のとおりに作る (`子一覧` は手順 10 で足すので、まだ作らない)。専用ユーザーに参照・追加・変更・削除を許可する
  3. 自動計算の式 (`数値` × 2・`文字` と `ラジオ` をつなげる) は画面で設定する (式の書き方は担当者が画面で確かめる)
- **Claude Code がやること**: 部品名・選択肢・設定を「3.」の表と 1 行ずつ突き合わせる手伝いをする (担当者に画面の部品の一覧を読み上げてもらう)
- **確かめ方**: 手順 10 の後にまとめて。AllParts を使うテストは、どれもモジュールに `子一覧` の列を持つので、`子一覧` を足すまで流せません

### 手順 8. AllParts の基準行と添付

- **担当者に聞くこと**: AllParts にまだ 1 行も登録していないか (基準行のデータ ID を 1〜4 にするため。消して作り直すと ID が進みます)
- **担当者が画面でやること**
  1. プルダウンの `D` (選択肢に無い値) を入れるため、いったん選択肢に `D` を足して ALL-3 に `D` を入れ、そのあと選択肢を `A`・`B`・`C` に戻す。前任者の環境では「選択肢にない値の入力を許可する」の設定が画面に無く、この方法で入れました
  2. 専用ユーザー**以外**で ALL-1〜ALL-4 をこの順に登録する (「3.」の基準行・ほかの部品・明細の表のとおり)
  3. 添付ファイル `CLB-test-attachment.txt` を ALL-1 の `添付` と ALL-2 の明細の 1 行目の `資料` に付ける
  4. 4 行のデータ ID を Claude Code に伝える (詳細の画面かアドレスで分かるもの。分からなければ手順 11 で Claude Code がテストの出力から確かめる)
- **Claude Code がやること**: 添付ファイルを、リポジトリの外 (スクラッチの置き場など) に作って、場所を担当者に伝える。中身は 24 バイトなら何でもよい (例: `CLB connector test file` と改行 1 つ (LF)・BOM なし = 24 バイト)。作った後に大きさが 24 バイトであることを確かめる
- **確かめ方**: 手順 10 の後に `LiveTypesTest`・`LiveFilterTest` で確かめる

### 手順 9. 識別子のアプリ (P3)

- **担当者に聞くこと**: アプリケーション識別子と部品の識別子を付ける画面がどこにあるか (担当者に見えている名前を聞く)
- **担当者が画面でやること**
  1. 「3.」の AliasApp の表のとおりに作る。アプリケーション識別子 `clb_alias`、[アプリケーション設定 > API 設定] の「部品識別子でデータの取得、設定を行う」をオン。`メモ` には識別子を付けない。登録日時などのシステムの部品には識別子を足さない
  2. 専用ユーザーに参照・追加・変更・削除を許可し、基準行 ALIAS-1 を登録する
  3. アプリ ID を伝える
- **Claude Code がやること**: 「6.」の流し方で `Live.LiveAliasTest` を流す (手順 11 の ID 合わせが要るなら先に)
- **確かめ方**: `LiveAliasTest` の 6 件が成功

### 手順 10. 参照のアプリ (P4) と子一覧

- **担当者に聞くこと**: ALL-1・ALL-2 のデータ ID (REF の `親ID` に入れる値)
- **担当者が画面でやること**
  1. 「3.」の RefApp の表のとおりに作る。専用ユーザーに参照・追加・変更・削除を許可する (閲覧だけのユーザー P5-a には付けない)
  2. REF-1〜REF-4 を登録する
  3. AllParts に `子一覧` (参照データ一覧) を足す
  4. アプリ ID を伝える
- **Claude Code がやること**: 手順 11 を済ませてから、`Live.LiveTypesTest`・`Live.LiveFilterTest`・`Live.LiveJoinTest`・`Live.LiveLimitsTest` を 1 つずつ流す
  - `LiveFilterTest` の初回は `CLB-BULK-*` の 1,200 行を 1 件ずつ作るので時間がかかる (前任者の所要時間の記録は無い)。バックグラウンドで流すか、タイムアウトを長くする
  - `LiveLimitsTest` の `R4` は 15 本の要求を同時に送って HTTP 429 を起こす。ほかのテストと同時に流さない
- **確かめ方**: 8・12・6・5 件が成功。`T2` で失敗したら、失敗のメッセージの実際の値と「3.」の表を比べ、どちらが違うか担当者と確かめる (テストの期待値を環境に合わせて書き換えない)

### 手順 11. ID が違うときに定数を合わせる

新しい環境のアプリ ID・データ ID・ユーザー ID・組織 ID が前任者の環境と違うときだけ行います。テストのコードを変えるので、**先に担当者に確かめます** (手順 1 で決めたこと)。

- **担当者に聞くこと**: 違っている ID を変えてよいか。コミットするか (ID・部品名は秘密ではないので公開リポジトリに書いてよい。ホスト名・キー・ログイン ID は書かない)
- **担当者が画面でやること**: ID が分からないものを画面で確かめる (アプリ ID はアプリを開いたアドレスの `app_id=`)
- **Claude Code がやること**: 次の所を新しい値にそろえる。ユーザー ID は `L1` の出力の `[記録] L1: ... UserId=...` (手順 13 の後)、組織 ID・データ ID は `T2` の失敗のメッセージの実際の値でも確かめられる。そろえたら [DeskNets-Live-Test-Extended.md](DeskNets-Live-Test-Extended.md) の「準備した値」の表も新しい値に直す

  | 値 | 前任者の値 | 書いてある所 |
  |---|---|---|
  | LiveCases のアプリ ID | 1 | `Test/LiveTest.cs` の `Apps`・`Live/LiveBase.cs` の `Apps`・`Live/LiveWebServerTest.cs` の `apps:` (6 か所)・`Live/LiveLoginTest.cs` の `get_app` の `app_id` (2 か所)・`Live/LivePermissionTest.cs` の `K5` の `app_id`・`DesignerTest/DeskNetsDesignerTest.cs` の `Live_UpdateMetadata_WritesLiveApp` の `Apps`・`SeleniumTest/Live/LiveCaseTest.cs` の `{Table}:1:Name` |
  | Wide・AllParts・識別子・参照のアプリ ID | 2・3・4・5 | `Live/LiveBase.cs` の `WideApp`・`AllPartsApp`・`AliasAppId`・`RefAppId` と `Apps` |
  | ALL-1〜4 のデータ ID | 1〜4 | `Live/LiveTypesTest.cs` の `AllIds`・`Live/LiveJoinTest.cs` の `J4` (`"1"`) と `J5` の期待値 (`"1"`・`"2"`)・`Live/LivePermissionTest.cs` の `K3` (`"1"`) |
  | 専用ユーザーのユーザー ID・組織 ID | `2`・`1` | `Live/LiveBase.cs` の `TestUserId`・`TestGroupId` |

  パスは `Source/Codeer.LowCode.Blazor.Connectors.DeskNets.` の後ろ。変えたらオフラインのテスト (手順 2) も流し直す
- **確かめ方**: `git diff` に ID の数字の変更だけがあり、ホスト名・キー・ログイン ID が入っていない。直したクラスの実物のテストが通る

### 手順 12. 権限の違うユーザー (P5)

- **担当者に聞くこと**: あと何人ユーザーを作れるか (P5-d は任意)
- **担当者が画面でやること**
  1. 「3.」の「ユーザーと権限」の表のとおりにユーザーを作り、AllParts の権限を付ける (P5-c は部品の権限。画面の場所は担当者に確かめてもらう)
  2. それぞれのアクセスキーを発行し、自分の PowerShell で「5.」のひな形のコマンドでファイルに置く
- **Claude Code がやること**: ファイルがあるかだけを確かめてから、`Live.LivePermissionTest` を流す
- **確かめ方**: `LivePermissionTest` の 6 件が成功。`K2`・`K3` の出力に「後始末の削除に失敗」が出ていたら、「7. つまずく所」の後始末を見る

### 手順 13. ログイン (P1)

- **担当者に聞くこと**: ログイン API (`dneor` の `login`) を使うのに、アクセスキーの使用とは別の許可の設定があるか (前任者は確かめていません。担当者に画面で見てもらう)。誤ったパスワードで何回続けるとロックされる設定か (分かれば)
- **担当者が画面でやること**: 自分の PowerShell で、専用ユーザーのログイン ID とパスワードを「5.」のひな形でファイルに置く
- **Claude Code がやること**: `Live.LiveLoginTest` を **1 回だけ** 流す (`L2` が誤ったパスワードを 1 回送る)。ユーザー ID を確かめるときは `--logger "console;verbosity=detailed"` を足して `[記録] L1:` の行を見る (パスワード・キーは出ません)
- **確かめ方**: `LiveLoginTest` の 5 件が成功

### 手順 14. 全部を通す

- **担当者に聞くこと**: 全部を流してよいか (誤ったパスワードが 1 回・429 を起こす要求が 1 回送られる)
- **Claude Code がやること**: 「6.」の流し方で `--filter TestCategory=DeskNetsLive` を `.Test` に流す。続けて `.DesignerTest` と `.SeleniumTest` の実物のテスト
- **確かめ方**: `.Test` 59 件・`.DesignerTest` 1 件・`.SeleniumTest` 3 件が成功。前任者は `.Test` を 2 回続けて流して両方の成功を確かめました (2 回目も誤ったパスワードは 1 回)

## 5. 接続情報の置き方

テストは接続情報を**環境変数**からだけ読みます。値はリポジトリの外 (Git の管理外の `.vs/`) に、Windows の DPAPI で暗号化したファイルとして置きます。DPAPI のファイルは作った Windows の利用者でしか開けません。

| 環境変数 | 内容 | 置くファイル (`.vs/`) | 要るテスト |
|---|---|---|---|
| `DESKNETS_RUN_LIVE` | `1` で実物に接続する | (流すときに設定) | 全部 |
| `DESKNETS_TEST_URL` | ログインの URL (`https://<ホスト>/cgi-bin/dneo/dneo.cgi` の形) | `DeskNetsTestUrl.dpapi` | 全部 |
| `DESKNETS_TEST_ACCESS_KEY` | 専用ユーザーのアクセスキー | `DeskNetsTestAccessKey.dpapi` | 全部 |
| `DESKNETS_TEST_LOGIN_ID` | 専用ユーザーのログイン ID | `DeskNetsTestLoginId.dpapi` | `LiveLoginTest` |
| `DESKNETS_TEST_PASSWORD` | 専用ユーザーのパスワード | `DeskNetsTestPassword.dpapi` | `LiveLoginTest` |
| `DESKNETS_TEST_ACCESS_KEY_READONLY` | P5-a のアクセスキー | `DeskNetsTestAccessKey.ReadOnly.dpapi` | `LivePermissionTest` |
| `DESKNETS_TEST_ACCESS_KEY_NODELETE` | P5-b のアクセスキー | `DeskNetsTestAccessKey.NoDelete.dpapi` | `LivePermissionTest` |
| `DESKNETS_TEST_ACCESS_KEY_FIELDPERM` | P5-c のアクセスキー | `DeskNetsTestAccessKey.FieldPerm.dpapi` | `LivePermissionTest` |
| `DESKNETS_TEST_ACCESS_KEY_NOAPP` | P5-d のアクセスキー (任意) | `DeskNetsTestAccessKey.NoApp.dpapi` | `LivePermissionTest` の `K4` (無ければ P5-a で代わりに確かめる) |
| `DESKNETS_LIVE_TRACE` | `1` で、失敗したテストの出力に応答の本文の先頭を出す (調べるとき用) | (流すときに設定) | |

アクセスキー・パスワードのファイル名は前任者と同じです。`DeskNetsTestUrl.dpapi`・`DeskNetsTestLoginId.dpapi` はこの文書で足したもので、前任者は URL とログイン ID を Git の管理外の手順書に書いていました。

### 担当者が自分の PowerShell で行う (ファイルを作る)

Claude Code の外の PowerShell の窓で、リポジトリのルートから実行します (入力は画面に出ません)。ファイルごとに 1 行、要るものだけ実行します。

```powershell
New-Item -ItemType Directory -Force .vs | Out-Null
Read-Host -AsSecureString '接続先の URL (dneo.cgi)' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestUrl.dpapi
Read-Host -AsSecureString '専用ユーザーのアクセスキー' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestAccessKey.dpapi
Read-Host -AsSecureString '専用ユーザーのログイン ID' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestLoginId.dpapi
Read-Host -AsSecureString '専用ユーザーのパスワード' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestPassword.dpapi
Read-Host -AsSecureString '閲覧だけのユーザーのアクセスキー' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestAccessKey.ReadOnly.dpapi
Read-Host -AsSecureString '削除不可のユーザーのアクセスキー' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestAccessKey.NoDelete.dpapi
Read-Host -AsSecureString '部品の権限のユーザーのアクセスキー' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestAccessKey.FieldPerm.dpapi
Read-Host -AsSecureString '権限なしのユーザーのアクセスキー' | ConvertFrom-SecureString | Set-Content .vs/DeskNetsTestAccessKey.NoApp.dpapi
```

Claude Code の PowerShell は対話の入力を受け付けないので、このコマンドは Claude Code では実行しません。

### Claude Code が守ること

- 値を聞かない・会話に貼らせない。担当者が貼ってしまったら、そのキーを無効にして発行し直すよう伝える
- `.vs/*.dpapi` を Read・`Get-Content` で開かない。確かめるのは `Test-Path` (あるかどうか) だけ
- 環境変数の値を出すコマンド (`Get-ChildItem Env:`・`$env:DESKNETS_TEST_ACCESS_KEY` を出力する・`dir env:` など) を実行しない
- 接続文字列・URL・キーをリポジトリのファイル (設定・テスト・文書) に書かない。`Source/Example/Design/designer.settings.Development.json` は Git の管理外ですが、テストには要らないので作らない

## 6. テストの流し方と期待する結果

Claude Code の PowerShell は呼び出しごとに環境変数が消えるので、**読み込み・テスト・片付けを 1 回の呼び出しで**行います。値は画面に出しません。リポジトリのルートから:

```powershell
function Read-Dpapi($path) { $s = (Get-Content -Raw $path).Trim() | ConvertTo-SecureString; [System.Net.NetworkCredential]::new('', $s).Password }
function Set-EnvFromDpapi($name, $file) { if (Test-Path ".vs/$file.dpapi") { Set-Item "Env:$name" (Read-Dpapi ".vs/$file.dpapi") } }
Set-EnvFromDpapi DESKNETS_TEST_URL DeskNetsTestUrl
Set-EnvFromDpapi DESKNETS_TEST_ACCESS_KEY DeskNetsTestAccessKey
Set-EnvFromDpapi DESKNETS_TEST_LOGIN_ID DeskNetsTestLoginId
Set-EnvFromDpapi DESKNETS_TEST_PASSWORD DeskNetsTestPassword
Set-EnvFromDpapi DESKNETS_TEST_ACCESS_KEY_READONLY DeskNetsTestAccessKey.ReadOnly
Set-EnvFromDpapi DESKNETS_TEST_ACCESS_KEY_NODELETE DeskNetsTestAccessKey.NoDelete
Set-EnvFromDpapi DESKNETS_TEST_ACCESS_KEY_FIELDPERM DeskNetsTestAccessKey.FieldPerm
Set-EnvFromDpapi DESKNETS_TEST_ACCESS_KEY_NOAPP DeskNetsTestAccessKey.NoApp
$env:DESKNETS_RUN_LIVE = '1'
try {
  dotnet test Source/Codeer.LowCode.Blazor.Connectors.DeskNets.Test -m:1 --filter 'TestCategory=DeskNetsLive'
} finally {
  Get-ChildItem Env:DESKNETS_* | ForEach-Object { Remove-Item "Env:$($_.Name)" }
}
```

- 1 つのクラスだけ流すときは `--filter` を `TestCategory=DeskNetsLive&FullyQualifiedName~Live.LiveTypesTest` のようにする (`LiveTest` は `FullyQualifiedName~DeskNets.Test.LiveTest.`)
- `.DesignerTest` は VS の MSBuild でビルドしてから `dotnet test <dll> --no-build --filter TestCategory=DeskNetsLive`、`.SeleniumTest` はビルドしてから `dotnet test Source/Codeer.LowCode.Blazor.Connectors.DeskNets.SeleniumTest --no-build --filter TestCategory=DeskNetsLive` (ビルドのコマンドは CLAUDE.md の「ビルド・テスト」)。上のブロックの `dotnet test` の行を差し替えて使う
- 所要時間は測っていません。`LiveFilterTest` の初回 (1,200 行を作る)・`R4` (429 から戻るのを待つ)・GUI とブラウザのテストは長くなるので、タイムアウトを長くするかバックグラウンドで流す
- テストの出力には、URL・アクセスキー・パスワードを出さない作りです (送った要求は CGI 名・操作・HTTP の状態だけ。サーバーの出力は伏せてから出す)

期待する結果:

| テスト | 件数 |
|---|---:|
| `.Test` の `DeskNetsLive` | 59 件成功 (前任者の環境で 2026-12-07) |
| `.DesignerTest` の `DeskNetsLive` | 1 件成功 |
| `.SeleniumTest` の `DeskNetsLive` | 3 件成功 |

実物がコネクターの仕様 (CLAUDE.md) と違ったら、テストを環境に合わせて書き換えずに、操作・HTTP の状態・errorno・errormessage・実測値を担当者に報告します ([DeskNets-Live-Test-Extended.md](DeskNets-Live-Test-Extended.md) の「0. 前提と守ること」)。

### 流した後に環境に残るもの・片付け方

| 残るもの | 扱い |
|---|---|
| AllParts の `CLB-BULK-0001`〜`1200` | 残す (次回も使う。消すと次回の `LiveFilterTest` が作り直す) |
| `CLB-RUN-<GUID>` の一時行 | 残らないはず。LiveCases は `LiveTest` の最後のテストと `LiveCaseTest` の最後のテストが「残っていない」ことを確かめる。ほかのアプリは、出力に「後始末に失敗」「後始末の削除に失敗」が出ていたら、担当者が画面で試験コード `CLB-RUN-` で探して消す |
| 一時行の添付ファイル | 行と一緒に消える |
| ログインのテストで発行したアクセスキー | テストの中でログアウトして捨てる |
| 基準行 | 書かない。値が変わっていたら次回のテストが失敗する (`LiveCaseTest` は最初に確かめる) |

環境ごと片付けるときは、担当者がアクセスキーを無効にし、ユーザーとアプリを消し、`.vs/*.dpapi` を消します。

## 7. つまずく所

- **ロックアウト**: `L2` は誤ったパスワードを 1 回送ります (同じ実行の `L5` が正しいログインをする)。ロックまでの回数の設定は確かめていないので、`LiveLoginTest` を続けて何度も流しません。ロックされたら担当者に管理画面で解除してもらいます
- **要求数の上限 (HTTP 429)**: desknet's NEO は API を 1 つずつ順に処理し、待ちが 10 件を超えると約 10 秒 HTTP 429 を返します。`R4` はわざと 15 本同時に送ります。テストを 2 つ同時に流さない (Claude Code が別の実物のテストを並べて起動しない)
- **本文なしの HTTP 403**: アクセスキーの誤り・ログアウトしたキー・期限切れのキーは本文なしの 403 で返ります (コネクターの `Kind` = Authentication)。全部のテストが 403 なら、キーの有効期間・アクセスキーの使用の許可・ファイルに入れた値を担当者に確かめてもらう
- **権限不足の見え方**: 権限の無い操作 (閲覧だけのユーザーの作成など・権限の無いアプリの `get_app`) は HTTP 200・`status` = ng・errorno -10008 で返り、コネクターは Authentication にします。認証の失敗と見分けるには出力の errorno を見る。部品の権限で参照できない部品は値が null で返り、その部品で絞ると 1 行も当たりません
- **アプリの定義が取れない**: `get_app` の失敗には「V9.6 以降が必要」の案内が付きます (権限のエラー -10008 には付きません)。版が古ければ環境を替える
- **ID のずれ**: アプリ ID・データ ID・ユーザー ID・組織 ID はテストに決め打ちです (手順 11)。基準行を消して登録し直すとデータ ID が変わります
- **部品の集まりのずれ**: `T1` (AllParts) と `A1` (識別子のアプリ) は部品の集まりがちょうど「3.」の表になることを確かめます。部品を足す・名前を変えると失敗します。識別子のアプリでは、識別子を付けた部品が増えても失敗します
- **プルダウンの `D`**: 選択肢に無い値は普通には入りません (書くと E8000100)。手順 8 の方法で入れます
- **リッチテキスト**: 書式を付けると値が `テスト装飾` と一致しなくなる可能性があります (確かめていません)。文字だけを入れます
- **クラウド版の部品数の上限**: 一覧 (`list_data`) で読める部品は 50 個まで (版 `revision` も数える。超えると errorno -8000809)。`R1`・`R5` はこれを前提にしています
- **ユーザー数の上限**: お試しの環境ではユーザーを作り切れないことがあります。P5-d は無くても `K4` は通ります
- **後始末できない一時行**: `K2`・`K3` は権限の違うユーザーが作った一時行を、専用ユーザーの接続で消します。専用ユーザーが他人の行を消せない設定だと、出力に「後始末の削除に失敗」と出るだけでテストは成功し、行が残ります。担当者に画面で消してもらう
- **基準行を専用ユーザーで登録しない**: 前任者の環境では、基準行を別の人が登録し、専用ユーザーからは基準行を書き換え・削除できない状態にしていました
- **GUI とブラウザのテスト**: CLB のライセンスを登録したマシンでないと起動で止まります。デザイナのテストは流している間マウス・キーボードに触りません

## 8. 守ること

- **公開リポジトリです。** 実在の接続先 (ホスト名・URL)・組織名・利用者 (ログイン ID・氏名)・アクセスキー・パスワード・レコードの中身を、コード・文書・コミット・テストの出力・ログに入れません。例は `example.com` と `<...>` の伏せ字にします。アプリ ID・データ ID・部品名・テスト用のユーザーの表示名 (`CLBコネクターテスト`) は書いてよい
- コミットの前に `git diff` で、ホスト名・キー・ログイン ID が入っていないことを確かめます
- **業務のデータのある環境を使いません。** テストが書いてよいのは `CLB-RUN-<GUID>` の一時行と `CLB-BULK-*` だけです
- 前任者の手元にあった手順書 `Docs/DeskNets-Live-Test.md` は Git の管理外 (実在の接続先を含む) です。この文書があれば要りません。もし受け取っても、中身をリポジトリの文書に写しません
- 実物で確かめたことは CLAUDE.md の「未検証・未実装」、利用者向けには `Docs/DeskNets.md` の「実物の desknet's NEO で確かめていないこと」に反映します。確かめていないことを「確認済み」と書きません
