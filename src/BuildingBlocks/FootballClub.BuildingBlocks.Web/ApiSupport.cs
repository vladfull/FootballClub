using System.Security.Claims;
using FootballClub.BuildingBlocks.Domain;
using FootballClub.BuildingBlocks.Persistence;
using Microsoft.AspNetCore.Http;

namespace FootballClub.BuildingBlocks.Web;

/// <summary>Поточний користувач із <see cref="HttpContext"/> (claim <c>sub</c>, заголовки запиту).</summary>
/// <param name="accessor">Доступ до HTTP-контексту.</param>
public sealed class HttpCurrentUser(IHttpContextAccessor accessor) : ICurrentUser
{
    private HttpContext? Ctx => accessor.HttpContext;

    /// <inheritdoc />
    public Guid? UserId => Guid.TryParse(Ctx?.User.FindFirstValue("sub"), out var id) ? id : null;
    /// <inheritdoc />
    public string? CorrelationId => Ctx?.Request.Headers["X-Correlation-Id"].FirstOrDefault() ?? Ctx?.TraceIdentifier;
    /// <inheritdoc />
    public string? Ip => Ctx?.Connection.RemoteIpAddress?.ToString();
    /// <inheritdoc />
    public string? Reason => Ctx?.Request.Headers["X-Change-Reason"].FirstOrDefault();
}

/// <summary>Сторінка результатів: <c>{ items, page, pageSize, total }</c>.</summary>
/// <typeparam name="T">Тип елемента.</typeparam>
/// <param name="Items">Елементи сторінки.</param>
/// <param name="Page">Номер сторінки (з 1).</param>
/// <param name="PageSize">Розмір сторінки.</param>
/// <param name="Total">Загальна кількість елементів.</param>
public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>Витяг ролей і команд із токена користувача.</summary>
public static class UserClaims
{
    /// <summary>Ролі користувача (claim <c>role</c>).</summary>
    /// <param name="u">Користувач.</param>
    public static HashSet<string> RolesOf(this ClaimsPrincipal u) =>
        u.FindAll("role").Concat(u.FindAll(ClaimTypes.Role)).Select(c => c.Value).ToHashSet();

    /// <summary>Команди користувача (claim <c>team</c>).</summary>
    /// <param name="u">Користувач.</param>
    public static HashSet<Guid> TeamsOf(this ClaimsPrincipal u) =>
        u.FindAll("team").Select(c => Guid.TryParse(c.Value, out var g) ? g : Guid.Empty).Where(g => g != Guid.Empty).ToHashSet();

    /// <summary>Ідентифікатор користувача (claim <c>sub</c>).</summary>
    /// <param name="u">Користувач.</param>
    public static Guid? UserIdOf(this ClaimsPrincipal u) => Guid.TryParse(u.FindFirstValue("sub"), out var g) ? g : null;
}

/// <summary>Перетворення <see cref="Result"/> на HTTP-відповіді та параметри пагінації.</summary>
public static class ApiResults
{
    /// <summary>Обмежує <c>page</c> (≥ 1) і <c>pageSize</c> (1..200, за замовчуванням 50).</summary>
    /// <param name="page">Запитана сторінка.</param>
    /// <param name="pageSize">Запитаний розмір.</param>
    public static (int Page, int PageSize) Normalize(int? page, int? pageSize) =>
        (Math.Max(page ?? 1, 1), Math.Clamp(pageSize ?? 50, 1, 200));

    /// <summary>Перетворює помилку на <c>application/problem+json</c> з полем <c>code</c> (RFC 9457).</summary>
    /// <param name="e">Помилка бізнес-логіки.</param>
    public static IResult Problem(Error e)
    {
        var status = e.Type switch
        {
            ErrorType.NotFound => 404,
            ErrorType.Conflict => 409,
            ErrorType.Unprocessable => 422,
            ErrorType.Forbidden => 403,
            _ => 400,
        };
        var ext = new Dictionary<string, object?> { ["code"] = e.Code };
        if (e.Extensions is not null) foreach (var (k, v) in e.Extensions) ext[k] = v;
        return Results.Problem(title: e.Message, statusCode: status, extensions: ext);
    }

    /// <summary>Перетворює результат без значення: успіх → 204, помилка → problem+json.</summary>
    /// <param name="r">Результат операції.</param>
    public static IResult ToHttp(this Result r) => r.IsSuccess ? Results.NoContent() : Problem(r.Error!);

    /// <summary>Перетворює результат зі значенням: успіх → 200 із тілом, помилка → problem+json.</summary>
    /// <typeparam name="T">Тип значення.</typeparam>
    /// <param name="r">Результат операції.</param>
    public static IResult ToHttp<T>(this Result<T> r) => r.IsSuccess ? Results.Ok(r.Value) : Problem(r.Error!);
}
