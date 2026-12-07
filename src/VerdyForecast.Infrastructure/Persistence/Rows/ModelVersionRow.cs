using VerdyForecast.Domain.Common;

namespace VerdyForecast.Infrastructure.Persistence.Rows;

/// <summary>
/// モデルのバージョン（ModelVersions。Domain の ModelVersion を写したもの）。アプリは書かず、自分が 4-7 で手で INSERT する
/// （作業指示書の「4-1c で決めたこと」）。名前が主キーで、行は変えず、消さない（DB のトリガーが断る）。
/// </summary>
internal sealed class ModelVersionRow
{
    public required Name Name { get; init; }

    /// <summary>Elo の K。</summary>
    public required double EloK { get; init; }

    /// <summary>Elo のホームの補正。</summary>
    public required double EloHomeAdvantage { get; init; }

    /// <summary>シーズンの区切りで残す割合 c。</summary>
    public required double EloCarryOver { get; init; }

    /// <summary>期待得点の係数 a(ホーム)。</summary>
    public required double HomeIntercept { get; init; }

    /// <summary>期待得点の係数 a(アウェイ)。</summary>
    public required double AwayIntercept { get; init; }

    /// <summary>期待得点の係数 b。</summary>
    public required double Slope { get; init; }

    /// <summary>係数の推定に使ったデータの締め切り（UTC）。</summary>
    public required DateTimeOffset CoefficientsDataCutoff { get; init; }

    /// <summary>過去のシーズンの検証で、2つのベースラインに勝てたか（勝てなければ、画面に「参考値」と出す）。</summary>
    public required bool BeatsBaselines { get; init; }
}
