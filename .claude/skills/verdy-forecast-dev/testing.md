# テストの書き方とコマンド

## テストの種類と置き場所

| 種類 | 置き場所 | ツール | 何を確かめるか |
|---|---|---|---|
| ドメインの単体テスト | `tests/VerdyForecast.Domain.Tests` | xUnit v3、Shouldly | ルールと計算（予想のロック、MVP、Elo、ポアソン、評価指標、キックオフ時点のデータだけを使う仕組み） |
| ユースケースの単体テスト | `tests/VerdyForecast.Application.Tests` | xUnit v3、Shouldly、手書きのフェイク（`Fakes/`。モックのライブラリは使わない） | ユースケースの流れ、入力の検証、ポートの呼び出し（変更のあとに1回だけ保存したこと、失敗したら何も保存しないこと、監査ログ） |
| 依存ルールのテスト | `tests/VerdyForecast.ArchitectureTests` | ArchUnitNET | 層の依存の向き（例: Domain が ほかの層を参照していない）。あわせて、ポートのきまり（interface で、非同期で、最後に CancellationToken）、エラーの Code（層をまたいで重ならない。名前が Errors で終わるクラスでだけ作る）、キューのメッセージの項目（ID、種類、日時だけ）、監査ログの項目（日時、対象、試合の ID、変更の種類、変わった項目だけ。値やメモの本文を入れられない） |
| インフラの結合テスト | `tests/VerdyForecast.Infrastructure.IntegrationTests` | Testcontainers（SQL Server、Azurite） | EF Core のマッピングとマイグレーション、Blob、キュー |
| API の結合テスト | `tests/VerdyForecast.Api.IntegrationTests` | WebApplicationFactory | 認証（401）、CSRF 用ヘッダー、ロック後の拒否、セキュリティヘッダー、ProblemDetails、レート制限 |
| Functions の結合テスト | `tests/VerdyForecast.Functions.IntegrationTests` | Testcontainers（Azurite） | 同じメッセージの二重処理がないこと、リトライ、ポイズンキュー |
| 画面の部品のテスト | `src/web` の中（`*.test.tsx`） | Vitest、React Testing Library、MSW | 表示、入力、API エラー時の表示 |
| E2E テスト | `tests/e2e` | Playwright（TypeScript） | 主な画面の流れ（予想の入力、試合後のレビューの入力、答え合わせ） |
| ミューテーションテスト | Domain が対象 | Stryker.NET | テストがバグを見つけられるか（評価手順書で使う） |

ツールのバージョンは、導入するときに最新の安定版を確認して、`Directory.Packages.props` と `package.json` で固定する。アサーションには FluentAssertions を使わない（v8 から商用ライセンスになったため）。

## .NET 10 のテスト実行方式

- .NET 10 SDK の `dotnet test` は、Microsoft.Testing.Platform（MTP）のモードで動かす。リポジトリ直下の `global.json` に次を書く。

```json
{
  "sdk": {
    "version": "10.0.100",
    "rollForward": "latestFeature"
  },
  "test": {
    "runner": "Microsoft.Testing.Platform"
  }
}
```

