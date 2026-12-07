namespace VerdyForecast.Application.Ports;

/// <summary>保存した原本の記録（RawDataRecords）。</summary>
/// <param name="Source">取得元の名前。</param>
/// <param name="Location">
/// 保存した場所（raw/{取得元}/{yyyy}/{MM}/{dd}/{取得の ID}。日付は取得した日時の UTC の日付。拡張子は中身の形式に合わせる。JSON なら .json）。
/// </param>
/// <param name="Sha256">中身の SHA-256（小文字の16進数）。</param>
/// <param name="FetchedAt">取得した日時（UTC）。</param>
public sealed record RawDataRecord(string Source, string Location, string Sha256, DateTimeOffset FetchedAt);

/// <summary>取得したデータの原本の保存と、SHA-256 の記録（実装は Blob Storage と SQL。security.md の A08）。</summary>
public interface IRawDataStore
{
    /// <summary>
    /// 原本を保存して、場所と SHA-256 を記録する。上書きはしない（同じ場所に違う中身がすでにあれば、プログラムの誤りとして例外。
    /// 同じ中身があれば、書かずに記録する（書き込みのやり直しで、前の書き込みが届いていたとき）。同じ場所の記録がすでにあれば例外）。
    /// 取り込みの成否や、形式が正しいかどうかにかかわらず原本を残すため、<see cref="IUnitOfWork"/> とは別に、すぐに保存する
    /// （実装は、リポジトリとは別の接続を使い、リポジトリの保存待ちの変更を一緒に保存しない）。
    /// </summary>
    Task<RawDataRecord> SaveAsync(RawDocument document, CancellationToken cancellationToken);
}
