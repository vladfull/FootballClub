# Football Club IS

Інформаційна система футбольного клубу.

## Запуск
Потрібен лише Docker Desktop.
```powershell
docker compose up -d --build
```
```powershell
bash tools/smoke.sh
```
Адреси: кабінет http://localhost:5173, фан-портал http://localhost:5174, API http://localhost:5000, пошта http://localhost:8025.
Демо-користувачів і демо-дані сервіси створюють самі при старті в Development. Після зміни міграцій базу можна створити заново: `docker compose down -v`.

Огляд архітектури — `docs/architecture.md`; посібники користувачів — `docs/user/`.

## Демо-користувачі (Development)
`<роль>@demo.local`, пароль `Demo-password-2026`. Для ролей Medical, Legal, Finance, SportingDirector, Admin при першому вході налаштовується TOTP.
Клієнтські секрети `gates`, `core-svc`, `ticketing-svc` у dev: `dev-secret-change-me`.

## Фронтенди (M0.4)
`web/staff-web` (порт 5173, PWA) і `web/fan-web` (порт 5174): React + TypeScript + Vite, вхід через OIDC (authorization code + PKCE) на `http://localhost:5000` (Gateway → Identity).
```
cd web/staff-web   # або fan-web
npm install
npm run dev
npm run lint ; npm test ; npm run check:i18n ; npm run build
```
Ключі `uk.json` і `en.json` перевіряє `web/scripts/check-i18n-keys.mjs`. CI: `.github/workflows/ci.yml`.

## Адміністрування, команда, матчі, журнали (M1)
- Адмін-кабінет: http://localhost:5173/admin (Admin з TOTP): користувачі, ролі, команди, журнал змін (FR-20), журнал доступу, журнал входів. Блокування облікового запису → лист Admin у Mailpit (http://localhost:8025).
- Team API: `/api/v1/teams`, `/players`, `/matches`, `/staff`, `/audit/changes`, `/audit/access`, `/notifications`; адмін API Identity: `/api/v1/admin/*`. Опис — `docs/api/*.openapi.json`; оновити: `./tools/export-openapi.ps1` (compose запущений).
- Тести: `dotnet test FootballClub.slnx` (Architecture, Core.IntegrationTests і Identity.IntegrationTests потребують Docker — Testcontainers). e2e: `tests/e2e/README.md`.

## Медицина, допуск, заявка на матч, реальний час (M2)
- Розділ «Медицина» (роль Medical + TOTP): http://localhost:5173/medical — активні випадки, огляди на сьогодні, допуск команди; профіль гравця: картка, випадки, записи (append-only, анулювання з поясненням), зміна допуску. Тренер/директор бачать вкладку «Допуск» у профілі гравця (без діагнозу), заявка на матч — `Матчі → Заявка`.
- API: `/api/v1/medical/*` (картки, випадки, записи, огляди; кожне читання пишеться в `audit.access_log`), `PUT /api/v1/medical/players/{id}/clearance`, `GET /api/v1/clearance?teamId=` (+ `/summary` для Executive), `GET|PUT /api/v1/matches/{id}/squad`, `POST …/squad/submit`. Опис — `docs/api/core.openapi.json`.
- Автомат допуску — розд. 8.1 ТЗ; недозволений перехід → `422 medical.invalid_transition` (поле `reason` пояснює причину). Подія `core.clearance.changed` — `docs/events.md`.
- Реальний час: SignalR-хаб `/hubs/staff` (через Gateway, JWT у `access_token`), Redis-backplane (`Redis__ConnectionString`), групи `team:{id}`, `user:{id}`, `staff:all`; повідомлення `ClearanceChanged`, `SquadNeedsReview`, `NotificationCreated` (без діагнозів).
- Шифрування полів — ADR-0008, нові колонки реєструються в `src/Core/FootballClub.Core.Host/EncryptedColumns.cs`. Ключ для розробки лежить у `docker-compose.yml`.
- **Сповіщення SportingDirector і погодження переходу `IndividualTraining → LimitedClearance`** працюють лише для працівників, прив'язаних до облікового запису (`POST /api/v1/staff` з `userId`, Admin/HR) — див. assumptions 36. У демо-даних такої прив'язки немає; e2e-сценарій 13.3 створює її сам.
- e2e сценарії 13.1 і 13.3 створюють TOTP для `medical@demo.local` (ключ зберігається в `tests/e2e/.totp/`); щоб увійти лікарем вручну, додайте цей ключ у застосунок-автентифікатор.


