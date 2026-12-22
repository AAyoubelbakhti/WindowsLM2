using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public class ValidationTests
{
    [Theory]
    [InlineData("https://aelbak.dev/x?y=1", "https://aelbak.dev/x?y=1")]
    [InlineData("  HTTP://aelbak.dev  ", "HTTP://aelbak.dev")]
    [InlineData("www.aelbak.dev", "https://www.aelbak.dev")]
    [InlineData("github.com/usuario/repo", "https://github.com/usuario/repo")]
    [InlineData("localhost.test:8080/a", "https://localhost.test:8080/a")]
    [InlineData("example.com?q=1", "https://example.com?q=1")]
    [InlineData("www.españa.es", "https://www.españa.es")]
    [InlineData("пример.рф/путь", "https://пример.рф/путь")]
    [InlineData("ejemplo.xn--p1ai", "https://ejemplo.xn--p1ai")]
    [InlineData("web.archive.org/web/2020/https://elpais.com", "https://web.archive.org/web/2020/https://elpais.com")]
    [InlineData("192.168.1.1/admin", "http://192.168.1.1/admin")]
    [InlineData("localhost:3000", "http://localhost:3000")]
    [InlineData("file:///C:/a.txt", "file:///C:/a.txt")]
    public void AnAddressIsReadReadyToOpen(string text, string value) =>
        Assert.Equal(new LinkTarget(value, ItemTypes.Url), Validation.Parse(text));

    [Theory]
    [InlineData("\"C:\\Informes\\informe final.pdf\"", "C:\\Informes\\informe final.pdf")]
    [InlineData("\\\\servidor\\compartida", "\\\\servidor\\compartida")]
    [InlineData("/home/ana/x.txt", "/home/ana/x.txt")]
    [InlineData("~/notas", "~/notas")]
    [InlineData("C:/Informes/final.pdf", "C:/Informes/final.pdf")]
    [InlineData("content://media/1", "content://media/1")]
    public void APathIsReadWithoutTheQuotesOfWindows(string text, string value) =>
        Assert.Equal(new LinkTarget(value, ItemTypes.Path), Validation.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"\"")]
    [InlineData("hola")]
    [InlineData("una frase con punto. Y otra")]
    [InlineData("https://")]
    [InlineData("Documentos/x.txt")]
    [InlineData("Mira www.elpais.com/x")]
    public void WhatIsNeitherIsNotALink(string? text) => Assert.Null(Validation.Parse(text));
}
