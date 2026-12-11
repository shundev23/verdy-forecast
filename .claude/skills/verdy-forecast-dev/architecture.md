# アーキテクチャとファイルの置き場所

## 全体像

```
[ブラウザ（React）]
      │ 同じドメイン。Cookie＋CSRF用ヘッダー
      ▼
[App Service F1：VerdyForecast.Api] ── ログイン（OpenID Connect）──> [Entra ID]
      │ マネージドID
      ├──> [Azure SQL（無料枠）]   試合・スタッツ・採点・予想などの本体
      ├──> [Blob Storage]          取得データの原本、学習用スナップショット
      ├──> [Key Vault]             秘密情報（D1 で API キーを使わなくなった。入れるものが残るかは 4-5 で確かめる）
      └──> [Azure AI Language F0] 戦術タグの候補づくり

[Azure Functions（Flex Consumption）：VerdyForecast.Functions]
      タイマー → 「試合が終わった」メッセージ → Storageのキュー
      → 結果の取り込み → 原本の保存 → レーティングと予想の再計算 → 答え合わせ
      │ マネージドID
      └──> SQL / Blob / Queue / Key Vault / 試合データ API（自分のサブプロジェクト。許可リストのホストだけ。Entra ID のトークン）
```

- 本体（API）はクリーンアーキテクチャ、試合後の処理の流れはイベント駆動にする。
- API と Functions は、同じ Domain と Application を使う。入口が2つあっても、ルールは1か所にまとまる。

## フォルダ構成

```
verdy-forecast/
├─ .claude/skills/verdy-forecast-dev/   開発用スキル（このフォルダ）
├─ .github/
│  └─ dependabot.yml                    NuGet と npm の更新
├─ pipelines/                           Azure DevOps のパイプライン定義
│  ├─ ci.yml                            PRごと：ビルド、テスト、チェック
│  └─ cd.yml                            main：インフラとアプリのデプロイ
├─ docs/
│  ├─ work-instructions.md              作業指示書
│  ├─ evaluation-procedure.md           評価手順書
│  ├─ threat-model.md                   脅威モデル（Phase 1 で作る）
│  └─ evaluation-records/               評価の記録
├─ infra/                               Bicep
│  ├─ main.bicep
│  ├─ modules/
│  └─ ps-rule.yaml                      PSRule for Azure の設定
├─ src/
│  ├─ VerdyForecast.Domain/             ルールと計算。外部への依存なし
│  ├─ VerdyForecast.Application/        ユースケースとポート（インターフェース）
│  ├─ VerdyForecast.Infrastructure/     SQL、Blob、キュー、外部API、Key Vault、AI Language
│  ├─ VerdyForecast.Api/                ASP.NET Core（BFF、APIのエンドポイント、Reactの配信）
│  ├─ VerdyForecast.Functions/          Azure Functions（試合後の処理）
│  └─ web/                              React＋TypeScript（Vite）
├─ tests/
│  ├─ VerdyForecast.Domain.Tests/
│  ├─ VerdyForecast.Application.Tests/
│  ├─ VerdyForecast.Infrastructure.IntegrationTests/
│  ├─ VerdyForecast.Api.IntegrationTests/
│  ├─ VerdyForecast.Functions.IntegrationTests/
│  ├─ VerdyForecast.ArchitectureTests/  依存ルールの自動チェック
│  └─ e2e/                              Playwright
├─ analysis/                            自分のPCでの分析・実験（Jupyter）
│  └─ data/                             ※ .gitignore に入れる。コミットしない
├─ Directory.Build.props
├─ Directory.Packages.props
├─ global.json
├─ .editorconfig
├─ .gitignore
└─ VerdyForecast.slnx
```

## 層と依存のルール

| 層（プロジェクト） | 参照してよいもの | 置くもの | 置かないもの |
|---|---|---|---|
| Domain | なし（.NET の標準ライブラリだけ） | エンティティ、値オブジェクト、ルール（予想のロック、MVPの決定など）、計算（Elo、ポアソン、評価指標） | DB、HTTP、ファイル、設定、ログ、外部ライブラリ |
| Application | Domain | ユースケース、ポート（リポジトリや外部データ取得のインターフェース）、入力の検証、DTO | EF Core、Azure SDK、HttpClient の具体的な実装 |
| Infrastructure | Application、Domain | ポートの実装（EF Core、Blob、Queue、試合データ API、AI Language、Key Vault） | 画面やエンドポイントの処理、ビジネスルール |
| Api | Application、Infrastructure（DI の登録だけ） | エンドポイント、認証（BFF）、セキュリティヘッダー、Reactの配信 | ビジネスルール、SQL |
| Functions | Application、Infrastructure（DI の登録だけ） | トリガー（タイマー、キュー）と、ユースケースの呼び出し | ビジネスルール、SQL |

