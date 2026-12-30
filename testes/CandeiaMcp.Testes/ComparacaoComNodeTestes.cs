using System.Text.Json;
using CandeiaMcp.Motor;

namespace CandeiaMcp.Testes;

/// <summary>Usa o índice publicado (baixa alguns MB). Pule com: dotnet test --filter-not-trait "Category=Rede"</summary>
public sealed class ComparacaoComNodeTestes
{
    private sealed record Consulta(string Endereco, string Municipio, string Bairro, string Cep, string Resposta);

    [Fact, Trait("Category", "Rede")]
    public async Task RespostaIdenticaADoCandeiaNoNode()
    {
        var consultas = File.ReadLines(Path.Combine(AppContext.BaseDirectory, "referencia.jsonl"))
            .Select(l => JsonSerializer.Deserialize<Consulta>(l, JsonSerializerOptions.Web)!).ToList();
        Assert.True(consultas.Count >= 314);

        using var motor = new MotorCandeia(IndiceHttp.CriarPadrao());
        var diferentes = new List<string>();
        foreach (var c in consultas)
        {
            var obtida = await motor.GeocodificarAsync(c.Endereco, c.Municipio, c.Bairro, c.Cep, TestContext.Current.CancellationToken);
            if (obtida != c.Resposta) diferentes.Add($"{c.Endereco} ({c.Municipio})\n  Node: {c.Resposta}\n  C#:   {obtida}");
        }
        Assert.True(diferentes.Count == 0, $"{diferentes.Count} de {consultas.Count} divergiram:\n" + string.Join("\n", diferentes.Take(5)));
    }
}
