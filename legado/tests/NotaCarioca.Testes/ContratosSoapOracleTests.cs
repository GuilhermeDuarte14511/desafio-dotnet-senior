using System;
using System.Data;
using System.Globalization;
using System.Text;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NotaCarioca.Dados;
using NotaCarioca.Servicos;
using Oracle.ManagedDataAccess.Client;

namespace NotaCarioca.Testes
{
    [TestClass]
    [TestCategory("Oracle")]
    [DoNotParallelize]
    public class ContratosSoapOracleTests
    {
        private const string CpfValido = "52998224725";
        private const string CnpjValido = "04252011000110";

        [TestMethod]
        public void Recepcao_RejeitaXmlInvalidoEPrestadorInativoOuInexistente()
        {
            var servico = new RecepcaoLoteServico();
            StringAssert.Contains(servico.Recepcionar("<invalido"), "<Codigo>E001</Codigo>");
            StringAssert.Contains(servico.Recepcionar("<OutroRoot/>"), "<Codigo>E001</Codigo>");

            // Prestador 10000030 e inativo na carga base do desafio.
            string xmlInativo = MontarLote("10000030", 1, CenarioLoteOracle.RpsXml(1, "A1"));
            StringAssert.Contains(servico.Recepcionar(xmlInativo), "<Codigo>E010</Codigo>");

            string xmlInexistente = MontarLote("99999999", 1, CenarioLoteOracle.RpsXml(1, "A1"));
            StringAssert.Contains(servico.Recepcionar(xmlInexistente), "<Codigo>E010</Codigo>");
        }

        [TestMethod]
        public void ConsultasDeLote_ProtegemEstados1A4EErrosE070E071()
        {
            using (var prestador = new CenarioContrato("N"))
            using (var outro = new CenarioContrato("N"))
            {
                var recepcao = new RecepcaoLoteServico();
                var consulta = new ConsultaNfseServico();

                string resp = recepcao.Recepcionar(MontarLote(prestador.Inscricao, 2,
                    CenarioLoteOracle.RpsXml(1, "S1") + CenarioLoteOracle.RpsXml(2, "S1", "99.99")));
                string protocolo = ExtrairTag(resp, "Protocolo");

                // Antes do processamento: situacao 1 -> ConsultarLoteRps retorna E071.
                string sit1 = consulta.ConsultarSituacaoLoteRps(XmlConsultaLote("ConsultarSituacaoLoteRpsEnvio", prestador.Inscricao, protocolo));
                StringAssert.Contains(sit1, "<Situacao>1</Situacao>");
                string lote1 = consulta.ConsultarLoteRps(XmlConsultaLote("ConsultarLoteRpsEnvio", prestador.Inscricao, protocolo));
                StringAssert.Contains(lote1, "<Codigo>E071</Codigo>");

                // Protocolo de outro prestador ou inexistente -> E070.
                StringAssert.Contains(
                    consulta.ConsultarSituacaoLoteRps(XmlConsultaLote("ConsultarSituacaoLoteRpsEnvio", outro.Inscricao, protocolo)),
                    "<Codigo>E070</Codigo>");
                StringAssert.Contains(
                    consulta.ConsultarLoteRps(XmlConsultaLote("ConsultarLoteRpsEnvio", prestador.Inscricao, "NC99999999999999")),
                    "<Codigo>E070</Codigo>");

                // Processa: 1 nota valida + 1 item invalido -> situacao 3 com nota e ListaMensagemRetorno.
                new ProcessadorLoteRps().ProcessarPendentes();
                string sit3 = consulta.ConsultarSituacaoLoteRps(XmlConsultaLote("ConsultarSituacaoLoteRpsEnvio", prestador.Inscricao, protocolo));
                StringAssert.Contains(sit3, "<Situacao>3</Situacao>");
                string lote3 = consulta.ConsultarLoteRps(XmlConsultaLote("ConsultarLoteRpsEnvio", prestador.Inscricao, protocolo));
                StringAssert.Contains(lote3, "<ListaNfse><CompNfse>");
                StringAssert.Contains(lote3, "<Codigo>E061</Codigo>");

                // Segundo lote 100% valido -> situacao 4 sem ListaMensagemRetorno.
                string respOk = recepcao.Recepcionar(MontarLote(prestador.Inscricao, 1, CenarioLoteOracle.RpsXml(3, "S1")));
                string protOk = ExtrairTag(respOk, "Protocolo");
                new ProcessadorLoteRps().ProcessarPendentes();
                string sit4 = consulta.ConsultarSituacaoLoteRps(XmlConsultaLote("ConsultarSituacaoLoteRpsEnvio", prestador.Inscricao, protOk));
                StringAssert.Contains(sit4, "<Situacao>4</Situacao>");
                string lote4 = consulta.ConsultarLoteRps(XmlConsultaLote("ConsultarLoteRpsEnvio", prestador.Inscricao, protOk));
                StringAssert.Contains(lote4, "<Numero>2</Numero>");
                Assert.IsFalse(lote4.Contains("<ListaMensagemRetorno>"));
            }
        }

