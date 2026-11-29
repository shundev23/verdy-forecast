using VerdyForecast.Application.Common;
using VerdyForecast.Application.Ports;
using VerdyForecast.Domain.Common;
using VerdyForecast.Domain.Matches;
using VerdyForecast.Domain.Players;
using VerdyForecast.Domain.Reviews;
using VerdyForecast.Domain.Tags;
using VerdyForecast.Domain.Teams;

namespace VerdyForecast.Application.Reviews;

/// <summary>
/// 試合後のレビューを保存する（作業指示書 3-2）。終わったヴェルディの試合だけ。
/// 入力をすべて確かめてからレビューを変えるので、失敗したときはレビューを変えない。
/// 保存のたびに、参考点（D6）と自動の MVP（D7）を計算し直す（名簿のポジションや背番号、試合のスコアは、その時点の値を使う）。
/// 変わった項目を監査ログに残して（メモの本文は入れない）、まとめて1回で保存する。今と同じ内容なら、何もしない。
/// </summary>
public sealed class SaveMatchReview(
    IMatchRepository matches,
    ITeamRepository teams,
    IPlayerRepository players,
    ITagRepository tags,
    IMatchReviewRepository reviews,
    IAuditLog auditLog,
    IUnitOfWork unitOfWork,
    VerdyTeamSettings verdyTeam,
    TimeProvider clock)
{
    public async Task<Result<SaveKind>> ExecuteAsync(SaveMatchReviewCommand command, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        var match = await matches.FindAsync(command.MatchId, cancellationToken);
        if (match is null)
        {
            return Result.Failure<SaveKind>(ApplicationErrors.MatchNotFound);
        }

        var verdyTeamId = await teams.FindVerdyTeamIdAsync(verdyTeam, cancellationToken);
        if (verdyTeamId is null)
        {
            return Result.Failure<SaveKind>(ApplicationErrors.VerdyNotRegistered);
        }

        if (match.SideOf(verdyTeamId.Value) is null)
        {
            return Result.Failure<SaveKind>(ReviewErrors.NotVerdyMatch);
        }

        if (match.Score is null)
        {
            return Result.Failure<SaveKind>(ReviewErrors.MatchNotFinished);
        }

        var roster = await players.ListAsync(cancellationToken);
        var masterTags = await tags.ListAsync(cancellationToken);
        var existing = await reviews.FindByMatchAsync(match.Id, cancellationToken);

        var input = Validate(command, roster, masterTags, existing);
        if (input.IsFailure)
        {
            return Result.Failure<SaveKind>(input.Error);
        }

        var review = existing ?? MatchReview.Start(match.Id);
        var before = ReviewSnapshot.Of(review);
        Apply(review, input.Value, match, verdyTeamId.Value, roster);
        var changedItems = ReviewSnapshot.Of(review).ChangedItemsSince(before);
        if (changedItems.Count == 0)
        {
            return Result.Success(SaveKind.Unchanged);
        }

        if (existing is null)
        {
            await reviews.AddAsync(review, cancellationToken);
        }

        var action = existing is null ? AuditAction.Created : AuditAction.Changed;
        await auditLog.AddAsync(new AuditEntry(clock.GetUtcNow(), AuditTarget.MatchReview, match.Id, action, changedItems), cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return Result.Success(existing is null ? SaveKind.Created : SaveKind.Changed);
    }

    // 入力を Domain の値に直して、レビューに入れられるかを確かめる（レビューはまだ変えない）
    private static Result<ValidInput> Validate(
        SaveMatchReviewCommand command,
        IReadOnlyList<Player> roster,
        IReadOnlyList<Tag> masterTags,
        MatchReview? existing)
    {
        // 定義されていない選び方は、プログラムの誤り（入力の形の検証は作業指示書 3-3）。レビューを変える前に止める
        if (command.Tags.Any(t => !Enum.IsDefined(t.Source)))
        {
            throw new ArgumentOutOfRangeException(nameof(command), "定義されていないタグの選び方（TagSource）が入っています。");
        }

        var appearances = new List<PlayerAppearance>();
        foreach (var input in command.Appearances)
        {
            if (appearances.Exists(a => a.PlayerId == input.PlayerId))
            {
                return Result.Failure<ValidInput>(ApplicationErrors.DuplicatePlayer);
            }

            var appearance = PlayerAppearance.Create(
                input.PlayerId, input.Minutes, input.Goals, input.Assists, input.YellowCards, input.SentOff, input.OwnGoals);
            if (appearance.IsFailure)
            {
                return Result.Failure<ValidInput>(appearance.Error);
            }

            if (!roster.Any(p => p.Id == input.PlayerId))
            {
                return Result.Failure<ValidInput>(ReviewErrors.PlayerNotInRoster);
            }

            appearances.Add(appearance.Value);
        }

        var finals = new List<(PlayerId PlayerId, RatingScore Score)>();
        foreach (var input in command.FinalRatings)
        {
            if (finals.Exists(f => f.PlayerId == input.PlayerId))
            {
                return Result.Failure<ValidInput>(ApplicationErrors.DuplicatePlayer);
            }

            if (!appearances.Exists(a => a.PlayerId == input.PlayerId))
            {
                return Result.Failure<ValidInput>(ReviewErrors.PlayerNotAppeared);
            }

            var score = RatingScore.Create(input.Score);
            if (score.IsFailure)
            {
                return Result.Failure<ValidInput>(score.Error);
            }

            finals.Add((input.PlayerId, score.Value));
        }

        if (command.ManualMvp is { } mvp && !appearances.Exists(a => a.PlayerId == mvp))
        {
            return Result.Failure<ValidInput>(ReviewErrors.PlayerNotAppeared);
        }

        var tagError = ValidateTags(command.Tags, masterTags, existing);
        if (tagError is not null)
        {
            return Result.Failure<ValidInput>(tagError);
        }

        var stats = ToStats(command.Stats);
        if (stats.IsFailure)
        {
            return Result.Failure<ValidInput>(stats.Error);
        }

        return Result.Success(new ValidInput(appearances, finals, command.ManualMvp, command.Tags, command.Memo, stats.Value));
    }

    // マスタにあるタグだけ。使用中でないタグは、すでに付いているものだけ残せる（過去のレビューを保存し直せるように）
    private static DomainError? ValidateTags(IReadOnlyList<ReviewTagInput> inputs, IReadOnlyList<Tag> masterTags, MatchReview? existing)
    {
        var seen = new HashSet<TagId>();
        foreach (var input in inputs)
        {
            if (!seen.Add(input.TagId))
            {
                return ApplicationErrors.DuplicateTag;
            }

            var tag = masterTags.FirstOrDefault(t => t.Id == input.TagId);
            if (tag is null)
            {
                return ApplicationErrors.TagNotFound;
            }

            var alreadyTagged = existing is not null && existing.Tags.Any(t => t.TagId == input.TagId);
            if (!tag.IsActive && !alreadyTagged)
            {
                return ApplicationErrors.TagInactive;
            }
        }

        return null;
    }

    private static Result<MatchStats?> ToStats(MatchStatsInput? input)
    {
        if (input is null)
        {
            return Result.Success<MatchStats?>(null);
        }

        var verdy = ToTeamStats(input.Verdy);
        if (verdy.IsFailure)
        {
            return Result.Failure<MatchStats?>(verdy.Error);
        }

        var opponent = ToTeamStats(input.Opponent);
        if (opponent.IsFailure)
        {
            return Result.Failure<MatchStats?>(opponent.Error);
        }

        var stats = MatchStats.Create(verdy.Value, opponent.Value);
        return stats.IsSuccess ? Result.Success<MatchStats?>(stats.Value) : Result.Failure<MatchStats?>(stats.Error);
    }

    private static Result<TeamMatchStats> ToTeamStats(TeamStatsInput input) =>
        TeamMatchStats.Create(input.PossessionPercent, input.Shots, input.ShotsOnTarget, input.CornerKicks, input.DistanceKm, input.Sprints);

    // 確かめた入力で、レビューを入力のとおりにする
    private static void Apply(MatchReview review, ValidInput input, Match match, TeamId verdyTeamId, IReadOnlyList<Player> roster)
    {
        // 出場の記録: 入力にない選手を消して（その選手の採点と MVP も消える）、入力の選手を入れ直す
        var removedPlayers = review.Appearances
            .Select(a => a.PlayerId)
            .Where(playerId => !input.Appearances.Any(a => a.PlayerId == playerId))
            .ToList();
        foreach (var playerId in removedPlayers)
        {
            review.RemoveAppearance(playerId);
        }

        foreach (var appearance in input.Appearances)
        {
            review.RecordAppearance(appearance);
        }

        // 最終点: 入力にない選手の最終点を消して、入力の最終点を付ける
        var clearedPlayers = review.Ratings
            .Where(r => r.Final is not null && !input.Finals.Exists(f => f.PlayerId == r.PlayerId))
            .Select(r => r.PlayerId)
            .ToList();
        foreach (var playerId in clearedPlayers)
        {
            review.ClearFinal(playerId);
        }

        foreach (var (playerId, score) in input.Finals)
        {
            EnsureApplied(review.RateFinal(playerId, score));
        }

        EnsureApplied(review.RecalculateReferenceScores(match, verdyTeamId, roster));
        EnsureApplied(input.ManualMvp is { } mvp ? review.ChooseMvp(mvp) : review.ResetMvpToAutomatic(roster));

        // 戦術タグ: 入力にないタグを外して、入力のタグを付ける（すでに付いているタグの選び方は、最初に付けたときのまま）
        var removedTags = review.Tags
            .Select(t => t.TagId)
            .Where(tagId => !input.Tags.Any(t => t.TagId == tagId))
            .ToList();
        foreach (var tagId in removedTags)
        {
            review.RemoveTag(tagId);
        }

        foreach (var tag in input.Tags)
        {
            review.AddTag(tag.TagId, tag.Source);
        }

        review.UpdateMemo(input.Memo);
        review.UpdateStats(input.Stats);
    }

    // 確かめたあとの入力なので、失敗しない。失敗したら、確かめ方の漏れ（プログラムの誤り）
    private static void EnsureApplied(Result result)
    {
        if (result.IsFailure)
        {
            throw new InvalidOperationException("確かめたあとの入力で、レビューを変えられませんでした。エラー: " + result.Error.Code);
        }
    }

    private sealed record ValidInput(
        IReadOnlyList<PlayerAppearance> Appearances,
        List<(PlayerId PlayerId, RatingScore Score)> Finals,
        PlayerId? ManualMvp,
        IReadOnlyList<ReviewTagInput> Tags,
        string? Memo,
        MatchStats? Stats);

    // 監査ログに残す「変わった項目」を出すための、変える前と後の中身（並びの違いは、変わったとみなさない）
    private sealed record ReviewSnapshot(
        IReadOnlyList<PlayerAppearance> Appearances,
        IReadOnlyList<PlayerRating> Ratings,
        MvpSelection? Mvp,
        IReadOnlyList<ReviewTag> Tags,
        string Memo,
        MatchStats? Stats)
    {
        public static ReviewSnapshot Of(MatchReview review) => new(
            [.. review.Appearances.OrderBy(a => a.PlayerId.Value)],
            [.. review.Ratings.OrderBy(r => r.PlayerId.Value)],
            review.Mvp,
            [.. review.Tags.OrderBy(t => t.TagId.Value)],
            review.Memo,
            review.Stats);

        // 変わった項目（AuditItem の定義の順）。record なので、値で比べる
        public List<AuditItem> ChangedItemsSince(ReviewSnapshot before)
        {
            var items = new List<AuditItem>();
            if (!Appearances.SequenceEqual(before.Appearances))
            {
                items.Add(AuditItem.Appearances);
            }

            if (!Ratings.SequenceEqual(before.Ratings))
            {
                items.Add(AuditItem.Ratings);
            }

            if (Mvp != before.Mvp)
            {
                items.Add(AuditItem.Mvp);
            }

            if (!Tags.SequenceEqual(before.Tags))
            {
                items.Add(AuditItem.Tags);
            }

            if (!string.Equals(Memo, before.Memo, StringComparison.Ordinal))
            {
                items.Add(AuditItem.Memo);
            }

            if (Stats != before.Stats)
            {
                items.Add(AuditItem.Stats);
            }

            return items;
        }
    }
}
