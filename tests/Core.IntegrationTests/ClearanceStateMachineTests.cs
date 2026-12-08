using FootballClub.Core.Modules.Medical;
using FootballClub.Core.Modules.Medical.Contracts;
using Xunit;

namespace FootballClub.Core.IntegrationTests;

/// <summary>Автомат станів допуску — кожен дозволений і кожен заборонений перехід.</summary>
public class ClearanceStateMachineTests
{
    private static MedicalCase Case(Severity s = Severity.Moderate) => new() { Severity = s, Diagnosis = "x" };

    private static ClearanceContext Ctx(MedicalCase? c = null, string? restrictions = null, Guid? approver = null, bool coach = false) =>
        new(c, restrictions, approver, coach);

    /// <summary>Усі 16 пар станів: дозволені рівно 6 ребер графа переходів.</summary>
    [Fact]
    public void Graph_has_exactly_the_six_edges_of_the_spec()
    {
        var all = Enum.GetValues<ClearanceState>();
        var edges = (from a in all from b in all where ClearanceStateMachine.IsEdge(a, b) select (a, b)).ToHashSet();
        Assert.Equal(new HashSet<(ClearanceState, ClearanceState)>
        {
            (ClearanceState.Cleared, ClearanceState.NotCleared), (ClearanceState.Cleared, ClearanceState.LimitedClearance),
            (ClearanceState.NotCleared, ClearanceState.IndividualTraining), (ClearanceState.IndividualTraining, ClearanceState.LimitedClearance),
            (ClearanceState.LimitedClearance, ClearanceState.Cleared), (ClearanceState.NotCleared, ClearanceState.Cleared),
        }, edges);
    }

    /// <summary>Усі інші 10 пар (включно з «той самий статус») → 422 <c>medical.invalid_transition</c>.</summary>
    [Fact]
    public void Every_non_edge_is_rejected_with_invalid_transition()
    {
        var all = Enum.GetValues<ClearanceState>();
        foreach (var a in all) foreach (var b in all.Where(b => !ClearanceStateMachine.IsEdge(a, b)))
        {
            var r = ClearanceStateMachine.Evaluate(a, b, Ctx(Case(Severity.Mild), "r", Guid.NewGuid(), true));
            Assert.True(r.IsFailure, $"{a}→{b}");
            Assert.Equal("medical.invalid_transition", r.Error!.Code);
            Assert.Equal(FootballClub.BuildingBlocks.Domain.ErrorType.Unprocessable, r.Error.Type);
        }
    }

    /// <summary>Cleared → NotCleared потребує відкритого випадку.</summary>
    [Fact]
    public void Cleared_to_NotCleared_requires_open_case()
    {
        Assert.True(ClearanceStateMachine.Evaluate(ClearanceState.Cleared, ClearanceState.NotCleared, Ctx()).IsFailure);
        Assert.True(ClearanceStateMachine.Evaluate(ClearanceState.Cleared, ClearanceState.NotCleared, Ctx(Case())).IsSuccess);
    }

    /// <summary>Cleared → LimitedClearance потребує обмежень.</summary>
    [Theory]
    [InlineData(null, false)]
    [InlineData("  ", false)]
    [InlineData("без контакту", true)]
    public void Cleared_to_Limited_requires_restrictions(string? restrictions, bool ok) =>
        Assert.Equal(ok, ClearanceStateMachine.Evaluate(ClearanceState.Cleared, ClearanceState.LimitedClearance, Ctx(restrictions: restrictions)).IsSuccess);

    /// <summary>NotCleared → IndividualTraining й LimitedClearance → Cleared дозволені без додаткових умов.</summary>
    [Fact]
    public void Unconditional_edges_pass()
    {
        Assert.True(ClearanceStateMachine.Evaluate(ClearanceState.NotCleared, ClearanceState.IndividualTraining, Ctx()).IsSuccess);
        Assert.True(ClearanceStateMachine.Evaluate(ClearanceState.LimitedClearance, ClearanceState.Cleared, Ctx()).IsSuccess);
    }

    /// <summary>IndividualTraining → LimitedClearance потребує обмежень і погодження тренера з фізпідготовки.</summary>
    [Fact]
    public void IndividualTraining_to_Limited_requires_restrictions_and_coach_approval()
    {
        const ClearanceState a = ClearanceState.IndividualTraining, b = ClearanceState.LimitedClearance;
        Assert.True(ClearanceStateMachine.Evaluate(a, b, Ctx(restrictions: "r")).IsFailure);
        Assert.True(ClearanceStateMachine.Evaluate(a, b, Ctx(restrictions: "r", approver: Guid.NewGuid(), coach: false)).IsFailure);
        Assert.True(ClearanceStateMachine.Evaluate(a, b, Ctx(approver: Guid.NewGuid(), coach: true)).IsFailure);
        Assert.True(ClearanceStateMachine.Evaluate(a, b, Ctx(restrictions: "r", approver: Guid.NewGuid(), coach: true)).IsSuccess);
    }

    /// <summary>NotCleared → Cleared лише для Mild (Moderate → помилка).</summary>
    [Theory]
    [InlineData(Severity.Mild, true)]
    [InlineData(Severity.Moderate, false)]
    [InlineData(Severity.Severe, false)]
    public void NotCleared_to_Cleared_only_for_mild(Severity s, bool ok)
    {
        var r = ClearanceStateMachine.Evaluate(ClearanceState.NotCleared, ClearanceState.Cleared, Ctx(Case(s)));
        Assert.Equal(ok, r.IsSuccess);
        if (!ok) Assert.Equal("medical.invalid_transition", r.Error!.Code);
    }

    /// <summary>NotCleared → Cleared без відомого випадку не дозволено (тяжкість не підтверджена).</summary>
    [Fact]
    public void NotCleared_to_Cleared_without_case_is_rejected() =>
        Assert.True(ClearanceStateMachine.Evaluate(ClearanceState.NotCleared, ClearanceState.Cleared, Ctx()).IsFailure);
}
