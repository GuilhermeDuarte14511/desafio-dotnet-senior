using System;
using System.Data;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NotaCarioca.Dados;
using Oracle.ManagedDataAccess.Client;

namespace NotaCarioca.Testes
{
    [TestClass]
    [TestCategory("Oracle")]
    public class OcorrenciasFiscaisOracleTests
    {
        [TestMethod]
        public void Ch01_GuiaSomaIssGravadoDeNotasNormaisNaoRetidas()
        {
            using (var dados = new PrestadorDeTeste())
            {
                DateTime comp = dados.Competencia;
                dados.InserirNota(1, comp, 0.52m);
                dados.InserirNota(2, comp, 0.53m);
                dados.InserirNota(3, comp, 0.53m, retido: "S");
                dados.InserirNota(4, comp, 0.53m, situacao: "C");
                dados.InserirNota(5, comp, 0.53m, situacao: "S");
                dados.InserirNota(6, comp.AddMonths(-1), 0.53m);

                var guias = new GuiaRepositorio();
                guias.Recalcular(dados.Id, comp);
                DataRow guia = guias.ObterGuia(dados.Id, comp).Rows[0];

                Assert.AreEqual(1.05m, Convert.ToDecimal(guia["VALOR_ISS"]));
                Assert.AreEqual(comp.AddMonths(1).AddDays(9), Convert.ToDateTime(guia["DT_VENCIMENTO"]));
                Assert.AreEqual(0.52m, dados.ValorDaNota(1));

                dados.MarcarGuiaPaga(comp, 1.06m);
                guias.Recalcular(dados.Id, comp);
                Assert.AreEqual(1.06m, dados.ValorGuia(comp), "Guia paga deve preservar o valor registrado.");
            }
        }

        [TestMethod]
        public void Ch05_CancelamentoAtualizaGuiaImediatamenteERepeticaoEIdempotente()
        {
            using (var dados = new PrestadorDeTeste())
            {
                DateTime comp = dados.Competencia;
                dados.InserirNota(1, comp, 0.53m);
                dados.InserirNota(2, comp, 0.53m);
                new GuiaRepositorio().Recalcular(dados.Id, comp);
                Assert.AreEqual(1.06m, dados.ValorGuia(comp));

                var notas = new NfseRepositorio();
                Assert.IsNull(notas.Cancelar(dados.Id, 1, "Cancelamento em teste"));
                Assert.AreEqual("C", dados.SituacaoDaNota(1));
                Assert.AreEqual(0.53m, dados.ValorGuia(comp));
                Assert.AreEqual(0.53m, dados.ValorDaNota(1));

                Assert.IsNull(notas.Cancelar(dados.Id, 1, "Nova tentativa"));
                Assert.AreEqual(0.53m, dados.ValorGuia(comp));
            }
        }

        [TestMethod]
        public void Ch05_CancelamentoEmMassaAtualizaTodasAsGuiasNaMesmaTransacao()
        {
            using (var primeiro = new PrestadorDeTeste())
            using (var segundo = new PrestadorDeTeste())
            {
                DateTime comp = primeiro.Competencia;
                DateTime compAnterior = comp.AddMonths(-1);
                primeiro.InserirNota(1, comp, 0.53m);
                primeiro.InserirNota(2, comp, 0.53m);
                primeiro.InserirNota(3, compAnterior, 0.53m);
                segundo.InserirNota(1, comp, 0.53m);

                var guias = new GuiaRepositorio();
                guias.Recalcular(primeiro.Id, comp);
                guias.Recalcular(primeiro.Id, compAnterior);
                guias.Recalcular(segundo.Id, comp);

                using (OracleConnection conexao = OracleHelper.AbrirConexao())
                using (OracleTransaction transacao = conexao.BeginTransaction())
                {
                    int alteradas = OracleHelper.ExecuteNonQuery(conexao, transacao,
                        "UPDATE NFSE SET SITUACAO = 'C' WHERE (PRESTADOR_ID = :p1 AND NUMERO IN (1, 3)) " +
                        "OR (PRESTADOR_ID = :p2 AND NUMERO = 1)",
                        OracleHelper.P("p1", primeiro.Id), OracleHelper.P("p2", segundo.Id));

                    Assert.AreEqual(3, alteradas);
                    Assert.AreEqual(0.53m, primeiro.ValorGuia(comp, conexao, transacao));
                    Assert.AreEqual(0m, primeiro.ValorGuia(compAnterior, conexao, transacao));
                    Assert.AreEqual(0m, segundo.ValorGuia(comp, conexao, transacao));
                    Assert.AreEqual(1.06m, primeiro.ValorGuia(comp), "A alteração ainda não foi confirmada.");
                    transacao.Rollback();
                }

                Assert.AreEqual("N", primeiro.SituacaoDaNota(1));
                Assert.AreEqual("N", primeiro.SituacaoDaNota(3));
                Assert.AreEqual("N", segundo.SituacaoDaNota(1));
                Assert.AreEqual(1.06m, primeiro.ValorGuia(comp));
                Assert.AreEqual(0.53m, primeiro.ValorGuia(compAnterior));
                Assert.AreEqual(0.53m, segundo.ValorGuia(comp));
            }
        }

