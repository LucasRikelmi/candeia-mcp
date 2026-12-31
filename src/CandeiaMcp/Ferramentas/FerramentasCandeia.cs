using System.ComponentModel;
using System.Text.Json;
using CandeiaMcp.Dados;
using CandeiaMcp.Motor;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace CandeiaMcp.Ferramentas;

public sealed record MunicipioEncontrado(string CodigoIbge, string Nome, string Uf, long Populacao2022);
public sealed record ResultadoBusca(int Total, IReadOnlyList<MunicipioEncontrado> Municipios, string? Aviso);

public sealed record Confianca(double Ate100Metros, double Acima1Km, int EnderecosNaAmostra, string ComoFoiMedido);
public sealed record ResultadoEndereco(
    string Municipio, string Cor, string Metodo, string Precisao, double? Latitude, double? Longitude,
    double? RaioMetros, Confianca? Confianca, string? ViaEncontrada, string? BairroEncontrado, string? Km, string? Motivo, string? Aviso, string Fonte);

public sealed record ResultadoResumo(
    string Municipio, string CodigoIbge, long Populacao2022, double AreaKm2, long Enderecos, long EnderecosSemNumero,
    double PercentualSemNumero, long Registros, IReadOnlyDictionary<string, long> RegistrosPorEspecie,
    long Casas, long CasasEmVilaOuCondominio, long Apartamentos, string Observacao, string Fonte);

[McpServerToolType]
public sealed class FerramentasCandeia(MotorCandeia motor, BaseMunicipal dados)
{
    private const int MaxResultados = 20;
    private const string FonteIndice =
        "IBGE, CNEFE, Censo Demográfico 2022. Índice: Candeia (https://github.com/LucasRikelmi/candeia), CC BY 4.0.";
    // Sem isto, o modelo apresenta a fração como acerto garantido no endereço pedido.
    private const string MedidoForaDoCnefe =
        "Fração das respostas com a mesma cor e faixa de raio, comparadas com coordenadas de fora do CNEFE: postos (ANP), locais de votação (TSE) e imóveis de Belo Horizonte. Não são pontos conferidos em campo, e moradia só está representada por Belo Horizonte.";
    private const string MedidoNoCnefe =
        "Fração das respostas com a mesma cor e faixa de raio, em benchmark sintético que compara com o próprio CNEFE, não com pontos conferidos em campo. É otimista. Quadra e lote ainda não têm medição independente.";
    // Medido no candeia 1.3.2 (README do candeia, "Medição com coordenadas de fora do CNEFE").
    private const string LimiteDoRaio =
        "O raio é estimativa, não garantia: foi ajustado para cobrir cerca de 80% dos erros medidos com coordenadas de outras fontes, então cerca de 1 em cada 5 fica fora.";
    private const string LimiteDoRaioSemMedicao =
        "O raio é estimativa, não garantia: para quadra e lote, ele não foi medido com coordenadas de outras fontes.";
    private const string FonteResumo = "IBGE, CNEFE e Censo Demográfico 2022.";

