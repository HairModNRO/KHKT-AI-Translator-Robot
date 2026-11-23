using Microsoft.AspNetCore.Mvc.Testing;

namespace TranslatorProxy.Tests;

public class HealthTests
{
    [Fact]
    public async Task Health_ReturnsOk()
    {
        await using var factory = new WebApplicationFactory<Program>();
        var body = await factory.CreateClient().GetStringAsync("/health");
        Assert.Equal("""{"ok":true}""", body);
    }
}
