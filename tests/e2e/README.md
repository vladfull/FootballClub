# e2e-тести staff-web (Playwright)

Покривають сценарії розд. 13 ТЗ у частині, доступній після M2: вхід лікаря з MFA (13.1), травма й зміна допуску в реальному часі (13.3, `medical-scenarios.spec.ts`), додавання гравця й дублікат (13.2),
історія змін (13.4), перемикання мови (NFR-13), знімки 360/768/1440 px (NFR-14). Кроки, що залежать від наступних етапів, позначені `test.fixme`. Скаутинг (M4): `scouting-scenarios.spec.ts` — сценарій 13.2 повністю (кандидат → гравець) і офлайн-звіт, що синхронізується без дублів (service worker, `context.setOffline`).

## Вимоги

Запущений стек: `docker compose up -d --build` (з теки `app/`). Демо-дані створюються автоматично (`Seed__Demo`).
Ролі з обов'язковим TOTP тести виконують під окремими користувачами `e2e-<роль>@test.local` (admin, medical, finance, legal, sportingdirector). Демо-користувачів `<роль>@demo.local` з TOTP тести не займають. Перед запуском увімкніть їх створення (з теки `app/`):

```powershell
$env:SEED_E2E = "true"; docker compose up -d --build identity
```

Перший запуск налаштовує TOTP тестовим користувачам і зберігає ключі в `.totp/` (не комітити). Якщо ключ загублено, а TOTP увімкнено, видаліть у базі `identity` запис `AuthenticatorKey` цього користувача в `AspNetUserTokens` і встановіть `TwoFactorEnabled=false`.

## Запуск з Node.js на машині

```powershell
npm install
npx playwright install chromium
npx playwright test
```

## Запуск без встановленого Node.js (Docker)

Контейнер бачить стек через `host.docker.internal`, а Chromium підміняє `localhost` на нього, щоб адреса issuer (`http://localhost:5000`) збігалася:

```powershell
docker run --rm -v "${PWD}:/e2e" -w /e2e -e CHROMIUM_HOST_MAP="MAP localhost host.docker.internal" `
  mcr.microsoft.com/playwright:v1.49.1-noble sh -c "npm install && npx playwright test --trace off"
```

## Сценарій M3 (імпорт навантаження)

`training-scenarios.spec.ts` імпортує `docs/samples/load-demo.csv` (шлях задає `SAMPLES_DIR`, за замовчуванням `../../docs/samples`). У Docker додайте том із зразками:

```powershell
docker run --rm -v "${PWD}:/e2e" -v "${PWD}/../../docs/samples:/samples" -w /e2e -e SAMPLES_DIR=/samples -e CHROMIUM_HOST_MAP="MAP localhost host.docker.internal" `
  mcr.microsoft.com/playwright:v1.49.1-noble sh -c "npm install && npx playwright test training-scenarios --trace off"
```

## Квитки (M5)
`tickets-scenarios.spec.ts`: сценарій 13.6 (TicketManager створює домашній матч у staff-web → у «Квитки» з'являється подія продажу → вболівальник реєструється на fan-web, стає в чергу, обирає місця, оплачує у фейкового провайдера → квиток з QR у кабінеті, лист у Mailpit) і 13.7 (перенесення матчу → лист → «Повернути кошти» → повернення виконано). Потрібні також `FAN_URL` (за замовчуванням http://localhost:5174) і `MAILPIT_URL` (у Docker — `http://host.docker.internal:8025`):

```powershell
docker run --rm -v "${PWD}:/e2e" -w /e2e -e CHROMIUM_HOST_MAP="MAP localhost host.docker.internal" -e MAILPIT_URL=http://host.docker.internal:8025 `
  mcr.microsoft.com/playwright:v1.49.1-noble sh -c "npm install && npx playwright test tickets-scenarios --trace off"
```


У Docker для `privacy-analytics` додайте `-e API_URL=http://host.docker.internal:5000`: запити API з тестів не використовують підміну `localhost` у Chromium.
