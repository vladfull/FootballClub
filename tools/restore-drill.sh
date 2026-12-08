#!/usr/bin/env bash
# Репетиція відновлення на момент часу на тимчасовому PostgreSQL 17: базова копія + архів WAL → відновлення до часу T.
# Запуск з кореня репозиторію: bash tools/restore-drill.sh. Робочий стек не змінюється.
set -euo pipefail
export MSYS_NO_PATHCONV=1
src=fc-drill-src; dst=fc-drill-dst; vol=fc-drill-vol
cleanup() { docker rm -f $src $dst >/dev/null 2>&1 || true; docker volume rm $vol >/dev/null 2>&1 || true; }
trap cleanup EXIT; cleanup
docker volume create $vol >/dev/null
docker run --rm -v $vol:/backup postgres:17 sh -c "mkdir -p /backup/wal && chown -R postgres:postgres /backup"
docker run -d --name $src -v $vol:/backup -e POSTGRES_PASSWORD=drill postgres:17 \
  -c archive_mode=on -c "archive_command=cp %p /backup/wal/%f" -c archive_timeout=60 >/dev/null
sql() { docker exec "$1" psql -U postgres -h 127.0.0.1 -tAc "$2"; }
until docker exec $src pg_isready -U postgres -h 127.0.0.1 >/dev/null 2>&1; do sleep 1; done
sql $src "CREATE TABLE orders(id serial primary key, note text); INSERT INTO orders(note) SELECT 'до копії' FROM generate_series(1,100000);" >/dev/null
docker exec -u postgres $src pg_basebackup -D /backup/base -Fp -Xn -c fast
sql $src "INSERT INTO orders(note) SELECT 'після копії' FROM generate_series(1,5000);" >/dev/null
sleep 2; target=$(sql $src "SELECT now()"); sleep 2
sql $src "DELETE FROM orders;" >/dev/null            # «аварія»: помилкове видалення
sql $src "SELECT pg_switch_wal();" >/dev/null; sleep 3
docker stop $src >/dev/null
echo "Цільовий час відновлення: $target"
start=$(date +%s)
docker run -d --name $dst -v $vol:/backup --entrypoint sh postgres:17 -c "
  cp -a /backup/base /tmp/data && chmod 700 /tmp/data &&
  printf \"restore_command = 'cp /backup/wal/%%f %%p'\nrecovery_target_time = '$target'\nrecovery_target_action = 'promote'\n\" >> /tmp/data/postgresql.auto.conf &&
  touch /tmp/data/recovery.signal && chown -R postgres:postgres /tmp/data && exec gosu postgres postgres -D /tmp/data" >/dev/null
for _ in $(seq 1 120); do
  [ "$(sql $dst 'SELECT pg_is_in_recovery()' 2>/dev/null || true)" = "f" ] && break; sleep 1
done
elapsed=$(( $(date +%s) - start ))
count=$(sql $dst "SELECT count(*) FROM orders")
echo "Відновлено рядків: $count (очікується 105000); час відновлення: ${elapsed} с"
[ "$count" = "105000" ] && echo "РЕПЕТИЦІЯ УСПІШНА" || { docker logs $dst | tail -20; exit 1; }
