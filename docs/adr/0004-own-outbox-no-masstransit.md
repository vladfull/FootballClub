# ADR 0004. Власний outbox/inbox, RabbitMQ.Client, без MassTransit

**Контекст.** MassTransit v9 комерційний.
**Рішення.** Власні `OutboxDispatcher` (FOR UPDATE SKIP LOCKED, пакети по 100, publisher confirms) та `inbox_messages`; topic exchange `fc.events`.
**Наслідки.** Більше власного коду, але без ліцензійних ризиків; обробка ідемпотентна.
