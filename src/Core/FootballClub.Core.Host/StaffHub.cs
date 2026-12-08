using FootballClub.BuildingBlocks.Web;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace FootballClub.Core.Host;

/// <summary>
/// Хаб реального часу кабінету персоналу (<c>/hubs/staff</c>). Підключення: JWT (через <c>access_token</c> у query);
/// автоматично додає користувача до груп <c>user:{userId}</c>, <c>team:{teamId}</c> (з claim <c>team</c>) і, для Admin та SportingDirector, до <c>staff:all</c>.
/// </summary>
[Authorize(Roles = "Admin,Coach,Medical,SportsScience,Scout,SportingDirector,Legal,HR,TicketManager,Marketing,Finance,Executive")]
public sealed class StaffHub : Hub
{
    /// <summary>Назва групи команди.</summary>
    /// <param name="teamId">Команда.</param>
    public static string TeamGroup(Guid teamId) => $"team:{teamId}";

    /// <summary>Назва особистої групи користувача.</summary>
    /// <param name="userId">Користувач.</param>
    public static string UserGroup(Guid userId) => $"user:{userId}";

    /// <summary>Група для ролей без обмеження за командою, що стежать за всім клубом.</summary>
    public const string AllStaffGroup = "staff:all";

    /// <inheritdoc />
    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        if (user.UserIdOf() is { } id) await Groups.AddToGroupAsync(Context.ConnectionId, UserGroup(id));
        foreach (var t in user.TeamsOf()) await Groups.AddToGroupAsync(Context.ConnectionId, TeamGroup(t));
        var roles = user.RolesOf();
        if (roles.Contains(Roles.Admin) || roles.Contains(Roles.SportingDirector))
            await Groups.AddToGroupAsync(Context.ConnectionId, AllStaffGroup);
        await base.OnConnectedAsync();
    }
}

/// <summary>Доставка подій модулів у SignalR-групи (<see cref="IStaffRealtime"/>). Повідомлення не містять діагнозів.</summary>
/// <param name="hub">Контекст хаба.</param>
public sealed class SignalRStaffRealtime(IHubContext<StaffHub> hub) : IStaffRealtime
{
    /// <inheritdoc />
    public Task ClearanceChangedAsync(ClearanceChangedMessage m, CancellationToken ct) =>
        hub.Clients.Groups(StaffHub.TeamGroup(m.TeamId), StaffHub.AllStaffGroup).SendAsync("ClearanceChanged", m, ct);

    /// <inheritdoc />
    public Task SquadNeedsReviewAsync(SquadNeedsReviewMessage m, CancellationToken ct) =>
        hub.Clients.Groups(StaffHub.TeamGroup(m.TeamId), StaffHub.AllStaffGroup).SendAsync("SquadNeedsReview", m, ct);

    /// <inheritdoc />
    public Task NotificationCreatedAsync(Guid userId, string titleKey, CancellationToken ct) =>
        hub.Clients.Group(StaffHub.UserGroup(userId)).SendAsync("NotificationCreated", new { titleKey }, ct);

    /// <inheritdoc />
    public Task ImportCompletedAsync(Guid userId, Guid batchId, CancellationToken ct) =>
        hub.Clients.Group(StaffHub.UserGroup(userId)).SendAsync("ImportCompleted", new { batchId }, ct);
}
