using System;
using System.Collections.Generic;
using System.Data;
using System.Threading;
using System.Text;
using System.Threading.Tasks;
using NotaCarioca.Dados;
using NotaCarioca.Dominio;
using NotaCarioca.Servicos.Modelos;
using Oracle.ManagedDataAccess.Client;

namespace NotaCarioca.Servicos
{
    public class ProcessadorLoteRps
    {
        private int _executando;

        private LoteRepositorio _lotes = new LoteRepositorio();
        private RpsRepositorio _rps = new RpsRepositorio();
        private NfseRepositorio _nfse = new NfseRepositorio();
        private GuiaRepositorio _guias = new GuiaRepositorio();
        private ContribuinteRepositorio _contribuintes = new ContribuinteRepositorio();

        public void ProcessarPendentes()
        {
            if (Interlocked.Exchange(ref _executando, 1) != 0) return;
            try
            {
                Parallel.ForEach(_lotes.ObterPendentes(), new ParallelOptions { MaxDegreeOfParallelism = 4 }, protocolo =>
                {
                    try
                    {
                        _lotes.ProcessarComExclusividade(protocolo, () => ProcessarLote(protocolo));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("falha no lote {0}: {1}", protocolo, ex);
                    }
                });
            }
            finally
            {
                Volatile.Write(ref _executando, 0);
            }
        }

        private void ProcessarLote(string protocolo)
        {
            DateTime inicio = DateTime.Now;
            DataTable info = _lotes.ObterProcessamento(protocolo);
            long prestadorId = Convert.ToInt64(info.Rows[0]["PRESTADOR_ID"]);
            string regime = Convert.ToString(info.Rows[0]["REGIME"]);

            Dictionary<string, decimal> itens = new Dictionary<string, decimal>();
            foreach (DataRow r in _contribuintes.ListarItensServico().Rows)
                itens[Convert.ToString(r["CODIGO"])] = Convert.ToDecimal(r["ALIQUOTA"]);

            StringBuilder erros = new StringBuilder();
            int quantidade = 0;
            int qtdErros = 0;
            HashSet<DateTime> competencias = new HashSet<DateTime>();
            using (OracleConnection conn = OracleHelper.AbrirConexao())
            {
                foreach (RpsLote rps in _lotes.LerXml<RpsLote>(protocolo, LeitorLoteRps.LerItens))
                {
                    quantidade++;
                    ResultadoRps res = ProcessarRps(conn, rps, prestadorId, regime, protocolo, itens);
                    if (res.Sucesso)
                    {
                        competencias.Add(Competencia.PrimeiroDia(rps.DataEmissao));
                    }
                    else
                    {
                        if (qtdErros++ == 0) erros.Append("<ListaMensagemRetorno>");
                        erros.Append(XmlNfseBuilder.MensagemRps(res));
                    }
                }
            }

            foreach (DateTime comp in competencias)
                _guias.Recalcular(prestadorId, comp);

            if (qtdErros > 0) erros.Append("</ListaMensagemRetorno>");
            _lotes.Concluir(protocolo, qtdErros > 0 ? erros.ToString() : null);
            Console.WriteLine("lote {0} concluido em {1:0.0}s: {2} resultados, {3} com erro",
                protocolo, (DateTime.Now - inicio).TotalSeconds, quantidade, qtdErros);
        }
        private ResultadoRps ProcessarRps(OracleConnection conn, RpsLote rps, long prestadorId, string regime, string protocolo, Dictionary<string, decimal> itens)
        {
            ResultadoRps res = NovoResultado(rps);

            if (!ValidadorDocumento.ValidarCpfOuCnpj(rps.TomadorDocumento))
                return Erro(res, CodigosRetorno.E020);
            if (rps.ItemListaServico == null || !itens.ContainsKey(rps.ItemListaServico))
                return Erro(res, CodigosRetorno.E061);
            if (rps.ValorServicos <= 0 || rps.ValorDeducoes < 0 || rps.ValorDeducoes > rps.ValorServicos)
                return Erro(res, CodigosRetorno.E062);

            try
            {
                using (OracleTransaction tx = conn.BeginTransaction())
                {
                    if (!_rps.Existe(conn, tx, prestadorId, rps.Serie, rps.Numero))
                    {
                        long rpsId = _rps.Inserir(conn, tx, prestadorId, rps.Numero, rps.Serie, rps.Tipo, rps.DataEmissao,
                                                  protocolo, rps.TomadorDocumento, rps.TomadorRazaoSocial, rps.Indice);

                        decimal aliquota = CalculoIss.AliquotaEfetiva(itens[rps.ItemListaServico], regime);
                        decimal baseCalculo = CalculoIss.CalcularBase(rps.ValorServicos, rps.ValorDeducoes);
                        decimal valorIss = CalculoIss.CalcularValorIss(baseCalculo, aliquota, regime);

                        long nfseId;
                        long numero;
                        string codigo;
                        _nfse.GerarNfse(conn, tx, rpsId, prestadorId, Competencia.PrimeiroDia(rps.DataEmissao),
                                        rps.ItemListaServico, rps.Discriminacao, rps.ValorServicos, rps.ValorDeducoes,
                                        aliquota, valorIss, rps.IssRetido, rps.TomadorDocumento, rps.TomadorRazaoSocial,
                                        out nfseId, out numero, out codigo);
                        tx.Commit();

                        res.Sucesso = true;
                        res.NfseNumero = numero;
                    }
                    else
                    {
                        long? numeroEmitido = _rps.ObterNumeroEmitido(conn, tx, prestadorId,
                            rps.Serie, rps.Numero, protocolo, rps.Indice);
                        if (numeroEmitido.HasValue)
                        {
                            res.Sucesso = true;
                            res.NfseNumero = numeroEmitido.Value;
                            return res;
                        }
                        tx.Rollback();
                        return Erro(res, CodigosRetorno.E060);
                    }
                }
            }
            catch (OracleException ex)
            {
                if (ex.Number == 20060 || (ex.Number == 1 && ex.Message.Contains("UK_RPS_IDENTIDADE")))
                    return Erro(res, CodigosRetorno.E060);
                res.Sucesso = false;
                res.Codigo = CodigosRetorno.E999;
                res.Mensagem = ex.Message;
            }
            return res;
        }

        private static ResultadoRps NovoResultado(RpsLote rps)
        {
            ResultadoRps res = new ResultadoRps();
            res.Indice = rps.Indice;
            res.NumeroRps = rps.Numero;
            res.Serie = rps.Serie;
            return res;
        }

        private static ResultadoRps Erro(ResultadoRps res, string codigo)
        {
            res.Sucesso = false;
            res.Codigo = codigo;
            res.Mensagem = CodigosRetorno.Mensagem(codigo);
            return res;
        }
    }
}
