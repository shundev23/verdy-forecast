using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Masters;

/// <summary>
/// 戦術タグを変える入力（画面 S6）。種類は入れない（作ったあとは変えられないため）。毎回、タグの全体を送る
/// （送らなかった項目を、今の値のままにする作りにはしない）。名前とキーワードに、見えない文字と壊れた文字は使えない
/// （Domain の <see cref="MasterText"/>。作業指示書 3-3）。
/// </summary>
/// <param name="TagId">変えるタグ。</param>
/// <param name="Name">名前。</param>
/// <param name="Keywords">キーワード（作業指示書 D9）。一覧も要素も null にしない（null なら input.invalid）。</param>
/// <param name="IsActive">使用中か。</param>
public sealed record ChangeTagCommand(TagId TagId, string Name, IReadOnlyList<string> Keywords, bool IsActive);

/// <summary>
/// 戦術タグを変える（名前、キーワード、使用中かどうか。画面 S6。作業指示書 3-2e）。タグは消せない（使用中でなくする）。種類は変えられない。
/// 名前の変更は、言い回しの直しだけに使う（過去のレビューの表示も変わるため。意味を変えるときは、新しいタグを作って、古いタグを使用中でなくする）。
/// 名前を変えるときは、同じ種類の中で、使用中でないタグも含めて、名前が重ならない（Domain の <see cref="TagNameRule"/>）。
/// 入力をすべて確かめてから変え、変えたときだけ1回保存する。今と同じ内容（1文字も違わない）なら、何もしない。
/// 監査ログには入れない（脅威モデルの T14）。
/// </summary>
public sealed class ChangeTag(ITagRepository tags, IUnitOfWork unitOfWork)
{
    public async Task<Result<SaveKind>> ExecuteAsync(ChangeTagCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // キーワードの一覧と、その要素の null は、入力の形の誤り（作業指示書 3-3）。何かを読む前に止める
        if (command.Keywords is null || command.Keywords.Any(keyword => keyword is null))
        {
            return Result.Failure<SaveKind>(ApplicationErrors.InvalidInput);
        }

        var tag = await tags.FindAsync(command.TagId, cancellationToken);
        if (tag is null)
        {
            return Result.Failure<SaveKind>(ApplicationErrors.TagNotFound);
        }

        var name = MasterText.CreateName(command.Name);
        if (name.IsFailure)
        {
            return Result.Failure<SaveKind>(name.Error);
        }

        var keywords = TagKeywords.Create(command.Keywords);
        if (keywords.IsFailure)
        {
            return Result.Failure<SaveKind>(keywords.Error);
        }

        var masterTags = await tags.ListAsync(cancellationToken);
        if (TagNameRule.IsNameTaken(masterTags, tag, name.Value, tag.Kind))
        {
            return Result.Failure<SaveKind>(TagErrors.NameTaken);
        }

        // 1文字も違わないときだけ、今と同じとみなす（書き方や順番の直しも、変更として保存する）
        if (tag.Name == name.Value && tag.Keywords.SameAs(keywords.Value) && tag.IsActive == command.IsActive)
        {
            return Result.Success(SaveKind.Unchanged);
        }

        tag.Rename(name.Value);
        tag.ChangeKeywords(keywords.Value);
        if (command.IsActive)
        {
            tag.Activate();
        }
        else
        {
            tag.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(SaveKind.Changed);
    }
}
