SET DEFINE OFF
WHENEVER SQLERROR EXIT SQL.SQLCODE

CREATE OR REPLACE PACKAGE BODY PKG_GUIA AS
    PROCEDURE recalcular_guia(p_prestador_id NUMBER, p_competencia DATE) IS
        v_venc DATE := ADD_MONTHS(TRUNC(p_competencia, 'MM'), 1) + 9;
        v_prestador_id CONTRIBUINTES.ID%TYPE;
    BEGIN
        -- Serializa o primeiro insert e as recalculacoes concorrentes do prestador.
        -- O MERGE abre seu snapshot depois que o lock for obtido.
        SELECT ID INTO v_prestador_id FROM CONTRIBUINTES
         WHERE ID = p_prestador_id FOR UPDATE;

        MERGE INTO GUIAS g
        USING (SELECT v_prestador_id AS PRESTADOR_ID,
                      p_competencia AS COMPETENCIA,
                      NVL(SUM(n.VALOR_ISS), 0) AS VALOR
                 FROM NFSE n
                WHERE n.PRESTADOR_ID = v_prestador_id
                  AND n.COMPETENCIA = p_competencia
                  AND n.SITUACAO = 'N'
                  AND n.ISS_RETIDO = 'N') s
           ON (g.PRESTADOR_ID = s.PRESTADOR_ID AND g.COMPETENCIA = s.COMPETENCIA)
         WHEN MATCHED THEN
              UPDATE SET g.VALOR_ISS = s.VALOR, g.DT_ATUALIZACAO = SYSDATE
               WHERE g.SITUACAO = 'A'
         WHEN NOT MATCHED THEN
              INSERT (ID, PRESTADOR_ID, COMPETENCIA, VALOR_ISS, SITUACAO, DT_VENCIMENTO, DT_ATUALIZACAO)
              VALUES (SEQ_GUIAS.NEXTVAL, s.PRESTADOR_ID, s.COMPETENCIA, s.VALOR, 'A', v_venc, SYSDATE);
    END recalcular_guia;
END PKG_GUIA;
/
SHOW ERRORS PACKAGE BODY PKG_GUIA
DECLARE
    v_erros NUMBER;
BEGIN
    SELECT COUNT(*) INTO v_erros FROM USER_ERRORS
     WHERE NAME = 'PKG_GUIA' AND TYPE = 'PACKAGE BODY' AND ATTRIBUTE = 'ERROR';
    IF v_erros > 0 THEN RAISE_APPLICATION_ERROR(-20001, 'PKG_GUIA invalido'); END IF;
END;
/
EXIT
