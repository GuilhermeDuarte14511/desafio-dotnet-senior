#!/bin/bash
# Executado pelo entrypoint da imagem gvenzl/oracle-free (initdb.d) na primeira subida.
set -e
export LC_ALL=C
export NLS_LANG=.AL32UTF8
CONN="NFSE_OWNER/${APP_USER_PASSWORD}@//localhost:1521/FREEPDB1"
INICIO=$(date +%s)
for f in 01_schema 02_pkg_guia 03_pkg_nfse 04_triggers 05_seed_base 06_seed_volume; do
    echo "[init] $f.sql"
    sqlplus -s -L "$CONN" @/opt/nfse/db/$f.sql
done
for migration in /opt/nfse/db/migrations/V*__*.sql; do
    [[ -f "$migration" ]] || continue
    [[ "$migration" == *_rollback.sql ]] && continue
    echo "[init] $migration"
    sqlplus -s -L "$CONN" "@$migration"
done
echo "[init] concluido em $(( $(date +%s) - INICIO ))s"
