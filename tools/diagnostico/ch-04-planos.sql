-- Execute como DBA de teste em FREEPDB1 (ex.: sys/... as sysdba).
-- Compara o plano real da consulta de servicos tomados (CH-04) antes e depois,
-- usando a projecao completa da aplicacao (incluindo NUM_SUBSTITUIDORA) e binds DATE reais.
SET PAGESIZE 500
SET LINESIZE 220
SET TIMING OFF
SET SERVEROUTPUT ON
WHENEVER SQLERROR EXIT SQL.SQLCODE
ALTER SESSION SET CURRENT_SCHEMA = NFSE_OWNER;
ALTER SESSION SET STATISTICS_LEVEL = ALL;

DECLARE
    v_doc_num      NUMBER := 11444777000161;
    v_doc_txt      VARCHAR2(14) := '11444777000161';
    v_doc_seletivo VARCHAR2(14) := '01234567000195';
    v_ini          DATE := DATE '2026-09-01';
    v_fim          DATE := DATE '2026-10-01';
    v_ini_sel      DATE := DATE '2026-10-01';
    v_fim_sel      DATE := DATE '2026-11-01';
    v_limite       NUMBER := 51;
    v_deslocamento NUMBER := 0;
    v_qtd          NUMBER := 0;
    v_id           NUMBER;
    v_num          NUMBER;
    v_sql_id       VARCHAR2(13);
    v_child        NUMBER;
    rc             SYS_REFCURSOR;

    PROCEDURE imprimir_plano(p_titulo VARCHAR2) IS
    BEGIN
        SELECT prev_sql_id, prev_child_number INTO v_sql_id, v_child
          FROM v$session WHERE sid = SYS_CONTEXT('USERENV', 'SID');
        DBMS_OUTPUT.PUT_LINE(CHR(10) || '=== ' || p_titulo || ' (linhas=' || v_qtd || ') ===');
        FOR r IN (SELECT plan_table_output FROM TABLE(DBMS_XPLAN.DISPLAY_CURSOR(v_sql_id, v_child, 'ALLSTATS LAST +PREDICATE'))) LOOP
            DBMS_OUTPUT.PUT_LINE(r.plan_table_output);
        END LOOP;
    END;
