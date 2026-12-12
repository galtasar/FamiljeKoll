using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace FamiljeKoll.Api.IntegrationTests;

public class KeyDirectoryTests
{
    private sealed class FakeEnv(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Test";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values.ToDictionary(v => v.Key, v => (string?)v.Value)).Build();

    private static IHostEnvironment Env(string name) => new FakeEnv(name);

    [Fact]
    public void Keys_live_next_to_the_database_file()
    {
        var dir = AuthSetup.KeyDirectory(Config(("ConnectionStrings:DefaultConnection", "Data Source=/home/data/familjekoll.db")), Env("Production"));
        Assert.Equal(Path.Combine(Path.GetDirectoryName(Path.GetFullPath("/home/data/familjekoll.db"))!, "keys"), dir);
    }

    [Fact]
    public void Explicit_setting_wins()
    {
        var dir = AuthSetup.KeyDirectory(Config(("DataProtection:KeyDirectory", "/keys"), ("ConnectionStrings:DefaultConnection", "Data Source=/x/a.db")), Env("Production"));
        Assert.Equal("/keys", dir);
    }

    [Fact]
    public void In_memory_database_in_production_keeps_keys_in_memory()
    {
        Assert.Null(AuthSetup.KeyDirectory(Config(("ConnectionStrings:DefaultConnection", "Data Source=:memory:")), Env("Production")));
    }
}
