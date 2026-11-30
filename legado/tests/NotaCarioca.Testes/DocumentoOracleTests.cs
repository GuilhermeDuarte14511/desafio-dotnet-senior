using System;
using System.Data;
using System.Globalization;
using System.Xml;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using NotaCarioca.Dados;
using NotaCarioca.Servicos;

namespace NotaCarioca.Testes
{
    [TestClass]
    [TestCategory("Oracle")]
    public class DocumentoOracleTests
    {
        private const string CnpjAlfa = "12ABC34501DE35";
        private const string CnpjNumerico = "04252011000110";
        private long _prestador;
        private string _im;

        [TestInitialize]
        public void CriarPrestador()
        {
            _prestador = Convert.ToInt64(OracleHelper.ExecuteScalar("SELECT SEQ_CONTRIBUINTES.NEXTVAL FROM DUAL"));
            _im = _prestador.ToString("D8", CultureInfo.InvariantCulture);
            OracleHelper.ExecuteNonQuery(
                "INSERT INTO CONTRIBUINTES (ID, INSCRICAO_MUNICIPAL, DOCUMENTO, RAZAO_SOCIAL) VALUES (:id, :im, :doc, 'Teste CNPJ')",
                OracleHelper.P("id", _prestador), OracleHelper.P("im", _im), OracleHelper.P("doc", CnpjAlfa));
        }

        [TestCleanup]
        public void LimparPrestador()
        {
            OracleHelper.ExecuteNonQuery("DELETE FROM RPS WHERE PRESTADOR_ID = :id", OracleHelper.P("id", _prestador));
            OracleHelper.ExecuteNonQuery("DELETE FROM NFSE WHERE PRESTADOR_ID = :id", OracleHelper.P("id", _prestador));
            OracleHelper.ExecuteNonQuery("DELETE FROM GUIAS WHERE PRESTADOR_ID = :id", OracleHelper.P("id", _prestador));
            OracleHelper.ExecuteNonQuery("DELETE FROM LOTES_RPS WHERE PRESTADOR_ID = :id", OracleHelper.P("id", _prestador));
            OracleHelper.ExecuteNonQuery("DELETE FROM CONTRIBUINTES WHERE ID = :id", OracleHelper.P("id", _prestador));
        }

        [TestMethod]
        public void CnpjAlfanumerico_PercorreRecepcaoEmissaoConsultasECancelamento()
        {
            DateTime agora = Convert.ToDateTime(OracleHelper.ExecuteScalar("SELECT SYSDATE FROM DUAL"));
            string data = agora.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string emissao = agora.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            string prestador = "<Prestador><Cnpj>" + CnpjAlfa + "</Cnpj><InscricaoMunicipal>" + _im + "</InscricaoMunicipal></Prestador>";
            string tomador = "<CpfCnpj><Cnpj>12.abc.345/01de-35</Cnpj></CpfCnpj>";
            string lote = "<EnviarLoteRpsEnvio><LoteRps><NumeroLote>1</NumeroLote>" + prestador +
                "<QuantidadeRps>1</QuantidadeRps><ListaRps><Rps><InfRps>" +
                "<IdentificacaoRps><Numero>1</Numero><Serie>A1</Serie><Tipo>1</Tipo></IdentificacaoRps>" +
                "<DataEmissao>" + emissao + "</DataEmissao>" +
                "<Servico><Valores><ValorServicos>100</ValorServicos><IssRetido>2</IssRetido></Valores>" +
                "<ItemListaServico>01.01</ItemListaServico><Discriminacao>Servico</Discriminacao></Servico>" +
                "<Tomador><IdentificacaoTomador>" + tomador + "</IdentificacaoTomador><RazaoSocial>Teste</RazaoSocial></Tomador>" +
                "</InfRps></Rps></ListaRps></LoteRps></EnviarLoteRpsEnvio>";

            var xml = new XmlDocument();
            xml.LoadXml(new RecepcaoLoteServico().Recepcionar(lote));
            XmlNode protocolo = xml.SelectSingleNode("/EnviarLoteRpsResposta/Protocolo");
            Assert.IsNotNull(protocolo);
            new ProcessadorLoteRps().ProcessarPendentes();

            var consulta = new ConsultaNfseServico();
            string resultado = consulta.ConsultarLoteRps("<ConsultarLoteRpsEnvio>" + prestador +
                "<Protocolo>" + protocolo.InnerText + "</Protocolo></ConsultarLoteRpsEnvio>");
            StringAssert.Contains(resultado, "<IdentificacaoPrestador><Cnpj>" + CnpjAlfa + "</Cnpj>");
            StringAssert.Contains(resultado, "<CpfCnpj><Cnpj>" + CnpjAlfa + "</Cnpj></CpfCnpj>");

            const string sqlRps = "SELECT TOMADOR_CNPJ_TEXTO FROM RPS WHERE PRESTADOR_ID = :id";
            Assert.AreEqual(CnpjAlfa, Convert.ToString(OracleHelper.ExecuteScalar(sqlRps, OracleHelper.P("id", _prestador))));

            string fim = agora.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string periodo = "<PeriodoEmissao><DataInicial>" + data + "</DataInicial><DataFinal>" + fim + "</DataFinal></PeriodoEmissao>";
            StringAssert.Contains(consulta.ConsultarNfse("<ConsultarNfseEnvio>" + prestador + "<Tomador>" + tomador + "</Tomador>" +
                periodo + "</ConsultarNfseEnvio>"), "<CpfCnpj><Cnpj>" + CnpjAlfa + "</Cnpj></CpfCnpj>");
            StringAssert.Contains(consulta.ConsultarNfseServicoTomado("<ConsultarNfseServicoTomadoEnvio><Consulente>" +
                tomador + "</Consulente>" + periodo + "</ConsultarNfseServicoTomadoEnvio>"), "<CpfCnpj><Cnpj>" + CnpjAlfa + "</Cnpj></CpfCnpj>");

            string cancelamento = new CancelamentoNfseServico().Cancelar("<CancelarNfseEnvio><Pedido><InfPedidoCancelamento><IdentificacaoNfse>" +
                "<Numero>1</Numero><Cnpj>" + CnpjAlfa + "</Cnpj><InscricaoMunicipal>" + _im + "</InscricaoMunicipal>" +
                "</IdentificacaoNfse></InfPedidoCancelamento></Pedido></CancelarNfseEnvio>");
            StringAssert.Contains(cancelamento, "<Confirmacao>");
            StringAssert.Contains(cancelamento, "<Cnpj>" + CnpjAlfa + "</Cnpj>");
        }

