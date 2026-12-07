# 引き継ぎ

Codeer.LowCode.Blazor.Connectors.DeskNets の作業を引き継ぐ人が、最初に読む文書です (2026-12-07 時点)。

## これは何か

Codeer.LowCode.Blazor (CLB) のモジュールを、desknet's NEO の AppSuite のアプリに結び付けるコネクターです。
desknet's NEO をデータソースの 1 つとして登録すると、一覧・検索・詳細・保存・集計が AppSuite API での読み書きになります。

| パッケージ | 内容 |
|---|---|
| `Codeer.LowCode.Blazor.Connectors.DeskNets.Server` | コネクター本体 (本体の `IDataSourceConnector` の実装)・添付のダウンロード・desknet's NEO のアカウントの確認 |
| `Codeer.LowCode.Blazor.Connectors.DeskNets` | 画面の添付ファイルのフィールド |
| `Codeer.LowCode.Blazor.Connectors.DeskNets.Designer` | デザイナへの組み込み (メニュー「Tools > desknet's NEO のメタ情報を更新」・デザインチェック・AI 用の仕様) |

作りは先行のコネクター (Kintone 版・Pleasanter 版・NetSuite 版) と同じ構成です。

## いまの状態

**0.1.0 を nuget.org に公開済みで、実物の desknet's NEO (V9.7・クラウド版) を相手にしたテストも通っています。**

| 項目 | 状態 |
|---|---|
| 3 つのパッケージ | 0.1.0 を公開済み (2026-12-07)。依存は本体 `Codeer.LowCode.Blazor` 1.3.76・`Codeer.LowCode.Blazor.Designer` 1.3.76 |
| オフラインのテスト (`.Test`) | 332 件成功。相手は HTTP の偽物と、手元で動くモック (`DeskNets.Mock`) |
| ブラウザのテスト (`.SeleniumTest`・モック相手) | 15 件成功 |
| デザイナの GUI テスト (`.DesignerTest`) | 12 件成功 |
| 実物を相手にしたテスト (カテゴリ `DeskNetsLive`) | 59 件成功 |

件数は 2026-12-07 の実行のものです。

実物で確かめたことと、まだ確かめていないこと (実際の Basic 認証の Web サーバー・Windows 版など) は [CLAUDE.md](../CLAUDE.md) の「未検証・未実装」にあります。

## 準備

- Visual Studio (.NET デスクトップ開発。`.Designer`・`.DesignerTest`・Example のデザイナが WPF のため)
- .NET 8 SDK と .NET 10 SDK (Example の Web アプリとブラウザのテストが .NET 10)
- ブラウザのテストには Chrome
- デザイナの GUI テスト・ブラウザのテスト・Example は、CLB のライセンスを登録したマシンで動かします
- 参照するパッケージは全部 nuget.org から取れます (リポジトリに NuGet.config はありません。clone してそのままビルドできます)

### 手元に置くリポジトリ

| リポジトリ | 要るとき |
|---|---|
| このリポジトリ | いつも。ビルドとテストはこれだけでできます (ほかのリポジトリのコードは参照していません) |
| Kintone 版 https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Kintone | 構成の手本 (モック・ハーネス・Example・Designer の結線・添付のフィールド・定義のファイル) |
| Pleasanter 版 https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.Pleasanter | 読み出しの組み立て (正確に写せる条件だけサーバーに任せ、残りはメモリ) の元 |
| NetSuite 版 https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Connectors.NetSuite | 本体のコネクターの口への載せ方の手本 |
| マニュアル https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Manual | 本体がコネクターに渡すものの約束が [データソースのコネクターを作る](https://github.com/Codeer-Software/Codeer.LowCode.Blazor.Manual/blob/main/JP/user_code/data_source_connector.md) にあります (Web で読めます) |
| CLB の本体 `Codeer.LowCode.Blazor` (社内のリポジトリ。公開していません) | 無くても作業できます。マニュアルに無い細かい所を確かめたいときだけ |

手本のリポジトリは、比べたいときに読むだけです。このリポジトリのビルドには要りません。

### ビルドとテスト

Visual Studio なら `Source/Codeer.LowCode.Blazor.Connectors.DeskNets.slnx` を開いて、ビルドとテスト エクスプローラーでの実行ができます。

コマンドならオフラインのテストは次のとおりです (実物の環境は要りません)。

```bash
cd Source
MSBUILDDISABLENODEREUSE=1 dotnet test Codeer.LowCode.Blazor.Connectors.DeskNets.Test -m:1
```

デザイナの GUI テストとブラウザのテストの手順、WPF のプロジェクトのビルド (VS の MSBuild) は [CLAUDE.md](../CLAUDE.md) の「ビルド・テスト」にあります。
GUI テストは実際にデザイナの画面が立ち上がるので、流している間はマウス・キーボードに触りません。

モックと Example を手で動かす手順は [DeskNetsMock.md](DeskNetsMock.md) と [Example.md](Example.md) です。

### 実物を相手にしたテストの接続情報

実物を相手にしたテストは、環境変数 `DESKNETS_RUN_LIVE=1` のときだけつなぎます (無ければ飛ばします)。接続先とキーは環境変数で渡し、リポジトリには置きません。

| 環境変数 | 内容 |
|---|---|
| `DESKNETS_TEST_URL` | テスト環境の `dneo.cgi` の URL |
| `DESKNETS_TEST_ACCESS_KEY` | 専用ユーザーのアクセスキー |
| `DESKNETS_TEST_LOGIN_ID` / `DESKNETS_TEST_PASSWORD` | 専用ユーザーのログイン ID とパスワード (ログインのテスト) |
| `DESKNETS_TEST_ACCESS_KEY_READONLY` / `_NODELETE` / `_FIELDPERM` / `_NOAPP` | 権限の違うユーザーのアクセスキー (権限のテスト。`_NOAPP` は無くても動きます) |
| `DESKNETS_LIVE_TRACE` | `1` で、失敗したテストの出力に応答の本文の先頭を出します (調べるとき用) |

- 値はリポジトリの外に置きます。前任者は `.vs/` (Git の管理外) に Windows の DPAPI で暗号化したファイルを置き、実行の前に環境変数へ読み込んでいました ([DeskNets-Live-Test-Extended.md](DeskNets-Live-Test-Extended.md) の「4. 実行と完了条件」)。DPAPI のファイルは作った Windows の利用者でしか開けないので、引き継ぐ人は自分で作り直します
- テスト環境の手順書 `Docs/DeskNets-Live-Test.md` は接続先の URL を含むので Git に入れていません。テスト環境の URL・アカウント・キーと一緒に、前任者から受け取ってください
- テスト環境に用意したアプリと基準行 (アプリ ID・部品・基準の値) は [DeskNets-Live-Test-Extended.md](DeskNets-Live-Test-Extended.md) の「準備した値」にあります

## 読む順

1. この文書
2. [README.md](../README.md) と [DeskNets.md](DeskNets.md) — 利用者から見た使い方と制限
3. [CLAUDE.md](../CLAUDE.md) — 設計の全部 (なぜそうしたか・決めてあること・実物で確かめたこと・知っている制限)。Claude Code 用ですが、人が読む設計書でもあります
4. [TODO.md](TODO.md) — 残っている作業
5. [DeskNetsMock.md](DeskNetsMock.md)・[Example.md](Example.md) — モックとサンプルのアプリ
6. [DeskNets-Live-Test-Extended.md](DeskNets-Live-Test-Extended.md) — 実物を相手にしたテストの準備と項目

`DeskNets-API-Inventory.md`・`DeskNets-AppSuite-Connector.md` は、作り始める前の外部の調査資料です。提案であって決定ではありません (食い違う所は CLAUDE.md が正。採らなかった点は CLAUDE.md の「決めてあること」)。

## 知っておくこと

### 検索は、正確に写せる条件だけ AppSuite に任せる

AppSuite の絞り込み条件は「部品 1 つ・演算子 1 つ」の AND だけです。正確に写せる条件だけを送り、写せない条件 (または・複数の列の並びなど) があれば広めに読んでメモリで評価します。
メモリで評価するときは条件に合う行を全部読むので、`MaxRows` (既定 10000) を超えるとエラーになります。条件を落として続けることはしません。

### 公開の仕様に無いことは、実物で確かめてから決める

版の不一致・無いレコードのエラー番号などは公開の仕様に書かれていません。推測で決め打ちせず、実物で確かめた範囲だけを CLAUDE.md に「確かめたこと」として書いています。
権限の無い操作の errorno -10008 だけを認証のエラーに当てているのも、実物で確かめたためです。

### 実物のテスト環境に書いてよい行は決まっている

書いてよいのは、テストが作る `CLB-RUN-<GUID>` の一時行と、P2 のアプリに置いてある `CLB-BULK-0001`〜`1200` だけです。基準行は読むだけです。
ログインのテストは誤ったパスワードを 1 回送ります (同じ実行の中で正しいログインもします)。ロックまでの回数の設定は確かめていないので、続けて何度も流さないでください。

### 保存はトランザクションに入らない

desknet's NEO への保存はレコードごとに確定します。途中で失敗した保存の書き込み済みの行は、本体が結果の `UnrevertedRecords` に載せます。

## 次にやること

くわしくは [TODO.md](TODO.md)。

1. **README と DeskNets.md の冒頭の注記を直す**。「実物での動作確認がまだ済んでいない」と書いたままで、2026-12-07 の実機での確認と合っていません (README はパッケージにも入るので、次の版で直ります)
2. **残りを実物で確かめる**。実際の Basic 認証の Web サーバー・Windows 版 (`.exe`)・アプリに権限の無いユーザー・添付のダウンロードの失敗の形
3. 未実装の機能 (アプリを選ぶ画面・ユーザー / 組織の候補・Webhook など) は、使う人からの要望を見て選びます

次の版を出す手順は [CLAUDE.md](../CLAUDE.md) の「リリース (NuGet)」にあります。

## 守ること

- **公開リポジトリです。** 接続先のホスト名・ログイン ID・パスワード・アクセスキーの実物を、コード・テスト・文書・コミットに入れません (例は `example.com` と架空のキー)。
  テストの出力にもキー・URL を出しません。コミットの前に差分を確かめます
- 実物で確かめていないことを「確認済み」と書かない。公開の仕様に無い識別子・エラー番号を推測で決め打ちしない
- CLB の本体はそのリポジトリで変えます (このリポジトリの都合で直接は変えません)。本体の口で足りないことは回り込まずに「未対応」にして、本体の担当に相談します
- Controller・DI の登録の要求など、ホストに置くべきものをライブラリに持ち込まない
- 文書は日本語。会社名の表記は Codeer

## Claude Code で作業するとき

このリポジトリのフォルダで Claude Code を開けば、[CLAUDE.md](../CLAUDE.md) が自動で読み込まれ、設計・ビルドの手順・守ることが伝わります。準備は要りません。

- 最初の依頼は「`Docs/Handover.md` と `Docs/TODO.md` を読んで、現在地を教えて」で通じます
- 設計を変えた・実物で何かが分かったときは、CLAUDE.md も一緒に直させてください (次に開いたときの前提になります)
- 実物を相手にしたテストを流させるときは、環境変数を自分で設定してから頼みます (キーを会話に貼らない)
- 個人の設定 (`.claude/settings.local.json`・`CLAUDE.local.md`) は Git に入りません。チームで共有したい設定ができたら `.claude/settings.json` に置いてコミットします
