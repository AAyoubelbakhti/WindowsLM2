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
    public void AnAddressIsReadReadyToOpen(string text, string value) =>
        Assert.Equal(new LinkTarget(value, ItemTypes.Url), Validation.Parse(text));

    [Theory]
    [InlineData("\"C:\\Informes\\informe final.pdf\"", "C:\\Informes\\informe final.pdf")]
    [InlineData("\\\\servidor\\compartida", "\\\\servidor\\compartida")]
    public void APathIsReadWithoutTheQuotesOfWindows(string text, string value) =>
        Assert.Equal(new LinkTarget(value, ItemTypes.Path), Validation.Parse(text));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("\"\"")]
    [InlineData("hola")]
    [InlineData("una frase con punto. Y otra")]
    [InlineData("https://")]
    public void WhatIsNeitherIsNotALink(string? text) => Assert.Null(Validation.Parse(text));
}
