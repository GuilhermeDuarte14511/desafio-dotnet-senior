SET DEFINE OFF
WHENEVER SQLERROR EXIT FAILURE
ALTER SESSION SET DDL_LOCK_TIMEOUT = 5;

DECLARE
    v_registros NUMBER;
BEGIN
    SELECT COUNT(*) INTO v_registros
      FROM RPS
     WHERE TOMADOR_CNPJ_TEXTO IS NOT NULL
       AND (TOMADOR_CNPJ IS NULL OR REGEXP_LIKE(TOMADOR_CNPJ_TEXTO, '[A-Za-z]', 'c'))
       AND ROWNUM = 1;
    IF v_registros > 0 THEN
        RAISE_APPLICATION_ERROR(-20007, 'Preserve a coluna: ha CNPJs sem representacao numerica em RPS.');
    END IF;

    SELECT COUNT(*) INTO v_registros
      FROM NFSE
     WHERE REGEXP_LIKE(TOMADOR_DOCUMENTO, '[A-Za-z]', 'c')
       AND ROWNUM = 1;
    IF v_registros > 0 THEN
        RAISE_APPLICATION_ERROR(-20008, 'Preserve o esquema e a aplicacao compativel: ha documentos alfanumericos em NFSE.');
    END IF;
END;
/

-- Interromper os escritores de RPS e NFSE antes de executar o script.
-- SET UNUSED remove a coluna do dicionario sem percorrer toda a tabela para apagar o dado.
ALTER TABLE RPS SET UNUSED (TOMADOR_CNPJ_TEXTO);
EXIT
