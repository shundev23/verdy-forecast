using VerdyForecast.Domain.Common;

namespace VerdyForecast.Domain.Tags;

/// <summary>戦術タグのマスタ（最初のリストは作業指示書の D9）。</summary>
public sealed class Tag
{
    private Tag(Name name, TagKind kind, TagKeywords keywords)
    {
        Name = name;
        Kind = kind;
        Keywords = keywords;
        IsActive = true;
    }

    public TagId Id { get; private set; }

    public Name Name { get; private set; }

    public TagKind Kind { get; private set; }

    /// <summary>AI が出した語句から候補を選ぶときに、名前のほかに使う言葉（<see cref="IsSuggestedBy"/>）。</summary>
    public TagKeywords Keywords { get; private set; }

    /// <summary>使用中かどうか。過去のレビューに残っているので、消さずに使用中でなくする。</summary>
    public bool IsActive { get; private set; }

    public static Tag Create(Name name, TagKind kind, TagKeywords keywords)
    {
        ArgumentNullException.ThrowIfNull(name);
        Guard.Defined(kind);
        ArgumentNullException.ThrowIfNull(keywords);
        return new Tag(name, kind, keywords);
    }

    public void Rename(Name name)
    {
        ArgumentNullException.ThrowIfNull(name);
        Name = name;
    }

    public void ChangeKeywords(TagKeywords keywords)
    {
        ArgumentNullException.ThrowIfNull(keywords);
        Keywords = keywords;
    }

    public void Deactivate() => IsActive = false;

    public void Activate() => IsActive = true;

    /// <summary>
    /// AI が出した候補の語句から、このタグを候補にするか（作業指示書 D9）。
    /// 使用中のタグで、語句にタグの名前かキーワードのどれかが含まれていれば候補にする（全角と半角、大文字と小文字の違いは無視する）。
    /// </summary>
    public bool IsSuggestedBy(string phrase)
    {
        ArgumentNullException.ThrowIfNull(phrase);
        if (!IsActive)
        {
            return false;
        }

        var normalized = TagText.Normalize(phrase);
        return TagText.Contains(normalized, Name.Value) || Keywords.Values.Any(keyword => TagText.Contains(normalized, keyword));
    }
}
