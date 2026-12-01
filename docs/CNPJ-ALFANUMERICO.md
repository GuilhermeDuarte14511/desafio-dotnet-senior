# Evolução — CNPJ Alfanumérico (IN RFB nº 2.229/2024)

## Escopo e compatibilidade

A partir de julho de 2026, prestadores e tomadores podem possuir CNPJs alfanuméricos de 14 posições (`[0-9A-Z]{12}[0-9]{2}`), convivendo com os CNPJs puramente numéricos existentes sem quebra de contrato para clientes integrados.

## Regra de validação (`NotaCarioca.Dominio`)

- Em [ValidadorDocumento.vb](../legado/src/NotaCarioca.Dominio/ValidadorDocumento.vb):
  - `NormalizarCpfOuCnpj` remove máscara (`.`, `/`, `-`), converte letras ASCII `a-z` para maiúsculas e rejeita caracteres fora de `[0-9A-Za-z]` (preservando a tolerância legada a espaços internos em documentos puramente numéricos).
  - `ValidarCnpj` exige 14 caracteres, rejeita sequências de 14 caracteres idênticos (`00000000000000`, `11111111111111`), exige dígitos numéricos nas posições 13 e 14 (DVs) e calcula os dois dígitos verificadores em **módulo 11** usando `ASCII - 48` (`'0'=0`, `'9'=9`, `'A'=17`, ..., `'Z'=42`) com pesos `2..9` da direita para a esquerda, conforme o [manual oficial da Receita Federal](https://www.gov.br/receitafederal/pt-br/centrais-de-conteudo/publicacoes/documentos-tecnicos/cnpj).
  - `ValidarCpfOuCnpj(doc, ehCnpj)` valida a correspondência entre o documento e a tag XML (`<Cpf>` exige CPF de 11 dígitos; `<Cnpj>` exige CNPJ de 14 posições). Tag trocada retorna `E020` no lote e nas consultas.
- `SomenteDigitos` e `ParaNumero` foram mantidos com comportamento original para não quebrar eventuais chamadores legados.

## Persistência, consultas e serialização XML

- **`CONTRIBUINTES.DOCUMENTO` e `NFSE.TOMADOR_DOCUMENTO`:** já são `VARCHAR2(14)`. Passaram a receber e filtrar o documento normalizado como `OracleDbType.Varchar2`, preservando letras e zeros à esquerda (corrigindo também o bug de `TO_NUMBER` do CH-04).
- **`RPS` (`V003__cnpj_alfanumerico.sql`):**
  - A coluna legada `TOMADOR_CNPJ NUMBER(14)` foi **mantida intacta** para convivência com consumidores legados e deploy sem travar a tabela.
  - `V003` adiciona apenas `TOMADOR_CNPJ_TEXTO VARCHAR2(14)` anulável sem `DEFAULT` (alteração somente de metadado no Oracle 19c).
  - Na gravação ([RpsRepositorio.cs](../legado/src/NotaCarioca.Dados/RpsRepositorio.cs)):
    - CNPJ numérico novo é gravado em **`TOMADOR_CNPJ` e `TOMADOR_CNPJ_TEXTO`** (dual-write);
    - CNPJ alfanumérico é gravado em **`TOMADOR_CNPJ_TEXTO`**, com `TOMADOR_CNPJ = NULL`.
  - Consumidores que precisem ler a forma canônica de registros antigos e novos devem usar `COALESCE(TOMADOR_CNPJ_TEXTO, LPAD(TO_CHAR(TOMADOR_CNPJ), 14, '0'))`.
- **Serialização XML (`XmlNfseBuilder.CompNfse`):**
  - `PRESTADOR_DOC` já era serializado como texto integral (14 posições).
  - Para `TOMADOR_DOCUMENTO`: se o documento for puramente numérico, mantém a serialização legada (`long.TryParse` sem zeros à esquerda, preservando 100% os arquivos de referência em `tools/exemplos/*.resposta.xml`); se contiver letras, serializa as 14 posições completas em `<Cnpj>`.
- **Prestador na recepção e cancelamento:** continua identificado por `InscricaoMunicipal`, aceitando `<Cnpj>` alfanumérico no cabeçalho e ecoando-o escapado na confirmação de cancelamento.

## Testes

- **Unitários (`CnpjAlfanumericoTests` + `ValidadorDocumentoTests`):** cobrem o exemplo oficial do manual (`12.ABC.345/01DE-35`), casos do simulador RFB (`AH.S62.MGW/0001-14`, `00.000.000/E08G-12`), letras minúsculas, zeros à esquerda, DVs inválidos, letras no DV, acentos e símbolos inválidos.
- **Integração com Oracle (`DocumentoOracleTests`):** exercita prestador e tomador com CNPJs alfanuméricos distintos ponta a ponta (recepção → processamento → `ConsultarLoteRps` → `ConsultarNfse` → `ConsultarNfseServicoTomado` → `CancelarNfse`), preserva documentos numéricos com espaços e rejeita tag `<Cpf>`/`<Cnpj>` trocada com `E020`.

## Implantação, Fase 2 e Rollback

1. **Implantação (Expand):** aplicar `V003__cnpj_alfanumerico.sql` antes de publicar a nova versão da aplicação.
2. **Fase 2 futura (Backfill / Contract, fora do escopo imediato):** após migrar todos os consumidores de `RPS.TOMADOR_CNPJ` para `TOMADOR_CNPJ_TEXTO`, fazer backfill em lotes pequenos das linhas históricas onde `TOMADOR_CNPJ IS NOT NULL AND TOMADOR_CNPJ_TEXTO IS NULL`, criar índice caso alguma consulta passe a filtrar `RPS` por tomador, e só então marcar `TOMADOR_CNPJ` como `UNUSED`.
3. **Rollback (`U003__cnpj_alfanumerico.sql`):**
   - Interromper escritores antes da execução.
   - O script aborta com erro explícito se encontrar prestador alfanumérico em `CONTRIBUINTES` (`ORA-20009`), tomador sem representação numérica em `RPS` (`ORA-20007`) ou tomador alfanumérico em `NFSE` (`ORA-20008`, usando `TOMADOR_DOCUMENTO IS NOT NULL` para permitir `INDEX FAST FULL SCAN` em `IX_NFSE_TOMADOR_DT` em vez de varrer blocos da tabela `NFSE`).
   - Se já houver documentos alfanuméricos gravados, **não** remova a coluna nem faça downgrade para a aplicação antiga (que quebraria com `Convert.ToInt64` na consulta); suspenda apenas a entrada de novos CNPJs alfanuméricos se necessário e mantenha a leitura compatível.
