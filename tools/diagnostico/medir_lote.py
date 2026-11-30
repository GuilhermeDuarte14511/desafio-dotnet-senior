"""Mede um lote SOAP em uma réplica exclusiva de teste com Oracle."""
import argparse
import datetime
import html
import json
from pathlib import Path
import re
import subprocess
import time
import urllib.request
import xml.etree.ElementTree as ET


NS = "http://notacarioca.rio.gov.br/"
QUANTIDADE = 50000
STATS = ("session logical reads", "physical reads", "redo size", "user commits", "CPU used by this session")


def docker(*args, sql=None):
    return subprocess.run(["docker", *args], input=sql, text=True, encoding="utf-8",
                          capture_output=True, check=True).stdout


def oracle(container, instrucao, sys=False, sid=None):
    conexao = "/ as sysdba" if sys else "NFSE_OWNER/nfse_dev_123@//localhost:1521/FREEPDB1"
    sessao = "ALTER SESSION SET CONTAINER = FREEPDB1;\n" if sys else ""
    sql = f"whenever sqlerror exit failure\nset pages 0 feedback off heading off\n{sessao}{instrucao}\nexit\n"
    opcoes = ["-e", f"ORACLE_SID={sid}"] if sid else []
    return docker("exec", "-i", *opcoes, container, "sqlplus", "-s", "-L", conexao, sql=sql).strip()


def stats(container, sid):
    nomes = ", ".join(f"'{nome}'" for nome in STATS)
    linhas = oracle(container, f"SELECT name || '|' || value FROM v$sysstat WHERE name IN ({nomes});", sys=True, sid=sid)
    return {k.strip(): int(v.strip()) for k, v in (linha.split("|") for linha in linhas.splitlines() if "|" in linha)}


def memoria(host):
    processo = docker("exec", host, "cat", "/proc/1/status")
    memoria = docker("exec", host, "cat", "/sys/fs/cgroup/memory.peak")
    return {
        "rss_kib": int(re.search(r"VmRSS:\s+(\d+)", processo)[1]),
        "pico_rss_kib": int(re.search(r"VmHWM:\s+(\d+)", processo)[1]),
        "pico_cgroup_bytes": int(memoria.strip()),
    }


def envelope(acao, xml):
    return (f'<soap:Envelope xmlns:soap="http://schemas.xmlsoap.org/soap/envelope/"><soap:Body>'
            f'<{acao}Request xmlns="{NS}"><inputXML>{html.escape(xml, quote=False)}</inputXML>'
            f'</{acao}Request></soap:Body></soap:Envelope>').encode("utf-8")


def soap(url, acao, corpo):
    requisicao = urllib.request.Request(url, data=corpo, headers={
        "Content-Type": "text/xml; charset=utf-8", "SOAPAction": f'"{NS}{acao}"',
    })
    with urllib.request.urlopen(requisicao, timeout=180) as resposta:
        xml = ET.fromstring(resposta.read()).findtext(".//{*}outputXML")
    if xml is None:
        raise RuntimeError(f"{acao} não retornou outputXML")
    return ET.fromstring(xml)


def lote(im, quantidade, serie, data):
    # Documentos usados nos exemplos e testes da réplica.
    itens = []
    for numero in range(1, quantidade + 1):
        desconto = "10.00" if numero % 10 == 0 else "0.00"
        retido = "1" if numero % 7 == 0 else "2"
        tomador = "<Cpf>52998224725</Cpf>" if numero % 4 == 0 else "<Cnpj>11222333000181</Cnpj>"
        itens.append(f"<Rps><InfRps><IdentificacaoRps><Numero>{numero}</Numero><Serie>{serie}</Serie>"
                     f"<Tipo>1</Tipo></IdentificacaoRps><DataEmissao>{data}</DataEmissao><Servico><Valores>"
                     f"<ValorServicos>{100 + numero % 10000}.50</ValorServicos><ValorDeducoes>{desconto}</ValorDeducoes>"
                     f"<IssRetido>{retido}</IssRetido></Valores><ItemListaServico>01.01</ItemListaServico>"
                     f"<Discriminacao>Prestação de serviço para teste. Ordem de serviço {numero}. "
                     f"Registro sintético para medir recepção, emissão de notas e recálculo da guia."
                     f"</Discriminacao></Servico><Tomador><IdentificacaoTomador><CpfCnpj>{tomador}</CpfCnpj>"
                     f"</IdentificacaoTomador><RazaoSocial>Tomador de teste</RazaoSocial></Tomador></InfRps></Rps>")
    return (f"<EnviarLoteRpsEnvio><LoteRps><NumeroLote>1</NumeroLote><Prestador>"
            f"<Cnpj>04252011000110</Cnpj><InscricaoMunicipal>{im}</InscricaoMunicipal></Prestador>"
            f"<QuantidadeRps>{quantidade}</QuantidadeRps><ListaRps>{''.join(itens)}</ListaRps>"
            f"</LoteRps></EnviarLoteRpsEnvio>")


