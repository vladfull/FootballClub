namespace FootballClub.BuildingBlocks.Web;

/// <summary>Фіксовані ідентифікатори демо-даних (Development): спільні для Identity (призначення команд) і Core (seed).</summary>
public static class DemoSeed
{
    /// <summary>Перша команда.</summary>
    public static readonly Guid FirstTeam = Guid.Parse("0196b0a0-0000-7000-8000-000000000001");

    /// <summary>Команда U-19.</summary>
    public static readonly Guid U19 = Guid.Parse("0196b0a0-0000-7000-8000-000000000002");

    /// <summary>Академія.</summary>
    public static readonly Guid Academy = Guid.Parse("0196b0a0-0000-7000-8000-000000000003");
}