        [TestMethod]
        public void ConsultaNfse_PreservaPeriodoExclusivoPaginacaoCancelamentoESubstituicao()
        {
            var consulta = new ConsultaNfseServico();

            // Validacoes de entrada (E001, E010, E030, E040).
            StringAssert.Contains(consulta.ConsultarNfse("<invalido"), "<Codigo>E001</Codigo>");
            StringAssert.Contains(consulta.ConsultarNfse(XmlConsultaNfse("10000030", "2026-10-01", "2026-10-05")), "<Codigo>E010</Codigo>");
            StringAssert.Contains(consulta.ConsultarNfse(XmlConsultaNfse("10000001", "2026-10-10", "2026-10-01")), "<Codigo>E030</Codigo>");
            StringAssert.Contains(consulta.ConsultarNfse(XmlConsultaNfse("10000001", "2026-09-01", "2026-10-05")), "<Codigo>E030</Codigo>");
            StringAssert.Contains(consulta.ConsultarNfse(XmlConsultaNfse("10000001", "2020-01-01", "2020-01-10")), "<Codigo>E040</Codigo>");

            // Contrato legado 04b/04c: DataFinal e exclusivo.
            string ateDia4 = consulta.ConsultarNfse(XmlConsultaNfse("10000001", "2026-10-01", "2026-10-04"));
            string ateDia5 = consulta.ConsultarNfse(XmlConsultaNfse("10000001", "2026-10-01", "2026-10-05"));
            Assert.IsFalse(ateDia4.Contains("<Numero>21</Numero>"));
            StringAssert.Contains(ateDia5, "<Numero>21</Numero>");

            // Nota substituida da carga base (prestador 10000003, agosto/2026) serializa NfseSubstituicao.
            string comSubstituicao = consulta.ConsultarNfse(XmlConsultaNfse("10000003", "2026-08-01", "2026-09-01"));
            StringAssert.Contains(comSubstituicao, "<NfseSubstituicao><NfseSubstituidora>");

            // Paginacao (51 notas -> pagina 1 com ProximaPagina=true, pagina 2 com false) e NfseCancelamento.
            using (var prestador = new CenarioContrato("N"))
            {
                DateTime dia = new DateTime(2025, 6, 10, 10, 0, 0);
                for (int i = 1; i <= 51; i++)
                    prestador.InserirNota(i, dia.AddMinutes(i), CnpjValido, situacao: i == 1 ? "C" : "N");

                string pag1 = consulta.ConsultarNfse(XmlConsultaNfse(prestador.Inscricao, "2025-06-10", "2025-06-11", pagina: 1));
                string pag2 = consulta.ConsultarNfse(XmlConsultaNfse(prestador.Inscricao, "2025-06-10", "2025-06-11", pagina: 2));
                StringAssert.Contains(pag1, "<ProximaPagina>true</ProximaPagina>");
                StringAssert.Contains(pag1, "<NfseCancelamento><Confirmacao><DataHora>");
                StringAssert.Contains(pag2, "<ProximaPagina>false</ProximaPagina>");
                StringAssert.Contains(pag2, "<Numero>51</Numero>");
            }
        }

