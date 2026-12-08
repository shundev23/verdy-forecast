# 試合データ API の契約（v1）

- 版: 1.0（D1 の決定に合わせて、Claude Code が下書きして、自分が確認した）
- 作成日: 2026-12-08
- 関連: 作業指示書 `docs/work-instructions.md`（D1、4-3）、脅威モデル `docs/threat-model.md`（T17、T33）

## 1. この文書について

- verdy-forecast が試合の予定と結果を取るために呼ぶ、自分の試合データ API の契約。
- 試合データ API は、別のサブプロジェクト（別のリポジトリ、別のサービス）で作る。試合を手で入れる画面、API、DB を持つ。
- verdy-forecast は、この API を試合結果の取得元（`IMatchResultSource` の実装）として呼ぶ。作るのは 4-3。
- 両方の実装は、この文書に合わせる。契約を変えるときは、先にこの文書を変える。

## 2. 呼び出し方

| 項目 | 内容 |
|---|---|
| エンドポイント | `GET /api/v1/seasons/{season}/matches` |
| `{season}` | シーズンの名前。春秋制の年は `2025`、秋春制のシーズンは `2026-27`、2026年前半の百年構想リーグは `2026`（verdy-forecast の `Season` と同じ形） |
| 認証 | Entra ID のアクセストークン（`Authorization: Bearer`）。サブプロジェクトのアプリの登録に、アプリロール `Matches.Read` を作る |
| 呼べる相手 | `Matches.Read` を割り当てた相手だけ。割り当てるのは、verdy-forecast の Functions のマネージド ID だけ。API キーは使わない |
| 応答 | 200 と JSON（`application/json`）。そのシーズンの全試合を返す。ページ分けはしない |

### エラー

| 状態 | 応答 |
|---|---|
| トークンがない、または正しくない | 401 |
| トークンは正しいが、`Matches.Read` がない | 403 |
| 知らないシーズン、または形の正しくないシーズン | 404 |

- エラーは、すべて ProblemDetails（`application/problem+json`）で返す。スタックトレースや内部の情報は入れない。

## 3. 応答の例

値は説明のための架空のもの。

```json
{
  "season": "2026-27",
  "matches": [
    {
      "id": "m000123",
      "round": 25,
      "date": "2027-03-06",
      "kickoff": "2027-03-06T14:00:00+09:00",
      "home": { "id": "tokyo-verdy", "name": "東京ヴェルディ" },
      "away": { "id": "example-fc", "name": "例のチーム" },
      "status": "finished",
      "score": { "home": 2, "away": 1 },
      "penalties": null
    }
  ]
}
```

## 4. 項目

| 項目 | 型 | 必須 | 内容 |
|---|---|---|---|
| `season` | 文字列 | はい | 呼んだシーズンの名前 |
| `matches` | 配列 | はい | そのシーズンの試合。試合がなければ空の配列 |
| `id` | 文字列 | はい | 試合の ID。サブプロジェクトが付ける。英数字と `-` だけ、100文字以内。延期しても変えない。消した試合の ID を、ほかの試合に使い回さない |
| `round` | 整数 | いいえ | 節。分からなければ `null` |
| `date` | 文字列 | いいえ | 日本時間の試合の日（`yyyy-MM-dd`）。日がまだ決まっていなければ `null` |
| `kickoff` | 文字列 | いいえ | キックオフの日時。日本時間で `+09:00` を付ける（ISO 8601）。時刻がまだ決まっていなければ `null` |
| `home`、`away` | オブジェクト | はい | ホームとアウェイのチーム |
| チームの `id` | 文字列 | はい | チームの ID。英小文字と `-` だけ、100文字以内。チームの名前が変わっても変えない |
| チームの `name` | 文字列 | はい | チームの名前（日本語）。50文字以内 |
| `status` | 文字列 | はい | 試合の状態（5章） |
| `score` | オブジェクト | いいえ | 90分のスコア（PK 戦の結果は含めない）。`status` が `finished` のときだけ入れて、それ以外は `null` |
| `penalties` | オブジェクト | いいえ | PK 戦のスコア。なければ `null`。verdy-forecast は使わない |

- `date` と `kickoff` の両方があるときは、`kickoff` の日本時間の日が `date` と同じになる。
- `score` と `penalties` の中身は、`home` と `away` の0以上の整数。

## 5. 試合の状態

| `status` | 意味 | verdy-forecast での扱い（`ExternalMatchStatus`） |
|---|---|---|
| `scheduled` | 予定どおり | Scheduled |
| `postponed` | 延期 | Postponed |
| `suspended` | 中断（あとで続きをする） | Suspended |
| `finished` | 終了 | Finished |
| `awarded` | 没収試合など、試合をせずに結果が決まった | Other（取り込まない） |

- verdy-forecast は、知らない `status` の試合を取り込まず、取り込めなかった項目（`RejectedItems`）に入れる。

## 6. 変え方のルール

- 項目を足すのは v1 のまま行う。verdy-forecast は、知らない項目を無視する。
- 項目の意味を変える、消す、必須にする、`status` の値を消すときは、`/api/v2/` を作る。v1 は、verdy-forecast が v2 に移るまで残す。
- `status` の値を足すのは v1 のまま行ってよい（verdy-forecast は、知らない値を取り込まないため）。

## 7. サブプロジェクトが守ること

- キックオフ時刻を過ぎた試合のキックオフを後ろに動かせるのは、その試合を延期（`postponed`）か中断（`suspended`）にするときだけ。キックオフを過ぎた試合を、予想を入れ直せる状態に戻さないため（脅威モデルの T33）。
- 試合の変更は、いつ、何を、何から何に変えたかの履歴を残す。
- 試合を手で入れる画面と API の書き込みは、自分だけが使える（Entra ID のログインと MFA）。
- verdy-forecast の本番は、この API が動いていることを前提にする。止まっているあいだ、verdy-forecast は前回取り込んだデータで動き、「データが古い」と表示する。
