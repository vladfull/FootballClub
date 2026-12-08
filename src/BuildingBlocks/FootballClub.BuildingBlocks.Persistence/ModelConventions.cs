using System.Text;
using Microsoft.EntityFrameworkCore;

namespace FootballClub.BuildingBlocks.Persistence;

/// <summary>Угода іменування колонок: <c>snake_case</c>.</summary>
public static class ModelConventions
{
    /// <summary>Перетворює <c>PascalCase</c> на <c>snake_case</c>.</summary>
    /// <param name="name">Ім'я у PascalCase.</param>
    public static string ToSnakeCase(string name)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            if (char.IsUpper(name[i]) && i > 0 && (char.IsLower(name[i - 1]) || (i + 1 < name.Length && char.IsLower(name[i + 1])))) sb.Append('_');
            sb.Append(char.ToLowerInvariant(name[i]));
        }
        return sb.ToString();
    }

    /// <summary>Задає <c>snake_case</c> для колонок сутностей, на які не задано явне ім'я; службові таблиці (аудит, outbox) не чіпає.</summary>
    /// <param name="b">Побудовник моделі.</param>
    /// <param name="skip">Типи, які пропускаються.</param>
    public static ModelBuilder UseSnakeCaseColumns(this ModelBuilder b, params Type[] skip)
    {
        foreach (var e in b.Model.GetEntityTypes())
        {
            if (skip.Contains(e.ClrType)) continue;
            foreach (var p in e.GetProperties())
                if (p.GetColumnName() == p.Name) p.SetColumnName(ToSnakeCase(p.Name));
        }
        return b;
    }
}