        [TestMethod]
        public void ConsultaServicoTomado_AceitaTagTomadorEValidaErros()
        {
            var consulta = new ConsultaNfseServico();
            StringAssert.Contains(consulta.ConsultarNfseServicoTomado("<invalido"), "<Codigo>E001</Codigo>");

            string periodoLongo = "<ConsultarNfseServicoTomadoEnvio><Tomador><CpfCnpj><Cnpj>" + CnpjValido +
                "</Cnpj></CpfCnpj></Tomador><PeriodoEmissao><DataInicial>2026-01-01</DataInicial><DataFinal>2026-03-01</DataFinal></PeriodoEmissao></ConsultarNfseServicoTomadoEnvio>";
            StringAssert.Contains(consulta.ConsultarNfseServicoTomado(periodoLongo), "<Codigo>E030</Codigo>");

            string semResultado = "<ConsultarNfseServicoTomadoEnvio><Tomador><CpfCnpj><Cnpj>" + CnpjValido +
                "</Cnpj></CpfCnpj></Tomador><PeriodoEmissao><DataInicial>2020-01-01</DataInicial><DataFinal>2020-01-10</DataFinal></PeriodoEmissao></ConsultarNfseServicoTomadoEnvio>";
            StringAssert.Contains(consulta.ConsultarNfseServicoTomado(semResultado), "<Codigo>E040</Codigo>");

            using (var prestador = new CenarioContrato("N"))
            {
                prestador.InserirNota(1, new DateTime(2025, 5, 15, 9, 0, 0), CnpjValido);
                string viaTomador = "<ConsultarNfseServicoTomadoEnvio><Tomador><CpfCnpj><Cnpj>" + CnpjValido +
                    "</Cnpj></CpfCnpj></Tomador><PeriodoEmissao><DataInicial>2025-05-15</DataInicial><DataFinal>2025-05-16</DataFinal></PeriodoEmissao></ConsultarNfseServicoTomadoEnvio>";
                string resposta = consulta.ConsultarNfseServicoTomado(viaTomador);
                StringAssert.Contains(resposta, "<Numero>1</Numero>");
                StringAssert.Contains(resposta, "<Cnpj>4252011000110</Cnpj>");
            }
        }

        [TestMethod]
        public void CancelamentoViaXml_CobreConfirmacaoIdempotenciaE001A053()
        {
            var servico = new CancelamentoNfseServico();
            StringAssert.Contains(servico.Cancelar("<invalido"), "<Codigo>E001</Codigo>");
            StringAssert.Contains(servico.Cancelar(XmlCancelamento("10000030", 1)), "<Codigo>E010</Codigo>");

            using (var prestador = new CenarioContrato("N"))
            {
                DateTime compAtual = Convert.ToDateTime(OracleHelper.ExecuteScalar("SELECT TRUNC(SYSDATE, 'MM') FROM DUAL"));
                prestador.InserirNota(1, compAtual.AddHours(10), CnpjValido, valorIss: 15m);
                prestador.InserirNota(2, compAtual.AddHours(11), CnpjValido, valorIss: 20m, situacao: "S");
                prestador.InserirNota(3, compAtual.AddMonths(-2).AddHours(10), CnpjValido, valorIss: 10m);
                new GuiaRepositorio().Recalcular(prestador.Id, compAtual);

                StringAssert.Contains(servico.Cancelar(XmlCancelamento(prestador.Inscricao, 999)), "<Codigo>E050</Codigo>");
                StringAssert.Contains(servico.Cancelar(XmlCancelamento(prestador.Inscricao, 2)), "<Codigo>E051</Codigo>");
                StringAssert.Contains(servico.Cancelar(XmlCancelamento(prestador.Inscricao, 3)), "<Codigo>E052</Codigo>");

                string ok = servico.Cancelar(XmlCancelamento(prestador.Inscricao, 1));
                StringAssert.Contains(ok, "<Confirmacao>");
                StringAssert.Contains(ok, "<Numero>1</Numero>");

                // Repeticao do mesmo cancelamento permanece idempotente.
                string repetido = servico.Cancelar(XmlCancelamento(prestador.Inscricao, 1));
                StringAssert.Contains(repetido, "<Confirmacao>");

                // Guia paga bloqueia cancelamento com E053.
                prestador.InserirNota(4, compAtual.AddHours(12), CnpjValido, valorIss: 30m);
                new GuiaRepositorio().Recalcular(prestador.Id, compAtual);
                OracleHelper.ExecuteNonQuery(
                    "UPDATE GUIAS SET SITUACAO = 'P' WHERE PRESTADOR_ID = :id AND COMPETENCIA = :comp",
                    OracleHelper.P("id", prestador.Id), OracleHelper.P("comp", OracleDbType.Date, compAtual));
                StringAssert.Contains(servico.Cancelar(XmlCancelamento(prestador.Inscricao, 4)), "<Codigo>E053</Codigo>");
            }
        }