- Api と Functions が Infrastructure を参照してよいのは、`Program.cs` での DI の登録だけ。エンドポイントや関数の中から Infrastructure の型を直接使わない。
- 依存ルールは `tests/VerdyForecast.ArchitectureTests`（ArchUnitNET）で自動チェックする。ルールを破るコードはテストで落ちる。

## ポート（Application に置くインターフェース）

置き場所は `src/VerdyForecast.Application/Ports/`（作業指示書 3-1）。

| ポート | 役割 | 実装（Infrastructure） |
|---|---|---|
| `IMatchRepository`、`ITeamRepository` | 試合とチームの保存と取得。取得元での ID（`ExternalId`）と一緒に持ち、取得元ごとに別の ID を足せる | EF Core |
| `IPlayerRepository`、`ITagRepository` | 選手名簿と、戦術タグのマスタの保存と取得（画面 S6 の登録と変更は 3-2e。どちらも消さずに、在籍中でない・使用中でないにする） | EF Core |
| `IMyPredictionRepository`、`IMatchReviewRepository` | 自分の予想と、試合後のレビューの保存と取得（どちらも1試合に1つ。画面 S5 のために、試合の一覧でまとめて読める。3-2d） | EF Core |
| `IForecastRepository`、`IModelVersionRepository` | モデルの予想の保存と取得と、モデルのバージョンの取得（使うバージョンの選び方は Domain の `ModelVersion.SelectFor`、見せる予想と答え合わせに使う予想の選び方は `Forecast.LatestBefore`。登録したバージョンの値は変えない。バージョンは「参考値」の判定も持つ） | EF Core |
| `ITeamRatingRepository`、`IEvaluationRepository` | 試合ごとのレーティングの変化と、答え合わせの結果（計算し直したら置き換える。レーティングの計算の手順は、予想と同じ Domain の `EloReplay`。答え合わせの1行と対象は Domain の `MatchEvaluation` と `EvaluationSubject`） | EF Core |
| `IAuditLog`、`IProcessedMessageStore` | 監査ログ（変わった項目は列挙型で、値とメモの本文は入れない）と、処理済みのメッセージ（二重処理の防止） | EF Core |
| `IUnitOfWork` | 1回のユースケースの書き込みを、1つのトランザクションで保存する | EF Core |
| `IMatchResultSource` | 全チームの試合の日程と結果の取得。受け取ること（受け取ったままのデータを返す）と、形式を確かめることを分ける | 自分の試合データ API（作業指示書 D1。契約は `docs/match-data-api.md`） |
| `IRawDataStore` | 取得データの原本の保存と SHA-256 の記録（上書きしない。取り込みの成否や形式にかかわらず、すぐに保存する。4-2a で作った） | Blob Storage と SQL（`Storage/BlobRawDataStore`） |
| `ISnapshotStore` | 学習用のスナップショットを表ごとの CSV にして保存し、ファイルごとの場所、SHA-256、行の数を記録する（上書きしない。すぐに保存する。中身を選ぶのは `Snapshots/ExportSnapshot` で、終わった試合のものだけを入れ、メモの本文は型に持たない。4-2b で作った） | Blob Storage と SQL（`Storage/BlobSnapshotStore`） |
| `IFetchLogReader`、`IFetchLog` | 取得を試した記録（最後に取れた日時を出して、取得元が止まっているときに「データが古い」と知らせる。最後に試した記録で、同じタイマーの回の試合後の処理が取得元を1回だけ呼ぶ。すぐに保存する）。読むメソッドだけの `IFetchLogReader` を、記録を足す `IFetchLog` が受け継ぐ。画面の取得（S7）には `IFetchLogReader` だけを渡す（3-2d） | EF Core（両方を同じクラスで） |
| `ISourceUsageReader` | 取得元を呼んだ回数の記録を読む（画面 S7 の使用状況。1日ごとの回数と上限。日の区切りは日本時間の0時。記録するのは 4-3c のクライアントで、このポートは読むだけ。3-2d） | EF Core（4-3c。回数は API からも読める SQL に残す） |
| `ITagSuggester` | 試合後のメモから、戦術タグの候補になる語句を出す（マスタにある使用中のタグだけを採るのはユースケース。AI Language は文章だけを受け取るので、スタッツは渡さない。3-2 で決定） | Azure AI Language |
| `IEventPublisher` | 「試合が終わった」などのメッセージを送る（その処理の書き込みを保存したあとに送る） | Storage のキュー |

