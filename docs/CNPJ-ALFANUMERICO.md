# CNPJ alfanumérico

O validador VB.NET aceita as primeiras 12 posições alfanuméricas e mantém os dois dígitos verificadores numéricos. O cálculo segue módulo 11 com ASCII menos 48. Preserve os zeros à esquerda, normalize a máscara e use texto nos parâmetros Oracle e nas respostas XML. As integrações por inscrição municipal continuam usando a mesma identificação em recepção e cancelamento. [Manual de cálculo da Receita Federal](https://www.gov.br/receitafederal/pt-br/centrais-de-conteudo/publicacoes/documentos-tecnicos/cnpj).

`CONTRIBUINTES.DOCUMENTO` e `NFSE.TOMADOR_DOCUMENTO` já são textuais. V003 acrescenta uma coluna textual anulável ao RPS e mantém a coluna numérica para clientes legados. CNPJs numéricos novos são gravados nas duas colunas. CNPJs alfanuméricos usam a coluna textual. Para um consumidor de dados históricos que precise da representação canônica, use `COALESCE(TOMADOR_CNPJ_TEXTO, LPAD(TO_CHAR(TOMADOR_CNPJ), 14, '0'))`.

Execute `CnpjAlfanumericoTests` e `DocumentoOracleTests`. O teste de integração usa prestador e tomador alfanuméricos na recepção, emissão, consultas e cancelamento. V003 deve preceder o deploy. O rollback bloqueia a remoção da coluna quando já houver CNPJs sem representação numérica. Nesse cenário, preserve a coluna e planeje a volta da aplicação sem perda de dados.
