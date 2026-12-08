using ArchUnitNET.Domain;
using ArchUnitNET.Fluent;
using ArchUnitNET.Loader;
using ArchUnitNET.xUnit;
using Xunit;
using static ArchUnitNET.Fluent.ArchRuleDefinition;

namespace FootballClub.Architecture.Tests;

/// <summary>Архітектурні тести: межі модулів Core та незалежність сервісів.</summary>
public class ArchitectureTests
{
    /// <summary>Назви модулів Core.</summary>
    public static readonly string[] ModuleNames =
        ["Team", "Training", "Medical", "Scouting", "Contracts", "Finance", "Privacy", "Audit", "Notifications"];

    private static readonly ArchUnitNET.Domain.Architecture Architecture = new ArchLoader()
        .LoadAssemblies(
            typeof(FootballClub.Core.Host.AssemblyMarker).Assembly,
            typeof(FootballClub.Ticketing.AssemblyMarker).Assembly,
            typeof(FootballClub.Analytics.AssemblyMarker).Assembly,
            typeof(FootballClub.Core.Modules.Team.TeamModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Training.TrainingModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Medical.MedicalModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Scouting.ScoutingModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Contracts.ContractsModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Finance.FinanceModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Privacy.PrivacyModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Audit.AuditModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Notifications.NotificationsModuleExtensions).Assembly,
            typeof(FootballClub.Core.Modules.Team.Contracts.TeamModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Training.Contracts.TrainingModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Medical.Contracts.MedicalModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Scouting.Contracts.ScoutingModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Contracts.Contracts.ContractsModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Finance.Contracts.FinanceModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Privacy.Contracts.PrivacyModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Audit.Contracts.AuditModuleInfo).Assembly,
            typeof(FootballClub.Core.Modules.Notifications.Contracts.NotificationsModuleInfo).Assembly)
        .Build();

    /// <summary>Дані для тесту: усі впорядковані пари різних модулів.</summary>
    public static IEnumerable<object[]> ModulePairs() =>
        from a in ModuleNames from b in ModuleNames where a != b select new object[] { a, b };

    /// <summary>Реалізація модуля не залежить від реалізації іншого модуля (лише від його <c>.Contracts</c>).</summary>
    /// <param name="module">Модуль-клієнт.</param>
    /// <param name="other">Інший модуль.</param>
    [Theory]
    [MemberData(nameof(ModulePairs))]
    public void NFR11_Module_does_not_depend_on_other_module_implementation(string module, string other)
    {
        var rule = Types().That().ResideInNamespaceMatching($@"^FootballClub\.Core\.Modules\.{module}$")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching($@"^FootballClub\.Core\.Modules\.{other}$");
        rule.Check(Architecture);
    }

    /// <summary>Контракти модулів не залежать від EF Core та від реалізацій.</summary>
    [Fact]
    public void Contracts_do_not_depend_on_EfCore()
    {
        var rule = Types().That().ResideInNamespaceMatching(@"^FootballClub\.Core\.Modules\.\w+\.Contracts$")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^Microsoft\.EntityFrameworkCore");
        rule.Check(Architecture);
    }

    /// <summary>Контракти не залежать від реалізації жодного модуля.</summary>
    [Fact]
    public void Contracts_do_not_depend_on_module_implementations()
    {
        var rule = Types().That().ResideInNamespaceMatching(@"^FootballClub\.Core\.Modules\.\w+\.Contracts$")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^FootballClub\.Core\.Modules\.\w+$");
        rule.Check(Architecture);
    }

    /// <summary>Ticketing і Analytics не посилаються на жоден проєкт Core.</summary>
    /// <param name="service">Кореневий простір імен сервісу.</param>
    [Theory]
    [InlineData("Ticketing")]
    [InlineData("Analytics")]
    public void Services_do_not_reference_Core(string service)
    {
        var rule = Types().That().ResideInNamespaceMatching($@"^FootballClub\.{service}")
            .Should().NotDependOnAnyTypesThat().ResideInNamespaceMatching(@"^FootballClub\.Core");
        rule.Check(Architecture);
    }
}