- どのメソッドも非同期にして、最後の引数で `CancellationToken` を受け取る。ポートは interface にする（ArchitectureTests の `PortConventionTests` で確かめる）。
- リポジトリは集約ごとに分けて、メソッドはユースケースで使うものだけにする。追加・削除・置き換えと、取り出したエンティティの変更は、`IUnitOfWork.SaveChangesAsync` を呼ぶまで保存されない（原本と取得の記録だけは、取り込みの成否にかかわらず残すため、すぐに保存する）。
- リポジトリで足したエンティティは、足したときに ID が決まる（保存の前でも、ほかのエンティティから参照できる）。リポジトリの検索は、同じユースケースで足して、まだ保存していないものも返す。
- 外部のサービスにつながらないなどの想定した失敗は、例外ではなく `Result` で返す（エラーは `PortErrors`）。エラー（`DomainError`）は、名前が Errors で終わるクラスのフィールドでだけ作り、Code の形は層をまたいでそろえて、重ねない（ArchitectureTests の `ErrorCodeTests`）。
- ただし、DB の保存と読み込みの失敗のうち、同時の保存がぶつかったとき（`PersistenceConflictException`。409）と、DB が使えないとき（`PersistenceUnavailableException`。503）は、Infrastructure が `Application/Common` の例外にして投げる（ユースケースは受け止めない。HTTP の応答に直すのは 5-4 の共通の例外ハンドラー。4-1b）。どちらも `DomainError` の Code と SQL のエラー番号だけを持ち、SQL Server のエラーの文（重複したキーの値が入る）を持たない（T26）。
- 外部から受け取るデータは、Application の record（取得元の ID と値のまま）で受け取る。Domain の型に直すのはユースケースで、そのときに値オブジェクトの作成で確かめる。
- 時刻は `TimeProvider`（.NET 標準）を使う。テストでは `FakeTimeProvider` に差し替える。
- 取得元を差し替えるときは、Infrastructure に新しい実装を足して、DI の登録を変える。取り込み済みのチームと試合には、新しい取得元での ID を足して結びつける（チームは名前、試合はシーズン・キックオフ・両チームで見つける）。そうしないと、同じチームと試合が二重にできる。

## ユースケース（Application に置く）

置き場所は `src/VerdyForecast.Application/` の、機能ごとのフォルダ（`Predictions/`、`Reviews/`、`Tags/`、画面 S1 の `Home/`、画面 S5 の試合一覧の `MatchList/`、画面 S6 の選手名簿と戦術タグの `Masters/`、画面 S7 のデータの状況の `DataStatus/`、答え合わせの `Evaluation/`、試合結果の取り込みの `MatchResults/`、試合後の処理のメッセージの `PostMatch/`、学習用のスナップショットの書き出しの `Snapshots/` など。作業指示書 3-2。名前空間に `Imports` などの言語の予約語は使えない。CA1716）。

