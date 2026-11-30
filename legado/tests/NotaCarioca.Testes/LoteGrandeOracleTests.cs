using System;
using System.Diagnostics;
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
#endif

        private static string Itens(int quantidade)
        {
            var itens = new StringBuilder();
            for (int numero = 1; numero <= quantidade; numero++)
                itens.Append(CenarioLoteOracle.RpsXml(numero, "A1", "ZZ.ZZ"));
            return itens.ToString();
        }
    }
}