        [TestMethod]
        public void Ch05_RecusaNotaSubstituidaForaDoPrazoOuComGuiaPaga()
        {
            using (var dados = new PrestadorDeTeste())
            {
                DateTime comp = dados.Competencia;
                dados.InserirNota(1, comp, 0.53m, situacao: "S");
                dados.InserirNota(2, comp.AddMonths(-2), 0.53m);
                dados.InserirNota(3, comp, 0.53m);
                new GuiaRepositorio().Recalcular(dados.Id, comp);
                dados.MarcarGuiaPaga(comp, 0.53m);

                var notas = new NfseRepositorio();
                Assert.AreEqual("E050", notas.Cancelar(dados.Id, 99, "Inexistente"));
                Assert.AreEqual("E051", notas.Cancelar(dados.Id, 1, "Substituída"));
                Assert.AreEqual("E052", notas.Cancelar(dados.Id, 2, "Prazo expirado"));
                Assert.AreEqual("E053", notas.Cancelar(dados.Id, 3, "Guia paga"));
                Assert.AreEqual("S", dados.SituacaoDaNota(1));
                Assert.AreEqual("N", dados.SituacaoDaNota(2));
                Assert.AreEqual("N", dados.SituacaoDaNota(3));
                Assert.AreEqual(0.53m, dados.ValorGuia(comp));
            }
        }

        [DataTestMethod]
        [DataRow(true)]
        [DataRow(false)]
        public async Task Ch05_CancelamentoEsperaCommitOuRollbackDoPagamento(bool confirmarPagamento)
        {
            using (var dados = new PrestadorDeTeste())
            {
                DateTime comp = dados.Competencia;
                dados.InserirNota(1, comp, 0.53m);
                var guias = new GuiaRepositorio();
                guias.Recalcular(dados.Id, comp);

                Task<string> cancelamento = null;
                try
                {
                    using (OracleConnection pagamento = OracleHelper.AbrirConexao())
                    using (OracleTransaction transacao = pagamento.BeginTransaction())
                    {
                        int alteradas = OracleHelper.ExecuteNonQuery(pagamento, transacao,
                            "UPDATE GUIAS SET SITUACAO = 'P' WHERE PRESTADOR_ID = :id AND COMPETENCIA = :comp",
                            OracleHelper.P("id", dados.Id), OracleHelper.P("comp", OracleDbType.Date, comp));
                        Assert.AreEqual(1, alteradas);

                        cancelamento = Task.Run(() => new NfseRepositorio().Cancelar(dados.Id, 1, "Pagamento concorrente"));
                        Assert.IsTrue(EsperarBloqueioDaNota(dados.Id, cancelamento),
                            "O cancelamento deve alcançar a nota enquanto o pagamento mantém a guia bloqueada.");

                        if (confirmarPagamento)
                            transacao.Commit();
                        else
                            transacao.Rollback();
                    }
                }
                finally
                {
                    // A transação do pagamento já foi liberada, inclusive quando o teste falha na espera.
                    if (cancelamento != null)
                        Assert.AreSame(cancelamento, await Task.WhenAny(cancelamento, Task.Delay(TimeSpan.FromSeconds(20))),
                            "O cancelamento deve terminar após a liberação da guia.");
                }

                string erro = await cancelamento;
                string situacao = dados.SituacaoDaNota(1);
                Assert.AreEqual(confirmarPagamento ? "E053" : null, erro);
                Assert.AreEqual(confirmarPagamento ? "N" : "C", situacao);
                DataRow guia = guias.ObterGuia(dados.Id, comp).Rows[0];
                Assert.AreEqual(confirmarPagamento ? "P" : "A", Convert.ToString(guia["SITUACAO"]));
                Assert.AreEqual(confirmarPagamento ? 0.53m : 0m, Convert.ToDecimal(guia["VALOR_ISS"]));
            }
        }

        private static bool EsperarBloqueioDaNota(long prestadorId, Task cancelamento)
        {
            using (OracleConnection observador = OracleHelper.AbrirConexao())
            {
                Stopwatch espera = Stopwatch.StartNew();
                while (!cancelamento.IsCompleted && espera.Elapsed < TimeSpan.FromSeconds(10))
                {
                    using (OracleTransaction transacao = observador.BeginTransaction())
                    {
                        try
                        {
                            OracleHelper.ExecuteScalar(observador, transacao,
                                "SELECT ID FROM NFSE WHERE PRESTADOR_ID = :id AND NUMERO = 1 FOR UPDATE NOWAIT",
                                OracleHelper.P("id", prestadorId));
                        }
                        catch (OracleException ex) when (ex.Number == 54)
                        {
                            return true;
                        }
                        transacao.Rollback();
                    }
                    Thread.Sleep(25);
                }
                return false;
            }
        }

