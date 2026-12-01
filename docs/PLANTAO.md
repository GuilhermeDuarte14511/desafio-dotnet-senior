# Runbook de Plantão — Nota Carioca

Guia rápido de diagnóstico para incidentes em produção. Antes de qualquer intervenção, anote **protocolo**, **inscrição municipal**, **competência**, **horário de início** e se o sintoma atinge um ou múltiplos prestadores. Nunca grave o XML completo do contribuinte em log público/chamado.

---

## 1. Guia divergente das notas ou cancelamento não refletido (CH-01 / CH-05)

**Verificar primeiro:** comparar `GUIAS.VALOR_ISS` com a soma do ISS gravado nas notas normais e não retidas.

```sql
SELECT c.INSCRICAO_MUNICIPAL,
       g.COMPETENCIA,
       g.SITUACAO AS SITUACAO_GUIA,
       g.VALOR_ISS AS VALOR_GUIA,
       NVL(SUM(n.VALOR_ISS), 0) AS SOMA_ISS_NOTAS,
       g.VALOR_ISS - NVL(SUM(n.VALOR_ISS), 0) AS DIFERENCA
  FROM CONTRIBUINTES c
  JOIN GUIAS g ON g.PRESTADOR_ID = c.ID
  LEFT JOIN NFSE n
    ON n.PRESTADOR_ID = c.ID
   AND n.COMPETENCIA  = g.COMPETENCIA
   AND n.SITUACAO     = 'N'
   AND n.ISS_RETIDO   = 'N'
 WHERE c.INSCRICAO_MUNICIPAL = :im
   AND g.COMPETENCIA = TO_DATE(:competencia_yyyy_mm, 'YYYY-MM')
 GROUP BY c.INSCRICAO_MUNICIPAL, g.COMPETENCIA, g.SITUACAO, g.VALOR_ISS;
```

- **Nunca altere `NFSE.VALOR_ISS`** (documento fiscal emitido é imutável) nem altere **`GUIAS` com `SITUACAO = 'P'`** (encaminhe divergência em guia paga à área fiscal).
- Se `SITUACAO_GUIA = 'A'` e houver diferença em apenas uma competência, confirme se `TRG_NFSE_SITUACAO_GUIA` e `PKG_GUIA` estão `VALID` (`USER_OBJECTS`).
- Para levantamento amplo em produção, rode [db/operacao/auditar_guias.sql](../db/operacao/auditar_guias.sql) em réplica analítica e só aplique [db/operacao/reconciliar_guias_abertas.sql](../db/operacao/reconciliar_guias_abertas.sql) em janelas de até 3 meses após aceite fiscal.
- Se houve reclamação de nota cancelada com guia paga, confira `DT_CANCELAMENTO` vs `GUIAS.DT_ATUALIZACAO` e verifique se a versão de `PKG_NFSE` da `V005` está ativa.

---

## 2. Lote travado em situação 2, `ORA-00001` ou retorno incompleto (CH-02 / CH-03)

**Verificar primeiro:** estado do lote, progresso de emissão e se existe worker segurando a trava em `LOTES_RPS_EXECUCAO`.

```sql
SELECT l.PROTOCOLO, l.PRESTADOR_ID, l.QTD_RPS, l.SITUACAO,
       l.DT_RECEBIMENTO, l.DT_PROCESSAMENTO,
       (SELECT COUNT(*) FROM RPS r WHERE r.PROTOCOLO = l.PROTOCOLO) AS RPS_GRAVADOS,
       (SELECT COUNT(*) FROM RPS r WHERE r.PROTOCOLO = l.PROTOCOLO AND r.NFSE_ID IS NOT NULL) AS NOTAS_EMITIDAS,
       CASE WHEN EXISTS (SELECT 1 FROM LOTES_RPS_EXECUCAO e WHERE e.PROTOCOLO = l.PROTOCOLO)
            THEN 'EM_EXECUCAO' ELSE 'SEM_CONTROLE' END AS CONTROLE
  FROM LOTES_RPS l
 WHERE l.PROTOCOLO = :protocolo;
```

