# ADR-0007. Міграції EF Core та ролі БД модулів Core

Статус: прийнято (M1.1).

## Рішення
- Кожен модуль Core має власний `DbContext` у власній схемі й **власний набір міграцій** (журнал `__ef_migrations_history` лежить у схемі модуля). Службові таблиці outbox (`messaging`) — міграції в `Core.Host`.
- Міграції застосовує обліковий запис-власник (`ConnectionStrings:Core`) при старті Core у Development (`CoreDatabaseMigrator`): створює схеми й ролі `core_<схема>` → застосовує міграції → видає права. У продакшні міграції виконує окремий крок розгортання (M7).
- Прикладний код працює від імені ролі модуля (`core_team`, `core_audit`, …): `SELECT/INSERT/UPDATE/DELETE` лише в своїй схемі. Пароль ролей — `Core:RolePassword` (у Development є значення за замовчуванням, у решті середовищ обов'язкова конфігурація).
- `audit.change_log` і `audit.access_log` (NFR-08): жодна роль не має `UPDATE`/`DELETE`/`TRUNCATE`; `core_audit` має `SELECT`+`INSERT`, ролі решти модулів — лише `INSERT` (аудит пишеться в тій самій транзакції, що й зміна даних, через спільне відображення таблиць, виключене з міграцій модуля-писця).
- Нові міграції: `dotnet ef migrations add <Name> --context <Ctx> --project <проєкт модуля> --startup-project src/Core/FootballClub.Core.Host -o Migrations` із `ASPNETCORE_ENVIRONMENT=Design`, `ConnectionStrings__Core=...`, `Core__RolePassword=x`.

## Наслідки
Для переходу з `EnsureCreated` потрібно створити БД заново (`docker compose down -v`). Identity: міграції та фабрика `IdentityDbFactory`; Analytics і Ticketing поки що `EnsureCreated` (перейдуть на міграції разом із першими предметними таблицями).
