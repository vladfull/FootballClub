using System.Diagnostics;
using System.Text.RegularExpressions;
using FootballClub.BuildingBlocks.Messaging;
using FootballClub.BuildingBlocks.Web;
using Xunit;

namespace FootballClub.Architecture.Tests;

/// <summary>Спостережуваність: журнали без персональних і медичних даних, передавання траси через RabbitMQ.</summary>
public partial class ObservabilityTests
{
    [GeneratedRegex(@"\.Log(?:Trace|Debug|Information|Warning|Error|Critical)\((?<call>.*?)\);", RegexOptions.Singleline)]
    private static partial Regex LogCall();

    [GeneratedRegex(@"\{@?(?:Email|Phone|To|Name|FirstName|LastName|DisplayName|BirthDate|Passport\w*|Diagnosis|Notes|Password|Token|Payload|Text|Body)\b[^}]*\}", RegexOptions.IgnoreCase)]
    private static partial Regex SensitivePlaceholder();

    /// <summary>Виклики журналу з чутливими заповнювачами мають маскувати значення через <see cref="LogMask"/>.</summary>
    [Fact]
    public void Log_calls_do_not_contain_unmasked_personal_data()
    {
        var src = new DirectoryInfo(AppContext.BaseDirectory);
        while (src is not null && !File.Exists(Path.Combine(src.FullName, "FootballClub.slnx"))) src = src.Parent;
        Assert.NotNull(src);
        var calls = 0;
        var bad = new List<string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(src.FullName, "src"), "*.cs", SearchOption.AllDirectories))
        {
            foreach (Match m in LogCall().Matches(File.ReadAllText(file)))
            {
                calls++;
                var call = m.Groups["call"].Value;
                if (SensitivePlaceholder().IsMatch(call) && !call.Contains("LogMask.Mask", StringComparison.Ordinal))
                    bad.Add($"{Path.GetFileName(file)}: {call}");
            }
        }
        Assert.True(calls > 5, "Перевірка не знайшла викликів журналу");
        Assert.Empty(bad);
    }

    /// <summary>Маскування лишає лише домен пошти або дві останні цифри.</summary>
    /// <param name="value">Вхідне значення.</param>
    /// <param name="expected">Очікуваний результат.</param>
    [Theory]
    [InlineData("ivan@club.ua", "***@club.ua")]
    [InlineData("+380501234567", "***67")]
    [InlineData("", "***")]
    public void Mask_hides_value(string value, string expected) => Assert.Equal(expected, LogMask.Mask(value));

    /// <summary>Контекст траси, вкладений у заголовки повідомлення, відновлюється споживачем.</summary>
    [Fact]
    public void Trace_context_survives_message_headers()
    {
        using var activity = new Activity("publish");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();
        var ctx = MessagingTracing.Extract(MessagingTracing.Inject(activity));
        Assert.Equal(activity.TraceId, ctx.TraceId);
        Assert.Equal(activity.SpanId, ctx.SpanId);
        Assert.Equal(default, MessagingTracing.Extract(null));
    }
}
