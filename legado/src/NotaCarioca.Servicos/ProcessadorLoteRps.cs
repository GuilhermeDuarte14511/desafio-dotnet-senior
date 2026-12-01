using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Data;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NotaCarioca.Dados;
using NotaCarioca.Dominio;
using NotaCarioca.Servicos.Modelos;
using Oracle.ManagedDataAccess.Client;

namespace NotaCarioca.Servicos
{
    public class ProcessadorLoteRps
    {
        private const int MaxLotesSimultaneos = 4;

        private readonly SemaphoreSlim _semaforo = new SemaphoreSlim(MaxLotesSimultaneos, MaxLotesSimultaneos);
        private readonly ConcurrentDictionary<string, byte> _emAndamento = new ConcurrentDictionary<string, byte>();

        private readonly LoteRepositorio _lotes = new LoteRepositorio();
        private readonly RpsRepositorio _rps = new RpsRepositorio();
        private readonly NfseRepositorio _nfse = new NfseRepositorio();
        private readonly GuiaRepositorio _guias = new GuiaRepositorio();
        private readonly ContribuinteRepositorio _contribuintes = new ContribuinteRepositorio();

        public void ProcessarPendentes()
        {
            List<string> pendentes = _lotes.ObterPendentes();
            List<Task> tarefas = new List<Task>();
            foreach (string protocolo in pendentes)
            {
                if (!_emAndamento.TryAdd(protocolo, 0))
                    continue;

                if (!_semaforo.Wait(0))
                {
                    _emAndamento.TryRemove(protocolo, out _);
                    // Se todos os slots ja estao ocupados por outra varredura, nao empilha threads do timer.
                    if (tarefas.Count == 0)
                        break;

                    _semaforo.Wait();
                    if (!_emAndamento.TryAdd(protocolo, 0))
                    {
                        _semaforo.Release();
                        continue;
                    }
                }

                string prot = protocolo;
                tarefas.Add(Task.Run(() =>
                {
                    try
                    {
                        _lotes.ProcessarComExclusividade(prot, () => ProcessarLote(prot));
                    }
                    catch (Exception ex)
                    {
                        Console.WriteLine("falha no lote {0}: {1}", prot, ex);
                    }
                    finally
                    {
                        _emAndamento.TryRemove(prot, out _);
                        _semaforo.Release();
                    }
                }));
            }

            if (tarefas.Count > 0)
                Task.WaitAll(tarefas.ToArray());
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
                        if (qtdErros == 0) erros.Append("<ListaMensagemRetorno>");
                        qtdErros++;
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

            if (!ValidadorDocumento.ValidarCpfOuCnpj(rps.TomadorDocumento, rps.TomadorEhCnpj))
                return Erro(res, CodigosRetorno.E020);
            decimal aliquotaItem;
            if (rps.ItemListaServico == null || !itens.TryGetValue(rps.ItemListaServico, out aliquotaItem))
                return Erro(res, CodigosRetorno.E061);
            if (rps.ValorServicos <= 0 || rps.ValorDeducoes < 0 || rps.ValorDeducoes > rps.ValorServicos)
                return Erro(res, CodigosRetorno.E062);

            try
            {
                using (OracleTransaction tx = conn.BeginTransaction())
                {
                    long rpsId = _rps.Inserir(conn, tx, prestadorId, rps.Numero, rps.Serie, rps.Tipo, rps.DataEmissao,
                        protocolo, rps.TomadorDocumento, rps.TomadorRazaoSocial, rps.Indice);

                    decimal aliquota = CalculoIss.AliquotaEfetiva(aliquotaItem, regime);
                    decimal baseCalculo = CalculoIss.CalcularBase(rps.ValorServicos, rps.ValorDeducoes);
                    decimal valorIss = CalculoIss.CalcularValorIss(baseCalculo, aliquota, regime);

                    long numero;
                    _nfse.GerarNfse(conn, tx, rpsId, prestadorId, Competencia.PrimeiroDia(rps.DataEmissao),
                        rps.ItemListaServico, rps.Discriminacao, rps.ValorServicos, rps.ValorDeducoes,
                        aliquota, valorIss, rps.IssRetido, rps.TomadorDocumento, rps.TomadorRazaoSocial,
                        out _, out numero, out _);
                    tx.Commit();

                    res.Sucesso = true;
                    res.NfseNumero = numero;
                }
            }
            catch (OracleException ex)
            {
                if (ex.Number == 1 && ex.Message.Contains("UK_RPS_IDENTIDADE"))
                {
                    // Em retomada apos queda, o mesmo item do lote pode ja ter sido efetivado.
                    long? numeroEmitido = _rps.ObterNumeroEmitido(conn, null, prestadorId,
                        rps.Serie, rps.Numero, protocolo, rps.Indice);
                    if (numeroEmitido.HasValue)
                    {
                        res.Sucesso = true;
                        res.NfseNumero = numeroEmitido.Value;
                        return res;
                    }
                    return Erro(res, CodigosRetorno.E060);
                }
                if (ex.Number == 20060)
                    return Erro(res, CodigosRetorno.E060);

                Console.WriteLine("erro Oracle no lote {0}, RPS {1}/{2}: {3}", protocolo, rps.Serie, rps.Numero, ex.Message);
                return Erro(res, CodigosRetorno.E999);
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
