using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Ratings;

namespace VerdyForecast.Domain.Forecasting;

/// <summary>
/// モデルのバージョン（作業指示書の7章の ModelVersions）。Elo の設定と、期待得点の係数をまとめたもの。
/// 値は過去のデータで選んで DB に保存する（分析の出力なので、リポジトリには入れない）。
/// </summary>
public sealed record ModelVersion
{
    private ModelVersion(Name name, EloSettings elo, GoalModelCoefficients coefficients, KickoffTime coefficientsDataCutoff, bool beatsBaselines)
    {
        Name = name;
        Elo = elo;
        Coefficients = coefficients;
        CoefficientsDataCutoff = coefficientsDataCutoff;
        BeatsBaselines = beatsBaselines;
    }

    /// <summary>バージョンの名前（例: 2026-08-01-v1。あとで登録するものほど、序数の順で後になるように付ける。作業指示書 4-7）。予想に記録する。</summary>
    public Name Name { get; }

    public EloSettings Elo { get; }

    public GoalModelCoefficients Coefficients { get; }

    /// <summary>係数の推定に使ったデータの締め切り。この日時より前に始まった試合だけで推定した（GoalModelFitter に渡した値）。</summary>
    public KickoffTime CoefficientsDataCutoff { get; }

    /// <summary>
    /// analysis/ の過去のシーズンの検証（ウォークフォワード）で、2つのベースライン（一様、リーグ平均の頻度）に勝てたか（評価手順書 9.2）。
    /// 勝てなかったバージョンの予想は、画面に「参考値」と出す。判定はバージョンと一緒に 4-7 で登録し、6-3 で画面に出す
    /// （アプリの答え合わせからは決めない。ヴェルディの試合だけでは、数が少なくて判定が揺れるため。作業指示書の 3-2b で決めたこと）。
    /// </summary>
    public bool BeatsBaselines { get; }

    public static ModelVersion Create(
        Name name,
        EloSettings elo,
        GoalModelCoefficients coefficients,
        KickoffTime coefficientsDataCutoff,
        bool beatsBaselines)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(elo);
        ArgumentNullException.ThrowIfNull(coefficients);
        ArgumentNullException.ThrowIfNull(coefficientsDataCutoff);
        return new ModelVersion(name, elo, coefficients, coefficientsDataCutoff, beatsBaselines);
    }

    /// <summary>
    /// 試合の予想に使うバージョンを選ぶ（作業指示書 3-2）。係数の推定の締め切りがキックオフ以前のもののうち、締め切りがいちばん新しいもの。
    /// 締め切りが同じなら、名前の順（序数の比較）で後のもの（名前は、あとで登録するものほど後になるように付ける。4-7）。
    /// 締め切りがキックオフより後のものは使わない（その試合やあとの試合で係数を推定したかもしれず、データリーケージになる）。
    /// 使えるものがなければ null。
    /// </summary>
    public static ModelVersion? SelectFor(KickoffTime kickoff, IEnumerable<ModelVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(kickoff);
        ArgumentNullException.ThrowIfNull(versions);
        return versions
            .Where(v => v.CoefficientsDataCutoff.Utc <= kickoff.Utc)
            .OrderByDescending(v => v.CoefficientsDataCutoff.Utc)
            .ThenByDescending(v => v.Name.Value, StringComparer.Ordinal)
            .FirstOrDefault();
    }
}