- 1つのユースケースを1つのクラスにして、`ExecuteAsync(入力, CancellationToken)` を持たせる。使うポートと `TimeProvider` はコンストラクターで受け取る（DI で登録する）。入力は record（`〜Command`）で、Domain の値オブジェクトに直すのはユースケース。入力が ID や文字列の1つだけなら、record にせずにそのまま受け取る（例: 予想を消すときの試合の ID、タグの候補を出すときのメモ）。
- 定義されていない列挙値などのプログラムの誤りは例外にする。そのときも、エンティティを変える前に確かめる。列挙は、API の入口で、定義された名前を1つだけ受け付ける（5-5）。
- 書き込みの入力の中の、一覧、入れ子の入力、一覧の要素の null は、入力の形の誤りとして、何かを読む前に `input.invalid`（400）を返す（API の入口の JSON の設定では、一覧の要素の null を断れないため。3-3）。入力そのものの null は例外にする。一覧の要素ではない文字列（名前など）の null は、空として値の決まりで確かめる（例: 名前がないときは `name.required`）。
- 想定した失敗は `Result` で返す。Domain にないエラーは `Common/ApplicationErrors`（Code の形は Domain とそろえる）。
- 入力をすべて確かめてから、エンティティを変える（失敗したときに、途中まで変えたエンティティを残さない）。
- 自分の記録（予想、レビュー）を変えたら、変わった項目を監査ログ（`IAuditLog`）に残して、最後に1回だけ `IUnitOfWork.SaveChangesAsync` を呼ぶ。今と同じ内容なら、保存も監査ログもしない（`SaveKind.Unchanged`）。試合後の処理の段階になるユースケース（下）は、入力を取らず、監査ログにも残さない（自分の記録ではなく、データから計算し直したものなので）。
- マスタ（選手名簿、戦術タグ）の変更（`Masters/RegisterPlayer`、`ChangePlayer`、`CreateTag`、`ChangeTag`）は、監査ログに入れない（自分の記録ではないため。T14。3-2e）。名前の変更は言い回しの直しだけに使い、意味が変わるタグや別の人の選手は、新しく作って古いほうを使用中・在籍中でなくする。在籍中の選手どうしの背番号と、同じ種類のタグの名前（使用中でないタグも含む）が重ならない決まりは、Domain の `RosterRule` と `TagNameRule` に置く。タグの種類は、作ったあとは変えられない（変更の入力に入れない）。名前は `MasterText.CreateName` で作る（見えない文字と壊れた文字を断る。取り込んだチーム名にも使う `Name.Create` には、この決まりを入れない。3-3）。
- ヴェルディのチームは、設定の `VerdyTeamSettings`（取得元での ID）で見つける。まだ取り込んでいなければ、`team.verdyNotRegistered` を返す。
- 試合後の処理の段階になるユースケース（予想を作り直す `UpdateForecast`、レーティングを計算し直す `RecalculateRatings`、答え合わせをする `Evaluation/EvaluateMatches`）は、保存しない変更 `StageAsync` と、それを呼んで変えたときだけ1回保存する `ExecuteAsync` を持つ（3-2b で決定）。3-2c のメッセージの処理は、いくつかの `StageAsync` と処理済みの記録を、1回の `SaveChangesAsync` にまとめる。結果は `StageOutcome`（変えた・同じ・することがない）で返し、することがないとき（次の試合やバージョンがない、ヴェルディ以外の試合など）は失敗にしない（失敗にすると、メッセージがリトライされてポイズンキューに入るため）。日程の誤りなど、直す必要があるものだけを失敗にする。
- ヴェルディの次の試合は、予定の状態で、キックオフが今より後の試合のうち、いちばん早いもの（`Common/VerdySchedule`。予想のロックと同じ境目で、画面 S1 でも同じ決め方を使う）。始まってから中断して日時を決め直した試合も選ぶが、予想はロックしたまま（S1 の取得は、予想を入れられるかも返す。3-2c）。
- 画面の取得のユースケース（S1 の `Home/GetNextMatch`、S2 の `Predictions/GetMyPrediction`、S3 の `Reviews/GetMatchReview`、S4 の `Evaluation/GetEvaluationSummary`、S5 の `MatchList/ListMatches`、S6 の `Masters/GetMasters`、S7 の `DataStatus/GetDataStatus`）は読むだけで、`IUnitOfWork` を受け取らない。S1、S2、S3、S5、S6、S7 はモデルの出力（予想、Elo、期待得点）を読まない。S7 は、取得を試した記録を、記録を足すメソッドのない `IFetchLogReader` で読む（記録を足すメソッドはすぐに保存するので、保存の回数では書き込みに気づけないため）。S4 は終わった試合の答え合わせの結果を読むが、モデルの予想そのものは読まない。S3 は、タグの候補（AI にメモを送る）も使わない（脅威モデルの T11。ArchitectureTests の `ScreenReadTests` で、取得ごとに使ってよいものだけを並べて確かめる。保存や操作のユースケースと同じフォルダにある取得は、名前空間ではなく型の名前で選ぶ。3-2d からは、新しい取得はどれも型の名前で選ぶ。S1 の `Home/` だけ名前空間で選ぶ）。どの取得も使ってよい `Common/` も、使ってよいもの（Domain の Common・Matches・Teams と、ヴェルディのチームを探すポートと、設定の値）だけに依存する（共通の部品を通して、間接にモデルの出力を読んだり書いたりできないように。3-2d）。結果がないとき（次の試合がない、レビューがまだないなど）は、失敗にせず null で返す。失敗することがない取得（S6、S7）は、`Result` で包まずに返す。
- 保存が毎回全体を置き換えるもの（試合後のレビュー、3-2e の選手とタグの変更）は、画面の取得（S3 の `GetMatchReview`、S6 の `GetMasters`）で、保存で送る値をすべて返す（画面で一部を直して保存し直しても、ほかの値が消えないように。3-2d）。画面の選択肢の決まり（レビューに付けられるタグなど）は、保存の確かめと同じものを Domain に置いて、両方から使う（Domain の `ReviewTagRule`）。
- 答え合わせ（3-2b-3）の決まりは Domain に置く。1試合ごとに、どの対象の行を作るかは `VerdyMatchEvaluation`、成績のまとめ（比べる相手がそろった試合だけで比べる、シーズンごとに分ける）は `EvaluationReport`。`EvaluateMatches` は、入力を取らずに毎回すべての終わったヴェルディの試合を答え合わせし直し、保存した結果と試合と対象の組で比べて、変わった試合だけ置き換える。
- モデルの予想を見せるのは `Predictions/RevealModelForecast` だけ（T11。3-2b-2）。自分の予想がなければ見せない。ただし、状態が「終了」の試合は、自分の予想がなくても見せ、そのときは何も記録しない（「キックオフを過ぎた」では決めない。延期した試合は、日時を決め直すと予想を変えられるようになるため。3-2d）。キックオフ前は今の次の試合だけを見せ、予想を実際に返すときだけ、初めて見せた日時と写しを記録する。返すものを全部作ってから記録して、変えたときだけ1回保存する。予想がまだないときは、`UpdateForecast` の段階（次の試合だと確かめた試合を渡す入口）で作り、見せた記録と一緒に保存する。初めて見せたことは、自分の予想の変更だが、監査ログには入れない（日時を一度だけ記録して変えないので、その日時が記録になる。T11、T14。上の監査ログの決まりの例外）。
- 外部のサービス（AI Language など）の応答は、信用しない入力として扱う（例: 戦術タグの候補は、マスタにある使用中のタグだけにする）。
- 試合結果の取り込み（`MatchResults/ImportSeason`。3-2c）は、シーズンを指定して「受け取る → 原本を保存する → 形式を確かめる → 取り込む」の順に進める。取得を試したら、成否にかかわらず、途中の例外で止まっても `IFetchLog` に記録する。取得元から取れない・形式がおかしいときは、失敗にせず「取り込まなかった」（Skipped と `PortErrors` の理由）で返し、前回までのデータで動き続ける。試合は1つずつ、変える前に値を全部確かめ、取り込めない試合と、取り込み済みの値との食い違いは、変えずに結果に入れる（呼ぶ側がログに出す）。試合1つの反映の決まり（キックオフの変更を結果より先に反映する、延期中の試合は日時が同じでも決め直す、ホームとアウェイやシーズンが違えば変えない、終わった試合はスコアの訂正だけを反映する、中断した試合に印を付ける）は Domain の `MatchImport` に置く。取得元は1つだけ（`Common/MatchResultSourceSettings`。ほかの取得元の ID が入った試合は取り込まない。取得元を差し替えるときに、下の結びつけを作る）。
- シーズンを取り込んで、レーティング、予想、答え合わせまでを計算し直す入口は `MatchResults/SyncSeason`（1回で保存する。3-2c）。本番を始めたとき、新しいシーズン、過去のシーズン、日程の変更の取り込みに使う。予想と答え合わせは、取り込んだあともヴェルディのチームがないときだけ呼ばない。どれかの段階が失敗したら、取り込みも含めて DB の変更は保存しない（原本と、取得を試した記録は残る）。

