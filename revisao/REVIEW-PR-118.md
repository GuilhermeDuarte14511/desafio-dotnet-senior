# Revisão do PR #118 (`fix/lotes-ora-00001`)

**Decisão:** **Solicito alterações (Request Changes)** — não aprovo o merge para a release de quinta.

@rafael.sustentacao, obrigado por puxar os chamados do fechamento. A identificação da corrida na numeração (`UK_NFSE_NUMERO`), da corrida em `_resultados` e a preocupação em evitar DDL que trave `NFSE` fazem sentido, e os logs com protocolo/prestador ajudam no plantão.

Dito isso, o PR como está **quebra regra fiscal**, **piora o plano da consulta de serviços tomados**, **mantém a mistura de resultados entre lotes** e **consagra um bug de arredondamento no próprio teste unitário**. Abaixo detalho os bloqueadores e uma sugestão de como fatiar isso para destravar o fechamento com segurança.

---

## Bloqueadores (impedem o merge)

### 1. Numeração fiscal global com sequence quebra a regra da NFS-e (`db/03_pkg_nfse.sql` e `V001__seq_numero_nfse.sql`)
- A numeração da NFS-e precisa ser **sequencial por prestador, sem lacunas**. `SEQ_NFSE_NUMERO.NEXTVAL` compartilha o contador entre todos os prestadores e consome números em rollback.
- `CACHE 100` descarta até 99 números a cada restart, flush da shared pool ou troca de nó em RAC.
- Na migration `V001__seq_numero_nfse.sql`, fazer `SELECT NVL(MAX(NUMERO), 0) + 1` e em seguida `CREATE SEQUENCE ... START WITH` com o sistema no ar cria uma janela de corrida: notas emitidas entre a leitura e a ativação do package fazem a sequence nascer atrasada (`ORA-00001`), além de gerar um salto imediato para quase todos os prestadores.
- Sobre o argumento de desempenho no texto do PR: `SELECT MAX(NUMERO) FROM NFSE WHERE PRESTADOR_ID = :p` **não** varre todas as notas do prestador — `UK_NFSE_NUMERO (PRESTADOR_ID, NUMERO)` permite `INDEX RANGE SCAN (MIN/MAX)` em $O(\log N)$.
- **Como resolver:** manter a numeração por prestador dentro da transação da emissão, serializando o prestador no Oracle (`SELECT ... FROM CONTRIBUINTES WHERE ID = p_prestador_id FOR UPDATE`).

### 2. Unicidade do RPS continua sem garantia no banco e o retry de `ORA-00001` mascara erros (`ProcessadorLoteRps.cs`)
- A checagem `if (!_rps.Existe(...))` antes do `INSERT` tem janela TOCTOU. Com a sequence eliminando a colisão em `UK_NFSE_NUMERO`, duas sessões concorrentes para o mesmo RPS passam pelo `Existe`, inserem dois registros em `RPS` e geram **duas NFS-e para o mesmo RPS** (e o retry nunca entra). Além disso, no Oracle série vazia vira `NULL`, onde `SERIE = :serie` não encontra a linha.
- O loop de retry em `ORA-00001` não verifica qual constraint falhou: se um RPS for duplicado após criarmos a unicidade, ele vai tentar 3 vezes e devolver `E999` em vez de `E060`.
- `Thread.Sleep(new Random().Next(50, 200))` instancia `new Random()` dentro do loop: no .NET Framework 4.8 a seed vem de `Environment.TickCount`, então threads que colidem no mesmo milissegundo geram o mesmo atraso e colidem juntas novamente.
- **Como resolver:** criar índice único online `UK_RPS_IDENTIDADE (PRESTADOR_ID, NUMERO, SERIE)` em `RPS`, tratar `ORA-00001` especificamente dessa constraint como `E060` e remover o retry com sleep.

### 3. `_resultados` continua `static` compartilhado entre lotes (`ProcessadorLoteRps.cs`)
- O `lock (_resultados)` protege apenas `_resultados.Add(res)`. O `_resultados.Clear()` (início do lote) e a iteração ao montar os erros continuam desprotegidos.
- Mesmo travando todas as operações, a lista ainda é compartilhada pela classe: dois lotes simultâneos misturam os `ResultadoRps` e um lote apaga os erros do outro ao chamar `Clear()`, reproduzindo exatamente a reclamação de "retorno veio faltando RPS".
- **Como resolver:** remover o campo `static _resultados` e manter o estado dos erros isolado por execução de lote (e em `StringBuilder`, evitando concatenação quadrática em lote grande).

### 4. Ordem de deploy quebrada e rollback destrutivo (`db/03_pkg_nfse.sql`, `db/init.sh`, `V001__seq_numero_nfse_rollback.sql`)
- `db/03_pkg_nfse.sql` foi alterado diretamente (em vez de versionar o package na migration) e passa a referenciar `SEQ_NFSE_NUMERO`, que só é criada **depois** dos scripts base no `db/init.sh`. O `PKG_NFSE` compila com erro e `SQL*Plus` não aborta `CREATE OR REPLACE` por erro de compilação de PL/SQL sem verificação em `USER_ERRORS`.
- O rollback (`V001__seq_numero_nfse_rollback.sql`) executa apenas `DROP SEQUENCE SEQ_NFSE_NUMERO` sem restaurar o body anterior de `PKG_NFSE`, derrubando toda emissão de notas se precisar voltar atrás.
- **Como resolver:** toda alteração de objeto de banco deve entrar versionada em `db/migrations/`, validar `USER_ERRORS` ao final e restaurar o estado funcional completo no script de rollback.

