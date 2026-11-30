namespace VerdyForecast.Application.Common;

/// <summary>
/// 試合後の処理の段階（保存しない変更。StageAsync）の結果（作業指示書 3-2）。
/// 3-2c で、いくつかの段階と、処理済みのメッセージの記録を、1回の保存にまとめるために、変更と保存を分ける。
/// することがないとき（Skipped）と、前と同じとき（Unchanged）は、失敗にしない（失敗にすると、メッセージがリトライされて、ポイズンキューに入るため）。
/// </summary>
public enum StageOutcome
{
    /// <summary>変えた（保存が要る）</summary>
    Changed,

    /// <summary>前と同じなので、何も変えなかった</summary>
    Unchanged,

    /// <summary>
    /// することがなかった（理由は、それぞれの結果に入れる）。試合結果の取り込み（ImportSeason）では「取得元から取れなかった」で、
    /// 理由は SeasonImport.NotImportedReason。試合後の処理では、取り込まなかったメッセージを処理済みにしない（作業指示書 3-2c）。
    /// </summary>
    Skipped,
}
