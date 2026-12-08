namespace FootballClub.Core.Modules.Medical.Contracts;

/// <summary>Статус допуску гравця; значення збігаються з рядками в БД і в API.</summary>
public enum ClearanceState
{
    /// <summary>Допущений без обмежень.</summary>
    Cleared,
    /// <summary>Допущений з обмеженнями.</summary>
    LimitedClearance,
    /// <summary>Лише індивідуальні тренування.</summary>
    IndividualTraining,
    /// <summary>Не допущений.</summary>
    NotCleared
}
