namespace FootballClub.Ticketing.Sales;

/// <summary>Чи є вболівальник членом клубу (пріоритет у черзі). Реалізація — етап M6.</summary>
public interface IMembershipLookup
{
    /// <summary>Чи має вболівальник чинне членство.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="ct">Токен скасування.</param>
    Task<bool> IsMemberAsync(Guid fanId, CancellationToken ct = default);
}

/// <summary>Заглушка до M6: членів клубу немає.</summary>
public sealed class NoMembershipLookup : IMembershipLookup
{
    /// <inheritdoc />
    public Task<bool> IsMemberAsync(Guid fanId, CancellationToken ct = default) => Task.FromResult(false);
}

/// <summary>Точка розширення для нарахування балів лояльності після оплати (етап M6).</summary>
public interface ILoyaltyHook
{
    /// <summary>Викликається після успішної оплати замовлення.</summary>
    /// <param name="fanId">Вболівальник.</param>
    /// <param name="orderId">Замовлення.</param>
    /// <param name="amount">Сума, UAH.</param>
    /// <param name="ct">Токен скасування.</param>
    Task OnOrderPaidAsync(Guid fanId, Guid orderId, decimal amount, CancellationToken ct = default);
}

/// <summary>Заглушка до M6: бали не нараховуються.</summary>
public sealed class NoLoyaltyHook : ILoyaltyHook
{
    /// <inheritdoc />
    public Task OnOrderPaidAsync(Guid fanId, Guid orderId, decimal amount, CancellationToken ct = default) => Task.CompletedTask;
}
