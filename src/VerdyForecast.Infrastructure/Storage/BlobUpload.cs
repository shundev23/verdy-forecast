using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace VerdyForecast.Infrastructure.Storage;

/// <summary>
/// 上書きしない Blob の書き込み（取得データの原本と、学習用のスナップショットで共通。作業指示書 4-2a、4-2b）。
/// 同じ名前の Blob がないときだけ書く。同じ名前の Blob があり、中身が同じなら、書かずに進む（Blob への書き込みのやり直しで、前の書き込みが
/// 届いていたとき）。中身が違えば例外。
/// </summary>
internal static class BlobUpload
{
    /// <summary>同じ名前の Blob がなければ書く。</summary>
    /// <param name="container">書き込み先のコンテナ。</param>
    /// <param name="blobName">Blob の名前（コンテナの名前は含めない）。</param>
    /// <param name="content">中身。</param>
    /// <param name="contentType">中身の形式。</param>
    /// <param name="conflictMessage">同じ名前の Blob が、違う中身ですでにあるときの例外の文（場所を含める）。</param>
    /// <param name="cancellationToken">取り消し。</param>
    /// <exception cref="InvalidOperationException">同じ名前の Blob が、違う中身ですでにある。</exception>
    public static async Task UploadIfAbsentAsync(
        BlobContainerClient container,
        string blobName,
        ReadOnlyMemory<byte> content,
        string contentType,
        string conflictMessage,
        CancellationToken cancellationToken)
    {
        var blob = container.GetBlobClient(blobName);
        var options = new BlobUploadOptions
        {
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All },
            HttpHeaders = new BlobHttpHeaders { ContentType = contentType },
        };
        try
        {
            await blob.UploadAsync(BinaryData.FromBytes(content), options, cancellationToken);
        }
        catch (RequestFailedException exception) when (exception.ErrorCode == BlobErrorCode.BlobAlreadyExists)
        {
            // 前の書き込みが届いていたとき（やり直し）だけ、書かずに進む。違う中身なら上書きせずに止める
            var existing = await blob.DownloadContentAsync(cancellationToken);
            if (!existing.Value.Content.ToMemory().Span.SequenceEqual(content.Span))
            {
                throw new InvalidOperationException(conflictMessage, exception);
            }
        }
    }
}
