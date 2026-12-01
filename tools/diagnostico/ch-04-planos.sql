-- Execute como DBA de teste em FREEPDB1. Usa o tomador mais frequente da carga de volume.
SET PAGESIZE 500
SET LINESIZE 220
SET TIMING OFF
SET SERVEROUTPUT OFF
WHENEVER SQLERROR EXIT SQL.SQLCODE
ALTER SESSION SET CURRENT_SCHEMA = NFSE_OWNER;
ALTER SESSION SET STATISTICS_LEVEL = ALL;

VARIABLE doc_num NUMBER
VARIABLE doc_txt VARCHAR2(14)
VARIABLE ini VARCHAR2(10)
VARIABLE fim VARCHAR2(10)
VARIABLE limite NUMBER
VARIABLE deslocamento NUMBER

BEGIN
    :doc_txt := '11444777000161';
    :doc_num := 11444777000161;
    :ini := '2026-09-01';
    :fim := '2026-10-01';
    :limite := 51;
    :deslocamento := 0;
END;
/

-- Primeira variante: filtros e hint da vers?o original.
-- Exibe s? IDs para evitar imprimir XML e textos longos, mantendo join, ordena??o e pagina??o.
PROMPT CH-04 original
SELECT * FROM (
    SELECT a.*, ROWNUM rn FROM (
        SELECT /*+ FULL(n) */ n.ID, n.NUMERO, n.DT_EMISSAO, n.VALOR_ISS, p.DOCUMENTO
        FROM NFSE n JOIN CONTRIBUINTES p ON p.ID = n.PRESTADOR_ID
        WHERE n.TOMADOR_DOCUMENTO = :doc_num
          AND TRUNC(n.DT_EMISSAO) >= TO_DATE(:ini, 'YYYY-MM-DD')
          AND TRUNC(n.DT_EMISSAO) < TO_DATE(:fim, 'YYYY-MM-DD')
        ORDER BY n.DT_EMISSAO, n.ID
    ) a WHERE ROWNUM <= :limite
) WHERE rn > :deslocamento;
SELECT * FROM TABLE(DBMS_XPLAN.DISPLAY_CURSOR(NULL, NULL, 'ALLSTATS LAST +PREDICATE'));

PROMPT CH-04 corrigido
SELECT * FROM (
    SELECT a.*, ROWNUM rn FROM (
        SELECT n.ID, n.NUMERO, n.DT_EMISSAO, n.VALOR_ISS, p.DOCUMENTO
        FROM NFSE n JOIN CONTRIBUINTES p ON p.ID = n.PRESTADOR_ID
        WHERE n.TOMADOR_DOCUMENTO = :doc_txt
          AND n.DT_EMISSAO >= TO_DATE(:ini, 'YYYY-MM-DD')
          AND n.DT_EMISSAO < TO_DATE(:fim, 'YYYY-MM-DD')
        ORDER BY n.DT_EMISSAO, n.ID
    ) a WHERE ROWNUM <= :limite
) WHERE rn > :deslocamento
ORDER BY rn;
SELECT * FROM TABLE(DBMS_XPLAN.DISPLAY_CURSOR(NULL, NULL, 'ALLSTATS LAST +PREDICATE'));
EXIT
