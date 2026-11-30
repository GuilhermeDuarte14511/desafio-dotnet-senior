using System;
using System.Globalization;
using NotaCarioca.Dominio;
using Oracle.ManagedDataAccess.Client;

namespace NotaCarioca.Dados
{
    public class RpsRepositorio
    {
        public bool Existe(OracleConnection conn, OracleTransaction tx, long prestadorId, string serie, long numero)
        {
            OracleHelper.ExecuteScalar(conn, tx, "SELECT ID FROM CONTRIBUINTES WHERE ID = :prest FOR UPDATE",
                OracleHelper.P("prest", prestadorId));
            string sql = "SELECT COUNT(*) FROM RPS WHERE PRESTADOR_ID = :prest AND NUMERO = :num " +
                         (string.IsNullOrEmpty(serie) ? "AND SERIE IS NULL" : "AND SERIE = :serie");
            OracleParameter prestador = OracleHelper.P("prest", prestadorId);
            OracleParameter numeroRps = OracleHelper.P("num", numero);
            object encontrado = string.IsNullOrEmpty(serie)
                ? OracleHelper.ExecuteScalar(conn, tx, sql, prestador, numeroRps)
                : OracleHelper.ExecuteScalar(conn, tx, sql, prestador, numeroRps, OracleHelper.P("serie", serie));
            return Convert.ToInt32(encontrado) > 0;
        }

        public long Inserir(OracleConnection conn, OracleTransaction tx, long prestadorId, long numero, string serie, int tipo,
                            DateTime dtEmissao, string protocolo, string tomadorDoc, string tomadorRazao)
        {
            long id = Convert.ToInt64(OracleHelper.ExecuteScalar(conn, tx, "SELECT SEQ_RPS.NEXTVAL FROM DUAL"));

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
                         "TOMADOR_CNPJ, TOMADOR_CNPJ_TEXTO, TOMADOR_CPF, TOMADOR_RAZAO) " +
                         "VALUES (:id, :prest, :num, :serie, :tipo, :dt, :prot, :cnpj, :cnpjTexto, :cpf, :razao)";
            OracleHelper.ExecuteNonQuery(conn, tx, sql,
                OracleHelper.P("id", id),
                OracleHelper.P("prest", prestadorId),
                OracleHelper.P("num", numero),
                OracleHelper.P("serie", serie),
                OracleHelper.P("tipo", tipo),
                OracleHelper.P("dt", OracleDbType.Date, dtEmissao),
                OracleHelper.P("prot", protocolo),
                OracleHelper.P("cnpj", OracleDbType.Int64, cnpj),
                OracleHelper.P("cnpjTexto", OracleDbType.Varchar2, cnpjTexto),
                OracleHelper.P("cpf", OracleDbType.Int64, cpf),
                OracleHelper.P("razao", tomadorRazao));
            return id;
        }
    }
}
