SET DEFINE OFF
WHENEVER SQLERROR EXIT FAILURE
ALTER SESSION SET DDL_LOCK_TIMEOUT = 5;

-- Coluna nullable sem default: acrescenta metadado e preserva os registros e a coluna legada.
ALTER TABLE RPS ADD (TOMADOR_CNPJ_TEXTO VARCHAR2(14));
EXIT
