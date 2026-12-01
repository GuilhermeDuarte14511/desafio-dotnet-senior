# Ensaios complementares em Oracle 19c

Os ensaios usaram código da `main` em `9d4b2fd`, Oracle Database 19c 19.3 e um esquema descartável com a carga sintética do desafio. O IIS Express carregou os assemblies `net48` da entrega por meio de um ASMX de teste. O segundo host foi o SOAP .NET 8 da réplica em Docker.

## Recepção e processamento no IIS Express

O WSDL respondeu com HTTP 200. Alguns lotes de um a cinco RPS chegaram a emitir notas. Requisições de dez, vinte e cem itens do gerador também foram enviadas, mas o Oracle retornou `ORA-01013` no bind do CLOB nessas amostras, inclusive após retirar os acentos do XML. Dois lotes pequenos receberam protocolo e ficaram em situação 2, com o mesmo erro ao ler o CLOB no worker.

O mesmo XML de dez itens falhou na inserção em um executável `net48` fora do IIS. O trace do ODP.NET mostrou uma `FileLoadException` em `TTCLob.Process_RPA_Message` antes de devolver `ORA-01013`. O driver pediu `System.Runtime.CompilerServices.Unsafe` na versão de assembly `6.0.1.0`, mas o diretório `bin` tinha a versão `6.0.3.0`. O MSTest já tinha um redirecionamento gerado no arquivo de configuração, por isso os testes de leitura e gravação do CLOB passaram.

Nos hosts ASP.NET .NET Framework que publiquem esse mesmo conjunto de assemblies, adicione o redirecionamento abaixo à seção `runtime` do `Web.config` do aplicativo. Confirme a versão do assembly efetivamente publicado antes de usar o valor. No executável de teste, o mesmo XML que gerava `ORA-01013` foi aceito e recebeu protocolo depois da inclusão do redirecionamento no `.exe.config`.

```xml
<runtime>
  <assemblyBinding xmlns="urn:schemas-microsoft-com:asm.v1">
    <dependentAssembly>
      <assemblyIdentity name="System.Runtime.CompilerServices.Unsafe"
                        publicKeyToken="b03f5f7f11d50a3a"
                        culture="neutral" />
      <bindingRedirect oldVersion="0.0.0.0-6.0.3.0" newVersion="6.0.3.0" />
    </dependentAssembly>
  </assemblyBinding>
</runtime>
```

No IIS Express, já com o redirecionamento, dois lotes de 10 mil itens enviados pelo SOAP terminaram em **33,9 s** no total. O Oracle registrou **20 amostras** com os dois protocolos em situação 2. Cada protocolo terminou com 10 mil notas vinculadas.

Em seguida, o mesmo host recebeu dois lotes de 50 mil itens pelo SOAP. Os dois protocolos terminaram com **100 mil notas emitidas no total**, sem lacunas nem duplicidades. O tempo até a conclusão do par foi de **327,5 s** e o pico de memória residente do processo na série foi de aproximadamente **775 MiB**. O agendador processou um protocolo por vez nessa rodada. O ensaio valida a recepção e a emissão de lotes grandes após o redirecionamento. A execução simultânea no IIS Express foi observada na rodada de 10 mil por lote.

## Lotes concorrentes no host SOAP .NET 8

Os pares foram enviados em paralelo, com as duas requisições liberadas pela mesma barreira e XML preparado antes da medição. O tempo vai da liberação até a observação dos dois estados finais. A consulta ao Oracle conferiu as NFS-e vinculadas a cada protocolo.

| Cenário | Tempo do par | Resultado |
| --- | ---: | --- |
| Dois lotes de 10 mil, prestadores distintos, três rodadas | 22,648 s / 22,588 s / 22,562 s | 20 mil notas por rodada. Houve amostras dos dois protocolos em situação 2 em todas as rodadas. |
| Dois lotes de 10 mil, mesmo prestador | 25,754 s | 20 mil notas do par, com os dois protocolos em situação 2 na mesma amostra. |
| Dois lotes de 50 mil, prestadores distintos | 174,158 s | 100 mil notas. As recepções duraram cerca de 3,1 s cada. Um único protocolo ficou em situação 2 por amostra. |

O pico RSS do host durante a série foi de aproximadamente **1.171,4 MiB**. O par grande com envio simultâneo pelo SOAP validou a recepção de dois envelopes de 44.316.850 bytes. O agendador pode encontrar só um protocolo pendente no início de uma varredura, o que explica por que enviar em paralelo e processar em paralelo são verificações distintas.

Em uma segunda rodada, com o host parado, copiei os dois XMLs de 50 mil itens para novos protocolos e prestadores, enfileirando ambos no mesmo commit. Da partida do host à confirmação dos dois resultados foram **88,1 s**. O Oracle registrou **39 amostras** com os dois protocolos em situação 2. Cada prestador teve exatamente 50 mil notas distintas, numeradas de 1 a 50 mil. O pico RSS do host foi de **503,4 MiB**. Essa rodada começa com o CLOB já gravado, portanto o tempo e o pico não incluem a recepção SOAP. Uma suíte curta no Oracle Free rodou na mesma máquina durante parte da medição.

## Migrações sob tráfego SQL

O ensaio aplicou V001 a V005 em um esquema iniciado a partir dos scripts e da carga originais. Uma sessão separada alternava consultas em `NFSE` e atualizações sem mudança de valor em uma linha de `GUIAS`. Na passagem de V003 a V005, terminaram três ciclos do cliente SQL, todos com sucesso. Os tempos de aproximadamente 1,1 s por script incluem a abertura do SQL*Plus e se referem a esse tráfego leve.

Para testar contenção, outra sessão bloqueou `RPS` em modo row exclusive durante V003. O Oracle mostrou a sessão DDL aguardando em `blocking txn id for DDL`. Apesar de `DDL_LOCK_TIMEOUT = 5`, uma tentativa retornou com sucesso depois de cerca de 32 s, após a liberação do lock. Em outra, o cliente foi interrompido após 45 s. A coluna apareceu depois que o lock foi liberado. Antes de repetir uma migração após timeout do cliente, confirme a situação da sessão e consulte o dicionário para conferir quais alterações chegaram ao banco.

No ensaio após liberar o lock, as alterações foram aplicadas. A contagem e a soma do ISS antes e depois do DDL ficaram em **2.000.412 notas e 622.666.988,55**, com zero objetos inválidos. A aplicação dos scripts passou na réplica. Ainda falta medir a janela com volume e concorrência representativos de produção.

## Cancelamento e pagamento

`Ch05_CancelamentoEsperaCommitOuRollbackDoPagamento` usa duas transações Oracle e uma terceira sessão para observar o ponto de bloqueio. Com commit do pagamento, recebe `E053`, mantém a nota ativa e preserva o valor da guia paga. Com rollback do pagamento, conclui o cancelamento, mantém a guia aberta e recalcula o ISS para zero. O escritor do teste é um `UPDATE` transacional em `GUIAS`. O serviço municipal de pagamentos e seu ambiente de testes não fazem parte da réplica.

## Suítes

No Windows, a suíte completa passou em Oracle Free e Oracle 19c. Em cada banco, foram **55 testes aprovados em `net8.0`** e **51 em `net48`**, com o teste de mês por extenso ignorado em ambos os alvos. O teste de leitura e gravação do CLOB e os cenários de commit e rollback de pagamento rodaram nos dois alvos. A integração `net48` foi local. O workflow do GitHub Actions roda os unitários em Windows e a integração em `net8.0` no Linux.
