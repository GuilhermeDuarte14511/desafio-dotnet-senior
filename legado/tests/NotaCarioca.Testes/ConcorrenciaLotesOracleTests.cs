using System;
using System.Diagnostics;
using System.Globalization;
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
    public class ConcorrenciaLotesOracleTests
    {
        [TestMethod]
        public async Task EmissoesSimultaneasDoMesmoPrestadorRecebemNumerosConsecutivos()
        {
            using (var dados = new CenarioLoteOracle())
            using (var conexao = OracleHelper.AbrirConexao())
            using (var primeira = conexao.BeginTransaction())
            using (var iniciou = new ManualResetEventSlim())
            {
                var rps = new RpsRepositorio();
                var notas = new NfseRepositorio();
                long primeiroRps = rps.Inserir(conexao, primeira, dados.Id, 1, "A1", 1,
                    DateTime.Today, null, CenarioLoteOracle.Cpf, "Tomador");
                long primeiroNumero = Emitir(notas, conexao, primeira, dados.Id, primeiroRps);

                Task<long> concorrente = Task.Run(() =>
                {
                    using (var outraConexao = OracleHelper.AbrirConexao())
                    using (var segunda = outraConexao.BeginTransaction())
                    {
                        long segundoRps = rps.Inserir(outraConexao, segunda, dados.Id, 2, "A1", 1,
                            DateTime.Today, null, CenarioLoteOracle.Cpf, "Tomador");
                        iniciou.Set();
                        long segundoNumero = Emitir(notas, outraConexao, segunda, dados.Id, segundoRps);
                        segunda.Commit();
                        return segundoNumero;
                    }
                });

                bool iniciouEmissao = iniciou.Wait(TimeSpan.FromSeconds(15));
                bool concluiuAntesDoCommit = false;
                if (iniciouEmissao)
                {
                    // A segunda sessao ja inseriu o RPS e deve ficar aguardando o lock do prestador.
                    concluiuAntesDoCommit = await Task.WhenAny(concorrente, Task.Delay(300)) == concorrente;
                }
                primeira.Commit();

                long numeroConcorrente = await concorrente;
                Assert.IsTrue(iniciouEmissao, "A segunda sessão deveria ter iniciado a emissão.");
                Assert.IsFalse(concluiuAntesDoCommit, "A segunda sessão deveria aguardar o commit da primeira antes de numerar.");
                Assert.AreEqual(1L, primeiroNumero);
                Assert.AreEqual(2L, numeroConcorrente);
            }
        }

        [TestMethod]
        public void RollbackNaoConsomeNumeroFiscal()
        {
            using (var dados = new CenarioLoteOracle())
            using (var conexao = OracleHelper.AbrirConexao())
            {
                var rps = new RpsRepositorio();
                var notas = new NfseRepositorio();
                using (var cancelada = conexao.BeginTransaction())
                {
                    long rpsId = rps.Inserir(conexao, cancelada, dados.Id, 1, "A1", 1,
                        DateTime.Today, null, CenarioLoteOracle.Cpf, "Tomador");
                    Assert.AreEqual(1L, Emitir(notas, conexao, cancelada, dados.Id, rpsId));
                    cancelada.Rollback();
                }

                using (var efetivada = conexao.BeginTransaction())
                {
                    long rpsId = rps.Inserir(conexao, efetivada, dados.Id, 2, "A1", 1,
                        DateTime.Today, null, CenarioLoteOracle.Cpf, "Tomador");
                    Assert.AreEqual(1L, Emitir(notas, conexao, efetivada, dados.Id, rpsId));
                    efetivada.Commit();
                }
            }
        }

        [TestMethod]
        public void ReenvioDoMesmoRpsSemSerieEmOutroLoteRetornaE060()
        {
            using (var dados = new CenarioLoteOracle())
            {
                string original = dados.InserirLote(CenarioLoteOracle.RpsXml(15, ""));
                string reenvio = dados.InserirLote(CenarioLoteOracle.RpsXml(15, ""));
                new ProcessadorLoteRps().ProcessarPendentes();

                Assert.AreEqual(1, dados.ContarNotas());
                Assert.IsTrue(dados.Situacao(original) == 4 || dados.Situacao(reenvio) == 4);
                string rejeitado = dados.Situacao(original) == 3 ? original : reenvio;
                StringAssert.Contains(dados.Erros(rejeitado), "<Codigo>E060</Codigo>");
            }
        }

        [TestMethod]
        public void LotesConcorrentesTemResultadosProprios()
        {
            using (var dados = new CenarioLoteOracle())
            {
                string primeiro = dados.InserirLote(CenarioLoteOracle.RpsXml(71, "A1", "ZZ.ZZ"));
                string segundo = dados.InserirLote(CenarioLoteOracle.RpsXml(82, "A1", "ZZ.ZZ"));
                new ProcessadorLoteRps().ProcessarPendentes();

                Assert.AreEqual(3, dados.Situacao(primeiro));
                Assert.AreEqual(3, dados.Situacao(segundo));
                StringAssert.Contains(dados.Erros(primeiro), "<Numero>71</Numero>");
                StringAssert.Contains(dados.Erros(segundo), "<Numero>82</Numero>");
                Assert.IsFalse(dados.Erros(primeiro).Contains("<Numero>82</Numero>"));
                Assert.IsFalse(dados.Erros(segundo).Contains("<Numero>71</Numero>"));
            }
        }

        private static long Emitir(NfseRepositorio repo, OracleConnection conexao, OracleTransaction tx,
            long prestador, long rps)
        {
            long id;
            long numero;
            string codigo;
            DateTime hoje = DateTime.Today;
            repo.GerarNfse(conexao, tx, rps, prestador, new DateTime(hoje.Year, hoje.Month, 1), "01.01",
                "Teste de concorrência", 100m, 0m, 0.02m, 2m, false, CenarioLoteOracle.Cpf, "Tomador",
                out id, out numero, out codigo);
            return numero;
        }
    }

    internal sealed class CenarioLoteOracle : IDisposable
    {
        internal const string Cpf = "52998224725";
        internal long Id { get; private set; }
        internal string Inscricao { get; private set; }

        internal CenarioLoteOracle()
        {
            Id = OracleHelper.ToLong(OracleHelper.ExecuteScalar("SELECT SEQ_CONTRIBUINTES.NEXTVAL FROM DUAL"));
            Inscricao = "98" + Id.ToString("D6", CultureInfo.InvariantCulture);
            OracleHelper.ExecuteNonQuery(
                "INSERT INTO CONTRIBUINTES (ID, INSCRICAO_MUNICIPAL, DOCUMENTO, RAZAO_SOCIAL) VALUES (:id, :im, :doc, 'Teste Lote')",
                OracleHelper.P("id", Id), OracleHelper.P("im", Inscricao), OracleHelper.P("doc", "11222333000181"));
        }

        internal string InserirLote(string itens, int quantidade = 1)
        {
            string xml = "<EnviarLoteRpsEnvio><LoteRps><NumeroLote>1</NumeroLote><Prestador><Cnpj>11222333000181</Cnpj>" +
                "<InscricaoMunicipal>" + Inscricao + "</InscricaoMunicipal></Prestador>" +
                "<QuantidadeRps>" + quantidade.ToString(CultureInfo.InvariantCulture) + "</QuantidadeRps>" +
                "<ListaRps>" + itens + "</ListaRps></LoteRps></EnviarLoteRpsEnvio>";
            return new LoteRepositorio().Inserir(Id, 1, quantidade, xml);
        }

        internal static string RpsXml(long numero, string serie, string item = "01.01")
        {
            return "<Rps><InfRps><IdentificacaoRps><Numero>" + numero.ToString(CultureInfo.InvariantCulture) +
                "</Numero><Serie>" + serie + "</Serie><Tipo>1</Tipo></IdentificacaoRps>" +
                "<DataEmissao>" + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "</DataEmissao>" +
                "<Servico><Valores><ValorServicos>100</ValorServicos></Valores><ItemListaServico>" + item +
                "</ItemListaServico><Discriminacao>Teste de lote</Discriminacao></Servico><Tomador><IdentificacaoTomador>" +
                "<CpfCnpj><Cpf>" + Cpf + "</Cpf></CpfCnpj></IdentificacaoTomador><RazaoSocial>Tomador</RazaoSocial>" +
                "</Tomador></InfRps></Rps>";
        }

        internal int ContarNotas()
        {
            return Convert.ToInt32(OracleHelper.ExecuteScalar("SELECT COUNT(*) FROM NFSE WHERE PRESTADOR_ID = :id",
                OracleHelper.P("id", Id)));
        }

        internal int Situacao(string protocolo)
        {
            return Convert.ToInt32(OracleHelper.ExecuteScalar("SELECT SITUACAO FROM LOTES_RPS WHERE PROTOCOLO = :prot",
                OracleHelper.P("prot", protocolo)));
        }

        internal string Erros(string protocolo)
        {
            return Convert.ToString(OracleHelper.ExecuteScalar("SELECT ERROS FROM LOTES_RPS WHERE PROTOCOLO = :prot",
                OracleHelper.P("prot", protocolo)));
        }

        public void Dispose()
        {
            foreach (string tabela in new[] { "NFSE", "RPS", "GUIAS", "LOTES_RPS" })
                OracleHelper.ExecuteNonQuery("DELETE FROM " + tabela + " WHERE PRESTADOR_ID = :id", OracleHelper.P("id", Id));
            OracleHelper.ExecuteNonQuery("DELETE FROM CONTRIBUINTES WHERE ID = :id", OracleHelper.P("id", Id));
        }
    }
}
