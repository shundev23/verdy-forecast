using VerdyForecast.Domain.Forecasting;

namespace VerdyForecast.Application.Ports;

/// <summary>
/// モデルのバージョンの取得（ModelVersions）。値は自分が分析（analysis フォルダー）で選んで登録する（分析の出力なので、リポジトリには入れない）。
/// </summary>
public interface IModelVersionRepository
{
    /// <summary>
    /// 登録されているバージョンすべて。予想に使うのは、係数の推定の締め切りがキックオフ以前のもののうち、締め切りがいちばん新しいもの
    /// （締め切りが同じなら、名前の順で後のもの。選ぶのはユースケース。締め切りがキックオフより後のものを使うと、データリーケージになる）。
    /// </summary>
    Task<IReadOnlyList<ModelVersion>> ListAsync(CancellationToken cancellationToken);
}