BEGIN
    -- 1) Variante original: hint FULL(n), bind numerico em coluna VARCHAR2 e TRUNC(DT_EMISSAO).
    v_qtd := 0;
    FOR r IN (
        SELECT * FROM (
            SELECT a.*, ROWNUM RN FROM (
                SELECT /*+ FULL(n) CH04_ORIG_FREQ */
                       n.ID, n.PRESTADOR_ID, n.NUMERO, n.CODIGO_VERIFICACAO, n.DT_EMISSAO, n.COMPETENCIA,
                       n.ITEM_SERVICO, n.DISCRIMINACAO, n.VALOR_SERVICOS, n.VALOR_DEDUCOES, n.BASE_CALCULO,
                       n.ALIQUOTA, n.VALOR_ISS, n.ISS_RETIDO, n.TOMADOR_DOCUMENTO, n.TOMADOR_RAZAO,
                       n.SITUACAO, n.DT_CANCELAMENTO,
                       (SELECT s.NUMERO FROM NFSE s WHERE s.ID = n.NFSE_SUBSTITUIDORA_ID) AS NUM_SUBSTITUIDORA,
                       p.DOCUMENTO AS PRESTADOR_DOC, p.INSCRICAO_MUNICIPAL AS PRESTADOR_IM, p.RAZAO_SOCIAL AS PRESTADOR_RAZAO
                  FROM NFSE n JOIN CONTRIBUINTES p ON p.ID = n.PRESTADOR_ID
                 WHERE n.TOMADOR_DOCUMENTO = v_doc_num
                   AND TRUNC(n.DT_EMISSAO) >= v_ini AND TRUNC(n.DT_EMISSAO) < v_fim
                 ORDER BY n.DT_EMISSAO, n.ID
            ) a WHERE ROWNUM <= v_limite
        ) WHERE RN > v_deslocamento
    ) LOOP
        v_qtd := v_qtd + 1;
    END LOOP;
    SELECT sql_id, child_number INTO v_sql_id, v_child
      FROM v$sql
     WHERE sql_text LIKE '%CH04_ORIG_FREQ%' AND sql_text NOT LIKE '%v$sql%'
     ORDER BY last_active_time DESC
     FETCH FIRST 1 ROW ONLY;
    DBMS_OUTPUT.PUT_LINE(CHR(10) || '=== CH-04 ORIGINAL (tomador frequente 11444777000161, linhas=' || v_qtd || ') ===');
    FOR p IN (SELECT plan_table_output FROM TABLE(DBMS_XPLAN.DISPLAY_CURSOR(v_sql_id, v_child, 'ALLSTATS LAST +PREDICATE'))) LOOP
        DBMS_OUTPUT.PUT_LINE(p.plan_table_output);
    END LOOP;

    -- 2) Variante corrigida (tomador frequente): sem hint, bind VARCHAR2 e intervalo semiaberto em DT_EMISSAO.
    v_qtd := 0;
    FOR r IN (
        SELECT * FROM (
            SELECT a.*, ROWNUM RN FROM (
                SELECT /*+ CH04_FIX_FREQ */
                       n.ID, n.PRESTADOR_ID, n.NUMERO, n.CODIGO_VERIFICACAO, n.DT_EMISSAO, n.COMPETENCIA,
                       n.ITEM_SERVICO, n.DISCRIMINACAO, n.VALOR_SERVICOS, n.VALOR_DEDUCOES, n.BASE_CALCULO,
                       n.ALIQUOTA, n.VALOR_ISS, n.ISS_RETIDO, n.TOMADOR_DOCUMENTO, n.TOMADOR_RAZAO,
                       n.SITUACAO, n.DT_CANCELAMENTO,
                       (SELECT s.NUMERO FROM NFSE s WHERE s.ID = n.NFSE_SUBSTITUIDORA_ID) AS NUM_SUBSTITUIDORA,
                       p.DOCUMENTO AS PRESTADOR_DOC, p.INSCRICAO_MUNICIPAL AS PRESTADOR_IM, p.RAZAO_SOCIAL AS PRESTADOR_RAZAO
                  FROM NFSE n JOIN CONTRIBUINTES p ON p.ID = n.PRESTADOR_ID
                 WHERE n.TOMADOR_DOCUMENTO = v_doc_txt
                   AND n.DT_EMISSAO >= v_ini AND n.DT_EMISSAO < v_fim
                 ORDER BY n.DT_EMISSAO, n.ID
            ) a WHERE ROWNUM <= v_limite
        ) WHERE RN > v_deslocamento ORDER BY RN
    ) LOOP
        v_qtd := v_qtd + 1;
    END LOOP;
    SELECT sql_id, child_number INTO v_sql_id, v_child
      FROM v$sql
     WHERE sql_text LIKE '%CH04_FIX_FREQ%' AND sql_text NOT LIKE '%v$sql%'
     ORDER BY last_active_time DESC
     FETCH FIRST 1 ROW ONLY;
    DBMS_OUTPUT.PUT_LINE(CHR(10) || '=== CH-04 CORRIGIDO (tomador frequente 11444777000161, linhas=' || v_qtd || ') ===');
    FOR p IN (SELECT plan_table_output FROM TABLE(DBMS_XPLAN.DISPLAY_CURSOR(v_sql_id, v_child, 'ALLSTATS LAST +PREDICATE'))) LOOP
        DBMS_OUTPUT.PUT_LINE(p.plan_table_output);
    END LOOP;

    -- 3) Variante corrigida (tomador seletivo com zero a esquerda 01234567000195).
    v_qtd := 0;
    FOR r IN (
        SELECT * FROM (
            SELECT a.*, ROWNUM RN FROM (
                SELECT /*+ CH04_FIX_SEL */
                       n.ID, n.PRESTADOR_ID, n.NUMERO, n.CODIGO_VERIFICACAO, n.DT_EMISSAO, n.COMPETENCIA,
                       n.ITEM_SERVICO, n.DISCRIMINACAO, n.VALOR_SERVICOS, n.VALOR_DEDUCOES, n.BASE_CALCULO,
                       n.ALIQUOTA, n.VALOR_ISS, n.ISS_RETIDO, n.TOMADOR_DOCUMENTO, n.TOMADOR_RAZAO,
                       n.SITUACAO, n.DT_CANCELAMENTO,
                       (SELECT s.NUMERO FROM NFSE s WHERE s.ID = n.NFSE_SUBSTITUIDORA_ID) AS NUM_SUBSTITUIDORA,
                       p.DOCUMENTO AS PRESTADOR_DOC, p.INSCRICAO_MUNICIPAL AS PRESTADOR_IM, p.RAZAO_SOCIAL AS PRESTADOR_RAZAO
                  FROM NFSE n JOIN CONTRIBUINTES p ON p.ID = n.PRESTADOR_ID
                 WHERE n.TOMADOR_DOCUMENTO = v_doc_seletivo
                   AND n.DT_EMISSAO >= v_ini_sel AND n.DT_EMISSAO < v_fim_sel
                 ORDER BY n.DT_EMISSAO, n.ID
            ) a WHERE ROWNUM <= v_limite
        ) WHERE RN > v_deslocamento ORDER BY RN
    ) LOOP
        v_qtd := v_qtd + 1;
    END LOOP;
    SELECT sql_id, child_number INTO v_sql_id, v_child
      FROM v$sql
     WHERE sql_text LIKE '%CH04_FIX_SEL%' AND sql_text NOT LIKE '%v$sql%'
     ORDER BY last_active_time DESC
     FETCH FIRST 1 ROW ONLY;
    DBMS_OUTPUT.PUT_LINE(CHR(10) || '=== CH-04 CORRIGIDO (tomador seletivo 01234567000195, linhas=' || v_qtd || ') ===');
    FOR p IN (SELECT plan_table_output FROM TABLE(DBMS_XPLAN.DISPLAY_CURSOR(v_sql_id, v_child, 'ALLSTATS LAST +PREDICATE'))) LOOP
        DBMS_OUTPUT.PUT_LINE(p.plan_table_output);
    END LOOP;
END;
/
EXIT