- `sdk.version` は、インストールした .NET 10 SDK に合わせて調整する。
- xUnit v3 は 4.0 から、既定で MTP v2 を使う。
- カバレッジは MTP 用の Coverlet（`coverlet.MTP`、MIT）で取る。従来の `coverlet.collector`（VSTest 用）は MTP では使えない。`Microsoft.Testing.Extensions.CodeCoverage` は Microsoft 独自のライセンスなので使わない（Phase 2 の完了確認で決定）。
- ミューテーションテストの Stryker.NET は、リポジトリ専用のツール（リポジトリ直下の `dotnet-tools.json` でバージョンを固定）。設定は `tests/VerdyForecast.Domain.Tests/stryker-config.json`（対象は Domain、MTP のランナー、並列数1、80% を下回ると失敗）。時間がかかり、CI の無料枠の分数を使うので、CI では動かさない。
- MTP 用のランナーはプレビュー版で、同じコードとテストでも、実行するたびに判定が変わることがある（Phase 2 の完了確認では、並列数8で 93.50%〜95.74% にぶれた。くわしくは `docs/evaluation-records/2026-11-28-phase2.md`）。並列数1のほうが安定したので、設定で1にしている。生き残った書き換えは、Stryker の判定だけで決めずに、その書き換えを手でソースに入れて `dotnet test` を動かし、本当にテストで見つけられないかを確かめてから扱いを決める（終わったら元に戻して、`git status` で src に変更が残っていないことを確かめる。写しのファイルで上書きして戻すと、更新日時が古いままになり、次のビルドで書き換えたときの DLL がそのまま使われることがあるので、戻したあとはファイルの更新日時を新しくするか、`dotnet build --no-incremental` でビルドし直してからテストを動かす。3-2a で確認）。静的な値（`static readonly` のエラーの Code と Message など）は、ランナーがテストのプロセスを使い回すため、最初に使ったときの状態のまま固まり、書き換えが正しく反映されない。並列数1でも、対象を絞っても、「検出」も「生き残り」も1件ずつの証拠にしない（Phase 3 の完了確認で、Message の書き換えまで、Code だけを見るテストの「検出」になっているのを確認）。必ず見つけるテスト（エラーの Code と Message は `DomainErrorCatalogTests`、`Baselines.Uniform` は `BaselinesTests`、ほかはその型のテスト）があることを確かめ、手でも確かめる（エラーは、全部の Code、全部の Message をそれぞれまとめて空にして、そのテストが落ちることを見る。ほかは1件ずつソースに入れる）。スコアは、静的な値を除いた値と、静的な値の件数も記録する。

## よく使うコマンド

```powershell
# ビルド（警告はエラー扱い）
dotnet build

# .NET のテストを全部
dotnet test

# プロジェクトを指定する
dotnet test --project tests/VerdyForecast.Domain.Tests

# カバレッジを取る（Domain。cobertura 形式。結果は --results-directory に出る）
dotnet test --project tests/VerdyForecast.Domain.Tests --coverlet --coverlet-output-format cobertura --coverlet-include "[VerdyForecast.Domain]*"

# カバレッジを取る（Application）
dotnet test --project tests/VerdyForecast.Application.Tests --coverlet --coverlet-output-format cobertura --coverlet-include "[VerdyForecast.Application]*"

# マイグレーションを足す（Infrastructure。DB にはつながない。名前は内容が分かるものにする）
dotnet tool run dotnet-ef migrations add <名前> --project src/VerdyForecast.Infrastructure --startup-project src/VerdyForecast.Infrastructure --output-dir Persistence/Migrations

# モデルの変更に、マイグレーションの足し忘れがないか
dotnet tool run dotnet-ef migrations has-pending-model-changes --project src/VerdyForecast.Infrastructure --startup-project src/VerdyForecast.Infrastructure

# ミューテーションテスト（Domain。MTP 用のランナーはプレビュー機能。設定は stryker-config.json）
dotnet tool restore
cd tests/VerdyForecast.Domain.Tests
dotnet tool run dotnet-stryker

# 画面のテスト
cd src/web
npm run test

# E2E（Testing 環境のアプリを起動してから）
cd tests/e2e
npx playwright test
```

コマンドのオプションは、ツールのバージョンで変わることがある。エラーになったら `--help` で確認する。

## テストを書くときのルール

