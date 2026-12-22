using LinkManager2.Data;
using Xunit;

namespace LinkManager2.Tests;

public class BrowserAddressTests
{
    [Theory]
    [InlineData("http://192.168.1.1/", "http://192.168.1.1/")]
    [InlineData("https://es.wikipedia.org/wiki/Espa%C3%B1a", "https://es.wikipedia.org/wiki/Espa%C3%B1a")]
    [InlineData("file:///C:/Informes/a%20b.pdf", "C:\\Informes\\a b.pdf")]
    [InlineData("about:newtab", null)]
    [InlineData("chrome://newtab/", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void APageGivesItsOwnAddress(string? address, string? kept) => Assert.Equal(kept, BrowserAddress.OfPage(address));

    [Theory]
    [InlineData("aelbak.dev/x", "https://aelbak.dev/x")]
    [InlineData("http://aelbak.dev", "http://aelbak.dev")]
    [InlineData("192.168.1.1", "http://192.168.1.1")]
    [InlineData("C:/Informes/a%20b.pdf", "C:\\Informes\\a b.pdf")]
    [InlineData("chrome://settings", "chrome://settings")]
    public void WhatTheBarLeavesOutIsPutBack(string shown, string address) =>
        Assert.Equal(address, BrowserAddress.Complete(shown));

    [Theory]
    [InlineData("A - B — Mozilla Firefox", "A - B")]
    [InlineData("A — B - Google Chrome", "A — B")]
    [InlineData("Sin navegador", "Sin navegador")]
    [InlineData(" ", null)]
    public void TheTitleIsThatOfThePageAlone(string window, string? title) =>
        Assert.Equal(title, BrowserAddress.TitleOf(window));
}
