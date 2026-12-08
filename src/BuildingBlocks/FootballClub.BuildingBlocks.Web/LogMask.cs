namespace FootballClub.BuildingBlocks.Web;

/// <summary>Маскування персональних даних у журналах.</summary>
public static class LogMask
{
    /// <summary>Приховує пошту чи телефон: лишає домен пошти або дві останні цифри.</summary>
    /// <param name="value">Пошта чи номер телефону.</param>
    /// <returns>Замаскований рядок.</returns>
    public static string Mask(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "***";
        var at = value.IndexOf('@', StringComparison.Ordinal);
        return at >= 0 ? "***" + value[at..] : value.Length > 4 ? "***" + value[^2..] : "***";
    }
}