def enviar(url, im, corpo):
    inicio = time.perf_counter()
    raiz = soap(url, "RecepcionarLoteRps", corpo)
    recebido = time.perf_counter()
    protocolo = raiz.findtext("Protocolo")
    if not protocolo or not re.fullmatch(r"NC\d+", protocolo):
        raise RuntimeError(ET.tostring(raiz, encoding="unicode"))
    xml = (f"<ConsultarSituacaoLoteRpsEnvio><Prestador><Cnpj>04252011000110</Cnpj>"
           f"<InscricaoMunicipal>{im}</InscricaoMunicipal></Prestador><Protocolo>{protocolo}</Protocolo>"
           f"</ConsultarSituacaoLoteRpsEnvio>")
    consulta = envelope("ConsultarSituacaoLoteRps", xml)
    acao = "ConsultarSituacaoLoteRps"
    while time.perf_counter() - inicio < 900:
        situacao = soap(url, acao, consulta).findtext("Situacao")
        if situacao in ("3", "4"):
            return protocolo, situacao, recebido - inicio, time.perf_counter() - inicio
        if situacao not in ("1", "2"):
            raise RuntimeError(f"{protocolo}: situação inesperada {situacao}")
        time.sleep(0.5)
    raise TimeoutError(protocolo)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--oracle", required=True)
    parser.add_argument("--oracle-sid", help="SID para autenticação local no container, por exemplo ORCLCDB no 19c")
    parser.add_argument("--url", required=True)
    parser.add_argument("--host-docker", required=True)
    parser.add_argument("--im", required=True, help="Inscrição inédita nesta base sintética")
    parser.add_argument("--saida", required=True, type=Path)
    parser.add_argument("--data", default=datetime.date.today().isoformat())
    parser.add_argument("--quantidade", type=int, default=QUANTIDADE)
    args = parser.parse_args()
    if not re.fullmatch(r"99\d{6}", args.im):
        parser.error("Use uma inscrição de teste de oito dígitos iniciada por 99.")
    data = datetime.date.fromisoformat(args.data).isoformat()
    oracle(args.oracle, "INSERT INTO CONTRIBUINTES (ID, INSCRICAO_MUNICIPAL, DOCUMENTO, RAZAO_SOCIAL) "
           f"VALUES (SEQ_CONTRIBUINTES.NEXTVAL, '{args.im}', '04252011000110', 'Medicao');\nCOMMIT;")
    print("Aquecimento: 100 RPS", flush=True)
    warmup = envelope("RecepcionarLoteRps", lote(args.im, 100, "AQ", data))
    if enviar(args.url, args.im, warmup)[1] != "4":
        raise RuntimeError("O aquecimento retornou com erros")
    corpo = envelope("RecepcionarLoteRps", lote(args.im, args.quantidade, "MED", data))
    antes = stats(args.oracle, args.oracle_sid)
    memoria_antes = memoria(args.host_docker)
    print(f"Enviando {args.quantidade} RPS, {len(corpo)} bytes", flush=True)
    protocolo, situacao, recepcao, total = enviar(args.url, args.im, corpo)
    memoria_depois = memoria(args.host_docker)
    depois = stats(args.oracle, args.oracle_sid)
    emitidos = int(oracle(args.oracle, "SELECT COUNT(*) FROM RPS r JOIN NFSE n ON n.ID = r.NFSE_ID "
                          f"WHERE r.PROTOCOLO = '{protocolo}';"))
    resultado = {
        "protocolo": protocolo, "rps_enviados": args.quantidade, "nfse_emitidas": emitidos,
        "situacao": situacao, "bytes_soap": len(corpo), "recepcao_s": round(recepcao, 3),
        "total_s": round(total, 3), "rps_por_segundo": round(emitidos / total, 1),
        "memoria_antes": memoria_antes, "memoria_depois": memoria_depois,
        "oracle_delta": {chave: depois[chave] - antes[chave] for chave in antes},
    }
    texto = json.dumps(resultado, ensure_ascii=False, indent=2)
    args.saida.write_text(texto + "\n", encoding="utf-8")
    print(texto, flush=True)
    if situacao != "4" or emitidos != args.quantidade:
        raise RuntimeError("Nem todos os RPS foram emitidos")


if __name__ == "__main__":
    main()