    [McpServerTool(Name = "buscar_municipio", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Encontra municípios brasileiros pelo nome e devolve o código IBGE. Nomes repetidos em vários estados voltam todos; nesse caso, pergunte ao usuário qual é.")]
    public ResultadoBusca BuscarMunicipio(
        [Description("Nome ou parte do nome, com ou sem acento. Ex.: \"Trindade\" ou \"Trindade GO\".")] string nome,
        [Description("Sigla do estado, se souber. Ex.: \"GO\".")] string? uf = null)
    {
        var achados = dados.Buscar(nome, uf);
        var aviso = achados.Count switch
        {
            0 => "Nenhum município com esse nome.",
            > MaxResultados => $"Mostrando os {MaxResultados} mais populosos de {achados.Count}. Informe a UF ou o nome completo.",
            _ => null,
        };
        return new ResultadoBusca(achados.Count,
            [.. achados.Take(MaxResultados).Select(m => new MunicipioEncontrado(m.Codigo, m.Nome, m.Uf, m.Populacao))], aviso);
    }

    [McpServerTool(Name = "geocodificar_endereco", ReadOnly = true, Idempotent = true, OpenWorld = true, UseStructuredContent = true)]
    [Description("Converte um endereço brasileiro em coordenada usando o CNEFE 2022, com raio de erro estimado em metros. O raio não é garantia. Entende quadra e lote. Informe sempre o raio e o aviso ao usuário, compare o bairro encontrado com o pedido e nunca invente coordenada quando o resultado for impreciso.")]
    public async Task<ResultadoEndereco> GeocodificarEndereco(
        [Description("Logradouro com número, ou quadra e lote. Sem cidade. Separe o número da rua com vírgula: em \"Rua X, 20\" o 20 é o número; em \"Rua X Casa 20\", é o da casa, que não localiza o ponto. Ex.: \"Rua 8, Qd 21 Lt 4\".")] string endereco,
        [Description("Código IBGE de 7 dígitos, ou nome com UF. Ex.: \"5208707\" ou \"Goiânia GO\".")] string municipio,
        [Description("Bairro, se souber. Ajuda a separar ruas com o mesmo nome.")] string? bairro = null,
        [Description("CEP, se souber.")] string? cep = null,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(endereco)) throw new McpException("Informe o endereço.");
        if (endereco.Length > 300) throw new McpException("Endereço longo demais (máximo de 300 caracteres). Envie um por vez.");
        var m = Resolver(municipio);

        string json;
        try { json = await motor.GeocodificarAsync(endereco, m.Codigo, bairro, cep, ct); }
        catch (IndiceException e) { throw new McpException(e.Message, e); }

        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        var cor = Texto(r, "status") ?? "vermelho";
        var metodo = Texto(r, "metodo") ?? "falha";
        var raio = Numero(r, "raio");
        double? lat = null, lon = null;
        // Na falha, o candeia devolve o centro do município. Aqui a coordenada é omitida, para o modelo não a
        // apresentar como se fosse o endereço.
        if (metodo != "falha" && r.TryGetProperty("coord", out var coord) && coord.ValueKind == JsonValueKind.Object)
            (lat, lon) = (Numero(coord, "lat"), Numero(coord, "lon"));
        var km = Texto(r, "km");
        Confianca? confianca = null;
        var medidoNoCnefe = false;
        if (r.TryGetProperty("confianca", out var c) && c.ValueKind == JsonValueKind.Object)
        {
            medidoNoCnefe = Texto(c, "fonte") == "cnefe";
            confianca = new(c.GetProperty("ate100m").GetDouble(), c.GetProperty("acima1km").GetDouble(),
                c.GetProperty("amostra").GetInt32(), medidoNoCnefe ? MedidoNoCnefe : MedidoForaDoCnefe);
        }

        return new ResultadoEndereco($"{m.Nome} ({m.Uf})", cor, metodo, Precisao(metodo), lat, lon, raio, confianca,
            Texto(r, "viaKey"), Texto(r, "bairroIndexado"), km, Texto(r, "motivo"), Aviso(metodo, raio, km, medidoNoCnefe), FonteIndice);
    }

    [McpServerTool(Name = "resumir_cnefe", ReadOnly = true, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
    [Description("Resume o cadastro de endereços do Censo 2022 (CNEFE) de um município: endereços, endereços sem número, domicílios, escolas, saúde, obras, casas e apartamentos.")]
    public ResultadoResumo ResumirCnefe(
        [Description("Código IBGE de 7 dígitos, ou nome com UF. Ex.: \"Goiânia GO\".")] string municipio)
    {
        var r = dados.Resumir(Resolver(municipio));
        var m = r.Municipio;
        return new ResultadoResumo($"{m.Nome} ({m.Uf})", m.Codigo, m.Populacao, m.AreaKm2, r.Enderecos, r.EnderecosSemNumero,
            r.Enderecos == 0 ? 0 : Math.Round(100.0 * r.EnderecosSemNumero / r.Enderecos, 1),
            r.RegistrosPorEspecie, r.Especies, r.Casas, r.CasasEmVilaOuCondominio, r.Apartamentos,
            "Um endereço com mais de uma espécie gera mais de um registro, por isso registros e endereços têm totais diferentes. Dados de 2022.",
            FonteResumo);
    }

    private Municipio Resolver(string texto)
    {
        var achados = dados.Resolver(texto ?? "");
        return achados.Count switch
        {
            1 => achados[0],
            0 => throw new McpException($"Município \"{texto}\" não encontrado. Use buscar_municipio."),
            _ => throw new McpException($"\"{texto}\" pode ser mais de um município: " +
                string.Join("; ", achados.Take(8).Select(m => $"{m.Nome} ({m.Uf}), código {m.Codigo}")) +
                (achados.Count > 8 ? $"; e mais {achados.Count - 8}" : "") + ". Pode haver nomes mais longos que começam assim; veja em buscar_municipio. Pergunte qual é e informe o código."),
        };
    }

    private static string Precisao(string metodo) => metodo switch
    {
        "numero" => "Número de porta encontrado",
        "quadra_lote" => "Quadra e lote (ou casa, no DF) encontrados",
        "lote" => "Lote (ou casa, no DF) encontrado, sem confirmar a quadra",
        "quadra" => "Quadra encontrada, sem o lote exato",
        "interpolacao" => "Número estimado entre vizinhos",
        "eixo" => "Só a rua foi encontrada",
        "cruzamento" => "Ponto pelo cruzamento de vias",
        "cep" => "Ponto pelo CEP, sem confirmar a rua",
        "falha" => "Endereço não encontrado",
        _ => metodo,
    };

    private static string Aviso(string metodo, double? raio, string? km, bool medidoNoCnefe)
    {
        if (metodo == "falha") return "Endereço não encontrado. Nenhuma coordenada foi devolvida. Não estime uma.";
        var partes = new List<string>();
        // O índice não diz se o número gravado em rodovia é km ou porta, então o km nunca confirma o ponto.
        if (km is not null && metodo != "numero")
            partes.Add($"O km {km} não foi localizado. O ponto é só da via; confira se a via encontrada é a rodovia pedida.");
        if (raio is null) partes.Add("Sem estimativa de erro para este ponto.");
        else if (raio > 1000) partes.Add("Margem de erro acima de 1 km. Não use como localização do endereço.");
        else if (raio > 100) partes.Add("Localização aproximada. Confira antes de usar.");
        if (raio is not null) partes.Add(medidoNoCnefe ? LimiteDoRaioSemMedicao : LimiteDoRaio);
        return string.Join(" ", partes);
    }

    private static string? Texto(JsonElement e, string nome) =>
        e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static double? Numero(JsonElement e, string nome) =>
        e.TryGetProperty(nome, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