        [TestMethod]
        public void ServicoTomado_FiltraDocumentoExatoEConservaPaginaEIntervalo()
        {
            DateTime inicio = new DateTime(2020, 10, 1);
            DateTime fim = inicio.AddDays(1);
            using (var conexao = OracleHelper.AbrirConexao())
            using (var transacao = conexao.BeginTransaction())
            {
                InserirNota(conexao, transacao, 1, inicio, CnpjNumerico.TrimStart('0'));
                for (int i = 2; i <= 53; i++)
                    InserirNota(conexao, transacao, i, inicio, CnpjNumerico);
                InserirNota(conexao, transacao, 54, fim, CnpjNumerico);
                transacao.Commit();
            }

            var repositorio = new NfseRepositorio();
            DataTable primeira = repositorio.ConsultarServicoTomado("04.252.011/0001-10", inicio, fim, 1);
            DataTable segunda = repositorio.ConsultarServicoTomado(CnpjNumerico, inicio, fim, 2);
            Assert.AreEqual(51, primeira.Rows.Count, "A 51a linha sinaliza a próxima página.");
            Assert.AreEqual(2L, Convert.ToInt64(primeira.Rows[0]["NUMERO"]));
            Assert.AreEqual(2, segunda.Rows.Count);
            Assert.AreEqual(52L, Convert.ToInt64(segunda.Rows[0]["NUMERO"]));
            Assert.AreEqual(53L, Convert.ToInt64(segunda.Rows[1]["NUMERO"]));
        }

        private void InserirNota(Oracle.ManagedDataAccess.Client.OracleConnection conexao,
            Oracle.ManagedDataAccess.Client.OracleTransaction transacao, long numero, DateTime data, string doc)
        {
            const string sql = "INSERT INTO NFSE (ID, PRESTADOR_ID, NUMERO, DT_EMISSAO, COMPETENCIA, TOMADOR_DOCUMENTO) " +
                "VALUES (SEQ_NFSE.NEXTVAL, :prest, :num, :dt, TRUNC(:dt, 'MM'), :doc)";
            OracleHelper.ExecuteNonQuery(conexao, transacao, sql, OracleHelper.P("prest", _prestador),
                OracleHelper.P("num", numero), OracleHelper.P("dt", data), OracleHelper.P("doc", doc));
        }
    }
}
