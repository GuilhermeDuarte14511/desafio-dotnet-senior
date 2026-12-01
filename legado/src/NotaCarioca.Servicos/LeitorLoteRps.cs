using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using NotaCarioca.Servicos.Modelos;

namespace NotaCarioca.Servicos
{
    public class LoteLido
    {
        public long NumeroLote;
        public string Cnpj;
        public string InscricaoMunicipal;
    }

    public static class LeitorLoteRps
    {
        private static XmlReaderSettings ConfiguracaoLeitura()
        {
            return new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null
            };
        }

        public static XmlDocument Carregar(string xml)
        {
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            using (XmlReader leitor = XmlReader.Create(new StringReader(xml), ConfiguracaoLeitura()))
                doc.Load(leitor);
            return doc;
        }

        public static string Texto(XmlNode no, string caminho)
        {
            XmlNode n = no.SelectSingleNode(caminho);
            if (n == null) return null;
            return n.InnerText.Trim();
        }

        public static decimal Decimal(string s)
        {
            decimal d;
            if (s != null && decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out d)) return d;
            return -1m;
        }

        public static LoteLido LerCabecalho(string xml, out int quantidade)
        {
            quantidade = 0;
            LoteLido cabecalho = null;
            using (XmlReader leitor = XmlReader.Create(new StringReader(xml), ConfiguracaoLeitura()))
            {
                if (leitor.MoveToContent() != XmlNodeType.Element || leitor.Name != "EnviarLoteRpsEnvio")
                    throw new XmlException("Elemento raiz inesperado.");

                while (leitor.Read())
                {
                    if (leitor.Depth != 1 || !leitor.IsStartElement("LoteRps", ""))
                        continue;

                    bool primeiro = cabecalho == null;
                    if (primeiro) cabecalho = new LoteLido();
                    quantidade += LerLote(leitor, primeiro ? cabecalho : null);
                }
            }

            if (cabecalho == null) throw new XmlException("LoteRps ausente.");
            return cabecalho;
        }

        private static int LerLote(XmlReader leitor, LoteLido cabecalho)
        {
            int quantidade = 0;
            bool leuNumero = false;
            bool leuPrestador = false;
            using (XmlReader lote = leitor.ReadSubtree())
            {
                while (lote.Read())
                {
                    if (lote.NodeType != XmlNodeType.Element || lote.Depth != 1 || lote.NamespaceURI.Length != 0)
                        continue;

                    if (lote.Name == "ListaRps")
                    {
                        quantidade += ContarRps(lote);
                    }
                    else if (cabecalho != null)
                    {
                        switch (lote.Name)
                        {
                            case "NumeroLote" when !leuNumero:
                                using (XmlReader numero = lote.ReadSubtree())
                                {
                                    numero.Read();
                                    long.TryParse(numero.ReadElementContentAsString().Trim(), out cabecalho.NumeroLote);
                                }
                                leuNumero = true;
                                break;
                            case "Prestador" when !leuPrestador:
                                XmlNode prestador = LerNo(lote);
                                cabecalho.Cnpj = Texto(prestador, "Cnpj");
                                cabecalho.InscricaoMunicipal = Texto(prestador, "InscricaoMunicipal");
                                leuPrestador = true;
                                break;
                        }
                    }
                }
            }
            return quantidade;
        }

        private static int ContarRps(XmlReader leitor)
        {
            int quantidade = 0;
            using (XmlReader lista = leitor.ReadSubtree())
            {
                while (lista.Read())
                {
                    if (lista.Depth == 1 && lista.IsStartElement("Rps", ""))
                        quantidade++;
                }
            }
            return quantidade;
        }

        private static XmlNode LerNo(XmlReader leitor)
        {
            XmlDocument doc = new XmlDocument();
            using (XmlReader trecho = leitor.ReadSubtree())
                doc.Load(trecho);
            return doc.DocumentElement;
        }

        public static IEnumerable<RpsLote> LerItens(TextReader xml)
        {
            using (XmlReader leitor = XmlReader.Create(xml, ConfiguracaoLeitura()))
            {
                string[] caminho = new string[5];
                int indice = 0;
                while (leitor.Read())
                {
                    if (leitor.NodeType != XmlNodeType.Element || leitor.Depth >= caminho.Length)
                        continue;
                    caminho[leitor.Depth] = leitor.NamespaceURI.Length == 0 ? leitor.Name : null;
                    if (leitor.Depth != 4 || caminho[0] != "EnviarLoteRpsEnvio" ||
                        caminho[1] != "LoteRps" || caminho[2] != "ListaRps" ||
                        caminho[3] != "Rps" || caminho[4] != "InfRps")
                        continue;

                    yield return LerItem(LerNo(leitor), indice++);
                }
            }
        }

        internal static string LerCpfCnpj(XmlNode no, out bool ehCnpj)
        {
            ehCnpj = false;
            if (no == null) return null;
            string cnpj = Texto(no, "Cnpj");
            ehCnpj = !string.IsNullOrEmpty(cnpj);
            return ehCnpj ? cnpj : Texto(no, "Cpf");
        }

        private static RpsLote LerItem(XmlNode no, int indice)
        {
            RpsLote r = new RpsLote();
            r.Indice = indice;
            long num;
            long.TryParse(Texto(no, "IdentificacaoRps/Numero") ?? "0", out num);
            r.Numero = num;
            r.Serie = Texto(no, "IdentificacaoRps/Serie") ?? "";
            int tipo;
            int.TryParse(Texto(no, "IdentificacaoRps/Tipo") ?? "1", out tipo);
            r.Tipo = tipo;

            DateTime dt;
            if (!DateTime.TryParse(Texto(no, "DataEmissao"), CultureInfo.InvariantCulture, DateTimeStyles.None, out dt))
                dt = DateTime.Now;
            r.DataEmissao = dt;

            r.ValorServicos = Decimal(Texto(no, "Servico/Valores/ValorServicos"));
            string ded = Texto(no, "Servico/Valores/ValorDeducoes");
            r.ValorDeducoes = ded == null ? 0m : Decimal(ded);
            r.IssRetido = Texto(no, "Servico/Valores/IssRetido") == "1";
            r.ItemListaServico = Texto(no, "Servico/ItemListaServico");
            r.Discriminacao = Texto(no, "Servico/Discriminacao");

            r.TomadorDocumento = LerCpfCnpj(no.SelectSingleNode("Tomador/IdentificacaoTomador/CpfCnpj"), out r.TomadorEhCnpj);
            r.TomadorRazaoSocial = Texto(no, "Tomador/RazaoSocial");
            return r;
        }
    }
}