        private sealed class PrestadorDeTeste : IDisposable
        {
            public long Id { get; }
            public DateTime Competencia { get; }

            public PrestadorDeTeste()
            {
                Competencia = Convert.ToDateTime(OracleHelper.ExecuteScalar("SELECT TRUNC(SYSDATE, 'MM') FROM DUAL"));
                Id = Convert.ToInt64(OracleHelper.ExecuteScalar("SELECT SEQ_CONTRIBUINTES.NEXTVAL FROM DUAL"));
                OracleHelper.ExecuteNonQuery(
                    "INSERT INTO CONTRIBUINTES (ID, INSCRICAO_MUNICIPAL, DOCUMENTO) VALUES (:id, :im, '11222333000181')",
                    OracleHelper.P("id", Id), OracleHelper.P("im", "TF" + Id.ToString("D6")));
            }

            public void InserirNota(long numero, DateTime comp, decimal iss, string situacao = "N", string retido = "N")
            {
                OracleHelper.ExecuteNonQuery(
                    "INSERT INTO NFSE (ID, PRESTADOR_ID, NUMERO, DT_EMISSAO, COMPETENCIA, VALOR_SERVICOS, " +
                    "VALOR_DEDUCOES, BASE_CALCULO, ALIQUOTA, VALOR_ISS, ISS_RETIDO, SITUACAO) " +
                    "VALUES (SEQ_NFSE.NEXTVAL, :id, :num, SYSDATE, :comp, 10.50, 0, 10.50, 0.05, :iss, :retido, :sit)",
                    OracleHelper.P("id", Id), OracleHelper.P("num", numero), OracleHelper.P("comp", OracleDbType.Date, comp),
                    OracleHelper.P("iss", OracleDbType.Decimal, iss), OracleHelper.P("retido", retido), OracleHelper.P("sit", situacao));
            }

            public void MarcarGuiaPaga(DateTime comp, decimal valor)
            {
                OracleHelper.ExecuteNonQuery(
                    "UPDATE GUIAS SET SITUACAO = 'P', VALOR_ISS = :iss WHERE PRESTADOR_ID = :id AND COMPETENCIA = :comp",
                    OracleHelper.P("iss", OracleDbType.Decimal, valor), OracleHelper.P("id", Id),
                    OracleHelper.P("comp", OracleDbType.Date, comp));
            }

            public decimal ValorGuia(DateTime comp)
            {
                using (OracleConnection conexao = OracleHelper.AbrirConexao())
                    return ValorGuia(comp, conexao, null);
            }

            public decimal ValorGuia(DateTime comp, OracleConnection conexao, OracleTransaction transacao)
            {
                object valor = OracleHelper.ExecuteScalar(conexao, transacao,
                    "SELECT VALOR_ISS FROM GUIAS WHERE PRESTADOR_ID = :id AND COMPETENCIA = :comp",
                    OracleHelper.P("id", Id), OracleHelper.P("comp", OracleDbType.Date, comp));
                Assert.IsNotNull(valor, "A guia precisa existir.");
                return Convert.ToDecimal(valor);
            }

            public string SituacaoDaNota(long numero)
            {
                return Convert.ToString(OracleHelper.ExecuteScalar("SELECT SITUACAO FROM NFSE WHERE PRESTADOR_ID = :id AND NUMERO = :num",
                    OracleHelper.P("id", Id), OracleHelper.P("num", numero)));
            }

            public decimal ValorDaNota(long numero)
            {
                return Convert.ToDecimal(OracleHelper.ExecuteScalar("SELECT VALOR_ISS FROM NFSE WHERE PRESTADOR_ID = :id AND NUMERO = :num",
                    OracleHelper.P("id", Id), OracleHelper.P("num", numero)));
            }

            public void Dispose()
            {
                using (OracleConnection conexao = OracleHelper.AbrirConexao())
                using (OracleTransaction transacao = conexao.BeginTransaction())
                {
                    OracleHelper.ExecuteNonQuery(conexao, transacao, "DELETE FROM GUIAS WHERE PRESTADOR_ID = :id", OracleHelper.P("id", Id));
                    OracleHelper.ExecuteNonQuery(conexao, transacao, "DELETE FROM NFSE WHERE PRESTADOR_ID = :id", OracleHelper.P("id", Id));
                    OracleHelper.ExecuteNonQuery(conexao, transacao, "DELETE FROM CONTRIBUINTES WHERE ID = :id", OracleHelper.P("id", Id));
                    transacao.Commit();
                }
            }
        }
    }
}