- **Lote em `SITUACAO = 2` com `CONTROLE = 'EM_EXECUCAO'`:** cheque se há sessão ativa segurando o lock da linha (via DBA em `V$LOCK` / `V$SESSION` filtrando `LOTES_RPS_EXECUCAO`). Se o worker caiu/reciclou, a sessão Oracle libera o lock e o próximo ciclo retoma automaticamente a partir dos RPS ainda não emitidos (preservando os já vinculados via `ORDEM_LOTE`).
- **Lote preso em `SITUACAO = 2` com `CONTROLE = 'SEM_CONTROLE'`:** lote originado antes da `V004` — não tem retomada automática; audite `RPS_GRAVADOS` vs `QTD_RPS` antes de qualquer reprocessamento.
- **Lote em loop de falha repetida (poison pill):** verifique o log do host para o protocolo (ex.: XML corrompido ou erro permanente de dados) antes de intervir manualmente.
- **`ORA-00001` nos logs:** identifique **qual constraint** disparou antes de agir:
  - `UK_RPS_IDENTIDADE`: reenvio de RPS já emitido (deve virar `E060` ou reaproveitamento em retomada).
  - `UK_NFSE_NUMERO`: indica regressão/bypass do lock em `CONTRIBUINTES` no `PKG_NFSE.gerar_nfse`.
  - Verifique se há lacuna na numeração do prestador:
    ```sql
    SELECT COUNT(*) AS TOTAL_NOTAS, MIN(NUMERO) AS MENOR, MAX(NUMERO) AS MAIOR
      FROM NFSE
     WHERE PRESTADOR_ID = :prestador_id;
    ```

---

## 3. Timeout ou pico de I/O em `ConsultarNfseServicoTomado` (CH-04)

**Não aumente `CommandTimeout` nem adicione hints antes de capturar o plano real.**

1. Colete tomador, período, página e `SQL_ID` da sessão lenta.
2. Inspecione o plano real e os predicados (procure por `TABLE ACCESS FULL NFSE`, `TO_NUMBER("N"."TOMADOR_DOCUMENTO")` ou `TRUNC("N"."DT_EMISSAO")`):

```sql
SELECT * FROM TABLE(DBMS_XPLAN.DISPLAY_CURSOR(:sql_id, :child_number, 'ALLSTATS LAST +PREDICATE'));
```

3. Verifique o estado do índice composto e a data das estatísticas:

```sql
SELECT INDEX_NAME, STATUS, LAST_ANALYZED, BLEVEL, LEAF_BLOCKS
  FROM USER_INDEXES
 WHERE TABLE_NAME = 'NFSE'
   AND INDEX_NAME IN ('IX_NFSE_TOMADOR_DT', 'IX_NFSE_PRESTADOR_COMP');
```

4. Se o índice está sendo usado (`INDEX RANGE SCAN IX_NFSE_TOMADOR_DT`), mas o `A-Rows` da tabela `NFSE` é muito alto (tomador gigante com dezenas de milhares de notas no mês), avalie com o DBA evoluir o índice para `(TOMADOR_DOCUMENTO, DT_EMISSAO, ID)` para eliminar o `SORT ORDER BY STOPKEY` nas primeiras páginas.

---

## 4. Checklist pós-migração e incidentes de deploy

```sql
-- 1. Objetos invalidos (esperado: 0 linhas)
SELECT OBJECT_TYPE, OBJECT_NAME, STATUS
  FROM USER_OBJECTS
 WHERE STATUS <> 'VALID';

-- 2. Indices invalidos ou UNUSABLE (esperado: 0 linhas)
SELECT TABLE_NAME, INDEX_NAME, STATUS
  FROM USER_INDEXES
 WHERE STATUS <> 'VALID';

-- 3. Lotes pendentes / travados
SELECT SITUACAO, COUNT(*) AS QTD
  FROM LOTES_RPS
 GROUP BY SITUACAO
 ORDER BY SITUACAO;
```

- **Timeout do cliente SQL\*Plus durante DDL:** nunca reexecute às cegas; confirme antes se a sessão ainda está ativa no Oracle ou se o objeto já foi criado/alterado no dicionário.
- **Erro `ORA-01013` em CLOB no IIS (.NET Framework 4.8):** confira o `bindingRedirect` de `System.Runtime.CompilerServices.Unsafe` no `Web.config` (detalhes em [ensaios-complementares.md](medicoes/ensaios-complementares.md)).