        [TestMethod]
        public void ProcessamentoDeLote_RespeitaMeiIssRetidoDeducoesEValorInvalido()
        {
            using (var mei = new CenarioContrato("M"))
            using (var normal = new CenarioContrato("N"))
            {
                DateTime hoje = DateTime.Today;
                DateTime comp = new DateTime(hoje.Year, hoje.Month, 1);

                // MEI: ISS = 0 e guia = 0.
                string protMei = new LoteRepositorio().Inserir(mei.Id, 1, 1,
                    MontarLote(mei.Inscricao, 1, RpsPersonalizado(1, "M1", 1000m, 0m, false, "17.01")));

                // Normal:
                // RPS 1: 1000 - 200 = 800 * 5% = 40.00 (entra na guia)
                // RPS 2: 500 retido -> ISS 25.00 na nota, mas NAO entra na guia do prestador
                // RPS 3: deducao maior que servico -> E062
                // RPS 4: valor servicos zero -> E062
                string itensNormal =
                    RpsPersonalizado(1, "N1", 1000m, 200m, false, "17.01") +
                    RpsPersonalizado(2, "N1", 500m, 0m, true, "17.01") +
                    RpsPersonalizado(3, "N1", 100m, 150m, false, "17.01") +
                    RpsPersonalizado(4, "N1", 0m, 0m, false, "17.01");
                string protNormal = new LoteRepositorio().Inserir(normal.Id, 1, 4, MontarLote(normal.Inscricao, 4, itensNormal));

                new ProcessadorLoteRps().ProcessarPendentes();

                var nfse = new NfseRepositorio();
                var guias = new GuiaRepositorio();

                DataRow notaMei = nfse.ObterPorNumero(mei.Id, 1).Rows[0];
                Assert.AreEqual(0m, Convert.ToDecimal(notaMei["ALIQUOTA"]));
                Assert.AreEqual(0m, Convert.ToDecimal(notaMei["VALOR_ISS"]));
                Assert.AreEqual(0m, Convert.ToDecimal(guias.ObterGuia(mei.Id, comp).Rows[0]["VALOR_ISS"]));

                DataRow notaComDeducao = nfse.ObterPorNumero(normal.Id, 1).Rows[0];
                Assert.AreEqual(800m, Convert.ToDecimal(notaComDeducao["BASE_CALCULO"]));
                Assert.AreEqual(40m, Convert.ToDecimal(notaComDeducao["VALOR_ISS"]));

                DataRow notaRetida = nfse.ObterPorNumero(normal.Id, 2).Rows[0];
                Assert.AreEqual("S", Convert.ToString(notaRetida["ISS_RETIDO"]));
                Assert.AreEqual(25m, Convert.ToDecimal(notaRetida["VALOR_ISS"]));

                // Guia do prestador normal soma apenas a nota nao retida (40.00).
                Assert.AreEqual(40m, Convert.ToDecimal(guias.ObterGuia(normal.Id, comp).Rows[0]["VALOR_ISS"]));

                DataRow loteNormal = new LoteRepositorio().Obter(protNormal).Rows[0];
                Assert.AreEqual(3, Convert.ToInt32(loteNormal["SITUACAO"]));
                string erros = Convert.ToString(loteNormal["ERROS"]);
                StringAssert.Contains(erros, "<Numero>3</Numero>");
                StringAssert.Contains(erros, "<Numero>4</Numero>");
                StringAssert.Contains(erros, "<Codigo>E062</Codigo>");
                Assert.AreEqual(4, Convert.ToInt32(new LoteRepositorio().Obter(protMei).Rows[0]["SITUACAO"]));
            }
        }

