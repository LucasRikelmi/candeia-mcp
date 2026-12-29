using CandeiaMcp.Dados;

namespace CandeiaMcp.Testes;

public sealed class BaseMunicipalTestes
{
    private static readonly BaseMunicipal Dados = BaseMunicipal.Carregar();

    [Theory]
    [InlineData("5208707")]
    [InlineData("goiania")]
    [InlineData("Goiânia - GO")]
    [InlineData("GOIÂNIA/GO")]
    public void EncontraGoiania(string texto) => Assert.Equal("5208707", Assert.Single(Dados.Buscar(texto)).Codigo);

    [Fact]
    public void HomonimosVoltamTodos()
    {
        var achados = Dados.Buscar("Bom Jesus");
        Assert.Equal(["PB", "PI", "RN", "RS", "SC"], achados.Select(m => m.Uf).Order());
        Assert.Equal("PI", Assert.Single(Dados.Buscar("Bom Jesus PI")).Uf);
    }

    [Fact]
    public void ApostrofoEAcentoNaoAtrapalham() =>
        Assert.Equal("1100015", Assert.Single(Dados.Buscar("alta floresta doeste")).Codigo);

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Cidade Que Não Existe")]
    [InlineData("9999999")]
    public void TextoSemMunicipioVoltaVazio(string texto) => Assert.Empty(Dados.Buscar(texto));

    [Fact]
    public void TotaisDoPaisBatemComOIbge()
    {
        var (municipios, enderecos) = Dados.TotaisDoPais();
        Assert.Equal(5570, municipios);
        Assert.Equal(106_814_877, enderecos);
    }

    [Fact]
    public void RegistrosPorEspecieSomamOTotal()
    {
        var r = Dados.Resumir(Dados.PorCodigo("5208707")!);
        Assert.True(r.Enderecos > 0);
        Assert.Equal(r.RegistrosPorEspecie, r.Especies.Values.Sum());
    }
}
