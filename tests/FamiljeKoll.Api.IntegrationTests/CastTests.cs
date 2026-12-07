using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Time.Testing;

namespace FamiljeKoll.Api.IntegrationTests;

public class CastApiFactory : ApiFactory
{
    public const string DeviceKey = "test-device-key-0123456789abcdefghijklmnop";
    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Cast:DeviceKeys:solbritt"] = DeviceKey,
            ["Cast:DeviceKeys:weak"] = "too-short",
        }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Time);
        });
    }
}

public class CastTests(CastApiFactory factory) : IClassFixture<CastApiFactory>
{
    private const string Family = "familj@example.com";
    private static readonly string Today = DateTime.Today.ToString("yyyy-MM-dd");
    private static readonly string Week = $"/api/activities?from={Today}&to={DateTime.Today.AddDays(6):yyyy-MM-dd}";

    private async Task<string> IssueTokenAsync()
    {
        var res = await factory.ClientFor(Family).PostAsync("/api/cast/token", null);
        res.EnsureSuccessStatusCode();
        return (await res.Content.ReadFromJsonAsync<CastTokenResult>())!.Token;
    }

    private HttpClient CastClient(string token)
    {
        var client = factory.ClientFor(null);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private async Task<Guid> CreateActivityAsync(string title)
    {
        var client = factory.ClientFor(Family);
        (await client.PostAsJsonAsync("/api/activities", new { title, date = Today, points = 0 })).EnsureSuccessStatusCode();
        var list = await client.GetFromJsonAsync<List<JsonElement>>(Week);
        return list!.First(a => a.GetProperty("title").GetString() == title).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task IssueToken_RequiresLoggedInFamilyMember()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.ClientFor(null).PostAsync("/api/cast/token", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await factory.ClientFor("stranger@example.com").PostAsync("/api/cast/token", null)).StatusCode);
    }

    [Fact]
    public async Task CastToken_CanReadWeekAndMarkDone()
    {
        var id = await CreateActivityAsync("Vattna blommor");
        var client = CastClient(await IssueTokenAsync());

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Week)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/members?includeArchived=true")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/categories")).StatusCode);
        var done = await client.PatchAsJsonAsync($"/api/activities/{id}/done", new { isDone = true, completedByMemberId = (Guid?)null });
        Assert.Equal(HttpStatusCode.OK, done.StatusCode);
    }

    [Fact]
    public async Task CastToken_IsDeniedEverythingElse()
    {
        var id = await CreateActivityAsync("Städa");
        var client = CastClient(await IssueTokenAsync());
        var activity = new { title = "X", date = Today, points = 0 };

        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/activities", activity)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync($"/api/activities/{id}", activity)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.DeleteAsync($"/api/activities/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/members", new { name = "A", color = "#000000" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/activities/upcoming")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/api/points")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/cast/token", null)).StatusCode);
    }

    [Fact]
    public async Task TamperedToken_IsUnauthorized()
    {
        var token = await IssueTokenAsync();
        var tampered = token[..^4] + (token.EndsWith("AAAA") ? "BBBB" : "AAAA");
        Assert.Equal(HttpStatusCode.Unauthorized, (await CastClient(tampered).GetAsync("/api/categories")).StatusCode);
    }

    [Fact]
    public async Task TokenForEmailNotOnAllowlist_IsForbidden()
    {
        var token = factory.Services.GetRequiredService<CastTokens>().Issue("removed@example.com").Token;
        Assert.Equal(HttpStatusCode.Forbidden, (await CastClient(token).GetAsync("/api/categories")).StatusCode);
    }

    [Fact]
    public async Task UnrefreshedToken_ExpiresAfter12Hours()
    {
        var token = factory.Services.GetRequiredService<CastTokens>().Issue(Family).Token;
        factory.Time.Advance(CastTokens.TokenLifetime);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CastClient(token).GetAsync("/api/categories")).StatusCode);
    }

    [Fact]
    public async Task RefreshedToken_LivesAtMost7DaysFromCastStart()
    {
        var castStart = factory.Time.GetUtcNow();
        var token = factory.Services.GetRequiredService<CastTokens>().Issue(Family).Token;

        // Refreshing every 11 hours keeps it alive for 6 days...
        for (var elapsed = TimeSpan.Zero; elapsed < TimeSpan.FromDays(6); elapsed += TimeSpan.FromHours(11))
        {
            factory.Time.Advance(TimeSpan.FromHours(11));
            var res = await CastClient(token).PostAsync("/api/cast/token/refresh", null);
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            token = (await res.Content.ReadFromJsonAsync<CastTokenResult>())!.Token;
        }
        Assert.Equal(HttpStatusCode.OK, (await CastClient(token).GetAsync("/api/categories")).StatusCode);

        // ...but 7 days after the cast started nothing works, not even refresh.
        factory.Time.SetUtcNow(castStart + CastTokens.MaxCastLifetime);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CastClient(token).GetAsync("/api/categories")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await CastClient(token).PostAsync("/api/cast/token/refresh", null)).StatusCode);
    }

    private async Task<HttpResponseMessage> DeviceTokenAsync(string? key)
    {
        var req = new HttpRequestMessage(HttpMethod.Post, "/api/cast/device-token");
        if (key is not null) req.Headers.Add("X-Device-Key", key);
        return await factory.ClientFor(null).SendAsync(req);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-key-wrong-key-wrong-key-wrong-key")]
    [InlineData("too-short")]
    public async Task DeviceToken_RequiresValidKey(string? key) =>
        Assert.Equal(HttpStatusCode.Unauthorized, (await DeviceTokenAsync(key)).StatusCode);

    [Fact]
    public async Task DeviceToken_GivesTheSameLimitedCastAccess()
    {
        var res = await DeviceTokenAsync(CastApiFactory.DeviceKey);
        res.EnsureSuccessStatusCode();
        var client = CastClient((await res.Content.ReadFromJsonAsync<CastTokenResult>())!.Token);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync(Week)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/api/cast/token/refresh", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsJsonAsync("/api/activities", new { title = "X", date = Today, points = 0 })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync("/api/cast/token", null)).StatusCode);
    }

    [Fact]
    public async Task TokenForRemovedDevice_IsForbidden()
    {
        var token = factory.Services.GetRequiredService<CastTokens>().Issue("device:removed").Token;
        Assert.Equal(HttpStatusCode.Forbidden, (await CastClient(token).GetAsync("/api/categories")).StatusCode);
    }
}
