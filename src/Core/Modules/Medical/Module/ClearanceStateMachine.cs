using FootballClub.BuildingBlocks.Domain;
using FootballClub.Core.Modules.Medical.Contracts;

namespace FootballClub.Core.Modules.Medical;

/// <summary>Дані, потрібні для перевірки переходу статусу допуску.</summary>
/// <param name="OpenCase">Відкритий медичний випадок гравця, якщо є.</param>
/// <param name="Restrictions">Обмеження, передані в запиті.</param>
/// <param name="ApprovedBy">Користувач, що погодив перехід, якщо передано.</param>
/// <param name="ApproverIsFitnessCoach">Чи підтверджено, що погоджувач — тренер із фізпідготовки.</param>
public sealed record ClearanceContext(MedicalCase? OpenCase, string? Restrictions, Guid? ApprovedBy, bool ApproverIsFitnessCoach);

/// <summary>Автомат станів допуску гравця: перевіряє, чи дозволено перехід <c>from → to</c>.</summary>
public static class ClearanceStateMachine
{
    /// <summary>Код помилки недопустимого переходу (<c>422</c>).</summary>
    public const string InvalidTransition = "medical.invalid_transition";

    private static readonly HashSet<(ClearanceState, ClearanceState)> Allowed =
    [
        (ClearanceState.Cleared, ClearanceState.NotCleared),
        (ClearanceState.Cleared, ClearanceState.LimitedClearance),
        (ClearanceState.NotCleared, ClearanceState.IndividualTraining),
        (ClearanceState.IndividualTraining, ClearanceState.LimitedClearance),
        (ClearanceState.LimitedClearance, ClearanceState.Cleared),
        (ClearanceState.NotCleared, ClearanceState.Cleared),
    ];

    /// <summary>Чи існує перехід у графі станів (без перевірки умов).</summary>
    /// <param name="from">Поточний статус.</param>
    /// <param name="to">Бажаний статус.</param>
    public static bool IsEdge(ClearanceState from, ClearanceState to) => Allowed.Contains((from, to));

    /// <summary>Перевіряє перехід і його умови; усі порушення — <c>422 medical.invalid_transition</c> з поясненням у <c>reason</c>.</summary>
    /// <param name="from">Поточний статус (<see cref="ClearanceState.Cleared"/>, якщо запису ще немає).</param>
    /// <param name="to">Бажаний статус.</param>
    /// <param name="ctx">Дані для перевірки умов.</param>
    public static Result Evaluate(ClearanceState from, ClearanceState to, ClearanceContext ctx)
    {
        if (!IsEdge(from, to)) return Fail("not_allowed", $"Перехід {from} → {to} не передбачений");
        switch (from, to)
        {
            case (ClearanceState.Cleared, ClearanceState.NotCleared):
                if (ctx.OpenCase is null) return Fail("open_case_required", "Для статусу NotCleared потрібен відкритий медичний випадок");
                break;
            case (ClearanceState.Cleared, ClearanceState.LimitedClearance):
                if (string.IsNullOrWhiteSpace(ctx.Restrictions)) return Fail("restrictions_required", "Для LimitedClearance потрібні обмеження");
                break;
            case (ClearanceState.IndividualTraining, ClearanceState.LimitedClearance):
                if (string.IsNullOrWhiteSpace(ctx.Restrictions)) return Fail("restrictions_required", "Для LimitedClearance потрібні обмеження");
                if (ctx.ApprovedBy is null || !ctx.ApproverIsFitnessCoach)
                    return Fail("approval_required", "Потрібне погодження тренера з фізпідготовки (approvedBy)");
                break;
            case (ClearanceState.NotCleared, ClearanceState.Cleared):
                if (ctx.OpenCase is not { Severity: Severity.Mild })
                    return Fail("severity_not_mild", "Перехід NotCleared → Cleared можливий лише для випадку з тяжкістю Mild");
                break;
        }
        return Result.Success();
    }

    private static Result Fail(string reason, string message) =>
        Result.Failure(new Error(InvalidTransition, message, ErrorType.Unprocessable,
            new Dictionary<string, object?> { ["reason"] = reason }));
}