### 5. Consulta de serviços tomados: o hint `INDEX` piora o plano e quebra CNPJ alfanumérico (`NfseRepositorio.cs`)
- A query continua enviando `:doc` como `OracleDbType.Int64` (`ValidadorDocumento.ParaNumero`) contra `TOMADOR_DOCUMENTO VARCHAR2(14)`. Isso obriga o Oracle a aplicar `TO_NUMBER(n.TOMADOR_DOCUMENTO)` em cada linha — o que:
  1. Impede `INDEX RANGE SCAN` em `IX_NFSE_TOMADOR_DT` mesmo com `/*+ INDEX(n IX_NFSE_TOMADOR_DT) */`, forçando um `INDEX FULL SCAN` + leitura aleatória na tabela `NFSE` (**pior do que o `FULL(n)` original**);
  2. Descarta zeros à esquerda na comparação;
  3. Vai explodir com `ORA-01722: invalid number` assim que existir qualquer CNPJ alfanumérico na tabela.
- `TRUNC(n.DT_EMISSAO)` também impede o uso da segunda coluna do índice composto `(TOMADOR_DOCUMENTO, DT_EMISSAO)`.
- Subir `CommandTimeout` para 120 s no `OracleHelper` apenas segura conexões e cursores por mais tempo sob carga sem resolver o consumo de banco.
- **Como resolver:** remover o hint e o timeout de 120 s, passar `:doc` como `OracleDbType.Varchar2` normalizado e usar intervalo semiaberto na coluna (`n.DT_EMISSAO >= :ini AND n.DT_EMISSAO < :fim`), comprovando a melhora com `DBMS_XPLAN.DISPLAY_CURSOR` antes e depois.

### 6. Cálculo do ISS continua em `Double` e o teste unitário foi alterado para aprovar o valor errado (`CalculoIss.vb`, `CalculoIssTests.cs`)
- Em `CalculoIss.vb`, trocar apenas o `MidpointRounding` mantendo `Dim valor As Double = CDbl(baseCalculo) * CDbl(aliquota)` **não resolve o erro de precisão binária**.
- Em `CalculoIssTests.cs` (linha 336 do diff), o teste `Iss_DuasCasas` foi trocado para:
  ```csharp
  Assert.AreEqual(37.03m, CalculoIss.CalcularValorIss(1234.50m, 0.03m, "S"));
  ```
  Matematicamente, `1234,50 × 0,03 = 37,035`. Com `MidpointRounding.AwayFromZero`, o resultado correto é **`37,04`**, não `37,03`. Ele só deu `37,03` porque em IEEE-754 `CDbl(1234.50) * CDbl(0.03) = 37.034999999999997` — ou seja, o teste passou a validar o bug.
- Nenhum dos 6 novos testes em `CalculoIssArredondamentoTests` exercita empate exato de meio centavo (`xxx.xx5`).
- Além disso, o CH-01 não está completo sem corrigir `PKG_GUIA.recalcular_guia` (que recalcula a partir de base × alíquota em vez de somar `NFSE.VALOR_ISS`) e levantar as guias históricas divergentes antes de reconciliar guias abertas.

---

## O que dá para aproveitar

- **Log operacional em `ProcessadorLoteRps.cs`:** incluir `prestadorId` e protocolo no log de processamento e a exceção completa no log interno (apenas garantindo que `ex.Message` do Oracle não vaze no XML de resposta do contribuinte).
- **Evitar locks longos em `NFSE`:** boa preocupação em não alterar a tabela grande no fechamento.

## Proposta para destravar a release de quinta

Para reduzir risco e facilitar revisão/rollback, sugiro **fatiar este PR em três PRs independentes**, um por chamado, cada um com teste que falha antes da correção no Oracle real:

1. **PR do CH-04 (menor risco, alto impacto imediato no banco):** remover hint + `TRUNC` + bind `Int64` em `NfseRepositorio.cs`, anexando `DBMS_XPLAN.DISPLAY_CURSOR` antes/depois (tomador frequente e seletivo) e teste de paginação/zero à esquerda.
2. **PR do CH-02:** migration com `UK_RPS_IDENTIDADE ONLINE` + lock do prestador no `PKG_NFSE.gerar_nfse` + isolamento de estado por lote no `ProcessadorLoteRps`, com testes multi-sessão no Oracle (concorrência, reenvio `E060` e rollback sem lacuna).
3. **PR do CH-01:** `Decimal.Round(..., MidpointRounding.AwayFromZero)` em `CalculoIss.vb`, `PKG_GUIA` somando `NFSE.VALOR_ISS`, auditoria histórica e script de reconciliação apenas de guias abertas (após validação da fiscalização).

Testar só um lote sequencial de 1.000 RPS não exercita concorrência nem o plano da consulta em volume; assim que os PRs vierem separados com as evidências no Oracle, priorizo a revisão no mesmo dia.
