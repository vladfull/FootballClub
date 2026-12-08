# Розгортання в Azure

> **Стан: поза обсягом: хостинг у хмарі не планується; файли збережено як необов'язковий приклад.** Не застосовано: `main.bicep` компілюється (`az bicep build`), workflow перевірені `actionlint`, режим `Production` сервісів перевірено локально; жодного ресурсу в Azure не створювалося, `deploy.yml` не запускався. Розділи нижче — довідкові.

## 1. Репозиторій
Корінь репозиторію — папка з цим проєктом: GitHub Actions бере workflow з `.github/workflows`. Перед комітом перевірте, що `tests/e2e/.totp/` не потрапляє в репозиторій.

## 2. Azure і GitHub
1. Дві групи ресурсів (`staging`, `prod`) в регіоні ЄС.
2. Застосунок Entra ID з федеративними обліковими даними GitHub (OIDC) і роллю `Contributor` + `User Access Administrator` на групах.
3. Середовища GitHub: `staging`, `production` (увімкнути **Required reviewers** — ручне підтвердження), `staging-build`, `production-build`.
4. Змінні середовищ: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`, `RESOURCE_GROUP`, `GATEWAY_URL`, `STAFF_URL`, `FAN_URL`, `GHCR_USER`, `SMTP_HOST`; секрет `POSTGRES_ADMIN_PASSWORD`.

## 3. Перший прохід: інфраструктура
```powershell
az deployment group create -g <група> -f infra/azure/main.bicep -p environmentName=staging postgresAdminPassword=<пароль>
```
Вихідні значення дають адреси (`gatewayUrl`, `staffWebUrl`, `fanWebUrl`) для змінних GitHub.

## 4. Секрети в Key Vault
| Секрет | Вміст |
|---|---|
| `pg-identity`, `pg-core`, `pg-ticketing`, `pg-analytics` | `Host=<postgres>;Database=<бд>;Username=…;Password=…;SSL Mode=Require` (для ticketing додати `Maximum Pool Size=60`) |
| `core-role-password` | пароль ролей модулів Core |
| `encryption-key` | 32 випадкові байти в base64 (шифрування полів, ADR-0008). **Втрата ключа = втрата медичних даних** |
| `redis` | `<host>:10000,password=…,ssl=True,abortConnect=False` |
| `rabbitmq-password`, `rabbitmq-uri` | `amqp://fc:<пароль>@rabbitmq:5672` |
| `storage` | рядок підключення облікового запису сховища |
| `identity-signing-cert`, `identity-encryption-cert` | PFX без пароля в base64 |
| `client-gates`, `client-core-svc`, `client-ticketing-svc` | секрети OIDC-клієнтів |
| `bootstrap-admin-email`, `bootstrap-admin-password` | перший адміністратор |
| `pseudonym-salt` | сіль псевдонімів анонімізації |
| `payments-secret` | секрет підпису платіжних callback |
| `smtp-password` | ключ SMTP-провайдера (користувач `apikey`) |
| `ghcr-token` | токен із правом `read:packages` |

## 5. Другий прохід
Запустити `deploy.yml` (злиття в `main` або вручну).

## NFR-16 (≤ 30 хв) — оцінка, не вимірювання
Образи паралельно ≤ 10 хв (таймаут), staging ≤ 12 хв, production ≤ 12 хв без урахування очікування підтвердження. Типово очікується 5 + 6 + 6 ≈ 17 хв. Підтвердити можна лише реальним запуском.

## Залишкові ризики й невиконане
- **Платежі**: працює лише `FakePaymentGateway`. Продаж у продакшні відкривати не можна, доки замовник не обере провайдера (ТЗ, розд. 21).
- RabbitMQ — один контейнер без постійного тому.
- Немає власної VNet: PostgreSQL доступний зі служб Azure, середовище не зонно-надлишкове (NFR-02).
- Приймач метрик і алертів у хмарі не налаштовано.
- Міграції виконуються під час старту (`Database__MigrateOnStartup`); для великих змін схеми потрібен окремий крок.
- CDN для статичних сторінок матчів (ТЗ 16.2) не описано.
