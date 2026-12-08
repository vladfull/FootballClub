# Огляд архітектури

Модульний моноліт Core і окремі сервіси (ADR-0001). Кожен сервіс має власну базу; обмін між ними — події RabbitMQ (outbox/inbox).

```mermaid
flowchart LR
  staff[staff-web] --> gw
  fan[fan-web] --> gw
  gates[Турнікети] --> gw
  gw[Gateway YARP] --> id[Identity]
  gw --> core[Core ×2]
  gw --> tk[Ticketing ×2..10]
  gw --> an[Analytics]
  core <--> mq[(RabbitMQ)]
  tk <--> mq
  mq --> an
  core -. службові виклики FR-23 .-> id
  core -. службові виклики FR-23 .-> tk
  id --> pg[(PostgreSQL)]
  core --> pg
  tk --> pg
  an --> pg
  core --> redis[(Redis)]
  tk --> redis
  core --> blob[(MinIO / Azure Blob)]
```

## Модулі Core

```mermaid
flowchart TB
  Host --> Team & Training & Medical & Scouting & Contracts & Finance & Privacy & Notifications & Audit
```
Модулі взаємодіють лише через проєкти `*.Contracts`; кожен має власну схему й роль БД (ADR-0007). Межі перевіряють архітектурні тести.

## Купівля квитка

```mermaid
sequenceDiagram
  participant F as Вболівальник
  participant T as Ticketing
  participant R as Redis
  participant P as PostgreSQL
  F->>T: стати в чергу
  T->>R: ZADD
  F->>T: опитування → допуск
  F->>T: утримати місця
  T->>R: SET NX EX (атомарно)
  F->>T: замовлення (Idempotency-Key)
  T->>P: Order
  Note over F,T: оплата у провайдера (локально — фейковий)
  T->>P: Ticket + outbox (унікальний індекс на місце)
  P-->>T: публікація ticketing.ticket.sold
```

## Спостережуваність
`/metrics` → Prometheus; траси й журнали по OTLP → OpenTelemetry Collector → Tempo й Loki; Grafana з дашбордами й алертами (`infra/observability/`):

```powershell
$env:OTEL_ENDPOINT = "http://otel-collector:4317"; docker compose --profile observability up -d --build
```
Grafana — http://localhost:3000, Prometheus — http://localhost:9090.

## Інші документи
[Події](events.md) · [API](api/) · [Припущення](assumptions.md) · [ADR](adr/) · [Runbooks](runbooks/) · [Посібники](user/README.md) · [Приймання](acceptance.md) · [Розгортання в Azure](../infra/azure/README.md)