- 時刻は `TimeProvider` を受け取り、テストでは `FakeTimeProvider` を使う。キックオフの1秒前、ちょうど、1秒後を必ず試す。
- テストデータは、作り物だけにする。API から取った本物のデータや、自分のメモをテストに入れない（公開リポジトリのため）。
- テストから Azure のサービスや外部の API に接続しない。外部 API の応答は、作り物の JSON で再現する。
- ランダムな値を使う計算は、シードを固定する。
- 1つのテストでは1つのことを確かめる。名前は「何を・どんな条件で・どうなるか」が分かるようにする（例: `Submit_AfterKickoff_IsRejected`）。
- 書き込みのユースケースの、入力の中の null（一覧、入れ子の入力、一覧の要素）は `input.invalid` になることを、ほかの失敗より先に返すこと（試合やタグを入れていない準備でも、見つからないのエラーにならない）と一緒に確かめる。値の上限は、ちょうどと1つ上の両方を確かめ、テストには決めた数をそのまま書く（定数を使うと、定数の値を変えたときに気づけないため。3-3）。
- プログラムの誤り（null や定義されていない列挙値を渡すなど）で出す例外は、型と `ParamName`（どの引数か）を確かめる。メッセージの文言はテストで固定しない（開発者向けで、ログにしか出ないため。API の応答にも入れない）。ミューテーションテストで文言の書き換えが生き残っても、テストは足さずに記録に理由を書く。画面や API に出す文言は `DomainError` の Message で、こちらは形を確かめている（Domain は `DomainErrorCatalogTests`、すべての層は ArchitectureTests の `ErrorCodeTests`）。
- Testcontainers を使うテストは、Docker Desktop が起動している必要がある。Docker Desktop は自分が起動する（Claude Code は起動せず、止まっていたら伝えて待つ）。止まっていると `dotnet test` は失敗する（黙って飛ばさない）。Apple シリコンの Mac では、SQL Server のイメージ（x86-64 用だけ）を Docker Desktop の Rosetta で動かす（設定は作業指示書の付録 A）。新しい PC の最初の実行の前には、`SqlServerContainer.Image` のイメージを `docker pull --platform linux/amd64` で、`AzuriteStorage.Image` のイメージ（arm64 もある。4-2a）を `docker pull` で取っておく（起動の待ちの上限の5分に、イメージの取得の時間も入るため。2026-12 の時点で SQL Server は約480MB）。CI では Microsoft がホストする Linux のエージェントで動かし、後片付けのコンテナ（Ryuk）は使わない（`TESTCONTAINERS_RYUK_DISABLED`）。
- Infrastructure の結合テスト（4-1a）: SQL Server のコンテナは、テストの実行ごとに1つ（`TestSupport/SqlServerContainer`。イメージは CU のタグで固定し、いちばん新しい CU の中の、いちばん新しい GDR のタグを使う（GDR がなければ CU のタグ）。評価手順書の月1回の確認で上げる。消えたときは、下の「SQL Server のイメージのタグ」）。SA のパスワードは実行のたびに乱数で作り、コードに書かない。接続文字列をテストの出力やログに出さない。DB はテストクラスごとに新しい名前で作り（同じ名前で作り直すと、HiLo で取った番号と重なる）、テストは1つずつ順に動かす（DB の作成とマイグレーションを同時に走らせない）。同じクラスのテストは同じ DB を使うので、テストごとに別の取得元の名前を使い、ID の値そのものや全件の数を期待値にしない。ポートは、本番と同じ DI の登録（`AddVerdyForecastSql`）から、スコープの確かめつきで取り出す。DB の制約は、Domain を通すと作れない行を、テストのコードから SQL で直接入れて確かめる（生の SQL を禁じる依存ルールのテストは、Infrastructure だけが対象で、テストのプロジェクトは対象外。`TestSupport/RawSql`）。
- Infrastructure の結合テスト（4-1b）: クラスで共有する DB には、D9 の16行と、一意の決まり（在籍中の背番号、タグの種類と名前）がある。タグの名前はテストごとに変え（`TestData.NewTagName`）、在籍中の選手の背番号は、クラスの中で重ならない番号を使う（`TestDatabase.NextShirtNumber`）。レビューのテスト（4-1b-2）の選手は、在籍中でない選手で作る（背番号が重なっても断られないため）。D9 は ID 1〜16 の行だけを比べ、表の全件の数や、名簿とタグの数を期待値にしない（監査ログの行のように、同じテストの前と後の差で確かめるのはよい）。同時の書き込みのテストは、2つのスコープで読んでから順に保存し、rowversion がないと通らない順番にする（「消す → 変える」の順は、rowversion がなくても0行の更新で失敗するので、確かめにならない）。503 のテストは、回数と待ちを小さくした実行戦略、本物の DB の RAISERROR（重大度の境目の19と20。重大度19以上と WITH LOG は sysadmin（か ALTER TRACE の権限）が要り、テストのコンテナは sa でつなぐ）、閉じたローカルのポートと、接続を受けるだけで応答しないローカルの TcpListener（どちらも Connect Timeout を短くする。応答しない相手が -2 になることは、Windows と Linux の両方で確かめた）で行う。503 にしない SqlException（DbUpdateException に包んだ待ち時間切れ、取り消し、重大度19）も、本物を作って渡す（`RawSql` の `TimedOutAsync`、`CanceledAsync`、`RaisedErrorAsync`。作るときに番号と重大度も確かめる）。本番の設定（8回、待ちの合計で約2分）でやり直しを使い切らせるテストは作らない（1件で数分かかるため）。Docker のコンテナは止めない（ほかのテストクラスが使っているため。コンテナを止める試験は、評価手順の10章で 5-4 のあと）。
- Infrastructure の結合テスト（4-1b-2）: レビューの同時の保存の 409 は、ぶつかる制約ごとに、2つのスコープがどちらも相手の保存の前にレビューを読み、先の保存のあとに、あとの保存の目当ての1文だけが失敗するように準備して、エラー番号も確かめる（ほかの文が先に失敗すると、別の違反の 409 を確かめてしまう）。外部キーの違反は、INSERT の側（先に消して、あとで足す）と DELETE の側（先に足して、あとで消す）の両方を確かめる。409 にする制約の名前は SQL Server のエラーの文から取り出すので、文のひな形（sys.messages の us_english と日本語）をテストで固定する（`UnitOfWorkTests`。イメージを上げて文が変わったら落ちる）。子の表の行があるかは `RawSql.CountAsync` で数え、保存し直しで SQL が出ないことは、ユースケースのあとに DbContext の SaveChanges の戻り値（0）で確かめる。
- Infrastructure の結合テスト（4-1c）: DB のすべての試合とバージョンを読むユースケース（予想、レーティング、答え合わせ、取り込み、試合後の処理）を本物の DB で動かすテストは、1つのクラスに1つのテストにする（同じクラスのほかのテストのデータが混ざるため）。ModelVersions の行はトリガーで消せないので、テストごとに新しい名前（`ModelData.NewVersionName`）で入れる。double はビットまで同じかで比べ（`ShouldBeBitIdentical`。-0.0 と 0.0 も区別する）、日時は時差まで比べる（`ShouldBeExactly`）。対になる列（作った日時と材料の時点、ホームとアウェイ、予想スコアの一致の2列など）は違う値にする（入れ替わりを見つけるため）。モデルのテストの準備は `TestSupport/ModelData`（4-7 のひな形と同じ列のバージョンの INSERT、2つのシーズンの試合、予想）、ユースケースは `TestSupport/ModelUseCases`（本番と同じ DI の登録から作り、保存の回数を数える。最初の保存の直前に、別のスコープの処理を動かせる）、取得元は `TestSupport/StubMatchResultSource`（呼ばれないはずのテストでは、呼ばれたら失敗にする）。ユースケースのあとに、保存していない変更が残っていないことを、DbContext の SaveChanges の戻り値（0）で確かめる。テストの順番は決まっていない（xUnit v3。手元とリポジトリの写しで順番が違った）ので、クラスで共有する DB に、ほかのテストが入れる値と = で比べて同じになる値（末尾の空白だけが違う文字列など）を、別のテストで入れない（先に入っていると、CHECK より先に主キーの違反になる。4-1c の書き換えの確認の、書き換えなしの実行で見つかった）。同じスコープで2回置き換えるテストは、1回目に、DB にないキーの行も足す（DB にある行を変えるだけだと、変更の追跡の中から消す実装と、DB から読んだ行を消す実装を区別できない）。同時の2回の処理のテストは、書き込む表が違う段階ごとに作る（EF Core は、つながりのない表の文を表の名前の順に送るので、最初にぶつかる制約が、段階と足す行で変わる。ResultImported は処理済みの記録の主キーで 409、新しい答え合わせの行を足す RatingsRecalculated は答え合わせの結果の主キーで 500。MatchFinished の段階（取り込みの表に書く）の同時の2回の処理は、本物の DB ではまだ動かしていない）。この2つの決まり（2回の置き換えと、段階ごとの同時の処理）と、RatingsRecalculated のテストは、4-1c のコードのレビューで足した。
- Infrastructure の結合テスト（4-2a）: Blob は Azurite のコンテナ（`TestSupport/AzuriteStorage`。テストの実行ごとに1つ。イメージは版で固定し、評価手順書の月1回の確認で上げる。中身はメモリーに置き、`--disableTelemetry` で使い方のデータを送らない）。`raw` コンテナはテストの全部のクラスで共有するので、取得元の名前をテストごとに変え（`TestData.NewSource`）、Blob はその名前で始まるものだけを見る。原本は、読み戻したバイトで比べ（文字に直して比べない）、UTF-8 でないバイトの原本も試す（4-2a の手での書き換えで、受け取ったバイトを UTF-8 に直して書く書き換えが、正しい UTF-8 の原本だけでは生き残るため）。上書きしなかったことは、Blob の ETag が変わらないことで確かめる。Blob に書いた直後の取り消しは、テストだけの Blob のクライアント（Azure SDK のモック用のコンストラクターで作り、書き込みを本物に渡したあとに取り消す）で起こす。断る入力のテストは、記録の数の前と後の差と、その取得元の名前で始まる Blob が空のことの両方を確かめる（取得元の名前そのものを断る値にしたときは、Blob の名前がその値で始まるので、記録の数の差で確かめる）。
- Infrastructure の結合テスト（4-2b）: スナップショットの CSV は、1文字ずつの期待値で確かめる（`analysis/` の Python が読む約束なので。見出し、列挙のすべての値、値がない欄、`"` と `,` と改行を含む名前、数式に見える名前、端数のある日時と UTC でない日時、double のいちばん短い形と指数の形、decimal の桁）。スコアの分布の確率のように期待値を書き出せない double は、読み戻して同じビットになることで確かめる。`snapshots` コンテナもテストの全部のクラスで共有するので、書き出した日時（名前になる）をクラスごとに違う年にし（`SnapshotStoreTests` は 2031〜2032 年）、Blob はその書き出しの名前で始まるものだけを見る。書き出しのユースケースは DB のすべての試合を読むので、本物の DB で動かすテスト（`Snapshots/ExportSnapshotTests`）は、1つのテストだけのクラスにする。
- SQL Server のイメージのタグ（4-1b-1 の CI で分かったこと）: MCR からは、タグもイメージも消えることがある（Microsoft が Linux 版の CU28 を取り下げ（KB5125472。理由は書かれていない）、2026-12-05 に `2022-CU28-ubuntu-22.04` がダイジェストでも取れなくなって、PR の CI で結合テストが全部 manifest unknown で落ちた）。手元には前に取ったイメージが残っていて通るので、PR の CI まで気づけない。ダイジェストで固定しても防げない。CI がこれで落ちたら、MCR のタグの一覧（`https://mcr.microsoft.com/v2/mssql/server/tags/list`）を見て、残っているタグから上の決まりで選び直し（ふつうは `2022-latest` と同じダイジェストのもの。前より古い CU になることもある）、手元でもそのイメージで全テストを通す。GDR を選ぶのはセキュリティの修正のためで、GDR のタグも消えないとは限らない。
- Infrastructure の手での書き換え: 処理（保存前の検索、並べ方など）は src を書き換える。制約と列（照合順序、主キー、CHECK、外部キー、長さ）は、モデルではなくマイグレーションの Up を書き換える（モデルだけを変えると、マイグレーションを当てるところで全部のテストが落ちて、検出に見えるため）。DB の準備の失敗で全部が落ちたものは、検出に数えない。rowversion を外す書き換えは、列を消さずに、値が変わらない NOT NULL の列（例: varbinary(8) NOT NULL、既定値 0x00…）にする（列を消すと、読み戻しで全部のテストが落ちるため）。制約の名前の定数のように、モデルにも使う値を書き換えると、モデルとマイグレーションのずれ（PendingModelChangesWarning）で DB の準備が止まり、全部が落ちる（これはマイグレーションの確かめで見つかったことになる）。対応表の中の使い方を確かめたいときは、定数を変えずに、対応表のキーだけを変える。使っていない using（IDE0005）は警告がエラーになるので、行を消す書き換えは、using が使われたままになる形にする（例: 読み込みを消す代わりに、何も読まない読み込みにする）。写しを並べて動かすときは、写しをリポジトリにそろえたあと、ファイルの更新日時を新しくしてからビルドする（そろえると更新日時が古くなり、前の書き換えの DLL が残る。4-1b-1 で、書き換えなしの確かめが全部落ちて分かった）。並べ替えを消す書き換えは、DB の読み出しの順（主キーの順）がポートの順と同じだと見つからない（4-1c の ModelVersions の名前の順。生き残ると分かっている書き換えは、流す前に予想と理由を書いておく）。書き換えなしの実行が落ちたら、書き換えの結果を見る前に、その原因を直し、直したあとの写しで全部を流し直す（4-1c では、テストの順番で落ちるテストが見つかった。落ちたままの実行では、生き残るはずの書き換えも、その落ちたテストのせいで「検出」に見えた。コードのレビューで分かり、流し直した）。確かめを足したときは、前からある確かめと二重になっていないかも、書き換えで見る（4-1c で、読み戻しに3つの確率の確かめを足したら、合計の確かめが二重になり、誤差の幅を緩める書き換えが生き残った。合計の確かめを1つにまとめた）。
- Infrastructure の CHECK のテスト（4-1b）: 列がそろうか全部空かの CHECK（任意の複合型）は、列ごとに「1つだけ欠ける行」と「1つだけある行」を作る（どの列の条件を外しても、どれかの行が通ってしまうように。4-1b-1 の手での書き換えで、モデルの予想を見せていないのに写しの3択だけがある行が抜けていて、その列の条件を外しても落ちなかった）。ほかの CHECK でも断られる組み合わせ（写しの％が1つだけある行など）は、その CHECK のテストで確かめる。
- ユースケースのテストでは、ポートのフェイクを `tests/VerdyForecast.Application.Tests/Fakes/` に手書きする（3-2 で決定）。フェイクは 3-1 のポートの約束（足したときに ID が決まる、同じユースケースで足した保存前のものも検索で返す）を守り、保存の回数と、保存していない変更の数を数える（`FakeDatabase`）。テストでは、成功したら変更のあとに1回だけ保存したこと、失敗したら何も保存せず監査ログも残さないことを確かめる。準備は `TestSupport/Harness.cs` にまとめる。
- xUnit v3 では、取り消し（CancellationToken）を受け取るメソッドに `TestContext.Current.CancellationToken` を渡す（アナライザーの xUnit1051）。
- 試合後の処理の段階になるユースケースは、`StageAsync` が保存しないこと（保存していない変更だけが残る）と、いくつかの段階をまとめて1回で保存できること（`StageCompositionTests`）を確かめる。することがないときは、失敗ではなく「何もしない」になることも確かめる。
- エンティティを直接変えるだけで、リポジトリの足す・消すを通らない変更（モデルの予想を見せた記録など）は、`FakeDatabase` の数に出ない。そうした変更は、エンティティの値そのものと、保存の回数を確かめる（例: 見せられなかったときは、見せた日時も写しも null のままで、保存は0回）。保存しなければならない変更は、`FakeDatabase.OnSaving` で保存の時点の値を確かめる（保存のあとに変えても、本番の DB には残らないため）。画面の取得のユースケースは、保存も変更もしないこと（保存0回、保存していない変更0）を確かめる。エンティティを直接変える道もあるので、読んだエンティティの値が変わっていないことも確かめる（例: S3 の取得のあと、レビューの採点と MVP がそのまま。保存したあとにスコアや背番号を変えて、計算し直すと値が変わる状態にしてから読む）。すぐに保存する取得を試した記録を、読むだけの `IFetchLogReader` で読む画面の取得（S7。3-2d-2）は、テストでは記録もできる `FakeFetchLog` を渡すので、記録の呼び出しが `Harness.Calls` にないことも確かめる（すぐに保存するので、`FakeDatabase` の数には出ない。`GetDataStatusTests`）。並びの順を決めない約束の、まとめて読むメソッド（`ListByMatchesAsync`）のフェイクは、足した順の逆に返して、使う側が順番に頼っていないことを確かめる（3-2d-2）。
- 保存が毎回全体を置き換えるユースケース（試合後のレビュー、選手とタグの変更）の画面の取得は、保存して、取得して、取得した値のまま保存し直すと「変わらない」（保存0回、監査ログなし）になることを確かめる（取得に抜けがあると、その値が消えるため。3-2d。`GetMatchReviewTests`、3-2e の `ChangePlayerTests` と `ChangeTagTests`）。どの値も落とさないことを確かめるため、入力の値は既定値と違うものにする。
- 試合結果の取り込み（3-2c）のフェイク（`Fakes/FakeImportPorts.cs` の取得元、原本の保存、取得を試した記録）は、すぐに保存されるポートなので `FakeDatabase` を使わない。呼んだ順番を `Harness.Calls` に残すので、「受け取る → 原本を保存する → 形式を確かめる」の順と、例外や取り消しで止まっても取得を試した記録が残ることを、順番で確かめる（フェイクは、本物の実装と同じく、取り消された CancellationToken を受け取ったら例外を出す）。取得元から受け取る試合は `TestSupport/SourceData.cs` で作り、取り込み済みの試合は `FakeMatchRepository.Seed(試合, 取得元での ID)` で入れる。取り込みで変えた試合は直接の変更なので、上の `OnSaving` で保存の時点の値を確かめる。試合1つの反映の決まりの組み合わせ（DB の状態 × 取得元の状態 × キックオフ）は、Domain の `MatchImportTests` で表にして確かめ（ミューテーションテストの対象にするため）、Application のテストは、取得、足し方、確かめ方、食い違いの返し方、保存の回数に絞る。
- 試合後の処理のメッセージ（3-2c-2）のフェイク（`Fakes/FakeMessagePorts.cs`）: 処理済みの記録は、保存が終わったときだけ「処理済み」になり、保存に失敗したら捨てる（`FakeDatabase.SaveException` で保存の失敗を起こす）。送るフェイクは、送ったときの保存の回数を残すので、保存してから送ったかを確かめられる。`FakeDatabase` は、エンティティを直接変えた分を巻き戻さないので、失敗のあとに届き直したときのテストは、準備し直した Harness（保存の前の状態）から始め、すぐに保存される記録（取得を試した記録など）だけを持ち越す。

