namespace FootballClub.BuildingBlocks.Domain;

/// <summary>Помилка бізнес-логіки з машинним кодом (напр. <c>medical.invalid_transition</c>) для ProblemDetails.</summary>
/// <param name="Code">Машинний код помилки; текст для користувача формує фронтенд.</param>
/// <param name="Message">Технічний опис помилки для журналу й розробників.</param>
/// <param name="Type">Категорія помилки, що визначає HTTP-статус.</param>
/// <param name="Extensions">Додаткові поля ProblemDetails (напр. <c>existingPlayerId</c>).</param>
public sealed record Error(string Code, string Message, ErrorType Type = ErrorType.Validation,
    IReadOnlyDictionary<string, object?>? Extensions = null)
{
    /// <summary>Створює помилку валідації (HTTP 400).</summary>
    public static Error Validation(string code, string message) => new(code, message, ErrorType.Validation);

    /// <summary>Створює помилку «не знайдено» (HTTP 404).</summary>
    public static Error NotFound(string code, string message) => new(code, message, ErrorType.NotFound);

    /// <summary>Створює помилку конфлікту (HTTP 409), напр. дублікат або конфлікт версій.</summary>
    public static Error Conflict(string code, string message, IReadOnlyDictionary<string, object?>? extensions = null) =>
        new(code, message, ErrorType.Conflict, extensions);

    /// <summary>Створює помилку «недостатньо прав» (HTTP 403).</summary>
    public static Error Forbidden(string code, string message) => new(code, message, ErrorType.Forbidden);

    /// <summary>Створює помилку порушення бізнес-правила (HTTP 422).</summary>
    public static Error Unprocessable(string code, string message) => new(code, message, ErrorType.Unprocessable);
}

/// <summary>Категорія помилки, за якою обирається HTTP-статус відповіді.</summary>
public enum ErrorType
{
    /// <summary>Некоректні вхідні дані.</summary>
    Validation,
    /// <summary>Ресурс не знайдено.</summary>
    NotFound,
    /// <summary>Конфлікт стану або версій.</summary>
    Conflict,
    /// <summary>Порушено бізнес-правило.</summary>
    Unprocessable,
    /// <summary>Недостатньо прав.</summary>
    Forbidden
}

/// <summary>Результат операції без значення: успіх або помилка.</summary>
public class Result
{
    /// <summary>Ініціалізує результат.</summary>
    /// <param name="ok">Чи успішна операція.</param>
    /// <param name="error">Помилка (для невдалого результату).</param>
    protected Result(bool ok, Error? error) { IsSuccess = ok; Error = error; }

    /// <summary>Ознака успіху.</summary>
    public bool IsSuccess { get; }

    /// <summary>Ознака невдачі.</summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>Помилка; <c>null</c> для успішного результату.</summary>
    public Error? Error { get; }

    /// <summary>Створює успішний результат.</summary>
    public static Result Success() => new(true, null);

    /// <summary>Створює невдалий результат із помилкою.</summary>
    public static Result Failure(Error e) => new(false, e);
}

/// <summary>Результат операції зі значенням: успіх із даними або помилка.</summary>
/// <typeparam name="T">Тип значення.</typeparam>
public sealed class Result<T> : Result
{
    private readonly T? _value;
    private Result(T value) : base(true, null) => _value = value;
    private Result(Error e) : base(false, e) { }

    /// <summary>Значення успішного результату; для невдалого викидає <see cref="InvalidOperationException"/>.</summary>
    public T Value => IsSuccess ? _value! : throw new InvalidOperationException("Result is failure");

    /// <summary>Створює успішний результат зі значенням.</summary>
    public static Result<T> Success(T value) => new(value);

    /// <summary>Створює невдалий результат із помилкою.</summary>
    public static new Result<T> Failure(Error e) => new(e);
}