## Тренування й навантаження (M3)
- Розділ «Тренування» (http://localhost:5173/training; Coach/SportsScience — запис, Admin/Medical/SportingDirector — читання): вкладки «Тиждень» (тренування за днями, створення, **копіювання тижня**), «Навантаження» (графік команди + таблиця готовності зі прапорцями ACWR), «Імпорт» (CSV або вибірка з API провайдера). Сторінка тренування: вправи, учасники, попередження про гравців з обмеженим допуском, скасування/копіювання. Вкладка «Навантаження» є й у профілі гравця.
- **Демо-імпорт:** увійдіть як `coach@demo.local` → Тренування → Імпорт → оберіть `docs/samples/load-demo.csv`. GPS-ідентифікатори демо-гравців (`FT-01`, `FT-04`, `FT-08`, `FT-09`, `U19-11`, `U19-06`) додає сид Team при старті; рядки гравців U-19 потрапляють у звіт як `import.player_out_of_scope`. Очікувані прапорці на 2026-12-05: Ткаченко — перевантаження (ACWR ≈ 1,60), Шевченко — недовантаження (≈ 0,30).
- API: `/api/v1/microcycles`, `/sessions` (+ `cancel`, `complete`, `copy`, `copy-week`, `exercises`, `participants`), `POST /load-imports` (multipart CSV або `{source:"Api",from,to}`), `GET /load-imports/{id}`, `GET /players/{id}/load`, `GET /teams/{id}/load`, `GET /teams/{id}/load-flags`, `GET|PUT /training/settings` (пороги ACWR, Admin), `PUT /players/{id}/external-ids/{provider}` (Admin). Правила й припущення — `docs/assumptions.md` 39–45, ADR-0009 (власні SVG-діаграми).
- Метрика `import_rows_failed_total` (Meter `FootballClub.Training`); після імпорту автор отримує SignalR-подію `ImportCompleted {batchId}`.
- Запуск e2e M3: див. `tests/e2e/README.md` (потрібен том із `docs/samples`).

## Скаутинг, контракти, трансфери (M4)
- **Скаутинг** (http://localhost:5173/scouting; запис — Scout/SportingDirector, читання — Coach/SportsScience/Legal): кандидати, шаблон оцінювання (`/rating-criteria`), скаутські звіти, шорт-листи й порівняння 2–4 кандидатів. Форма «Новий звіт» працює **офлайн як PWA**: довідники кешуються в IndexedDB, звіт без зв'язку кладеться в чергу (вкладка «Мої звіти») і синхронізується при поверненні мережі; повтор безпечний, бо `POST /api/v1/scout-reports` ідемпотентний за `clientGeneratedId`. Інші розділи офлайн показують «Немає з'єднання». Синхронізація — подія `online` + таймер 30 с (без Background Sync API: він недоступний у Firefox/Safari).
- **Контракти** (`/contracts`; Legal — запис, SD/HR/Finance — читання, Executive — лише агрегати без сум): `/api/v1/contracts` (+ `activate`, `terminate`, `expiring?withinDays=`, `summary`), версії документів `/contracts/{id}/documents` (multipart, лише додаються, `compare?from=&to=` із текстовим diff для `text/*`), завантаження — короткочасне підписане посилання. Зарплата й бонуси шифруються (NFR-06), читання пишеться в `access_log`. MFA обов'язковий.
- **Трансфери**: `/api/v1/transfers` (+ `advance`, `cancel`, `documents`), `/transfer-windows`, `/required-documents`. Етапи Negotiation → TermsAgreed → Signed → SubmittedForRegistration → Registered; перехід без обов'язкових документів → `422 transfers.missing_documents` зі списком. Після `Registered` кандидат стає активним гравцем (потрібна команда в тілі `advance`, якщо гравця ще не створено).
- **Нагадування (FR-13)**: контракти за 180/90/30 днів, вікно й реєстрація за 14/3 дні; кабінет + email (Mailpit http://localhost:8025). Налаштування, адресати й ручний запуск — `/api/v1/admin/reminders/*` (Admin з MFA); планувальник — `BackgroundService` щогодини. У демо адресати — `legal|sportingdirector|hr|finance@demo.local`.
- **Сховище**: MinIO у compose (`bitnamilegacy/minio`, консоль http://localhost:9001, `minio` / `minio12345`), ADR-0010. Реальний S3-тест: `STORAGE_ENDPOINT=http://localhost:9000 dotnet test tests/Core.IntegrationTests --filter S3StorageTests`.
- Правила й припущення — `docs/assumptions.md` 46–49. e2e: `tests/e2e/specs/scouting-scenarios.spec.ts` (сценарій 13.2 і офлайн-синхронізація).

## Квитки (M5)
- **fan-web** (http://localhost:5174): матчі й схема секторів — анонімно; «Увійти / Зареєструватися» веде на Identity (`/Account/Register`, роль `Fan`, лист підтвердження у Mailpit http://localhost:8025). Потік покупки: матч → черга (опитування 5 с) → схема стадіону → утримання 10 хв з таймером → оплата на сторінці фейкового провайдера → «Мої квитки» з QR; рішення «залишити/повернути» для перенесеного матчу; абонементи; профіль (мова). uk/en, від 360 px.
- **staff-web → Квитки** (`TicketManager` змінює; решта ролей з ТЗ 16.1 — читає/403): події продажу (відкрити/призупинити/закрити, ціни по секторах, продано/виручка/заповнення/скани), стадіон і сектори, вболівальники, продукти абонементів.
- **API** `/api/v1/ticketing/*` (OpenAPI: `docs/api/ticketing.openapi.json`; у Development також http://localhost:5003/openapi/v1.json). Подія продажу створюється автоматично з `core.match.scheduled` для домашніх матчів; у compose `Ticketing__AutoOpenNewSaleEvents=true`. Демо-стадіон «Арена» — 25 000 місць (10 секторів).
- **Скан на вході**: клієнт `gates` (client credentials, scope `ticketing.entry`, секрет `dev-secret-change-me`), `POST /api/v1/ticketing/entry/scan {qrToken, gate}`.
- **Два екземпляри Ticketing** (`ticketing` :5003, `ticketing2` :5013) за Gateway (RoundRobin); стан — у PostgreSQL і Redis. Ліміти Gateway: `RATE_DEFAULT`/`RATE_TICKETING` (за IP).
- **Тести**: `dotnet test tests/Ticketing.IntegrationTests` (Testcontainers PostgreSQL + Redis, у т.ч. NFR-05: 500 паралельних утримань → один квиток); e2e `tests/e2e/specs/tickets-scenarios.spec.ts` (сценарії 13.6 і 13.7, див. `tests/e2e/README.md`); навантаження `tests/load/ticket-rush.js` (k6 у Docker, інструкція й звіт — `docs/load-reports/`).
- Рішення й припущення — ADR-0011, `docs/assumptions.md` 50–64.


## Членство, аналітика, обмін, персональні дані (M6)
- **Членство й бали (FR-19)**: fan-web → «Членство і бали» (вступ/вихід, рівень Member/Silver/Gold, баланс, історія; члени входять у чергу на годину раніше), згода на маркетинг у профілі (з датою зміни). Правила нарахування — `PUT /api/v1/ticketing/loyalty/rules` (TicketManager); припущення 65–66.
- **Фінанси (FR-22)**: staff-web → «Фінанси» (роль Finance + MFA): надходження з подій Ticketing, місячні нарахування за контрактами, експорт CSV для бухгалтерії (`docs/integrations/accounting-export.md`); повторний експорт не дублює рядки. Припущення 67.
- **Аналітика (FR-21)**: сервіс Analytics будує проєкції лише з подій RabbitMQ (власна БД `analytics`, міграція `Initial`). staff-web → «Аналітика» (вкладки за ролями; діаграми — власні SVG, ADR-0009). Ендпоїнти `GET /api/v1/analytics/dashboards/{squad-readiness|injuries|contract-costs|ticket-sales|attendance|membership}`; Executive отримує лише агрегати без імен/ідентифікаторів гравців. Відтворення проєкцій і прогалина `player_match_stats` — припущення 68–72. Для демо-гравців, створених сидером без подій, `PlayerRegistered` не надсилається — вони з'являються в аналітиці після першої зміни допуску або при реєстрації нового гравця.
- **Персональні дані (FR-23, NFR-15)**: Admin → «Адміністрування → Персональні дані»: запит `Export`/`Anonymize` для гравця, працівника або вболівальника (`POST /api/v1/admin/data-subject-requests`). Експорт збирає розділи Core (Team, Contracts, Training; Medical — лише після підтвердження користувачем ролі Medical у розділі «Медицина») і Ticketing/Identity через внутрішні ендпоїнти `/internal/v1/privacy/*` (токен `core-svc`, scope `privacy.internal`; шлюз їх не віддає); архів JSON — в MinIO з підписаним посиланням на 15 хв. Анонімізація замінює персональні поля псевдонімом і каскадом зачіпає Ticketing та Identity. Щоденне завдання строків зберігання (3 роки неактивності вболівальників, 5 років після завершення контрактів), `Privacy__WorkerEnabled=false` вимикає. Припущення 73–77.
- **Тести**: `dotnet test` (Core `PrivacyTests`/`FinanceTests`, Ticketing `LoyaltyTests`/`PrivacyTests`, Identity `PrivacyTests`, Analytics `tests/Analytics.IntegrationTests`); e2e `tests/e2e/specs/privacy-analytics.spec.ts` (13.5, членство, фінансовий експорт, експорт/анонімізація).

## Експлуатація (M7)
- Спостережуваність: `$env:OTEL_ENDPOINT = "http://otel-collector:4317"; docker compose --profile observability up -d --build` → Grafana http://localhost:3000, Prometheus http://localhost:9090.
- Стан сервісів: `/health/live`, `/health/ready`.
- Репліки: Core ×2, Ticketing ×2 за Gateway.
- Runbooks: `docs/runbooks/` (відновлення, матчдень, інцидент); репетиція відновлення: `bash tools/restore-drill.sh`.
- Azure (`infra/azure/README.md`): поза обсягом: хостинг у хмарі не планується; файли збережено як необов'язковий приклад.
- Навантаження: `docs/load-reports/`. Приймання за вимогами: `docs/acceptance.md`.
