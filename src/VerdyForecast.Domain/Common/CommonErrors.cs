namespace VerdyForecast.Domain.Common;

/// <summary>複数の場所で使う値の失敗。</summary>
public static class CommonErrors
{
    public static readonly DomainError NameRequired = new("name.required", "名前を入力してください。");

    public static readonly DomainError NameTooLong = new("name.tooLong", "名前は50文字以内にしてください。");

    /// <summary>画面 S6 の選手やタグの名前に、使えない文字が入っている（<see cref="MasterText"/>。取り込んだチーム名には使わない。作業指示書 3-3）。</summary>
    public static readonly DomainError NameInvalidCharacter = new("name.invalidCharacter", "名前に、見えない文字（制御文字や書式文字など）や壊れた文字は使えません。");
}