        private static string MontarLote(string im, int qtd, string itens)
        {
            return "<EnviarLoteRpsEnvio><LoteRps><NumeroLote>1</NumeroLote><Prestador><Cnpj>" + CnpjValido +
                   "</Cnpj><InscricaoMunicipal>" + im + "</InscricaoMunicipal></Prestador><QuantidadeRps>" +
                   qtd.ToString(CultureInfo.InvariantCulture) + "</QuantidadeRps><ListaRps>" + itens +
                   "</ListaRps></LoteRps></EnviarLoteRpsEnvio>";
        }

        private static string RpsPersonalizado(long numero, string serie, decimal servicos, decimal deducoes, bool retido, string item)
        {
            return "<Rps><InfRps><IdentificacaoRps><Numero>" + numero.ToString(CultureInfo.InvariantCulture) +
                   "</Numero><Serie>" + serie + "</Serie><Tipo>1</Tipo></IdentificacaoRps>" +
                   "<DataEmissao>" + DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "</DataEmissao>" +
                   "<Servico><Valores><ValorServicos>" + servicos.ToString("0.00", CultureInfo.InvariantCulture) +
                   "</ValorServicos><ValorDeducoes>" + deducoes.ToString("0.00", CultureInfo.InvariantCulture) +
                   "</ValorDeducoes><IssRetido>" + (retido ? "1" : "2") + "</IssRetido></Valores>" +
                   "<ItemListaServico>" + item + "</ItemListaServico><Discriminacao>Contrato fiscal</Discriminacao></Servico>" +
                   "<Tomador><IdentificacaoTomador><CpfCnpj><Cpf>" + CpfValido + "</Cpf></CpfCnpj></IdentificacaoTomador>" +
                   "<RazaoSocial>Tomador Contrato</RazaoSocial></Tomador></InfRps></Rps>";
        }

        private static string XmlConsultaLote(string raiz, string im, string protocolo)
        {
            return "<" + raiz + "><Prestador><Cnpj>" + CnpjValido + "</Cnpj><InscricaoMunicipal>" + im +
                   "</InscricaoMunicipal></Prestador><Protocolo>" + protocolo + "</Protocolo></" + raiz + ">";
        }

        private static string XmlConsultaNfse(string im, string ini, string fim, int pagina = 1)
        {
            return "<ConsultarNfseEnvio><Prestador><Cnpj>" + CnpjValido + "</Cnpj><InscricaoMunicipal>" + im +
                   "</InscricaoMunicipal></Prestador><PeriodoEmissao><DataInicial>" + ini +
                   "</DataInicial><DataFinal>" + fim + "</DataFinal></PeriodoEmissao><Pagina>" +
                   pagina.ToString(CultureInfo.InvariantCulture) + "</Pagina></ConsultarNfseEnvio>";
        }

