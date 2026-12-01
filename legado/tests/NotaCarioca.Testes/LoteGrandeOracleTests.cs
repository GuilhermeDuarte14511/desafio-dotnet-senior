using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NotaCarioca.Dados;
using NotaCarioca.Servicos;
using Oracle.ManagedDataAccess.Client;

namespace NotaCarioca.Testes
{
    [TestClass]
    [TestCategory("Oracle")]
    [DoNotParallelize]
    public class LoteGrandeOracleTests
    {
#if NET8_0_OR_GREATER
        [TestMethod]
        public void DoisMilEQuinhentosRpsRejeitadosNaoAlocamUmXmlNovoPorErro()
        {
            using (var dados = new CenarioLoteOracle())
            {
                const int quantidade = 2500;
                string protocolo = dados.InserirLote(Itens(quantidade), quantidade);

                long antes = GC.GetTotalAllocatedBytes(true);
                var cronometro = Stopwatch.StartNew();
                new ProcessadorLoteRps().ProcessarPendentes();
                long alocado = GC.GetTotalAllocatedBytes(true) - antes;
                Console.WriteLine("RPS={0}; alocação gerenciada={1:N0} bytes; tempo={2}", quantidade, alocado, cronometro.Elapsed);

                Assert.AreEqual(3, dados.Situacao(protocolo));
                StringAssert.Contains(dados.Erros(protocolo), "<Numero>2500</Numero>");
                Assert.IsTrue(alocado < 96L * 1024 * 1024, "O processamento alocou " + alocado + " bytes.");
            }
        }
        [TestMethod]
        public void LoteDeCinquentaMilRpsConcluiComRetornoCompleto()
        {
            using (var dados = new CenarioLoteOracle())
            {
                const int quantidade = 50000;
                string protocolo = dados.InserirLote(CenarioLoteOracle.RpsXml(1, "A1") + Itens(quantidade - 1, 2), quantidade);
                long antes = GC.GetTotalAllocatedBytes(true);
                var cronometro = Stopwatch.StartNew();
                new ProcessadorLoteRps().ProcessarPendentes();
                Console.WriteLine("RPS={0}; alocação gerenciada={1:N0} bytes; tempo={2}",
                    quantidade, GC.GetTotalAllocatedBytes(true) - antes, cronometro.Elapsed);

                Assert.AreEqual(3, dados.Situacao(protocolo));
                Assert.AreEqual(1, dados.ContarNotas());
                string erros = dados.Erros(protocolo);
                Assert.AreEqual(quantidade - 1, System.Xml.Linq.XDocument.Parse(erros).Root.Elements().Count());
                StringAssert.Contains(erros, "<Numero>50000</Numero>");
            }
        }
        [TestMethod]
        public void RecepcaoContaOsRpsSemMontarUmaArvoreParaOLoteTodo()
        {
            using (var dados = new CenarioLoteOracle())
            {
                const int quantidade = 5000;
                string xml = XmlRecepcao(dados.Inscricao, Itens(quantidade), "50000");
                long antes = GC.GetAllocatedBytesForCurrentThread();
                string resposta = new RecepcaoLoteServico().Recepcionar(xml);
                long alocado = GC.GetAllocatedBytesForCurrentThread() - antes;

                string protocolo = System.Xml.Linq.XElement.Parse(resposta).Element("Protocolo").Value;
                var lote = new LoteRepositorio().Obter(protocolo);
                Assert.AreEqual(quantidade, Convert.ToInt32(lote.Rows[0]["QTD_RPS"]));
                // A medida inclui o buffer do ODP.NET para gravar o CLOB.
                Console.WriteLine("Recepção: {0:N0} bytes alocados", alocado);
                Assert.IsTrue(alocado < 18L * 1024 * 1024, "A recepção alocou " + alocado + " bytes.");
            }
        }

#endif

