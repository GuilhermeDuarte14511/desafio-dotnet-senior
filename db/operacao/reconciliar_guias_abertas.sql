-- Uso SQL*Plus: @reconciliar_guias_abertas.sql 2026-07-01 2026-10-01
-- Intervalo [inicio, fim). Rodar auditoria antes e guardar o relatorio.
SET DEFINE ON
WHENEVER SQLERROR EXIT SQL.SQLCODE ROLLBACK
SET SERVEROUTPUT ON
DECLARE
    v_inicio DATE := TO_DATE('&1', 'FXYYYY-MM-DD');
    v_fim DATE := TO_DATE('&2', 'FXYYYY-MM-DD');
    v_total NUMBER := 0;
BEGIN
    IF v_fim <= v_inicio OR v_fim > ADD_MONTHS(v_inicio, 3) THEN
        RAISE_APPLICATION_ERROR(-20003, 'Informe intervalo de ate tres meses');
    END IF;

    FOR g IN (
        SELECT g.PRESTADOR_ID, g.COMPETENCIA
          FROM GUIAS g
          LEFT JOIN (
              SELECT PRESTADOR_ID, COMPETENCIA, SUM(VALOR_ISS) VALOR
                FROM NFSE
               WHERE COMPETENCIA >= v_inicio AND COMPETENCIA < v_fim
                 AND SITUACAO = 'N' AND ISS_RETIDO = 'N'
               GROUP BY PRESTADOR_ID, COMPETENCIA
          ) n ON n.PRESTADOR_ID = g.PRESTADOR_ID AND n.COMPETENCIA = g.COMPETENCIA
         WHERE g.COMPETENCIA >= v_inicio AND g.COMPETENCIA < v_fim
           AND g.SITUACAO = 'A' AND g.VALOR_ISS <> NVL(n.VALOR, 0)
         ORDER BY g.PRESTADOR_ID, g.COMPETENCIA
    ) LOOP
        PKG_GUIA.recalcular_guia(g.PRESTADOR_ID, g.COMPETENCIA);
        COMMIT;
        v_total := v_total + 1;
    END LOOP;
    DBMS_OUTPUT.PUT_LINE('Guias encaminhadas para recalculo: ' || v_total);
END;
/
EXIT
