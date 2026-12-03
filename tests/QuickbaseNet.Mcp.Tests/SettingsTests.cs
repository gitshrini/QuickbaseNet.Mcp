using Microsoft.Extensions.Configuration;

namespace QuickbaseNet.Mcp.Tests;

public class SettingsTests
{
    [Fact]
    public void Lists_every_missing_setting_at_once()
    {
        var ex = Assert.Throws<SettingsException>(() => ServerSettings.Load(Config([]), requireToken: true));

        Assert.Equal(3, ex.Problems.Count);
        Assert.Contains(ex.Problems, p => p.StartsWith("QB_REALM", StringComparison.Ordinal));
        Assert.Contains(ex.Problems, p => p.StartsWith("QB_USER_TOKEN", StringComparison.Ordinal));
        Assert.Contains(ex.Problems, p => p.StartsWith("QB_ALLOWED_APPS", StringComparison.Ordinal));
        Assert.Contains("QB_REALM is required", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Defaults_to_read_mode_and_200_rows()
    {
        var settings = ServerSettings.Load(Config(new() { ["QB_REALM"] = "acme.quickbase.com", ["QB_ALLOWED_APPS"] = "bqabc1234, bqdef5678" }), requireToken: false);

        Assert.Equal(AccessMode.Read, settings.Mode);
        Assert.Equal(200, settings.MaxRows);
        Assert.Equal(["bqabc1234", "bqdef5678"], settings.AllowedApps.Order());
        Assert.Empty(settings.AllowedTables);
        Assert.True(settings.HiddenFields.IsEmpty);
    }

    [Theory]
    [InlineData("QB_MAX_ROWS", "6000", "QB_MAX_ROWS is 6000 but the limit is 5000.")]
    [InlineData("QB_MAX_ROWS", "0", "QB_MAX_ROWS must be a whole number from 1 to 5000. Got '0'.")]
    [InlineData("QB_MODE", "admin", "QB_MODE must be read or write. Got 'admin'.")]
    [InlineData("QB_REALM", "https://acme.quickbase.com", "QB_REALM should be a host name such as acme.quickbase.com, not a URL. Got 'https://acme.quickbase.com'.")]
    [InlineData("QB_ALLOWED_TABLES", "bq-bad!", "QB_ALLOWED_TABLES has 'bq-bad!', which is not a table ID.")]
    public void Rejects_invalid_values_with_a_clear_message(string key, string value, string expected)
    {
        var values = new Dictionary<string, string?> { ["QB_REALM"] = "acme.quickbase.com", ["QB_ALLOWED_APPS"] = "bqabc1234", [key] = value };

        var ex = Assert.Throws<SettingsException>(() => ServerSettings.Load(Config(values), requireToken: false));

        Assert.Equal([expected], ex.Problems);
    }

    [Fact]
    public void Hidden_fields_match_by_fid_label_and_table()
    {
        var hidden = HiddenFields.Parse("12, ssn, bqprojects.20, bqprojects.Bonus");

        Assert.True(hidden.Matches("anytable", 12, "Whatever"));
        Assert.True(hidden.Matches("anytable", 99, "SSN"));
        Assert.True(hidden.Matches("bqprojects", 20, "Notes"));
        Assert.True(hidden.Matches("bqprojects", 21, "bonus"));
        Assert.False(hidden.Matches("bqtasks01", 20, "Notes"));
        Assert.False(hidden.Matches("bqtasks01", 21, "Bonus"));
    }

    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();
}
