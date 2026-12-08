# ADR-0012. Розгортання в Azure: Bicep, Azure Blob, Azure Managed Redis

Статус: прийнято (M7). Не застосовано в хмарі.

## Контекст
ТЗ 17.2 вимагає Azure Container Apps, керовані PostgreSQL, Redis, об'єктне сховище й Key Vault.

## Рішення
- Інфраструктура описана **Bicep** (`infra/azure/`): рідний для Azure, без окремого сховища стану (на відміну від Terraform).
- Об'єктне сховище — **Azure Blob** через нову реалізацію `AzureBlobObjectStorage` за наявним `IObjectStorage` (`Storage:Provider=AzureBlob`). Локально лишається MinIO (ADR-0010).
- Redis — **Azure Managed Redis** з політикою `NoCluster`, бо Lua-скрипти черги й утримань працюють із кількома ключами (ADR-0011).
- RabbitMQ лишається (стек зафіксовано) і запускається контейнером у тому ж середовищі.
- Пакет `Azure.Storage.Blobs` додано до стеку; для `BuildingBlocks.Storage` піднято версії `Microsoft.Extensions.*` до 10.0.9.
- Алерти й дашборди описані для Prometheus/Grafana (`infra/observability/`); у хмарі їх приймач (керований Prometheus/Grafana) ще треба підключити.

## Наслідки
- Один RabbitMQ без кластера й постійного тому — єдина точка відмови; перед продакшном замінити на керований брокер або кластер.
- Без власної VNet немає зонної надлишковості середовища Container Apps і приватного доступу до БД.
