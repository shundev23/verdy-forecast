using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Tags;

/// <summary>
/// 戦術タグの名前の決まり（作業指示書 3-2e）。同じ種類の中で、使用中でないタグも含めて、名前が重ならないようにする
/// （使用中でなくしたタグと同じ名前・種類のタグを作り直すと、1つの意味が2つのタグに分かれ、過去のレビューと v3 の学習データが割れるため。
/// 昔のタグを使いたいときは、使用中に戻す）。種類が違えば、同じ名前でもよい（種類を変えたいときは、新しいタグを作るため）。
/// 名前は、キーワードと同じく、全角と半角、大文字と小文字の違いを同じとみなして比べる。
/// </summary>
public static class TagNameRule
{
    /// <summary>
    /// 作るか名前を変えるタグの名前が、同じ種類のほかのタグの名前と重なるか。changing は名前を変えるタグ（作るときは null）で、比べる相手から除く。
    /// 名前が今と同じ（1文字も違わない）なら、重なりは見ない（前からある重なりで、キーワードの直しなど、ほかの変更を止めないため）。
    /// </summary>
    public static bool IsNameTaken(IEnumerable<Tag> tags, Tag? changing, Name name, TagKind kind)
    {
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(name);
        Guard.Defined(kind);
        if (changing is not null && changing.Name == name)
        {
            return false;
        }

        return tags.Any(t => t.Kind == kind && (changing is null || t.Id != changing.Id) && TagText.AreSame(t.Name.Value, name.Value));
    }
}