        [TestMethod]
        public void RetomaLoteInterrompidoSemDuplicarRpsJaEfetivado()
        {
            using (var dados = new CenarioLoteOracle())
            {
                string protocolo = dados.InserirLote(CenarioLoteOracle.RpsXml(1, "A1") +
                    CenarioLoteOracle.RpsXml(2, "A1") + CenarioLoteOracle.RpsXml(1, "A1"), 3);
                using (var conn = OracleHelper.AbrirConexao())
                using (var tx = conn.BeginTransaction())
                {
                    long rps = new RpsRepositorio().Inserir(conn, tx, dados.Id, 1, "A1", 1,
                        DateTime.Today, protocolo, CenarioLoteOracle.Cpf, "Tomador");
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.Transaction = tx;
                        cmd.CommandText = "UPDATE RPS SET ORDEM_LOTE = 0 WHERE ID = :id";
                        cmd.Parameters.Add("id", rps);
                        cmd.ExecuteNonQuery();
                        cmd.CommandText = "INSERT INTO LOTES_RPS_EXECUCAO (PROTOCOLO) VALUES (:p)";
                        cmd.Parameters.Clear();
                        cmd.Parameters.Add("p", protocolo);
                        cmd.ExecuteNonQuery();
                        cmd.CommandText = "UPDATE LOTES_RPS SET SITUACAO = 2 WHERE PROTOCOLO = :p";
                        cmd.ExecuteNonQuery();
                    }

                    long id;
                    long numero;
                    string codigo;
                    DateTime competencia = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                    new NfseRepositorio().GerarNfse(conn, tx, rps, dados.Id, competencia, "01.01",
                        "Teste", 100m, 0m, 0.02m, 2m, false, CenarioLoteOracle.Cpf, "Tomador",
                        out id, out numero, out codigo);
                    tx.Commit();
                }

                new ProcessadorLoteRps().ProcessarPendentes();
                Assert.AreEqual(3, dados.Situacao(protocolo));
                Assert.AreEqual(2, dados.ContarNotas());
                var erros = System.Xml.Linq.XDocument.Parse(dados.Erros(protocolo));
                Assert.AreEqual(1, erros.Root.Elements().Count());
                Assert.AreEqual("E060", erros.Descendants("Codigo").Single().Value);
            }
        }

        [TestMethod]
        public void LoteConcluidoRemoveRegistroDeExecucao()
        {
            using (var dados = new CenarioLoteOracle())
            {
                string protocolo = dados.InserirLote(CenarioLoteOracle.RpsXml(1, "A1"), 1);
                new ProcessadorLoteRps().ProcessarPendentes();

                Assert.AreEqual(4, dados.Situacao(protocolo));
                int pendentesExecucao = Convert.ToInt32(OracleHelper.ExecuteScalar(
                    "SELECT COUNT(*) FROM LOTES_RPS_EXECUCAO WHERE PROTOCOLO = :p",
                    OracleHelper.P("p", protocolo)));
                Assert.AreEqual(0, pendentesExecucao, "Lote concluído não deve deixar linha órfã em LOTES_RPS_EXECUCAO.");
            }
        }

        [TestMethod]
        public async Task LoteEmAndamentoNaoBloqueiaLoteNovoEmOutroSlot()
        {
            using (var bloqueado = new CenarioLoteOracle())
            using (var rapido = new CenarioLoteOracle())
            {
                string protBloqueado = bloqueado.InserirLote(CenarioLoteOracle.RpsXml(1, "A1"), 1);
                var processador = new ProcessadorLoteRps();
                Task primeiraVarredura = null;

                using (OracleConnection conn = OracleHelper.AbrirConexao())
                using (OracleTransaction tx = conn.BeginTransaction())
                {
                    // Segura o prestador do primeiro lote para mantê-lo em andamento no slot 1.
                    OracleHelper.ExecuteScalar(conn, tx,
                        "SELECT ID FROM CONTRIBUINTES WHERE ID = :id FOR UPDATE",
                        OracleHelper.P("id", bloqueado.Id));

                    primeiraVarredura = Task.Run(() => processador.ProcessarPendentes());

                    // Aguarda o primeiro lote assumir SITUACAO = 2.
                    var espera = Stopwatch.StartNew();
                    while (bloqueado.Situacao(protBloqueado) != 2 && espera.Elapsed < TimeSpan.FromSeconds(10))
                        Thread.Sleep(25);
                    Assert.AreEqual(2, bloqueado.Situacao(protBloqueado), "O primeiro lote deveria estar em processamento.");

                    // Novo lote de outro prestador chega enquanto o primeiro ainda ocupa o slot 1.
                    string protRapido = rapido.InserirLote(CenarioLoteOracle.RpsXml(1, "A1"), 1);
                    Task segundaVarredura = Task.Run(() => processador.ProcessarPendentes());

                    Task terminou = await Task.WhenAny(segundaVarredura, Task.Delay(TimeSpan.FromSeconds(5)));
                    bool rapidoConcluiuAntesDoBloqueado = terminou == segundaVarredura && rapido.Situacao(protRapido) == 4;

                    tx.Rollback();
                    await primeiraVarredura;
                    await segundaVarredura;

                    Assert.IsTrue(rapidoConcluiuAntesDoBloqueado,
                        "Um lote em andamento não deve bloquear lotes novos nos slots livres do mesmo processador.");
                    Assert.AreEqual(4, bloqueado.Situacao(protBloqueado));
                }
            }
        }

