using System.Globalization;
using System.Text;

namespace CandeiaMcp.Dados;

public sealed record Municipio(
    string Codigo, string Nome, string Uf, string Estado, long Populacao, double AreaKm2, double Latitude, double Longitude);

public sealed record ResumoCnefe(
    Municipio Municipio, long Enderecos, long EnderecosSemNumero, long RegistrosPorEspecie,
    IReadOnlyDictionary<string, long> Especies, long Casas, long CasasEmVilaOuCondominio, long Apartamentos);

/// <summary>Municípios (IBGE) e totais do CNEFE 2022, lidos dos CSVs que acompanham o programa.</summary>
public sealed class BaseMunicipal
{
    // Dicionário do IBGE, COD_ESPECIE.
    private static readonly Dictionary<int, string> NomesEspecie = new()
    {
        [1] = "Domicílio particular", [2] = "Domicílio coletivo", [3] = "Estabelecimento agropecuário",
        [4] = "Estabelecimento de ensino", [5] = "Estabelecimento de saúde", [6] = "Estabelecimento de outras finalidades",
        [7] = "Edificação em construção ou reforma", [8] = "Estabelecimento religioso",
    };

    private readonly record struct Registro(int Especie, int Edificacao, long Quantidade);

    private readonly Dictionary<string, Municipio> _porCodigo = [];
    private readonly List<(string Chave, Municipio Municipio)> _chaves = [];
    private readonly Dictionary<string, (long Total, long SemNumero)> _enderecos = [];
    private readonly ILookup<string, Registro> _registros;

    private BaseMunicipal(string pasta)
    {
        foreach (var c in Linhas(pasta, "municipios.csv"))
        {
            var m = new Municipio(c[0], c[1], c[3], c[4], Inteiro(c[6]), Decimal(c[7]), Decimal(c[8]), Decimal(c[9]));
            _porCodigo[m.Codigo] = m;
            _chaves.Add((Normalizar(m.Nome), m));
        }
        foreach (var c in Linhas(pasta, "enderecos.csv")) _enderecos[c[0]] = (Inteiro(c[1]), Inteiro(c[2]));
        _registros = Linhas(pasta, "registros.csv").ToLookup(
            c => c[0], c => new Registro((int)Inteiro(c[1]), (int)Inteiro(c[2]), Inteiro(c[4])));
    }

    public static BaseMunicipal Carregar() => new(Path.Combine(AppContext.BaseDirectory, "dados"));

    public Municipio? PorCodigo(string codigo) => _porCodigo.GetValueOrDefault(codigo.Trim());

    /// <summary>
    /// Aceita "Trindade", "Trindade GO", "Trindade/GO" e "Trindade - GO". Nome exato vem primeiro, depois os
    /// que começam assim, depois os que só contêm o texto. Dentro de cada grupo, do mais ao menos populoso.
    /// </summary>
    public IReadOnlyList<Municipio> Buscar(string texto, string? uf = null)
    {
        if (PorCodigo(texto) is { } direto) return [direto];
        var (chave, filtro) = Interpretar(texto, uf);
        if (chave.Length == 0) return [];
        return [.. _chaves
            .Where(c => (filtro is null || c.Municipio.Uf == filtro) && c.Chave.Contains(chave))
            .OrderBy(c => c.Chave == chave ? 0 : c.Chave.StartsWith(chave) ? 1 : 2)
            .ThenByDescending(c => c.Municipio.Populacao)
            .Select(c => c.Municipio)];
    }

    /// <summary>Só os de nome idêntico, ou os parciais quando nenhum é idêntico. Serve para decidir sem perguntar.</summary>
    public IReadOnlyList<Municipio> Resolver(string texto)
    {
        var achados = Buscar(texto);
        var chave = Interpretar(texto, null).Chave;
        var exatos = achados.Where(m => Normalizar(m.Nome) == chave).ToList();
        return exatos.Count > 0 ? exatos : achados;
    }

    private (string Chave, string? Uf) Interpretar(string texto, string? uf)
    {
        var chave = Normalizar(texto);
        if (!string.IsNullOrWhiteSpace(uf)) return (chave, uf.Trim().ToUpperInvariant());
        if (chave.LastIndexOf(' ') is > 0 and var corte)
        {
            var fim = chave[(corte + 1)..].ToUpperInvariant();
            if (_chaves.Any(c => c.Municipio.Uf == fim) && !_chaves.Any(c => c.Chave == chave)) return (chave[..corte], fim);
        }
        return (chave, null);
    }

    public ResumoCnefe Resumir(Municipio m)
    {
        var registros = _registros[m.Codigo].ToList();
        var (total, semNumero) = _enderecos.GetValueOrDefault(m.Codigo);
        long Edificacao(int cod) => registros.Where(r => r.Edificacao == cod).Sum(r => r.Quantidade);
        var especies = NomesEspecie.ToDictionary(
            e => e.Value, e => registros.Where(r => r.Especie == e.Key).Sum(r => r.Quantidade));
        return new ResumoCnefe(m, total, semNumero, registros.Sum(r => r.Quantidade), especies,
            Edificacao(101), Edificacao(102), Edificacao(103));
    }

    internal (int Municipios, long Enderecos) TotaisDoPais() => (_porCodigo.Count, _enderecos.Values.Sum(e => e.Total));

    internal static string Normalizar(string texto)
    {
        var sb = new StringBuilder(texto.Length);
        foreach (var ch in texto.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark || ch is '\'' or '’') continue;
            sb.Append(char.IsLetterOrDigit(ch) ? char.ToLowerInvariant(ch) : ' ');
        }
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    // Os CSVs são gerados pelo projeto e não têm campo com vírgula nem aspas.
    private static IEnumerable<string[]> Linhas(string pasta, string arquivo) =>
        File.ReadLines(Path.Combine(pasta, arquivo)).Skip(1).Where(l => l.Length > 0).Select(l => l.Split(','));

    private static long Inteiro(string s) => long.Parse(s, CultureInfo.InvariantCulture);
    private static double Decimal(string s) => double.Parse(s, CultureInfo.InvariantCulture);
}
