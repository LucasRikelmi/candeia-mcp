# candeia-mcp

Servidor [MCP](https://modelcontextprotocol.io/) em C# que dá a um assistente de IA a geocodificação de endereços brasileiros do [candeia](https://github.com/LucasRikelmi/candeia). Roda na sua máquina, sem chave de API e sem custo por consulta.

O modelo de linguagem escolhe a ferramenta. A coordenada vem do CNEFE 2022 (IBGE), com raio de erro, e nunca do modelo.

## Ferramentas

| Ferramenta | O que faz |
|---|---|
| `buscar_municipio` | Acha o código IBGE pelo nome. Nomes repetidos em vários estados voltam todos. |
| `geocodificar_endereco` | Converte um endereço em coordenada, com método, raio em metros e aviso quando o ponto é impreciso. Endereço não encontrado volta sem coordenada. |
| `resumir_cnefe` | Totais do CNEFE 2022 de um município: endereços, sem número, domicílios, ensino, saúde, obras, apartamentos. |

## Uso

Precisa do [SDK do .NET 10](https://dotnet.microsoft.com/download/dotnet/10.0).

```sh
git clone https://github.com/LucasRikelmi/candeia-mcp
cd candeia-mcp
dotnet publish src/CandeiaMcp -c Release -o publicado
```

No Claude Code:

```sh
claude mcp add candeia -- dotnet "$PWD/publicado/candeia-mcp.dll"
```

Em outros clientes MCP, configure um servidor stdio com o comando `dotnet` e o caminho completo de `candeia-mcp.dll`.

Depois, pergunte algo como "onde fica a Av. T-63, 1200, em Goiânia?".

## Privacidade

- O servidor de dados do candeia vê só qual arquivo de município foi baixado, nunca o endereço.
- **O endereço passa pelo modelo de linguagem que você usa.** Se o modelo for de um provedor externo, o provedor recebe o endereço. Para manter tudo na máquina, use um modelo local ou o candeia direto, sem IA.

## Como funciona

```
cliente MCP  <- stdio, JSON-RPC ->  candeia-mcp (C#)
                                      ├─ FerramentasCandeia  valida a entrada e explica o resultado
                                      ├─ MotorCandeia        executa o candeia 1.2.0 com o Jint
                                      ├─ IndiceHttp          download, sha256 e cache em disco
                                      └─ BaseMunicipal       municípios e totais do CNEFE
```

- **O motor não foi reescrito.** O JavaScript do candeia está em `src/CandeiaMcp/candeia`, sem alteração, e roda no [Jint](https://github.com/sebastienros/jint), um interpretador de JavaScript para .NET. Reescrever criaria um segundo motor, que com o tempo daria respostas diferentes.
- **O custo dessa escolha** é velocidade e memória: o Jint é mais lento que o Node, e cidades grandes ocupam centenas de MB. Por isso, só 3 municípios ficam em memória.
- **Uma consulta por vez.** O Jint não aceita uso concorrente, então chamadas paralelas esperam na fila.
- **Cache:** os arquivos ficam na pasta de dados do usuário (`~/.local/share/candeia-mcp` no Linux). Depois da primeira consulta, um município funciona sem rede.

Variáveis opcionais: `CANDEIA_BASE` (endereço de um espelho do índice) e `CANDEIA_CACHE` (pasta do cache).

## Testes

```sh
dotnet test --filter-not-trait "Category=Rede"   # sem rede
dotnet test --filter-trait "Category=Rede"       # 300 consultas comparadas com o Node, cerca de 1 min
```

A comparação exige que o C# devolva o mesmo JSON que o candeia no Node em 300 consultas, sorteadas em Trindade, Cruzeiro do Sul, Palmas, Brasília e Goiânia. Ela prova que a integração não muda o resultado. A precisão do motor está medida no [repositório do candeia](https://github.com/LucasRikelmi/candeia).

Para atualizar o candeia, troque a pasta `src/CandeiaMcp/candeia` e rode `node comparacao/gerar-referencia.mjs`.

## Limites

- O CNEFE é de 2022. Endereços novos não aparecem.
- Endereço sem número costuma voltar só com a rua, e o raio mostra a incerteza.
- Uma consulta por chamada. Ainda não processa planilhas.

## Licença e fontes

Código sob [MIT](LICENSE). Dados: IBGE, Cadastro Nacional de Endereços para Fins Estatísticos (CNEFE) e Censo Demográfico 2022. Índice: Candeia, CC BY 4.0.