        private static string XmlCancelamento(string im, long numero)
        {
            return "<CancelarNfseEnvio><Pedido><InfPedidoCancelamento><IdentificacaoNfse><Numero>" +
                   numero.ToString(CultureInfo.InvariantCulture) + "</Numero><Cnpj>" + CnpjValido +
                   "</Cnpj><InscricaoMunicipal>" + im + "</InscricaoMunicipal></IdentificacaoNfse>" +
                   "<CodigoCancelamento>1</CodigoCancelamento><Motivo>Teste contrato</Motivo>" +
                   "</InfPedidoCancelamento></Pedido></CancelarNfseEnvio>";
        }

        private static string ExtrairTag(string xml, string tag)
        {
            var doc = new XmlDocument();
            doc.LoadXml(xml);
            XmlNode node = doc.SelectSingleNode("//" + tag);
            Assert.IsNotNull(node, "Tag ausente: " + tag + " em " + xml);
            return node.InnerText;
        }

        private sealed class CenarioContrato : IDisposable
        {
            public long Id { get; }
            public string Inscricao { get; }

            public CenarioContrato(string regime)
            {
                Id = OracleHelper.ToLong(OracleHelper.ExecuteScalar("SELECT SEQ_CONTRIBUINTES.NEXTVAL FROM DUAL"));
                Inscricao = "97" + Id.ToString("D6", CultureInfo.InvariantCulture);
                OracleHelper.ExecuteNonQuery(
                    "INSERT INTO CONTRIBUINTES (ID, INSCRICAO_MUNICIPAL, DOCUMENTO, RAZAO_SOCIAL, REGIME, ATIVO) " +
                    "VALUES (:id, :im, :doc, 'Prestador Contrato', :reg, 'S')",
                    OracleHelper.P("id", Id), OracleHelper.P("im", Inscricao),
                    OracleHelper.P("doc", CnpjValido), OracleHelper.P("reg", regime));
            }

            public void InserirNota(long numero, DateTime emissao, string tomadorDoc, decimal valorIss = 10m, string situacao = "N")
            {
                DateTime comp = new DateTime(emissao.Year, emissao.Month, 1);
                OracleHelper.ExecuteNonQuery(
                    "INSERT INTO NFSE (ID, PRESTADOR_ID, NUMERO, CODIGO_VERIFICACAO, DT_EMISSAO, COMPETENCIA, ITEM_SERVICO, " +
                    "DISCRIMINACAO, VALOR_SERVICOS, VALOR_DEDUCOES, BASE_CALCULO, ALIQUOTA, VALOR_ISS, ISS_RETIDO, " +
                    "TOMADOR_DOCUMENTO, TOMADOR_RAZAO, SITUACAO, DT_CANCELAMENTO) " +
                    "VALUES (SEQ_NFSE.NEXTVAL, :id, :num, 'V00000001', :dt, :comp, '01.01', 'Teste', 500, 0, 500, 0.02, :iss, 'N', :doc, 'Tomador', :sit, :dtCanc)",
                    OracleHelper.P("id", Id), OracleHelper.P("num", numero),
                    OracleHelper.P("dt", OracleDbType.Date, emissao), OracleHelper.P("comp", OracleDbType.Date, comp),
                    OracleHelper.P("iss", OracleDbType.Decimal, valorIss), OracleHelper.P("doc", tomadorDoc),
                    OracleHelper.P("sit", situacao),
                    OracleHelper.P("dtCanc", OracleDbType.Date, situacao == "C" ? (object)emissao.AddHours(1) : DBNull.Value));
            }

            public void Dispose()
            {
                foreach (string tabela in new[] { "NFSE", "RPS", "GUIAS", "LOTES_RPS" })
                    OracleHelper.ExecuteNonQuery("DELETE FROM " + tabela + " WHERE PRESTADOR_ID = :id", OracleHelper.P("id", Id));
                OracleHelper.ExecuteNonQuery("DELETE FROM CONTRIBUINTES WHERE ID = :id", OracleHelper.P("id", Id));
            }
        }
    }
}
