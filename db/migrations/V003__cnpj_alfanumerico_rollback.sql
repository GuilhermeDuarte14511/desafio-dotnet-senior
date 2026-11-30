SET DEFINE OFF
WHENEVER SQLERROR EXIT FAILURE
ALTER SESSION SET DDL_LOCK_TIMEOUT = 5;

DECLARE
    v_registros NUMBER;
BEGIN
    SELECT COUNT(*) INTO v_registros
      FROM RPS
     WHERE TOMADOR_CNPJ_TEXTO IS NOT NULL
       AND TOMADOR_CNPJ IS NULL
       AND ROWNUM = 1;
    IF v_registros > 0 THEN
        RAISE_APPLICATION_ERROR(-20007, 'Preserve a coluna: ha CNPJs sem representacao numerica em RPS.');
    END IF;
END;
/

-- Executar apenas apos retirar a aplicacao nova e desativar a entrada alfanumerica.
-- SET UNUSED remove a coluna do dicionario sem percorrer toda a tabela para apagar o dado.
ALTER TABLE RPS SET UNUSED (TOMADOR_CNPJ_TEXTO);
EXIT
