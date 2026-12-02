using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Tests.TestSupport;

namespace VerdyForecast.Domain.Tests.Common;

/// <summary>
/// 画面 S6 の名前とキーワードに使えない文字の決まり（作業指示書 3-3）。
/// 文字は、コードの中で文字コードから作る（見えない文字や、対になっていないサロゲートを、テストのデータにそのまま書かないため）。
/// </summary>
public class MasterTextTests
{
    [Theory]
    [InlineData(0x0000)] // NUL（Cc）
    [InlineData(0x0009)] // タブ（Cc）
    [InlineData(0x000A)] // 改行（Cc）
    [InlineData(0x001F)] // C0 の制御文字の終わり
    [InlineData(0x007F)] // DEL（Cc）
    [InlineData(0x0080)] // C1 の制御文字の始まり
    [InlineData(0x009F)] // C1 の制御文字の終わり
    [InlineData(0x00AD)] // ソフトハイフン（Cf）
    [InlineData(0x200B)] // ゼロ幅スペース（Cf）
    [InlineData(0x200D)] // ゼロ幅接合子（Cf）
    [InlineData(0x202E)] // 右から左への書き換え（Cf）
    [InlineData(0xFEFF)] // BOM（Cf）
    [InlineData(0xE0041)] // タグ文字（Cf。BMP の外なので、char ごとに見るとサロゲートに見える）
    [InlineData(0x1D173)] // 楽譜の書式文字（Cf。BMP の外）
    [InlineData(0x2028)] // 行の区切り（Zl）
    [InlineData(0x2029)] // 段落の区切り（Zp）
    [InlineData(0xFDD0)] // 非文字の範囲の始まり
    [InlineData(0xFDEF)] // 非文字の範囲の終わり
    [InlineData(0xFFFE)] // 非文字
    [InlineData(0xFFFF)]
    [InlineData(0x1FFFE)]
    [InlineData(0x10FFFF)]
    [InlineData(0xFFFD)] // 置き換え文字（壊れた文字）
    public void HasForbiddenCharacter_InvisibleOrBrokenCharacterInside_IsTrue(int codePoint) =>
        MasterText.HasForbiddenCharacter("前線" + char.ConvertFromUtf32(codePoint) + "プレス").ShouldBeTrue();

    [Theory]
    [InlineData(0x0020)] // 半角スペース（Zs）
    [InlineData(0x3000)] // 全角スペース（Zs）
    [InlineData(0x00A0)] // ノーブレークスペース（Zs）
    [InlineData(0xFF21)] // 全角の「Ａ」
    [InlineData(0x20BB7)] // 「𠮷」（BMP の外の漢字。対になったサロゲート）
    [InlineData(0x1F600)] // 絵文字（So）
    [InlineData(0xFE0F)] // 異体字セレクタ（Mn。見た目の紛らわしさは見ない）
    [InlineData(0xE0100)] // 漢字の異体字セレクタ（Mn。BMP の外。断るタグ文字 U+E0041 と同じ面にある）
    [InlineData(0x034F)] // 結合用の記号（Mn）
    [InlineData(0x3164)] // ハングルの埋め字（Lo）
    [InlineData(0xE000)] // 私用の文字（Co）
    [InlineData(0xFDCF)] // 非文字の範囲のすぐ前
    [InlineData(0xFDF0)] // 非文字の範囲のすぐあと
    [InlineData(0xFFFC)] // 置き換え文字のすぐ前
    [InlineData(0x1FFFD)] // 面の最後の2つのすぐ前
    public void HasForbiddenCharacter_VisibleCharacterInside_IsFalse(int codePoint) =>
        MasterText.HasForbiddenCharacter("前線" + char.ConvertFromUtf32(codePoint) + "プレス").ShouldBeFalse();

    [Theory]
    [InlineData("前線からのプレス")]
    [InlineData("CKの守備")]
    [InlineData("ＣＫ")]
    [InlineData("")]
    public void HasForbiddenCharacter_OrdinaryText_IsFalse(string value) =>
        MasterText.HasForbiddenCharacter(value).ShouldBeFalse();

    [Fact]
    public void HasForbiddenCharacter_UnpairedSurrogates_IsTrue()
    {
        // 対になっていないサロゲートは、テストのデータ（InlineData）にすると保存のときに置き換わることがあるので、コードの中に持つ
        string[] values =
        [
            ((char)0xD800).ToString(), // 上位のサロゲートだけ
            "前線" + (char)0xD800, // 最後に、上位のサロゲートだけ
            (char)0xD800 + "前線", // 上位のサロゲートのあとに、下位のサロゲートがない
            (char)0xDC00 + "前線", // 下位のサロゲートだけ
            "前線" + (char)0xDC00 + (char)0xD800, // 下位と上位が逆の順
        ];

        values.Where(value => !MasterText.HasForbiddenCharacter(value)).ShouldBeEmpty();
    }

    [Fact]
    public void CreateName_OrdinaryName_TrimsLikeName() =>
        MasterText.CreateName("  前線からのプレス  ").ShouldSucceed().ShouldBe(Make.NameOf("前線からのプレス"));

    [Theory]
    [InlineData(null)]
    [InlineData("   ")]
    public void CreateName_Blank_FailsWithNameRequired(string? value) =>
        MasterText.CreateName(value).ShouldFailWith(CommonErrors.NameRequired);

    [Fact]
    public void CreateName_TooLongWithInvisibleCharacter_FailsWithNameTooLongFirst() =>
        MasterText.CreateName(new string('あ', 50) + (char)0x200B).ShouldFailWith(CommonErrors.NameTooLong);

    [Fact]
    public void CreateName_InvisibleCharacterInside_FailsWithNameInvalidCharacter() =>
        MasterText.CreateName("前線" + (char)0x200B + "プレス").ShouldFailWith(CommonErrors.NameInvalidCharacter);

    [Fact]
    public void CreateName_SurroundingWhiteSpaceIsTrimmedBeforeChecking()
    {
        // 前後の空白（改行や行の区切りも空白に数える）は、Name が除くので断らない。ゼロ幅スペースは空白に数えないので、前にあっても断る
        MasterText.CreateName("\n前線からのプレス" + (char)0x2028).ShouldSucceed().Value.ShouldBe("前線からのプレス");
        MasterText.CreateName((char)0x200B + "前線からのプレス").ShouldFailWith(CommonErrors.NameInvalidCharacter);
    }
}