## Infrastructure（ポートの実装）

置き場所は `src/VerdyForecast.Infrastructure/`（作業指示書 4-1。表は 4-1a、4-1b-1、4-1b-2、4-1c、4-2a、4-2b で足した。決めたことは作業指示書の「4-1 の方針で決めたこと」「4-1b の方針で決めたこと」「4-1b-2 で決めたこと」「4-1c で決めたこと」「4-2a で決めたこと」「4-2b で決めたこと」）。

- DB は `Persistence/`。DbContext は `VerdyForecastDbContext`、表ごとの設定は `Configurations/`、Domain の値オブジェクトと列の値の変換は `Conversions/`、行のクラス（Domain の型をそのまま保存しないもの）は `Rows/`、リポジトリは `Repositories/`、マイグレーションは `Migrations/`（dotnet ef で作る。前のものは作り直さない。作業指示書の「4-1 の方針で決めたこと」）。
- Blob Storage は `Storage/`。原本の保存は `BlobRawDataStore`（`raw` コンテナに上書きせずに書き、場所と SHA-256 を `RawDataRecords` の表に、工場で作る別の DbContext ですぐに保存する。4-2a）。本番はマネージド ID の資格情報（`BlobServiceClient(Uri, TokenCredential)`）でつなぎ、共有キー、接続文字列、SAS は使わない。Azure.Storage のクライアント（キューも入る）は、URI と資格情報を受け取るコンストラクターでだけ作る（ArchitectureTests の `InfrastructureStorageTests`）。Blob に書いたあとは、取り消されても記録を保存する。学習用のスナップショットの保存は `BlobSnapshotStore`（表ごとの CSV（`SnapshotCsv`）を `snapshots` コンテナに上書きせずに書き、全部を書いてから、ファイルごとの場所、SHA-256、行の数を `SnapshotRecords` に記録する。4-2b）。上書きしない書き込みは、原本と共通の `BlobUpload`。コンテナは作らない（Bicep で作る。8-1）。
- DI の登録は `InfrastructureServiceCollectionExtensions.AddVerdyForecastSql` と `AddVerdyForecastBlobStorage`（Blob の URI は https だけ。Api と Functions の Program.cs から呼ぶ。つなぐのは 4-5 と 8-1）。Infrastructure の型は、この拡張メソッドのほかは internal にする（dotnet ef が作るマイグレーションを除く）。
- DbContext は DI のスコープごとに1つ。1つのスコープで呼ぶ書き込みのユースケースは1つだけ（保存しなかった変更はスコープに残り、次の保存で一緒に保存されるため）。API は1つの要求で1つのユースケース。続けて複数を呼ぶ入口（7-2 のタイマー）は、ユースケースごとにスコープを作る。
- 保存は `IUnitOfWork` の SaveChanges の1回（1つのトランザクション）。一時的なエラーのやり直し（無料枠の DB が止まったあとの再開のため）と組み合わせるので、明示のトランザクションは使わない。すぐに保存する記録（取得を試した記録、4-2a の原本の記録、4-2b のスナップショットの記録）は、工場（IDbContextFactory）で別の DbContext を作る。
- 足したときの ID は、表ごとのシーケンスと HiLo。リポジトリは AddAsync を使う（HiLo は、足すときに DB から番号を取ることがあるため）。HiLo の番号取りは実行戦略の外なので、やり直されない（今のユースケースは足す前に読むので、止まった DB を起こすのは、やり直しのある読む処理になる）。
- 検索は、変更の追跡の中（同じユースケースで足したもの）も見る。一覧は、DB から読み込んでから変更の追跡の中を返す（足したものを含み、消したものを含まない）。DbSet.Find と追跡つきの問い合わせは、保存の前に消したものも返すので、消せるもの（自分の予想）の検索は、状態を見て除く。子の表を持つもの（試合後のレビュー）は、DbSet.Find を使わず、変更の追跡の中を先に見て、なければ子の表を Include で、表ごとの問い合わせ（AsSplitQuery）で読む。一覧は、追跡していないものだけを DB から読む（読み直すと、読んだあとにほかの保存が足した子の表の行が、Domain のメソッドを通らずにレビューに入るため。4-1b-2）。まとめて置き換えるもの（レーティングの記録はバージョンごと、答え合わせの結果は試合ごと）は、DB から読み込んだあと、変更の追跡の中のその分の行を消して、新しい行を足す（同じキーの「消して足す」は、EF Core が変わった列だけの UPDATE にまとめ、同じ値なら SQL を出さない。4-1c）。アプリが書かず、読むだけのもの（モデルのバージョン）は、追跡しないで読む（AsNoTracking。4-1c）。処理済みのメッセージは、DB だけを見る（保存したものだけが処理済み。4-1c）。
- Domain の型をそのまま保存し、コンストラクターの引数で値を受け取れない型（複合型を持つ MyPrediction、PredictionSnapshot、MatchStats）は、EF Core が読み戻しに使う private の引数なしコンストラクターを Domain に置く（ArchitectureTests の `DomainReadBackConstructorTests`。ほかの型には置かない）。変えない記録（予想、モデルのバージョン、レーティングの記録、答え合わせの結果、処理済みのメッセージ）は、`Rows/` の行のクラスに写して保存し、読み戻しは Domain の作り方を通す。読み戻しのためだけの作り方（`Forecast.Restore`、`ScoreDistribution.Restore`）は Infrastructure だけが呼び、`RatingTable.Restore` は internal で src からは呼ばない（ArchitectureTests の `DomainReadBackFactoryTests`。4-1c）。
- 同時の保存がぶつかったときは、`EfUnitOfWork` が `PersistenceConflictException`（409）にする（rowversion の違反と、変えようとした行か消そうとした行がもうないとき（DbUpdateConcurrencyException。表を問わない）と、`ConflictConstraints` に名前を挙げた一意の索引・主キー（2601、2627）と外部キー（547）の違反だけ。ほかの違反は DbUpdateException のまま。4-1c で、処理済みのメッセージの主キーを足した（同じメッセージを2つの処理が同時に処理し、この主キーが最初にぶつかったとき。試合後の処理では、キューから届き直したときに処理済みとして扱われる）。レーティングの記録と答え合わせの結果の主キーは、計算し直す処理を同時に動かさない決まりなので足さない（同じメッセージの同時の2回の処理でも、答え合わせの行が先にぶつかると 500 になる。EF Core は、つながりのない表の文を表の名前の順に送り、`EfUnitOfWork` は最初のエラーだけを見るため））。DB が使えないとき（やり直しを使い切った、接続が使えなくなった（重大度20以上。保存では DbUpdateException の内側も見る）、DB が応答しない（包まれていない待ち時間切れ））は、実行戦略 `VerdyForecastExecutionStrategy` が `PersistenceUnavailableException`（503）にする（作業指示書の「4-1b の方針で決めたこと」）。
- 生の SQL（FromSqlRaw、ExecuteSqlRaw、SqlQueryRaw、CommandText の設定、SqlCommand など）、値をログに出す設定（EnableSensitiveDataLogging）、すぐに実行される削除・更新・SQL（ExecuteDelete、ExecuteUpdate、ExecuteSql）は使わない（ArchitectureTests の `InfrastructureSqlTests`）。

