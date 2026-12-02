using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Tags;

namespace VerdyForecast.Application.Masters;

/// <summary>戦術タグを作る入力（画面 S6）。名前とキーワードに、見えない文字と壊れた文字は使えない（Domain の <see cref="MasterText"/>。作業指示書 3-3）。</summary>
/// <param name="Name">名前。</param>
/// <param name="Kind">良かった点か、悪かった点か（作ったあとは変えられない）。</param>
/// <param name="Keywords">AI の候補から選ぶときに使うキーワード（作業指示書 D9。入れた数で10個まで、1つ20文字まで）。一覧も要素も null にしない（null なら input.invalid）。</param>
public sealed record CreateTagCommand(string Name, TagKind Kind, IReadOnlyList<string> Keywords);

/// <summary>
/// 戦術タグを作る（画面 S6。作業指示書 3-2e）。新しいタグは使用中。種類は、作ったあとは変えられない（作業指示書 3-2d）。
/// 同じ種類の中で、使用中でないタグも含めて、名前は重ならない（Domain の <see cref="TagNameRule"/>。昔のタグを使いたいときは、作り直さずに使用中に戻す）。
/// 入力をすべて確かめてから作って、1回だけ保存し、足したときに決まったタグの ID を返す。
/// タグのマスタは自分の記録ではないので、監査ログには入れない（脅威モデルの T14）。
/// </summary>
public sealed class CreateTag(ITagRepository tags, IUnitOfWork unitOfWork)
{
    public async Task<Result<TagId>> ExecuteAsync(CreateTagCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        // キーワードの一覧と、その要素の null は、入力の形の誤り（作業指示書 3-3）。何かを読む前に止める
        if (command.Keywords is null || command.Keywords.Any(keyword => keyword is null))
        {
            return Result.Failure<TagId>(ApplicationErrors.InvalidInput);
        }

        // 定義されていない種類は、プログラムの誤り（API の入口が、定義された名前を1つだけ受け付ける。作業指示書 3-3 の 5-5 への申し送り）。
        // 何かを変える前に止める
        if (!Enum.IsDefined(command.Kind))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "定義されていない種類（TagKind）が入っています。");
        }

        var name = MasterText.CreateName(command.Name);
        if (name.IsFailure)
        {
            return Result.Failure<TagId>(name.Error);
        }

        var keywords = TagKeywords.Create(command.Keywords);
        if (keywords.IsFailure)
        {
            return Result.Failure<TagId>(keywords.Error);
        }

        var masterTags = await tags.ListAsync(cancellationToken);
        if (TagNameRule.IsNameTaken(masterTags, changing: null, name.Value, command.Kind))
        {
            return Result.Failure<TagId>(TagErrors.NameTaken);
        }

        var tag = Tag.Create(name.Value, command.Kind, keywords.Value);
        await tags.AddAsync(tag, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(tag.Id);
    }
}
