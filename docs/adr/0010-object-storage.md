# ADR-0010: Об'єктне сховище — S3 API, MinIO (bitnamilegacy) у compose

Статус: прийнято (M4.2).

## Контекст
Документи контрактів (FR-12), далі трансферів (FR-14), медіа (M5) потребують S3-сумісного сховища (розд. 3.2 ТЗ). Образ `quay.io/minio/minio` анонімно недоступний (HTTP 401), `minio/minio` на Docker Hub відсутній.

## Рішення
- Абстракція `IObjectStorage` (проєкт `BuildingBlocks.Storage`): `PutAsync`, `OpenReadAsync`, `CreateDownloadUrl` (підписане посилання зі строком дії). Реалізації: `S3ObjectStorage` (AWSSDK.S3, path-style, бакет створюється автоматично) і `InMemoryObjectStorage` (тести, коли `Storage:Endpoint` не задано).
- У compose сервіс `minio` — образ `bitnamilegacy/minio:latest` (працює анонімно; архівна гілка Bitnami, оновлень безпеки не отримує — лише для розробки; у продакшні — керований S3). Core налаштовується `Storage__Endpoint` (внутрішня адреса), `Storage__PublicEndpoint` (адреса в підписаних посиланнях для браузера, `http://localhost:9000`).
- Посилання на завантаження діють 5 хвилин; кожне видання записується в `audit.access_log`.

## Наслідки
- Порівняння версій документів (FR-12) повертає метадані, SHA-256, посилання й текстовий diff лише для `text/*` ≤ 256 КБ; для PDF/сканів diff не будується (потрібен окремий рушій), користувач відкриває обидва файли за посиланнями.
- Реальний S3 перевіряє тест `S3StorageTests` (виконується за `STORAGE_ENDPOINT=http://localhost:9000`).