## 試合後の処理の流れ（イベント駆動）

1. タイマーで、終わった試合がないかを確認する（間隔は作業指示書の要決定）。設定に書いたシーズン（今のシーズンと、発表されたら次のシーズン）は、1日1回、`SyncSeason` で取り込む（日程の変更や新しいシーズンを入れるため。3-2c で決定。作るのは 7-2）。
2. 終わった試合があれば、試合ごとにメッセージをキューに送る。
3. キューのメッセージを受けて、順番に処理する。
   1. 結果の取り込み（原本を Blob に保存 → 形式を検証 → SQL に反映）
   2. Elo レーティングと、次の試合の予想を計算し直す
   3. 答え合わせ（モデルと自分の予想の評価指標を記録）
4. 各処理が終わったら、次の処理のメッセージを送る。

メッセージの形（個人のデータは入れない）:

```json
{
  "messageId": "0f8fad5b-d9cb-469f-a165-70867728950e",
  "type": "MatchFinished",
  "matchId": 12345,
  "occurredAt": "2026-11-28T08:00:00Z"
}
```

- 同じメッセージを二重に処理しないように、処理済みの `messageId` を、その処理の書き込みと同じトランザクションで SQL に記録する。記録済みのメッセージが届いたら、処理はせずに、次の処理のメッセージだけを送り直す（保存してから送るまでの間に失敗したときのため）。
- 次の処理のメッセージの `messageId` は、受け取ったメッセージの `messageId` と次の処理の種類から決まる値にする。何度送り直しても同じ ID になるので、受け取った側で二重に処理されない。
- 何回か失敗したメッセージはポイズンキューに移る。ポイズンキューにメッセージが入ったら、アラートを出す。
- ただし、取得元から取れなかった（つながらない、回数の上限、形式がおかしい）メッセージは、例外にも処理済みにもせず、次のタイマーのメッセージで取り直す（キューですぐにリトライすると、1日の回数を使うため）。理由は警告のログに出し、外部 API の連続した失敗のアラートで気づく（3-2c。脅威モデルの T22）。
- メッセージの処理は、Application の1つの入口 `PostMatch/ProcessMatchEvent` で行う（3-2c-2。キューの処理は、どのメッセージでも、これを呼ぶだけ）。Application の中で、メッセージを送るポートと処理済みの記録のポートを使うのは PostMatch だけ（ArchitectureTests の `PostMatchPortTests`）。
  - 次のメッセージは、処理済みの記録と段階の変更を1回で保存してから送る（保存に失敗したら送らない）。次の ID は、受け取った ID と次の段階からの SHA-256 で作る（`PostMatch/MatchEventIds`。値はテストで固定している）。
  - MatchFinished: 取り込み済みで終わった試合なら、取得元を呼ばない。同じタイマーの回の取得（メッセージの日時以後に試した記録。失敗も数える）があれば、取得元を呼ばずに、次の回に任せる。取得を試した記録が残ったあとで失敗したメッセージ（保存の失敗、取り込み中の例外、取得中の例外や取り消し）も、リトライはこれで終わり、次の回で取り直す（失敗は例外のログで気づく。取得の記録も書けなかったときは、リトライのたびに取得元を呼び、ポイズンキューに入る）。取り込んだら、頼まれた試合がまだ終わっていなくても、ResultImported を送る。
  - ResultImported はレーティングと予想、RatingsRecalculated は答え合わせ。ヴェルディのチームがまだないときは、予想と答え合わせの段階を呼ばない（警告のログに出す）。段階が失敗したら、何も保存も送りもせずに失敗を返す（リトライのあとポイズンキュー）。
  - 結果に、モデルの予想の中身は入れない（ログから予想が見えないように。T11。ArchitectureTests の `PostMatchPortTests` で確かめる）。結果の種類（Processed などの4つ）は、7-3 がログの重さを決めるのに使う（取り込みの結果の、取り込まなかった試合と食い違いは、結果の種類によらず警告）。
