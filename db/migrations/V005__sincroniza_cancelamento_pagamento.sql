SET DEFINE OFF
WHENEVER SQLERROR EXIT SQL.SQLCODE
ALTER SESSION SET DDL_LOCK_TIMEOUT = 5;

CREATE OR REPLACE PACKAGE BODY PKG_NFSE AS

    PROCEDURE gerar_nfse(p_rps_id             NUMBER,
                         p_prestador_id       NUMBER,
                         p_competencia        DATE,
                         p_item               VARCHAR2,
                         p_discriminacao      VARCHAR2,
                         p_valor_servicos     NUMBER,
                         p_valor_deducoes     NUMBER,
                         p_aliquota           NUMBER,
                         p_valor_iss          NUMBER,
                         p_iss_retido         VARCHAR2,
                         p_tomador_doc        VARCHAR2,
                         p_tomador_razao      VARCHAR2,
                         o_nfse_id        OUT NUMBER,
                         o_numero         OUT NUMBER,
                         o_codigo_verificacao OUT VARCHAR2) IS
        v_numero NUMBER;
        v_prestador_id CONTRIBUINTES.ID%TYPE;
        v_nota RPS.NFSE_ID%TYPE;
    BEGIN
        -- O lock pertence a mesma transacao que efetiva a nota e o vinculo.
        SELECT ID INTO v_prestador_id FROM CONTRIBUINTES
         WHERE ID = p_prestador_id FOR UPDATE;
        SELECT NFSE_ID INTO v_nota FROM RPS
         WHERE ID = p_rps_id AND PRESTADOR_ID = v_prestador_id FOR UPDATE;
        IF v_nota IS NOT NULL THEN
            RAISE_APPLICATION_ERROR(-20060, 'RPS ja possui NFS-e');
        END IF;

        -- numeracao sequencial por prestador, sem buracos (exigencia fiscal)
        SELECT NVL(MAX(NUMERO), 0) + 1
          INTO v_numero
          FROM NFSE
         WHERE PRESTADOR_ID = p_prestador_id;

        o_nfse_id := SEQ_NFSE.NEXTVAL;
        o_numero := v_numero;
        o_codigo_verificacao := DBMS_RANDOM.STRING('X', 9);

        INSERT INTO NFSE (ID, PRESTADOR_ID, NUMERO, CODIGO_VERIFICACAO, DT_EMISSAO, COMPETENCIA, ITEM_SERVICO,
                          DISCRIMINACAO, VALOR_SERVICOS, VALOR_DEDUCOES, BASE_CALCULO, ALIQUOTA, VALOR_ISS,
                          ISS_RETIDO, TOMADOR_DOCUMENTO, TOMADOR_RAZAO, SITUACAO, RPS_ID)
        VALUES (o_nfse_id, p_prestador_id, o_numero, o_codigo_verificacao, SYSDATE, p_competencia, p_item,
                p_discriminacao, p_valor_servicos, p_valor_deducoes, p_valor_servicos - p_valor_deducoes,
                p_aliquota, p_valor_iss, p_iss_retido, p_tomador_doc, p_tomador_razao, 'N', p_rps_id);

        UPDATE RPS SET NFSE_ID = o_nfse_id WHERE ID = p_rps_id;
    END gerar_nfse;

    PROCEDURE cancelar_nfse(p_prestador_id NUMBER,
                            p_numero       NUMBER,
                            p_motivo       VARCHAR2,
                            o_codigo_erro  OUT VARCHAR2) IS
        v_situacao    NFSE.SITUACAO%TYPE;
        v_competencia NFSE.COMPETENCIA%TYPE;
        v_nota_id       NFSE.ID%TYPE;
        v_prestador_id  CONTRIBUINTES.ID%TYPE;
        v_guia_id       GUIAS.ID%TYPE;
        v_situacao_guia GUIAS.SITUACAO%TYPE;
    BEGIN
        o_codigo_erro := NULL;

        BEGIN
            SELECT ID
              INTO v_nota_id
              FROM NFSE
             WHERE PRESTADOR_ID = p_prestador_id
               AND NUMERO = p_numero
               FOR UPDATE;
        EXCEPTION
            WHEN NO_DATA_FOUND THEN
                o_codigo_erro := 'E050';
                RETURN;
        END;

        SELECT SITUACAO, COMPETENCIA
          INTO v_situacao, v_competencia
          FROM NFSE
         WHERE ID = v_nota_id;

        IF v_situacao = 'C' THEN
            RETURN;
        END IF;

        IF v_situacao = 'S' THEN
            o_codigo_erro := 'E051';
            RETURN;
        END IF;

        IF NOT (SYSDATE < ADD_MONTHS(v_competencia, 1) + 10) THEN
            o_codigo_erro := 'E052';
            RETURN;
        END IF;

        -- Ordem do trigger de situacao: nota, prestador e guia.
        -- O prestador tambem protege o caso em que a guia ainda nao existe.
        SELECT ID INTO v_prestador_id FROM CONTRIBUINTES
         WHERE ID = p_prestador_id FOR UPDATE;

        BEGIN
            SELECT ID INTO v_guia_id FROM GUIAS
             WHERE PRESTADOR_ID = v_prestador_id AND COMPETENCIA = v_competencia
             FOR UPDATE;

            -- Ler em outra instrucao para enxergar o pagamento que acabou de confirmar.
            SELECT SITUACAO INTO v_situacao_guia FROM GUIAS WHERE ID = v_guia_id;
        EXCEPTION
            WHEN NO_DATA_FOUND THEN
                v_situacao_guia := NULL;
        END;

        IF v_situacao_guia = 'P' THEN
            o_codigo_erro := 'E053';
            RETURN;
        END IF;

        UPDATE NFSE
           SET SITUACAO = 'C',
               DT_CANCELAMENTO = SYSDATE,
               MOTIVO_CANCELAMENTO = SUBSTR(p_motivo, 1, 255)
         WHERE ID = v_nota_id;
    END cancelar_nfse;

END PKG_NFSE;
/

SHOW ERRORS PACKAGE BODY PKG_NFSE
DECLARE
    v_erros NUMBER;
BEGIN
    SELECT COUNT(*) INTO v_erros FROM USER_ERRORS
     WHERE NAME = 'PKG_NFSE' AND TYPE = 'PACKAGE BODY' AND ATTRIBUTE = 'ERROR';
    IF v_erros > 0 THEN RAISE_APPLICATION_ERROR(-20004, 'PKG_NFSE invalido'); END IF;
END;
/
EXIT
