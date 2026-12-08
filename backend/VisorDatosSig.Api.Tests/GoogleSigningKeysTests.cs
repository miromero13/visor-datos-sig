using Microsoft.Extensions.Configuration;
using Xunit;

namespace VisorDatosSig.Api.Tests;

public sealed class GoogleSigningKeysTests
{
    private sealed class ManualClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public async Task Keys_are_cached_for_the_max_age_and_forced_refreshes_are_throttled()
    {
        var google = new FakeGoogle();
        var clock = new ManualClock();
        var keys = new GoogleJwksSigningKeys(new HttpClient(google), clock);

        Assert.Single(await keys.GetAsync(false, default));
        await keys.GetAsync(false, default);
        Assert.Equal(1, google.JwksRequests);

        // An unknown kid forces one download; more forced refreshes within the interval reuse it.
        await keys.GetAsync(true, default);
        Assert.Equal(2, google.JwksRequests);
        await keys.GetAsync(true, default);
        Assert.Equal(2, google.JwksRequests);

        clock.Now += GoogleJwksSigningKeys.MinimumRefreshInterval;
        await keys.GetAsync(true, default);
        Assert.Equal(3, google.JwksRequests);

        clock.Now += TimeSpan.FromHours(6);
        await keys.GetAsync(false, default);
        Assert.Equal(4, google.JwksRequests);
    }

    [Fact]
    public async Task A_failed_download_keeps_the_previous_keys_and_fails_only_without_any()
    {
        var google = new FakeGoogle();
        var clock = new ManualClock();
        var keys = new GoogleJwksSigningKeys(new HttpClient(google), clock);
        var first = await keys.GetAsync(false, default);

        google.Fail = true;
        clock.Now += TimeSpan.FromHours(7);
        Assert.Same(first, await keys.GetAsync(false, default));

        var empty = new GoogleJwksSigningKeys(new HttpClient(google), clock);
        await Assert.ThrowsAsync<GoogleKeysUnavailableException>(() => empty.GetAsync(false, default));
    }

    [Theory]
    [InlineData("a.apps.googleusercontent.com, b.apps.googleusercontent.com", new[] { "a.apps.googleusercontent.com", "b.apps.googleusercontent.com" })]
    [InlineData("", new string[0])]
    public void Client_ids_come_from_one_comma_separated_value(string value, string[] expected)
    {
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["GoogleAuth:ClientIds"] = value }).Build();
        Assert.Equal(expected, GoogleAuthOptions.From(configuration).ClientIds);
    }

    [Fact]
    public void Client_ids_also_come_from_a_list()
    {
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["GoogleAuth:ClientIds:0"] = "a", ["GoogleAuth:ClientIds:1"] = "b" }).Build();
        Assert.Equal(["a", "b"], GoogleAuthOptions.From(configuration).ClientIds);
    }
}