- 処理の途中で失敗しても中途半端な状態が残らないように、SQLへの書き込みはトランザクションでまとめる。

## データの置き場所

| 置き場所 | 中身 | ルール |
|---|---|---|
| Azure SQL | チーム、選手、試合、レーティング、モデルの予想、自分の予想、スタッツ、採点、MVP、タグ、メモ、評価、処理済みメッセージ、監査ログ | 時刻は UTC で保存して、画面で日本時間に変換する |
| Blob `raw` コンテナ | API から取得したデータの原本（JSON） | `raw/{取得元}/{yyyy}/{MM}/{dd}/{取得の ID}.json`（日付は取得した日時の UTC）。上書きしない。場所、SHA-256、大きさ、中身の形式、取得した日時を SQL の `RawDataRecords` に記録する（4-2a） |
| Blob `snapshots` コンテナ | 学習・分析に使ったデータのスナップショット（CSV） | `snapshots/{書き出しの名前}/{表の名前}.csv`（書き出しの名前は、書き出した日時の UTC の `yyyyMMddTHHmmssfffZ`）。表ごとの CSV（UTF-8、BOM なし）。終わった試合のものだけを入れ、メモの本文は入れない。上書きしない。場所、SHA-256、大きさ、行の数を SQL の `SnapshotRecords` に記録する（4-2b）。どのデータでどのモデルを作ったか、後から辿れるようにする（4-7 で、使ったスナップショットの名前を評価の記録に書く） |
| 自分のPC `analysis/data/` | 分析用に落としたデータ | コミットしない（.gitignore に入れる） |

## 名前の付け方

- C# の名前空間はフォルダ構成に合わせる（例: `VerdyForecast.Domain.Matches`）。
- クラスやメソッドの名前は英語。コメントとドキュメントは日本語でよい。
- TypeScript のコンポーネントは PascalCase、それ以外のファイルは kebab-case。
- Azure のリソース名は `種類の略-verdy-forecast-環境` を基本にする（例: `rg-verdy-forecast`、`app-verdy-forecast-prod`）。ストレージアカウントのようにハイフンを使えないものは、ハイフンを抜いて短くする。
