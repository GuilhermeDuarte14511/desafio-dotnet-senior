using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using Oracle.ManagedDataAccess.Types;
using Oracle.ManagedDataAccess.Client;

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
                "SELECT PROTOCOLO FROM LOTES_RPS WHERE SITUACAO = 1 ORDER BY DT_RECEBIMENTO, PROTOCOLO");
            foreach (DataRow r in dt.Rows)
            {
                lista.Add(Convert.ToString(r["PROTOCOLO"]));
            }
            return lista;
        }

        public bool TentarIniciar(string protocolo)
        {
            return OracleHelper.ExecuteNonQuery(
                "UPDATE LOTES_RPS SET SITUACAO = 2 WHERE PROTOCOLO = :prot AND SITUACAO = 1",
                OracleHelper.P("prot", protocolo)) == 1;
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

            public LeitorClob(OracleClob clob)
            {
                _clob = clob;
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

        public void AtualizarSituacao(string protocolo, int situacao)
        {
            string sql = "UPDATE LOTES_RPS SET SITUACAO = :sit WHERE PROTOCOLO = :prot";
            if (situacao >= 3)
                sql = "UPDATE LOTES_RPS SET SITUACAO = :sit, DT_PROCESSAMENTO = SYSDATE WHERE PROTOCOLO = :prot";
            OracleHelper.ExecuteNonQuery(sql,
                OracleHelper.P("sit", situacao),
                OracleHelper.P("prot", protocolo));
        }
    }
}
