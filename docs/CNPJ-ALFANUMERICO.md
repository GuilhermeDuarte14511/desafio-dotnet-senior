# CNPJ alfanumérico

O validador VB.NET aceita letras de A a Z e algarismos nas primeiras 12 posições do CNPJ. Os dois dígitos verificadores são numéricos. O cálculo segue módulo 11 com ASCII menos 48 e roda localmente em ambos os alvos .NET. Os testes usam o exemplo do manual e um CNPJ fictício do simulador. [Manual e código de referência da Receita Federal](https://www.gov.br/receitafederal/pt-br/centrais-de-conteudo/publicacoes/documentos-tecnicos/cnpj) · [Simulador da Receita Federal](https://www.gov.br/pt-br/servicos/simulador-cnpj-alfanumerico)

CPF e CNPJ numéricos continuam aceitando a máscara e espaços internos. O CNPJ alfanumérico aceita máscara e letras minúsculas. No RPS e nas consultas, a tag `<Cpf>` exige CPF e `<Cnpj>` exige CNPJ. Um documento na tag errada gera `E020`. A inscrição municipal continua identificando o prestador na recepção e no cancelamento.

O Oracle armazena e consulta o documento normalizado como texto, com zeros à esquerda. O XML da nota mantém as 14 posições do CNPJ alfanumérico. Para documentos numéricos do tomador, o XML mantém a serialização legada sem zeros à esquerda.

`CONTRIBUINTES.DOCUMENTO` e `NFSE.TOMADOR_DOCUMENTO` já são textuais. V003 acrescenta uma coluna textual anulável ao RPS e mantém a coluna numérica para clientes legados. CNPJs numéricos novos são gravados nas duas colunas. CNPJs alfanuméricos usam a coluna textual. Para um consumidor de dados históricos que precise da representação canônica, use `COALESCE(TOMADOR_CNPJ_TEXTO, LPAD(TO_CHAR(TOMADOR_CNPJ), 14, '0'))`.

`DocumentoOracleTests` usa CNPJs diferentes para prestador e tomador. O teste passa pela recepção, emissão, consultas e cancelamento, e confere no Oracle a situação cancelada e os documentos dos dois participantes.

## Implantação e rollback

Aplique V003 antes de publicar a aplicação. Para executar U003, interrompa antes os processos que gravam RPS e NFS-e. O script bloqueia a alteração se encontrar um documento sem representação numérica em RPS (`ORA-20007`) ou um tomador alfanumérico em NFSE (`ORA-20008`), inclusive quando a nota foi importada sem RPS.

Se houver um bloqueio, preserve o esquema e mantenha uma versão da aplicação que consiga ler esses documentos. A versão original converte o documento do tomador em número ao consultar a NFS-e e falha ao ler um valor alfanumérico. Se for preciso interromper a entrada do novo formato, suspenda a entrada na origem e mantenha a leitura das notas já emitidas.
