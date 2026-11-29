namespace VerdyForecast.Application.Common;

/// <summary>保存のユースケースが、何をしたか。</summary>
public enum SaveKind
{
    /// <summary>新しく入れた</summary>
    Created,

    /// <summary>変えた</summary>
    Changed,

    /// <summary>今と同じ内容だったので、何もしなかった（監査ログも残さない）</summary>
    Unchanged,
}
