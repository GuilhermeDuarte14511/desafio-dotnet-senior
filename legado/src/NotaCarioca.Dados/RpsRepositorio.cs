using System;
using System.Data;
using System.Globalization;
using NotaCarioca.Dominio;
using Oracle.ManagedDataAccess.Client;

namespace NotaCarioca.Dados
{
    public class RpsRepositorio
    {
        public long? ObterNumeroEmitido(OracleConnection conn, OracleTransaction tx, long prestadorId,
                                       string serie, long numero, string protocolo, int indice)
        {
            string sql = "SELECT n.NUMERO FROM RPS r JOIN NFSE n ON n.ID = r.NFSE_ID " +
                         "WHERE r.PRESTADOR_ID = :prest AND r.NUMERO = :num AND r.PROTOCOLO = :prot " +
                         "AND r.ORDEM_LOTE = :ordem AND (r.SERIE = :serie OR (r.SERIE IS NULL AND :serie IS NULL))";
            object valor = OracleHelper.ExecuteScalar(conn, tx, sql,
                OracleHelper.P("prest", prestadorId), OracleHelper.P("num", numero),
                OracleHelper.P("prot", protocolo), OracleHelper.P("ordem", indice),
                OracleHelper.P("serie", OracleDbType.Varchar2, serie));
            return valor == null || valor == DBNull.Value ? (long?)null : Convert.ToInt64(valor);
        }

        public long Inserir(OracleConnection conn, OracleTransaction tx, long prestadorId, long numero, string serie, int tipo,
                            DateTime dtEmissao, string protocolo, string tomadorDoc, string tomadorRazao, int? ordemLote = null)
        {
            string documento = ValidadorDocumento.NormalizarCpfOuCnpj(tomadorDoc);
            string cnpjTexto = documento.Length == 14 ? documento : null;
            object cnpj = DBNull.Value;
            object cpf = DBNull.Value;
            long numeroDocumento;
            if (long.TryParse(documento, NumberStyles.None, CultureInfo.InvariantCulture, out numeroDocumento))
            {
                if (cnpjTexto != null)
                    cnpj = numeroDocumento;
                else if (documento.Length == 11)
                    cpf = numeroDocumento;
            }

            string sql = "INSERT INTO RPS (ID, PRESTADOR_ID, NUMERO, SERIE, TIPO, DT_EMISSAO, PROTOCOLO, " +
                         "TOMADOR_CNPJ, TOMADOR_CNPJ_TEXTO, TOMADOR_CPF, TOMADOR_RAZAO, ORDEM_LOTE) " +
                         "VALUES (SEQ_RPS.NEXTVAL, :prest, :num, :serie, :tipo, :dt, :prot, :cnpj, :cnpjTexto, :cpf, :razao, :ordem) " +
                         "RETURNING ID INTO :id";
            OracleParameter oId = new OracleParameter("id", OracleDbType.Int64);
            oId.Direction = ParameterDirection.Output;
            OracleHelper.ExecuteNonQuery(conn, tx, sql,
                OracleHelper.P("prest", prestadorId),
                OracleHelper.P("num", numero),
                OracleHelper.P("serie", serie),
                OracleHelper.P("tipo", tipo),
                OracleHelper.P("dt", OracleDbType.Date, dtEmissao),
                OracleHelper.P("prot", protocolo),
                OracleHelper.P("cnpj", OracleDbType.Int64, cnpj),
                OracleHelper.P("cnpjTexto", OracleDbType.Varchar2, cnpjTexto),
                OracleHelper.P("cpf", OracleDbType.Int64, cpf),
                OracleHelper.P("razao", tomadorRazao),
                OracleHelper.P("ordem", OracleDbType.Int32, ordemLote),
                oId);
            return Convert.ToInt64(oId.Value.ToString());
        }
    }
}
