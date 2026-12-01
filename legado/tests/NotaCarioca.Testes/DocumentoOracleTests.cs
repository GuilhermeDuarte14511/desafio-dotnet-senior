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
        private const string CnpjPrestador = "12ABC34501DE35";
        private const string CnpjTomador = "AHS62MGW000114";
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
                OracleHelper.P("id", _prestador), OracleHelper.P("im", _im), OracleHelper.P("doc", CnpjPrestador));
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
            DateTime agora = HoraDoBanco();
            string prestador = XmlPrestador();
            const string tomador = "<CpfCnpj><Cnpj>ah.s62.mgw/0001-14</Cnpj></CpfCnpj>";
            string protocolo = RecepcionarEProcessar(agora, tomador);

            var consulta = new ConsultaNfseServico();
            string resultado = consulta.ConsultarLoteRps("<ConsultarLoteRpsEnvio>" + prestador +
                "<Protocolo>" + protocolo + "</Protocolo></ConsultarLoteRpsEnvio>");
            StringAssert.Contains(resultado, "<IdentificacaoPrestador><Cnpj>" + CnpjPrestador + "</Cnpj>");
            StringAssert.Contains(resultado, "<CpfCnpj><Cnpj>" + CnpjTomador + "</Cnpj></CpfCnpj>");

            DataTable rps = OracleHelper.ExecuteDataTable(
                "SELECT TOMADOR_CNPJ_TEXTO, TOMADOR_CNPJ FROM RPS WHERE PRESTADOR_ID = :id",
                OracleHelper.P("id", _prestador));
            Assert.AreEqual(CnpjTomador, Convert.ToString(rps.Rows[0]["TOMADOR_CNPJ_TEXTO"]));
            Assert.AreEqual(DBNull.Value, rps.Rows[0]["TOMADOR_CNPJ"]);

            string periodo = XmlPeriodo(agora.Date);
            StringAssert.Contains(consulta.ConsultarNfse("<ConsultarNfseEnvio>" + prestador + "<Tomador>" + tomador + "</Tomador>" +
                periodo + "</ConsultarNfseEnvio>"), "<CpfCnpj><Cnpj>" + CnpjTomador + "</Cnpj></CpfCnpj>");
            StringAssert.Contains(consulta.ConsultarNfseServicoTomado("<ConsultarNfseServicoTomadoEnvio><Consulente>" +
                tomador + "</Consulente>" + periodo + "</ConsultarNfseServicoTomadoEnvio>"), "<CpfCnpj><Cnpj>" + CnpjTomador + "</Cnpj></CpfCnpj>");

            string cancelamento = new CancelamentoNfseServico().Cancelar("<CancelarNfseEnvio><Pedido><InfPedidoCancelamento><IdentificacaoNfse>" +
                "<Numero>1</Numero><Cnpj>" + CnpjPrestador + "</Cnpj><InscricaoMunicipal>" + _im + "</InscricaoMunicipal>" +
                "</IdentificacaoNfse></InfPedidoCancelamento></Pedido></CancelarNfseEnvio>");
            StringAssert.Contains(cancelamento, "<Confirmacao>");

            DataRow nota = new NfseRepositorio().ObterPorNumero(_prestador, 1).Rows[0];
            Assert.AreEqual("C", Convert.ToString(nota["SITUACAO"]));
            Assert.AreEqual(CnpjPrestador, Convert.ToString(nota["PRESTADOR_DOC"]));
            Assert.AreEqual(CnpjTomador, Convert.ToString(nota["TOMADOR_DOCUMENTO"]));
        }

        [DataTestMethod]
        [DataRow("Cpf", "529 982 247-25", "52998224725", "52998224725")]
        [DataRow("Cnpj", "04 252 011/0001-10", "04252011000110", "4252011000110")]
        public void DocumentoNumericoComEspacosMantemEmissaoConsultaEXmlLegado(string tag, string documento,
            string canonico, string documentoNoXml)
        {
            DateTime agora = HoraDoBanco();
            string tomador = "<CpfCnpj><" + tag + ">" + documento + "</" + tag + "></CpfCnpj>";
            string protocolo = RecepcionarEProcessar(agora, tomador);
            Assert.AreEqual(4, Convert.ToInt32(new LoteRepositorio().Obter(protocolo).Rows[0]["SITUACAO"]));

            DataRow nota = new NfseRepositorio().ObterPorNumero(_prestador, 1).Rows[0];
            Assert.AreEqual(canonico, Convert.ToString(nota["TOMADOR_DOCUMENTO"]));
            string xml = new ConsultaNfseServico().ConsultarNfseServicoTomado(
                "<ConsultarNfseServicoTomadoEnvio><Consulente>" + tomador + "</Consulente>" +
                XmlPeriodo(agora.Date) + "</ConsultarNfseServicoTomadoEnvio>");
            StringAssert.Contains(xml, "<" + tag + ">" + documentoNoXml + "</" + tag + ">");
        }

        [DataTestMethod]
        [DataRow("Cpf", CnpjTomador)]
        [DataRow("Cpf", CnpjNumerico)]
        [DataRow("Cnpj", "52998224725")]
        public void TagTrocadaRejeitaDocumentoNoLoteENasConsultas(string tag, string documento)
        {
            DateTime agora = HoraDoBanco();
            string tomador = "<CpfCnpj><" + tag + ">" + documento + "</" + tag + "></CpfCnpj>";
            string protocolo = RecepcionarEProcessar(agora, tomador);
            DataRow lote = new LoteRepositorio().Obter(protocolo).Rows[0];
            Assert.AreEqual(3, Convert.ToInt32(lote["SITUACAO"]), "O RPS deve ser rejeitado.");
            StringAssert.Contains(Convert.ToString(lote["ERROS"]), "<Codigo>E020</Codigo>");
            Assert.AreEqual(0, new NfseRepositorio().ObterPorNumero(_prestador, 1).Rows.Count);

            var consulta = new ConsultaNfseServico();
            string periodo = XmlPeriodo(agora.Date);
            StringAssert.Contains(consulta.ConsultarNfse("<ConsultarNfseEnvio>" + XmlPrestador() +
                "<Tomador>" + tomador + "</Tomador>" + periodo + "</ConsultarNfseEnvio>"), "<Codigo>E020</Codigo>");
            StringAssert.Contains(consulta.ConsultarNfseServicoTomado("<ConsultarNfseServicoTomadoEnvio><Consulente>" +
                tomador + "</Consulente>" + periodo + "</ConsultarNfseServicoTomadoEnvio>"), "<Codigo>E020</Codigo>");
        }

        private static DateTime HoraDoBanco()
        {
            return Convert.ToDateTime(OracleHelper.ExecuteScalar("SELECT SYSDATE FROM DUAL"));
        }

        private string XmlPrestador()
        {
            return "<Prestador><Cnpj>" + CnpjPrestador + "</Cnpj><InscricaoMunicipal>" + _im +
                "</InscricaoMunicipal></Prestador>";
        }

        private static string XmlPeriodo(DateTime dia)
        {
            return "<PeriodoEmissao><DataInicial>" + dia.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
                "</DataInicial><DataFinal>" + dia.AddDays(1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) +
                "</DataFinal></PeriodoEmissao>";
        }

        private string RecepcionarEProcessar(DateTime agora, string tomador)
        {
            string emissao = agora.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            string lote = "<EnviarLoteRpsEnvio><LoteRps><NumeroLote>1</NumeroLote>" + XmlPrestador() +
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
            return protocolo.InnerText;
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
