using CandeiaMcp.Dados;
using CandeiaMcp.Ferramentas;
using CandeiaMcp.Motor;

namespace CandeiaMcp.Testes;

/// <summary>
/// Resultado esperado escrito à mão, a partir da cidade fictícia de <see cref="IndiceFalso"/>. A comparação
/// com o Node não pega erro do motor, porque ele aparece igual nos dois lados.
/// </summary>
public sealed class CasosEscritosAMaoTestes : IDisposable
{
    private readonly IndiceFalso _servidor = new();
    private readonly MotorCandeia _motor;
    private readonly FerramentasCandeia _ferramentas;

    public CasosEscritosAMaoTestes()
    {
        _motor = new MotorCandeia(_servidor.CriarIndice());
        _ferramentas = new FerramentasCandeia(_motor, BaseMunicipal.Carregar());
    }

    private Task<ResultadoEndereco> Consultar(string endereco, string municipio = IndiceFalso.Codigo) =>
        _ferramentas.GeocodificarEndereco(endereco, municipio, ct: TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("Rodovia BR 153 KM 540")]
    [InlineData("BR 153 KM 540")]
    public async Task KmDeRodoviaNaoViraNumeroDePorta(string endereco)
    {
        var r = await Consultar(endereco);
        Assert.Equal("br 153", r.ViaEncontrada);
        Assert.Equal("eixo", r.Metodo);
        Assert.NotEqual("verde", r.Cor);
        Assert.Equal("540", r.Km);
        Assert.True(r.RaioMetros > 1000, $"raio {r.RaioMetros}");
        Assert.Contains("km 540 não foi localizado", r.Aviso);
    }

    [Fact]
    public async Task RodoviaForaDoIndiceNaoViraRuaDeMesmoNumero()
    {
        var r = await Consultar("BR 070 KM 5");
        Assert.Equal("falha", r.Metodo);
        Assert.Null(r.Latitude);
    }

    [Fact]
    public async Task QuadraNoNomeDaViaNaoECortada()
    {
        var r = await Consultar("Rua 26QD 133");
        Assert.Equal("26 qd 133", r.ViaEncontrada);
    }

    [Fact]
    public async Task NumeroDaCasaNaoViraNumeroDaRua()
    {
        var r = await Consultar("Rua das Acácias Casa 20");
        Assert.Equal("das acacias", r.ViaEncontrada);
        Assert.Equal("eixo", r.Metodo);
        Assert.NotEqual("verde", r.Cor);
    }

    [Fact]
    public async Task CasaNaoViraLote()
    {
        var r = await Consultar("Rua dos Lotes Casa 20");
        Assert.Equal("dos lotes", r.ViaEncontrada);
        Assert.Equal("eixo", r.Metodo);
        Assert.NotEqual("verde", r.Cor);
    }

    [Fact]
    public async Task NumeroDepoisDaVirgulaEODaRua()
    {
        var r = await Consultar("Rua das Acácias, 20");
        Assert.Equal("numero", r.Metodo);
        Assert.Equal(-16.701, r.Latitude!.Value, 6);
        Assert.Null(r.Km);
    }

    [Theory]
    [InlineData(IndiceFalso.Codigo)]
    [InlineData(IndiceFalso.CodigoFatiado)]
    public async Task RuaConstructorVoltaComoNaoEncontrada(string municipio)
    {
        var r = await Consultar("Rua Constructor, 20", municipio);
        Assert.Equal("falha", r.Metodo);
        Assert.Null(r.Latitude);
    }

    [Fact]
    public async Task GrafiaAntigaAchaARua()
    {
        var r = await Consultar("Rua Rui Barbosa, 200");
        Assert.Equal("ruy barbosa", r.ViaEncontrada);
        Assert.Equal(-16.751, r.Latitude!.Value, 6);
    }

    [Fact]
    public async Task MunicipioFatiadoEscolheAGrafiaComMaisPontos()
    {
        var r = await Consultar("Rua C2, 20", IndiceFalso.CodigoFatiado);
        Assert.Equal("c-2", r.ViaEncontrada);
        Assert.Equal("numero", r.Metodo);
        Assert.Equal(-16.301, r.Latitude!.Value, 6);
    }

    [Theory]
    [InlineData("Rua das Flores, 100")] // raio 0
    [InlineData("Rodovia BR 153 KM 540")]
    public async Task TodoPontoAvisaQueORaioNaoEGarantia(string endereco)
    {
        var r = await Consultar(endereco);
        Assert.NotNull(r.Latitude);
        Assert.Contains("não garantia", r.Aviso);
    }

    public void Dispose()
    {
        _motor.Dispose();
        _servidor.Dispose();
    }
}
