SET DEFINE OFF
WHENEVER SQLERROR EXIT SQL.SQLCODE

CREATE OR REPLACE TRIGGER TRG_NFSE_SITUACAO_GUIA
FOR UPDATE OF SITUACAO ON NFSE
COMPOUND TRIGGER
    TYPE t_chave IS RECORD (prestador_id NUMBER, competencia DATE);
    TYPE t_chaves IS TABLE OF t_chave INDEX BY VARCHAR2(80);
    g_chaves t_chaves;

    AFTER EACH ROW IS
        v_chave VARCHAR2(80);
    BEGIN
        IF NVL(:OLD.SITUACAO, '?') <> NVL(:NEW.SITUACAO, '?') THEN
            v_chave := TO_CHAR(:NEW.PRESTADOR_ID, 'FM00000000000000000000000000000000000000')
                       || ':' || TO_CHAR(:NEW.COMPETENCIA, 'YYYYMMDDHH24MISS');
            g_chaves(v_chave).prestador_id := :NEW.PRESTADOR_ID;
            g_chaves(v_chave).competencia := :NEW.COMPETENCIA;
        END IF;
    END AFTER EACH ROW;

    AFTER STATEMENT IS
        v_chave VARCHAR2(80);
    BEGIN
        -- Uma vez por prestador e competencia, com ordem consistente de locks.
        v_chave := g_chaves.FIRST;
        WHILE v_chave IS NOT NULL LOOP
            PKG_GUIA.recalcular_guia(g_chaves(v_chave).prestador_id, g_chaves(v_chave).competencia);
            v_chave := g_chaves.NEXT(v_chave);
        END LOOP;
    END AFTER STATEMENT;
END TRG_NFSE_SITUACAO_GUIA;
/
SHOW ERRORS TRIGGER TRG_NFSE_SITUACAO_GUIA
DECLARE
    v_erros NUMBER;
BEGIN
    SELECT COUNT(*) INTO v_erros FROM USER_ERRORS
     WHERE NAME = 'TRG_NFSE_SITUACAO_GUIA' AND TYPE = 'TRIGGER' AND ATTRIBUTE = 'ERROR';
    IF v_erros > 0 THEN RAISE_APPLICATION_ERROR(-20002, 'TRG_NFSE_SITUACAO_GUIA invalido'); END IF;
END;
/
EXIT