## データリーケージのテスト

予測に使うデータが「キックオフ時点で分かっていたもの」だけかを、テストで確かめる。

1. 過去のある試合について、予測を作る。
2. その試合のキックオフより後のデータ（その試合の結果や、試合後の採点）を足す。
3. もう一度、同じ試合の予測を作る。
4. 1 と 3 の予測が完全に同じであることを確かめる。

## セキュリティのテスト（API の結合テストに入れる）

- 未ログインで `/api/...` を呼ぶと 401 になる（ログイン画面へのリダイレクトにならない）。
- `X-CSRF` ヘッダーがない POST は拒否される。
- キックオフ後に予想を変えようとすると拒否され、DB の値が変わらない。
- 応答にセキュリティヘッダー（CSP など）が付いている。
- エラーの応答にスタックトレースや例外のメッセージが入っていない。
- セッションの Cookie に `Secure`、`HttpOnly`、`SameSite` が付いていて、名前が `__Host-` で始まる。
- 書き込み系のエンドポイントを短い時間に大量に呼ぶと、429 になる。
- `Testing` 以外の環境でテスト用の偽ログインを有効にすると、起動時に失敗する。

## E2E テストのログイン

- 本物のログインには MFA があるので、E2E では自動化できない。
- E2E は `Testing` 環境で起動したアプリに対して行い、テスト用の偽ログインを使う。
- 本番に対しては、ログインなしでできる確認だけを行う（未ログインで 401 になる、ヘッダーが付いている、など）。
