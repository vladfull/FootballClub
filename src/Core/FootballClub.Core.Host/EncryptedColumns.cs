namespace FootballClub.Core.Host;

/// <summary>Реєстр колонок, що шифруються на рівні застосунку; потрібен для перешифрування при ротації ключа.</summary>
public static class EncryptedColumns
{
    /// <summary>Усі зашифровані колонки Core (схема.таблиця, колонка).</summary>
    public static readonly (string Table, string Column)[] All =
    [
        ("team.players", "passport_no"),
        ("team.players", "guardian_contact"),
        ("medical.medical_cards", "blood_type"),
        ("medical.medical_cards", "allergies"),
        ("medical.medical_cards", "chronic_conditions"),
        ("medical.medical_cases", "diagnosis"),
        ("medical.medical_cases", "mechanism"),
        ("medical.medical_records", "clinical_notes"),
        ("contracts.contracts", "salary"),
        ("contracts.contracts", "bonus_terms"),
    ];
}
