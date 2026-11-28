namespace VerdyForecast.Application.Ports;

/// <summary>
/// 1回のユースケースの書き込みを、まとめて保存する（1つのトランザクション。実装は EF Core）。
/// リポジトリでの追加・削除・置き換えと、リポジトリから取り出したエンティティの変更は、これを呼ぶまで保存されない。
/// 途中で失敗したときに、中途半端な状態を残さないため（作業指示書 Phase 7 の完了条件）。
/// </summary>
/// <remarks>
/// リポジトリで足したエンティティは、足したときに ID が決まる。保存の前でも、その ID でほかのエンティティから参照できる
/// （例: 取り込みで、新しいチームと、そのチームの試合を一緒に足す。実装は、SQL Server のシーケンスなどで先に ID を決める）。
/// リポジトリの検索は、同じユースケースで足して、まだ保存していないものも返す（同じものを二重に足さないため）。
/// </remarks>
public interface IUnitOfWork
{
    Task SaveChangesAsync(CancellationToken cancellationToken);
}
