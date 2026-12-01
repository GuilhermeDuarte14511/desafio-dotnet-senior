using System;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NotaCarioca.Servicos;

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
        public void RetomaLoteInterrompidoSemDuplicarRpsJaEfetivado()
        {
            using (var dados = new CenarioLoteOracle())
            {
                string protocolo = dados.InserirLote(CenarioLoteOracle.RpsXml(1, "A1") +
                    CenarioLoteOracle.RpsXml(2, "A1") + CenarioLoteOracle.RpsXml(1, "A1"), 3);
                using (var conn = NotaCarioca.Dados.OracleHelper.AbrirConexao())
                using (var tx = conn.BeginTransaction())
                {
                    long rps = new NotaCarioca.Dados.RpsRepositorio().Inserir(conn, tx, dados.Id, 1, "A1", 1,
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
                    new NotaCarioca.Dados.NfseRepositorio().GerarNfse(conn, tx, rps, dados.Id, competencia, "01.01",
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
                var lote = new NotaCarioca.Dados.LoteRepositorio().Obter(protocolo);
                Assert.AreEqual(quantidade, Convert.ToInt32(lote.Rows[0]["QTD_RPS"]));
                // A medida inclui o buffer do ODP.NET para gravar o CLOB.
                Console.WriteLine("Recepção: {0:N0} bytes alocados", alocado);
                Assert.IsTrue(alocado < 18L * 1024 * 1024, "A recepção alocou " + alocado + " bytes.");
            }
        }

#endif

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
