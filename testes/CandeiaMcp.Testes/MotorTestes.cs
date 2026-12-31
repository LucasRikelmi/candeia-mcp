using System.Text.Json;
using CandeiaMcp.Dados;
using CandeiaMcp.Ferramentas;
using CandeiaMcp.Motor;

namespace CandeiaMcp.Testes;

public sealed class MotorTestes : IDisposable
{
    private readonly IndiceFalso _servidor = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Metodo(string json) => JsonDocument.Parse(json).RootElement.GetProperty("metodo").GetString()!;

    [Fact]
    public async Task EncontraNumeroDePorta()
    {
        using var motor = new MotorCandeia(_servidor.CriarIndice());
        Assert.Equal("numero", Metodo(await motor.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct)));
    }

    [Fact]
    public async Task EnderecoConsultadoNaoSaiDaMaquina()
    {
        using var motor = new MotorCandeia(_servidor.CriarIndice());
        await motor.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, "Centro", "75380-000", Ct);
        Assert.Equal(["/v1/manifesto.json", $"/v1/GO/{IndiceFalso.Codigo}.json.gz"], _servidor.Pedidos);
    }

    [Fact]
    public async Task EnderecoNaoEncontradoVoltaSemCoordenada()
    {
        using var motor = new MotorCandeia(_servidor.CriarIndice());
        var ferramentas = new FerramentasCandeia(motor, BaseMunicipal.Carregar());
        var r = await ferramentas.GeocodificarEndereco("Avenida Zzxw, 5", IndiceFalso.Codigo, ct: Ct);
        Assert.Equal("falha", r.Metodo);
        Assert.Null(r.Latitude);
        Assert.Null(r.Longitude);
        Assert.NotNull(r.Aviso);
    }

    [Fact]
    public async Task ConfiancaERaioDizemComoForamMedidos()
    {
        using var motor = new MotorCandeia(_servidor.CriarIndice());
        var ferramentas = new FerramentasCandeia(motor, BaseMunicipal.Carregar());
        var r = await ferramentas.GeocodificarEndereco("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct);
        Assert.Contains("fora do CNEFE", r.Confianca!.ComoFoiMedido);
        Assert.Contains("80%", r.Aviso);
        Assert.True(r.RaioMetros > 0, $"raio {r.RaioMetros}");

        // Quadra e lote não têm medição independente: os 80% não valem para eles.
        var lote = await ferramentas.GeocodificarEndereco("Rua dos Lotes, Qd 3 Lt 20", IndiceFalso.Codigo, ct: Ct);
        Assert.Equal("quadra_lote", lote.Metodo);
        Assert.Contains("próprio CNEFE", lote.Confianca!.ComoFoiMedido);
        Assert.DoesNotContain("80%", lote.Aviso);
    }

    [Fact]
    public async Task ArquivoAdulteradoERecusadoENaoVaiParaOCache()
    {
        _servidor.Adulterar();
        using var motor = new MotorCandeia(_servidor.CriarIndice());
        var erro = await Assert.ThrowsAsync<IndiceException>(() => motor.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct));
        Assert.Contains("sha256", erro.Message);
        Assert.False(File.Exists(_servidor.CaminhoEmCache));
    }

    [Fact]
    public async Task FuncionaSemRedeDepoisDaPrimeiraConsulta()
    {
        using (var motor = new MotorCandeia(_servidor.CriarIndice()))
            await motor.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct);
        _servidor.SemRede = true;
        using var outro = new MotorCandeia(_servidor.CriarIndice());
        Assert.Equal("numero", Metodo(await outro.GeocodificarAsync("Rua das Flores, 200", IndiceFalso.Codigo, ct: Ct)));
    }

    [Fact]
    public async Task CacheCorrompidoEBaixadoDeNovo()
    {
        using (var motor = new MotorCandeia(_servidor.CriarIndice()))
            await motor.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct);
        File.WriteAllText(_servidor.CaminhoEmCache, "lixo");
        using var outro = new MotorCandeia(_servidor.CriarIndice());
        Assert.Equal("numero", Metodo(await outro.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct)));
    }

    [Fact]
    public async Task RecuperaDepoisDeFicarSemRede()
    {
        _servidor.SemRede = true;
        using var motor = new MotorCandeia(_servidor.CriarIndice());
        await Assert.ThrowsAsync<IndiceException>(() => motor.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct));
        _servidor.SemRede = false;
        Assert.Equal("numero", Metodo(await motor.GeocodificarAsync("Rua das Flores, 100", IndiceFalso.Codigo, ct: Ct)));
    }

    [Fact]
    public async Task AceitaChamadasEmParalelo()
    {
        using var motor = new MotorCandeia(_servidor.CriarIndice());
        var respostas = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(i => motor.GeocodificarAsync($"Rua das Flores, {(i % 2 + 1) * 100}", IndiceFalso.Codigo, ct: Ct)));
        Assert.All(respostas, r => Assert.Equal("numero", Metodo(r)));
        Assert.Equal(2, respostas.Distinct().Count());
    }

    public void Dispose() => _servidor.Dispose();
}
