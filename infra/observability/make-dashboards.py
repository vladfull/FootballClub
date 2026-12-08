"""Генерує дашборди Grafana (розд. 18 ТЗ): python make-dashboards.py."""
import json
import pathlib

OUT = pathlib.Path(__file__).parent / "grafana" / "dashboards"
P95 = 'histogram_quantile(0.95, sum by (le, {by}) (rate(http_server_request_duration_seconds_bucket{{{sel}}}[5m])))'
DASHBOARDS = {
    "ticket-sales": ("Продаж квитків", [
        ("Створені замовлення за хвилину", "sum(rate(orders_created_total[1m])) * 60", "short"),
        ("Платежі за результатом", "sum by (result) (rate(payments_total[1m])) * 60", "short"),
        ("Конфлікти утримання місць за хвилину", "sum(rate(seat_hold_conflicts_total[1m])) * 60", "short"),
        ("Довжина черги", "max(queue_length)", "short"),
        ("p95 Ticketing за маршрутами", P95.format(by="http_route", sel='job="ticketing"'), "s"),
    ]),
    "services": ("Сервіси", [
        ("Доступність екземплярів", "up", "short"),
        ("Запитів за секунду", "sum by (job) (rate(http_server_request_duration_seconds_count[1m]))", "reqps"),
        ("p95 за сервісами", P95.format(by="job", sel=""), "s"),
        ("Відповіді 5xx за секунду", 'sum by (job) (rate(http_server_request_duration_seconds_count{http_response_status_code=~"5.."}[1m]))', "reqps"),
        ("Пам'ять процесу (GC, зайнято)", "sum by (job, instance) (dotnet_process_memory_working_set_bytes)", "bytes"),
        ("Рядки імпорту з помилками", "sum(increase(import_rows_failed_total[1h]))", "short"),
    ]),
    "event-bus": ("Шина подій", [
        ("Неопубліковані події (outbox_pending)", "max by (job, instance) (outbox_pending)", "short"),
        ("Вичерпані спроби (outbox_failed)", "sum by (job) (increase(outbox_failed_total[5m]))", "short"),
    ]),
}


def panel(i, title, expr, unit, wide=False):
    return {"id": i + 1, "title": title, "type": "timeseries", "datasource": {"type": "prometheus", "uid": "prometheus"},
            "gridPos": {"x": 0 if wide else (i % 2) * 12, "y": (i // 2) * 8, "w": 12, "h": 8},
            "fieldConfig": {"defaults": {"unit": unit}, "overrides": []},
            "targets": [{"refId": "A", "expr": expr}]}


OUT.mkdir(parents=True, exist_ok=True)
for uid, (title, panels) in DASHBOARDS.items():
    items = [panel(i, *p) for i, p in enumerate(panels)]
    if uid == "event-bus":
        items.append({"id": 99, "title": "Помилки споживачів і outbox (Loki)", "type": "logs", "datasource": {"type": "loki", "uid": "loki"},
                      "gridPos": {"x": 0, "y": 8, "w": 24, "h": 10},
                      "targets": [{"refId": "A", "expr": '{service_name=~".+"} |~ "outbox|Споживач"'}]})
    dash = {"uid": uid, "title": title, "schemaVersion": 39, "refresh": "10s", "time": {"from": "now-1h", "to": "now"}, "panels": items}
    (OUT / f"{uid}.json").write_text(json.dumps(dash, ensure_ascii=False, indent=2), encoding="utf-8")
