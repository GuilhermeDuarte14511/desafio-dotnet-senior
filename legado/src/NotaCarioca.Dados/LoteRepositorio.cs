using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using Oracle.ManagedDataAccess.Client;
using Oracle.ManagedDataAccess.Types;

namespace NotaCarioca.Dados
{
    public class LoteRepositorio
    {
        public string Inserir(long prestadorId, long numeroLote, int qtdRps, string xmlLote)
        {
            using (OracleConnection conn = OracleHelper.AbrirConexao())
            {
                long seq = Convert.ToInt64(OracleHelper.ExecuteScalar(conn, null, "SELECT SEQ_PROTOCOLO.NEXTVAL FROM DUAL"));
                string protocolo = "NC" + DateTime.Now.ToString("yyyyMM") + seq.ToString("D8");

                string sql = "INSERT INTO LOTES_RPS (PROTOCOLO, PRESTADOR_ID, NUMERO_LOTE, QTD_RPS, SITUACAO, XML_LOTE, DT_RECEBIMENTO) " +
                             "VALUES (:prot, :prest, :numlote, :qtd, 1, :xml, SYSDATE)";
                OracleHelper.ExecuteNonQuery(conn, null, sql,
                    OracleHelper.P("prot", protocolo),
                    OracleHelper.P("prest", prestadorId),
                    OracleHelper.P("numlote", numeroLote),
                    OracleHelper.P("qtd", qtdRps),
                    OracleHelper.P("xml", OracleDbType.Clob, xmlLote));
                return protocolo;
            }
        }

        public DataTable Obter(string protocolo)
        {
            string sql = "SELECT PROTOCOLO, PRESTADOR_ID, NUMERO_LOTE, QTD_RPS, SITUACAO, ERROS, DT_RECEBIMENTO, DT_PROCESSAMENTO " +
                         "FROM LOTES_RPS WHERE PROTOCOLO = :prot";
            return OracleHelper.ExecuteDataTable(sql, OracleHelper.P("prot", protocolo));
        }

        public List<string> ObterPendentes()
        {
            List<string> lista = new List<string>();
            DataTable dt = OracleHelper.ExecuteDataTable(
                "SELECT l.PROTOCOLO FROM LOTES_RPS l " +
                "WHERE l.SITUACAO = 1 OR (l.SITUACAO = 2 AND EXISTS (" +
                "SELECT 1 FROM LOTES_RPS_EXECUCAO e WHERE e.PROTOCOLO = l.PROTOCOLO)) " +
                "ORDER BY l.DT_RECEBIMENTO, l.PROTOCOLO");
            foreach (DataRow r in dt.Rows)
            {
                lista.Add(Convert.ToString(r["PROTOCOLO"]));
            }
            return lista;
        }

        public void ProcessarComExclusividade(string protocolo, Action processar)
        {
            try
            {
                OracleHelper.ExecuteNonQuery(
                    "INSERT INTO LOTES_RPS_EXECUCAO (PROTOCOLO) " +
                    "SELECT l.PROTOCOLO FROM LOTES_RPS l WHERE l.PROTOCOLO = :prot AND l.SITUACAO = 1 " +
                    "AND NOT EXISTS (SELECT 1 FROM LOTES_RPS_EXECUCAO e WHERE e.PROTOCOLO = l.PROTOCOLO)",
                    OracleHelper.P("prot", protocolo));
            }
            catch (OracleException ex) when (ex.Number == 1 && ex.Message.Contains("PK_LOTES_RPS_EXECUCAO"))
            {
                // Outro worker criou o registro de controle. A posse e decidida abaixo.
            }

            using (OracleConnection conn = OracleHelper.AbrirConexao())
            using (OracleTransaction tx = conn.BeginTransaction())
            {
                object lockObtido = OracleHelper.ExecuteScalar(conn, tx,
                    "SELECT PROTOCOLO FROM LOTES_RPS_EXECUCAO WHERE PROTOCOLO = :prot FOR UPDATE SKIP LOCKED",
                    OracleHelper.P("prot", protocolo));
                if (lockObtido == null || lockObtido == DBNull.Value) return;

                // O registro de controle fica bloqueado enquanto a sessao viver.
                // A situacao do lote e publicada em outra sessao para as consultas SOAP.
                if (OracleHelper.ExecuteNonQuery(
                    "UPDATE LOTES_RPS SET SITUACAO = 2 WHERE PROTOCOLO = :prot AND SITUACAO IN (1, 2)",
                    OracleHelper.P("prot", protocolo)) != 1) return;
                processar();
                OracleHelper.ExecuteNonQuery(conn, tx,
                    "DELETE FROM LOTES_RPS_EXECUCAO WHERE PROTOCOLO = :prot " +
                    "AND EXISTS (SELECT 1 FROM LOTES_RPS l WHERE l.PROTOCOLO = :prot AND l.SITUACAO IN (3, 4))",
                    OracleHelper.P("prot", protocolo));
                tx.Commit();
            }
        }

        public IEnumerable<T> LerXml<T>(string protocolo, Func<TextReader, IEnumerable<T>> ler)
        {
            using (OracleConnection conn = OracleHelper.AbrirConexao())
            using (OracleCommand cmd = conn.CreateCommand())
            {
                cmd.CommandText = "SELECT XML_LOTE FROM LOTES_RPS WHERE PROTOCOLO = :prot";
                cmd.Parameters.Add(OracleHelper.P("prot", protocolo));
                using (OracleDataReader resultado = cmd.ExecuteReader())
                {
                    if (!resultado.Read() || resultado.IsDBNull(0))
                        throw new InvalidOperationException("XML ausente para o lote " + protocolo);
                    using (OracleClob clob = resultado.GetOracleClob(0))
                    using (TextReader xml = new LeitorClob(clob))
                        foreach (T item in ler(xml))
                            yield return item;
                }
            }
        }

        private sealed class LeitorClob : TextReader
        {
            private readonly OracleClob _clob;
            private readonly char[] _unico = new char[1];

            public LeitorClob(OracleClob clob)
            {
                _clob = clob;
            }

            public override int Read()
            {
                return _clob.Read(_unico, 0, 1) == 1 ? _unico[0] : -1;
            }

            public override int Read(char[] buffer, int index, int count)
            {
                return _clob.Read(buffer, index, count);
            }
        }

        public void Concluir(string protocolo, string erros)
        {
            OracleHelper.ExecuteNonQuery(
                "UPDATE LOTES_RPS SET SITUACAO = :sit, ERROS = :erros, DT_PROCESSAMENTO = SYSDATE WHERE PROTOCOLO = :prot",
                OracleHelper.P("sit", erros == null ? 4 : 3),
                OracleHelper.P("erros", OracleDbType.Clob, erros),
                OracleHelper.P("prot", protocolo));
        }

        public DataTable ObterProcessamento(string protocolo)
        {
            return OracleHelper.ExecuteDataTable(
                "SELECT l.PRESTADOR_ID, l.NUMERO_LOTE, c.INSCRICAO_MUNICIPAL, c.REGIME " +
                "FROM LOTES_RPS l JOIN CONTRIBUINTES c ON c.ID = l.PRESTADOR_ID WHERE l.PROTOCOLO = :prot",
                OracleHelper.P("prot", protocolo));
        }
    }
}