        [TestMethod]
        public void LeitorClobSuportaLeituraPorCaractere()
        {
            using (var dados = new CenarioLoteOracle())
            {
                string xml = XmlRecepcao(dados.Inscricao, Itens(1), "1");
                string protocolo = new LoteRepositorio().Inserir(dados.Id, 1, 1, xml);
                string lido = new LoteRepositorio().LerXml(protocolo, leitor =>
                {
                    var sb = new StringBuilder();
                    int c;
                    while ((c = leitor.Read()) != -1)
                        sb.Append((char)c);
                    return new[] { sb.ToString() };
                }).Single();
                Assert.AreEqual(xml, lido);
            }
        }

        [TestMethod]
        public void RecepcaoRejeitaDtdNoXml()
        {
            const string xmlComDtd =
                "<?xml version=\"1.0\"?><!DOCTYPE EnviarLoteRpsEnvio [<!ENTITY a \"x\">]>" +
                "<EnviarLoteRpsEnvio><LoteRps><NumeroLote>1</NumeroLote><Prestador><InscricaoMunicipal>10000001</InscricaoMunicipal></Prestador>" +
                "<ListaRps/></LoteRps></EnviarLoteRpsEnvio>";
            string respRecepcao = new RecepcaoLoteServico().Recepcionar(xmlComDtd);
            StringAssert.Contains(respRecepcao, "<Codigo>E001</Codigo>");

            const string consultaComDtd =
                "<?xml version=\"1.0\"?><!DOCTYPE ConsultarNfseEnvio [<!ENTITY a \"x\">]><ConsultarNfseEnvio/>";
            string respConsulta = new ConsultaNfseServico().ConsultarNfse(consultaComDtd);
            StringAssert.Contains(respConsulta, "<Codigo>E001</Codigo>");
        }

        [DataTestMethod]
        [DataRow(20)]
        [DataRow(100)]
        public void RecepcaoGravaClobMaiorQueQuatroMilCaracteres(int quantidade)
        {
            using (var dados = new CenarioLoteOracle())
            {
                string itens = Itens(quantidade).Replace("Teste de lote", "Prestação de serviço");
                string xml = XmlRecepcao(dados.Inscricao, itens, quantidade.ToString(CultureInfo.InvariantCulture));
                Assert.IsTrue(xml.Length > 4000);

                string resposta = new RecepcaoLoteServico().Recepcionar(xml);
                string protocolo = System.Xml.Linq.XElement.Parse(resposta).Element("Protocolo").Value;
                string gravado = new NotaCarioca.Dados.LoteRepositorio()
                    .LerXml(protocolo, leitor => new[] { leitor.ReadToEnd() }).Single();
                Assert.AreEqual(xml, gravado);
            }
        }

        [TestMethod]
        public void RecepcaoRejeitaXmlInvalidoDepoisDoUltimoRps()
        {
            using (var dados = new CenarioLoteOracle())
            {
                string xml = XmlRecepcao(dados.Inscricao, Itens(1), "1") + "<fora />";
                string resposta = new RecepcaoLoteServico().Recepcionar(xml);
                StringAssert.Contains(resposta, "<Codigo>E001</Codigo>");
            }
        }

        private static string XmlRecepcao(string inscricao, string itens, string quantidadeInformada)
        {
            return "<EnviarLoteRpsEnvio><LoteRps><NumeroLote>1</NumeroLote><Prestador><InscricaoMunicipal>" +
                   inscricao + "</InscricaoMunicipal></Prestador><QuantidadeRps>" + quantidadeInformada +
                   "</QuantidadeRps><ListaRps>" + itens + "</ListaRps></LoteRps></EnviarLoteRpsEnvio>";
        }

        private static string Itens(int quantidade, int primeiro = 1)
        {
            var itens = new StringBuilder();
            for (int numero = primeiro; numero < primeiro + quantidade; numero++)
                itens.Append(CenarioLoteOracle.RpsXml(numero, "A1", "ZZ.ZZ"));
            return itens.ToString();
        }
    }
}
