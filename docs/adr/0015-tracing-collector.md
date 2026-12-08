# ADR-0015: Tempo та OpenTelemetry Collector

Статус: прийнято; записано заднім числом 2026-12-07.

## Контекст
ТЗ 4 і 18 називають OpenTelemetry, Prometheus, Grafana, Loki. Сховище трас і приймач OTLP не названі.

## Рішення
У профілі compose `observability` додано OpenTelemetry Collector (приймає OTLP, передає журнали в Loki, траси в Tempo) і Tempo. Метрики Prometheus збирає напряму з `/metrics`.

## Наслідки
+ Траси видно в Grafana; сервіси знають лише одну адресу OTLP.
− Ще два контейнери; без профілю вони не запускаються.
